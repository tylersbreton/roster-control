using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>Who else was in on a lane duel kill, on the side that won it.</summary>
public enum DuelHelp
{
    /// <summary>The winner alone (towers and minions aside).</summary>
    Alone,
    /// <summary>The winner's jungler helped.</summary>
    Jungler,
    /// <summary>Someone else helped, without the jungler.</summary>
    Others,
}

/// <summary>A kill between you and your lane opponent before 14:00: when, whether you won it, and who helped the winner.</summary>
public sealed record DuelKill(int T, bool Won, DuelHelp Help);

/// <summary>
/// A turret plate in your lane: when, whether your team took it (else lost it), and <see cref="ByLaner"/>: you took it,
/// or (a plate lost) your lane opponent took it.
/// </summary>
public sealed record PlateFall(int T, bool Ours, bool ByLaner);

/// <summary>The first tower to fall in your lane: when, and whether it was theirs.</summary>
public sealed record LaneTower(int T, bool Ours);

/// <summary>
/// Top and mid: the lane duel against your opponent from a game's timeline. Your kills on them and theirs on you before
/// 14:00 and who helped the winner; solo kills over the whole game (Riot's own count, game format 2 on); and (timeline
/// version 5) the turret plates in your lane, taken and lost, and the first tower to fall there.
/// </summary>
public sealed class LaneDuelReport
{
    public LaneDuelReport(RiotMatch match, RiotTimeline timeline, int me, int opponent)
    {
        Match = match;
        Me = me;
        Opponent = opponent;
        var players = match.Players;
        bool Valid(int p) => p >= 0 && p < players.Count;
        var myTeam = Valid(me) ? players[me].Team : 100;
        int JunglerOf(int team) => Enumerable.Range(0, players.Count).FirstOrDefault(i => players[i].Team == team && players[i].Role == Position.Jungle, -1);
        var myJungler = JunglerOf(myTeam);
        var theirJungler = JunglerOf(300 - myTeam);

        var kills = new List<DuelKill>();
        if (Valid(me) && Valid(opponent))
            foreach (var e in timeline.Events.Where(e => e.K == "kill" && e.T < LaneReport.EarlySeconds).OrderBy(e => e.T))
            {
                var side = new[] { e.P }.Concat(e.Assists ?? []).Where(Valid).Distinct().ToList();
                bool won;
                if (e.Victim == opponent && side.Contains(me)) won = true;
                else if (e.Victim == me && side.Contains(opponent)) won = false;
                else continue;
                var winner = won ? me : opponent;
                var jungler = won ? myJungler : theirJungler;
                var helpers = side.Where(p => p != winner).ToList();
                kills.Add(new DuelKill(e.T, won, helpers.Count == 0 ? DuelHelp.Alone : helpers.Contains(jungler) ? DuelHelp.Jungler : DuelHelp.Others));
            }
        Kills = kills;

        var mine = Valid(me) ? players[me].Stats : null;
        HasStats = mine is not null;
        SoloKills = mine?.SoloKills ?? 0;
        OpponentSoloKills = Valid(opponent) ? players[opponent].Stats?.SoloKills : null;

        // Plates and the lane's first tower (a plate or building event names the team that lost it).
        HasPlates = timeline.V >= 5;
        var lane = LaneName(Valid(me) ? players[me].Role : null);
        Plates = lane is null ? []
            : timeline.Events.Where(e => e.K == "plate" && e.Lane == lane).OrderBy(e => e.T)
                .Select(e => new PlateFall(e.T, e.Team != myTeam, e.Team != myTeam ? e.P == me : Valid(opponent) && e.P == opponent)).ToList();
        Tower = lane is not null && timeline.Events.Where(e => e.K == "building" && e.Building == "TOWER_BUILDING" && e.Lane == lane).MinBy(e => e.T) is { } tower
            ? new LaneTower(tower.T, tower.Team != myTeam)
            : null;
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    public int Opponent { get; }
    public bool HasOpponent => Opponent >= 0;
    public IReadOnlyList<DuelKill> Kills { get; }
    public int Won => Kills.Count(k => k.Won);
    public int Lost => Kills.Count(k => !k.Won);
    /// <summary>The game has Riot's own figures (solo kills).</summary>
    public bool HasStats { get; }
    /// <summary>Riot's count of your kills with no help from your team, over the whole game.</summary>
    public int SoloKills { get; }
    public int? OpponentSoloKills { get; }
    /// <summary>The timeline has turret plates (version 5).</summary>
    public bool HasPlates { get; }
    public IReadOnlyList<PlateFall> Plates { get; }
    public int PlatesTaken => Plates.Count(p => p.Ours);
    public int PlatesLost => Plates.Count(p => !p.Ours);
    /// <summary>Plates you took yourself (the rest of your team's went to others or to minions).</summary>
    public int PlatesByYou => Plates.Count(p => p.Ours && p.ByLaner);
    /// <summary>The first tower to fall in your lane, if one did.</summary>
    public LaneTower? Tower { get; }

    /// <summary>Riot's lane name in timeline events for a role: TOP_LANE, MID_LANE, BOT_LANE; null for the jungle.</summary>
    public static string? LaneName(Position? role) => role switch
    {
        Position.Top => "TOP_LANE",
        Position.Middle => "MID_LANE",
        Position.Bottom or Position.Support => "BOT_LANE",
        _ => null,
    };
}

/// <summary>Your share of your team's damage to champions, your damage and gold, and your time dead.</summary>
public sealed record DamageLine(double Share, int Damage, int Gold, int TimeDead)
{
    /// <summary>Damage to champions for each 1,000 gold earned.</summary>
    public double PerThousandGold => Gold <= 0 ? double.NaN : Damage * 1000.0 / Gold;

