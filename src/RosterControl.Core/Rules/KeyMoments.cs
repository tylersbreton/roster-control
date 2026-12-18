using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>What a key moment was.</summary>
public enum MomentKind
{
    /// <summary>The game's first kill.</summary>
    FirstBlood,
    /// <summary>Your triple, quadra or penta kill (<see cref="KeyMoment.Count"/> kills, each within 10 s of the one before).</summary>
    Multikill,
    /// <summary>
    /// A player on a streak (<see cref="KeyMoment.Count"/> kills without dying) killed: by you or with your help
    /// (<see cref="KeyMoment.Ours"/>), or you on yours (not ours).
    /// </summary>
    Shutdown,
    /// <summary>Kills close together (<see cref="KeyMoment.OurKills"/>–<see cref="KeyMoment.TheirKills"/>), until <see cref="KeyMoment.Until"/>.</summary>
    Teamfight,
    /// <summary>An epic monster (<see cref="KeyMoment.Monster"/>): the first dragon, the fourth (the soul), the Elder, the first grubs, the first Herald, Baron, Atakhan.</summary>
    Objective,
    /// <summary>The game's first tower.</summary>
    FirstTower,
    /// <summary>A team's first inhibitor.</summary>
    Inhibitor,
    /// <summary>Your team's gold lead moved by <see cref="KeyMoment.Gold"/> between <see cref="KeyMoment.T"/> and <see cref="KeyMoment.Until"/>.</summary>
    GoldSwing,
    /// <summary>You died and the enemy team took <see cref="KeyMoment.Monster"/> (or a tower) within a minute.</summary>
    DeathBeforeObjective,
}

/// <summary>
/// One turning point in a game. <see cref="Ours"/>: it went your team's way (the marker's colour); <see cref="You"/>: you
/// were in on it (a kill, an assist, a death, a monster). <see cref="Strong"/> ones (Baron, the Elder, the soul, Atakhan,
/// an inhibitor, an ace) get a bigger mark on the chart.
/// </summary>
public sealed record KeyMoment(
    int T,
    MomentKind Kind,
    bool Ours,
    bool You,
    string? Monster = null,
    string? Sub = null,
    int Count = 0,
    int OurKills = 0,
    int TheirKills = 0,
    int Gold = 0,
    int Until = 0,
    int Player = -1,
    bool Ace = false)
{
    public bool Strong => Ace || Kind == MomentKind.Inhibitor
        || Kind == MomentKind.Objective && (Monster is "BARON_NASHOR" or "ATAKHAN" || Sub == "ELDER_DRAGON" || Count >= 4);
}

/// <summary>
/// A Summoner's Rift game's turning points from its timeline, as seen by one player (<c>me</c>): at most
/// <see cref="Max"/>, the weightiest, in time order.
/// </summary>
public static class KeyMoments
{
    public const int Max = 10;
    /// <summary>Kills this close (seconds) to the one before are the same fight.</summary>
    public const int FightGapSeconds = 20;
    /// <summary>A fight needs this many kills in all.</summary>
    public const int FightKills = 4;
    /// <summary>Kills without dying that make a player's death a shutdown.</summary>
    public const int ShutdownStreak = 3;
    /// <summary>The smallest team gold swing worth a moment, and the most minutes it may take.</summary>
    public const int SwingGold = 2_000, SwingMinutes = 3;

    private static readonly string[] Epic = ["DRAGON", "HORDE", "RIFTHERALD", "BARON_NASHOR", "ATAKHAN"];