    /// <summary>A player's line: Riot's own share when the game has it, else their damage over their team's.</summary>
    public static DamageLine? Of(RiotMatch match, int player)
    {
        if (player < 0 || player >= match.Players.Count) return null;
        var p = match.Players[player];
        var team = match.Players.Where(x => x.Team == p.Team).Sum(x => (double)x.Damage);
        var share = p.Stats is { DamageShare: > 0 } s ? s.DamageShare : team > 0 ? p.Damage / team : 0;
        return new DamageLine(share, p.Damage, p.Gold, p.Stats?.TimeDead ?? 0);
    }
}

/// <summary>Where you were when something happened: in on it, near it, or away.</summary>
public enum Presence { In, Near, Away }

/// <summary>
/// A roam from mid: from <see cref="From"/> (the last minute you were seen in mid) to <see cref="To"/> (back, or the end
/// of the laning phase), your takedowns and deaths, objectives your team took, and what it cost: your CS swing against
/// the enemy mid laner, and plates your team lost in mid meanwhile (timeline version 5).
/// </summary>
public sealed record LaneRoam(int From, int To, int Takedowns, int Deaths, int Objectives, int? CsSwing, int PlatesLost)
{
    /// <summary>A takedown or an objective came of it.</summary>
    public bool Paid => Takedowns > 0 || Objectives > 0;
}

/// <summary>
/// Something your jungler did that a mid laner can help with: an epic monster taken (<see cref="Monster"/>, Riot's name;
/// Void Grubs taken together are one, with <see cref="Count"/>), or a fight in the river or a jungle with your jungler
/// in it (<see cref="Monster"/> null; <see cref="Count"/> kills). <see cref="Ours"/>: your team took the monster or
/// got more of the kills. <see cref="You"/>: whether you were in on it, near, or away.
/// </summary>
public sealed record JungleHelp(int T, string? Monster, bool Ours, Presence You, int Count = 1)
{
    public bool IsFight => Monster is null;
}

/// <summary>
/// Mid: roams before 14:00 (positions, timeline version 3) and what they cost; your part in your jungler's epic monsters
/// before 20:00 and in the fights in the river and the jungles before 14:00 your jungler was in.
/// </summary>
public sealed class MidReport
{
    /// <summary>Epic monsters until this time count for helping your jungler (the early ones).</summary>
    public const int HelpUntil = 20 * 60;
    /// <summary>Map units from the mid lane's line (x = y) that count as having left it.</summary>
    internal const int RoamDistance = 3_000;
    /// <summary>Kills within this many seconds of the last are one fight.</summary>
    internal const int FightGap = 20;