    public static IReadOnlyList<KeyMoment> For(RiotMatch match, RiotTimeline timeline, int me)
    {
        var players = match.Players;
        if (match.Map != 11 || match.Remake || me < 0 || me >= players.Count) return [];
        bool Valid(int p) => p >= 0 && p < players.Count;
        var myTeam = players[me].Team;
        bool Ally(int p) => Valid(p) && players[p].Team == myTeam;
        bool In(RiotTimelineEvent e) => e.P == me || e.Victim == me || e.Assists?.Contains(me) == true;
        var moments = new List<(KeyMoment Moment, int Weight)>();
        var kills = timeline.Events.Where(e => e.K == "kill" && Valid(e.Victim)).OrderBy(e => e.T).ToList();

        // First blood (a tower or minions' kill goes to the other team).
        if (kills.FirstOrDefault() is { } blood)
            moments.Add((new KeyMoment(blood.T, MomentKind.FirstBlood, !Ally(blood.Victim), In(blood), Player: blood.P), 3));

        // Your multikills, and shutdowns you were in on (or of you).
        var streak = new int[players.Count];
        var run = 0;
        var runStart = 0;
        var runLast = int.MinValue;
        void CloseRun()
        {
            if (run >= 3) moments.Add((new KeyMoment(runStart, MomentKind.Multikill, true, true, Count: run, Until: runLast), 4 + run));
            run = 0;
        }
        foreach (var k in kills)
        {
            if (streak[k.Victim] >= ShutdownStreak && (k.Victim == me || (!Ally(k.Victim) && In(k))))
                moments.Add((new KeyMoment(k.T, MomentKind.Shutdown, k.Victim != me, true, Count: streak[k.Victim], Player: k.Victim == me ? k.P : k.Victim), 5));
            streak[k.Victim] = 0;
            if (Valid(k.P)) streak[k.P]++;
            if (k.P == me)
            {
                if (run > 0 && k.T - runLast > 10) CloseRun();
                if (run == 0) runStart = k.T;
                run++;
                runLast = k.T;
            }
        }
        CloseRun();

        // Teamfights: kills close together, four or more.
        var fight = new List<RiotTimelineEvent>();
        void CloseFight()
        {
            if (fight.Count >= FightKills)
            {
                var ours = fight.Count(k => !Ally(k.Victim));
                var theirs = fight.Count - ours;
                var ace = fight.Where(k => !Ally(k.Victim)).Select(k => k.Victim).Distinct().Count() == 5
                    || fight.Where(k => Ally(k.Victim)).Select(k => k.Victim).Distinct().Count() == 5;
                moments.Add((new KeyMoment(fight[0].T, MomentKind.Teamfight, ours > theirs, fight.Any(In), OurKills: ours, TheirKills: theirs,
                    Until: fight[^1].T, Ace: ace), 5 + fight.Count + (ace ? 3 : 0)));
            }
            fight.Clear();
        }
        foreach (var k in kills)
        {
            if (fight.Count > 0 && k.T - fight[^1].T > FightGapSeconds) CloseFight();
            fight.Add(k);
        }
        CloseFight();

        // Epic monsters: the first dragon, the soul (a team's fourth), the Elder, the first grubs and Herald, Baron, Atakhan.
        var dragons = new Dictionary<int, int>();
        var seen = new HashSet<string>();
        var monsters = timeline.Events.Where(e => e.K == "monster" && Epic.Contains(e.Monster)).OrderBy(e => e.T).ToList();
        foreach (var m in monsters)
        {
            var ours = m.Team == myTeam;
            var you = m.P == me || m.Assists?.Contains(me) == true;
            var elder = m.Sub == "ELDER_DRAGON";
            var count = 0;
            if (m.Monster == "DRAGON" && !elder) count = dragons[m.Team] = dragons.GetValueOrDefault(m.Team) + 1;
            var weight = m.Monster switch
            {
                "BARON_NASHOR" => 9,
                "ATAKHAN" => 7,
                "DRAGON" when elder => 9,
                "DRAGON" when count == 4 => 8,
                "DRAGON" when seen.Add("DRAGON") => 4,
                "HORDE" when seen.Add("HORDE") => 3,
                "RIFTHERALD" when seen.Add("RIFTHERALD") => 3,
                _ => 0,
            };
            if (weight > 0) moments.Add((new KeyMoment(m.T, MomentKind.Objective, ours, you, m.Monster, m.Sub, count), weight));
        }

        // Buildings: the first tower, each team's first inhibitor (an event names the team that lost it).
        var buildings = timeline.Events.Where(e => e.K == "building").OrderBy(e => e.T).ToList();
        if (buildings.FirstOrDefault(b => b.Building == "TOWER_BUILDING") is { } tower)
            moments.Add((new KeyMoment(tower.T, MomentKind.FirstTower, tower.Team != myTeam, tower.P == me), 3));
        foreach (var team in new[] { 100, 200 })
            if (buildings.FirstOrDefault(b => b.Building == "INHIBITOR_BUILDING" && b.Team == team) is { } inhib)
                moments.Add((new KeyMoment(inhib.T, MomentKind.Inhibitor, team != myTeam, inhib.P == me), 6));

        // Gold swings: the biggest moves in your team's lead within a few minutes, not overlapping.
        var lead = timeline.Frames.OrderBy(f => f.T).Select(f => (f.T, Lead: Enumerable.Range(0, players.Count)
            .Sum(i => players[i].Team == myTeam ? f.Gold(i) : -f.Gold(i)))).ToList();
        var swings = new List<(int From, int To, int Gold)>();
        for (var i = 0; i < lead.Count; i++)
            for (var j = i + 1; j < lead.Count && lead[j].T - lead[i].T <= SwingMinutes * 60 + 30; j++)
                if (Math.Abs(lead[j].Lead - lead[i].Lead) >= SwingGold) swings.Add((lead[i].T, lead[j].T, lead[j].Lead - lead[i].Lead));
        var picked = new List<(int From, int To, int Gold)>();
        foreach (var s in swings.OrderByDescending(s => Math.Abs(s.Gold)).ThenBy(s => s.To - s.From))
            if (picked.Count < 3 && picked.All(p => s.To <= p.From || s.From >= p.To)) picked.Add(s);
        foreach (var s in picked)
            moments.Add((new KeyMoment(s.From, MomentKind.GoldSwing, s.Gold > 0, false, Gold: s.Gold, Until: s.To), 4 + Math.Abs(s.Gold) / 1_000));

        // Your deaths just before the enemy team took an objective.
        foreach (var death in kills.Where(k => k.Victim == me))
        {
            var taken = monsters.FirstOrDefault(m => m.Team != myTeam && m.T > death.T && m.T - death.T <= 60 && m.Monster is not "HORDE")
                ?? buildings.FirstOrDefault(b => b.Team == myTeam && b.T > death.T && b.T - death.T <= 60 && b.Building == "INHIBITOR_BUILDING");
            if (taken is null) continue;
            moments.Add((new KeyMoment(death.T, MomentKind.DeathBeforeObjective, false, true, taken.K == "monster" ? taken.Monster : "INHIBITOR",
                taken.Sub, Until: taken.T, Player: death.P), 6));
        }

        return moments.OrderByDescending(m => m.Weight).ThenBy(m => m.Moment.T).Take(Max)
            .Select(m => m.Moment).OrderBy(m => m.T).ToList();
    }
}