    public MidReport(RiotMatch match, RiotTimeline timeline, int me, int opponent)
    {
        Match = match;
        Me = me;
        Opponent = opponent;
        HasPlaces = timeline.V >= 3;
        var players = match.Players;
        bool Valid(int p) => p >= 0 && p < players.Count;
        var myTeam = Valid(me) ? players[me].Team : 100;
        bool Enemy(int p) => Valid(p) && players[p].Team != myTeam;
        bool Ally(int p) => Valid(p) && players[p].Team == myTeam;
        var jungler = Enumerable.Range(0, players.Count).FirstOrDefault(i => Ally(i) && i != me && players[i].Role == Position.Jungle, -1);
        Jungler = jungler;

        // Roams: minutes in the laning phase away from mid and out of both bases.
        var roams = new List<LaneRoam>();
        var frames = timeline.Frames;
        if (HasPlaces && Valid(me))
            for (var i = 1; i < frames.Count; i++)
            {
                if (frames[i].T < SupportReport.RoamFrom || frames[i].T > LaneReport.EarlySeconds || !Away(frames[i], me)) continue;
                var end = i;
                while (end + 1 < frames.Count && frames[end + 1].T <= LaneReport.EarlySeconds && Away(frames[end + 1], me)) end++;
                var from = frames[i - 1].T;
                var to = end + 1 < frames.Count ? frames[end + 1].T : frames[end].T;
                var inside = timeline.Events.Where(e => e.T > from && e.T <= to).ToList();
                var kills = inside.Where(e => e.K == "kill").ToList();
                int? swing = Valid(opponent) && end + 1 < frames.Count
                    ? (frames[end + 1].Cs(me) - frames[end + 1].Cs(opponent)) - (frames[i - 1].Cs(me) - frames[i - 1].Cs(opponent))
                    : null;
                roams.Add(new LaneRoam(from, to,
                    kills.Count(e => Enemy(e.Victim) && (e.P == me || e.Assists?.Contains(me) == true)),
                    kills.Count(e => e.Victim == me),
                    inside.Count(e => (e.K == "monster" && e.Team == myTeam) || (e.K == "building" && e.Team != myTeam && e.Team != 0)),
                    swing,
                    inside.Count(e => e.K == "plate" && e.Lane == "MID_LANE" && e.Team == myTeam)));
                i = end;
            }
        Roams = roams;

        // Your jungler's epic monsters (either team's) before 20:00.
        var help = new List<JungleHelp>();
        foreach (var e in timeline.Events.Where(e => e.K == "monster" && e.T < HelpUntil && e.Monster is "DRAGON" or "HORDE" or "RIFTHERALD").OrderBy(e => e.T))
        {
            var ours = e.Team == myTeam;
            var you = e.P == me || e.Assists?.Contains(me) == true ? Presence.In : JungleReport.Near(timeline, me, e) ? Presence.Near : Presence.Away;
            if (e.Monster == "HORDE" && help.Count > 0 && help[^1] is { Monster: "HORDE" } last && last.Ours == ours && e.T - last.T <= 90)
            {
                help[^1] = last with { You = (Presence)Math.Min((int)last.You, (int)you), Count = last.Count + 1 };
                continue;
            }
            help.Add(new JungleHelp(e.T, e.Monster, ours, you));
        }

        // Fights in the river or a jungle (not a lane) before 14:00 with your jungler in them.
        if (Valid(jungler))
        {
            var fight = new List<RiotTimelineEvent>();
            void Close()
            {
                if (fight.Count == 0) return;
                if (fight.Any(k => k.P == jungler || k.Victim == jungler || k.Assists?.Contains(jungler) == true))
                {
                    var ourKills = fight.Count(k => Enemy(k.Victim));
                    var inOn = fight.Any(k => k.P == me || k.Victim == me || k.Assists?.Contains(me) == true);
                    var near = !inOn && fight.Any(k => (k.X != 0 || k.Y != 0) && timeline.Frames.Any(f => Math.Abs(f.T - k.T) <= 60 && f.HasPlace(me)
                        && JungleReport.Distance(f.X(me), f.Y(me), k.X, k.Y) <= JungleReport.NearDistance));
                    help.Add(new JungleHelp(fight[0].T, null, ourKills > fight.Count - ourKills, inOn ? Presence.In : near ? Presence.Near : Presence.Away, fight.Count));
                }
                fight.Clear();
            }
            foreach (var k in timeline.Events.Where(e => e.K == "kill" && e.T < LaneReport.EarlySeconds && (e.X != 0 || e.Y != 0) && !SupportReport.InLane(e.X, e.Y)).OrderBy(e => e.T))
            {
                if (fight.Count > 0 && k.T - fight[^1].T > FightGap) Close();
                fight.Add(k);
            }
            Close();
        }
        Help = help.OrderBy(h => h.T).ToList();
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    public int Opponent { get; }
    /// <summary>Your jungler, as a player number; -1 when there's none.</summary>
    public int Jungler { get; }
    /// <summary>The timeline has places (version 3 on): roams and fights need them.</summary>
    public bool HasPlaces { get; }
    public IReadOnlyList<LaneRoam> Roams { get; }
    public IReadOnlyList<JungleHelp> Help { get; }

    /// <summary>Away from mid (more than <see cref="RoamDistance"/> from its line) and out of both bases; unknown places aren't.</summary>
    internal static bool Away(RiotTimelineFrame frame, int player)
    {
        var (x, y) = (frame.X(player), frame.Y(player));
        if (x == 0 && y == 0) return false;
        if ((x < 4_200 && y < 4_200) || (x > 10_600 && y > 10_600)) return false;
        return Math.Abs(x - y) > RoamDistance;
    }
}

/// <summary>A shopping trip after the start: when, and the gold you had on hand as you got there (timeline version 5; an estimate).</summary>
public sealed record ShoppingTrip(int T, int? OnHand);

/// <summary>How a death after the laning phase came about.</summary>
public enum LateDeathKind
{
    /// <summary>In a fight, the first of your team to die.</summary>
    FirstInFight,
    /// <summary>In a fight, after a teammate.</summary>
    LaterInFight,
    /// <summary>No other kill nearby: caught on your own.</summary>
    CaughtAlone,
}

/// <summary>A death after 14:00: when, how, and the enemies in on it (player numbers).</summary>
public sealed record LateDeath(int T, LateDeathKind Kind, IReadOnlyList<int> By);

/// <summary>
/// The ADC: when your first two legendary items were done against the enemy ADC, the gold on hand at each trip to the
/// shop (timeline version 5, estimated between Riot's once-a-minute figures), and how each death after 14:00 came about
/// (first of your team to die in a fight, later in one, or caught alone). The bottom lane pair is in the support report.
/// </summary>
public sealed class AdcReport
{
    /// <summary>Trips to the shop this close (seconds) to the last buy are the same trip.</summary>
    internal const int TripGap = 60;
    /// <summary>Buys before this (seconds) are the starting items, not a trip back.</summary>
    public const int StartSeconds = 90;

    public AdcReport(RiotMatch match, RiotTimeline timeline, int me, int opponent, Func<int, bool>? isLegendary)
    {
        Match = match;
        Me = me;
        Opponent = opponent;
        var players = match.Players;
        bool Valid(int p) => p >= 0 && p < players.Count;
        var myTeam = Valid(me) ? players[me].Team : 100;
        bool Enemy(int p) => Valid(p) && players[p].Team != myTeam;

        HasItems = isLegendary is not null;
        MyItems = isLegendary is null || !Valid(me) ? (null, null) : FirstItems(timeline, me, isLegendary);
        OpponentItems = isLegendary is null || !Valid(opponent) ? (null, null) : FirstItems(timeline, opponent, isLegendary);

        // Trips to the shop, and the gold on hand as each began.
        HasGold = timeline.V >= 5;
        var trips = new List<ShoppingTrip>();
        var last = int.MinValue;
        foreach (var t in Bought(timeline, me).Select(e => e.T))
        {
            if (t - last > TripGap && t >= StartSeconds) trips.Add(new ShoppingTrip(t, HasGold ? OnHand(timeline, me, t) : null));
            last = t;
        }
        Trips = trips;

        // Deaths after 14:00: in a fight (other kills close by), or caught alone.
        var late = timeline.Events.Where(e => e.K == "kill" && e.T >= LaneReport.EarlySeconds).OrderBy(e => e.T).ToList();
        var deaths = new List<LateDeath>();
        for (var i = 0; i < late.Count; i++)
        {
            var d = late[i];
            if (d.Victim != me) continue;
            var by = new[] { d.P }.Concat(d.Assists ?? []).Where(Enemy).Distinct().ToList();
            bool Close(RiotTimelineEvent k) => Math.Abs(k.T - d.T) <= SupportReport.FightSeconds
                && (k.X == 0 && k.Y == 0 || d.X == 0 && d.Y == 0 || JungleReport.Distance(k.X, k.Y, d.X, d.Y) <= SupportReport.FightUnits);
            if (!late.Where((k, j) => j != i).Any(Close))
            {
                deaths.Add(new LateDeath(d.T, LateDeathKind.CaughtAlone, by));
                continue;
            }
            // The fight: kills chained within a gap of each other, back from this death.
            var start = i;
            while (start > 0 && late[start].T - late[start - 1].T <= SupportReport.FightSeconds) start--;
            var teammatesBefore = late.Skip(start).Take(i - start).Count(k => Valid(k.Victim) && players[k.Victim].Team == myTeam);
            deaths.Add(new LateDeath(d.T, teammatesBefore == 0 ? LateDeathKind.FirstInFight : LateDeathKind.LaterInFight, by));
        }
        LateDeaths = deaths;
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    public int Opponent { get; }
    /// <summary>Built with the game data (item tiers): the item timings need it.</summary>
    public bool HasItems { get; }
    public (int? First, int? Second) MyItems { get; }
    public (int? First, int? Second) OpponentItems { get; }
    /// <summary>Seconds your first legendary item was done before the enemy ADC's (negative: after); null unless both were.</summary>
    public int? FirstItemLead => MyItems.First is { } m && OpponentItems.First is { } o ? o - m : null;
    public int? SecondItemLead => MyItems.Second is { } m && OpponentItems.Second is { } o ? o - m : null;
    /// <summary>The timeline has gold on hand (version 5).</summary>
    public bool HasGold { get; }
    public IReadOnlyList<ShoppingTrip> Trips { get; }
    public IReadOnlyList<LateDeath> LateDeaths { get; }

    /// <summary>A player's buys in order, an undo taking back the buy it undid.</summary>
    internal static List<RiotTimelineEvent> Bought(RiotTimeline timeline, int player)
    {
        var bought = new List<RiotTimelineEvent>();
        foreach (var e in timeline.Events.Where(e => e.P == player).OrderBy(e => e.T))
        {
            if (e.K == "buy") bought.Add(e);
            else if (e.K == "undo" && bought.FindLastIndex(b => b.Item == e.Item) is var i and >= 0) bought.RemoveAt(i);
        }
        return bought;
    }

    /// <summary>When a player's first two legendary items were bought.</summary>
    public static (int? First, int? Second) FirstItems(RiotTimeline timeline, int player, Func<int, bool> isLegendary)
    {
        var done = Bought(timeline, player).Where(e => isLegendary(e.Item)).ToList();
        return (done.Count > 0 ? done[0].T : null, done.Count > 1 ? done[1].T : null);
    }

    /// <summary>
    /// Gold on hand at a time: the last frame's, plus what was earned since, spread evenly over the minute to the next
    /// frame (frames are a minute apart). Null without gold on hand in the frames.
    /// </summary>
    public static int? OnHand(RiotTimeline timeline, int player, int t)
    {
        var frames = timeline.Frames;
        var i = -1;
        for (var j = 0; j < frames.Count && frames[j].T <= t; j++) i = j;
        if (i < 0 || frames[i].OnHand(player) is not { } had) return null;
        if (i + 1 >= frames.Count || frames[i + 1].T <= frames[i].T) return had;
        var earned = frames[i + 1].Gold(player) - frames[i].Gold(player);
        return had + (int)Math.Round(earned * (double)(t - frames[i].T) / (frames[i + 1].T - frames[i].T));
    }
}
