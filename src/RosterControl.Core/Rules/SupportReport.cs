using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>The support quest: when the World Atlas became a Runic Compass, and when the quest was done (Bounty of Worlds).</summary>
public sealed record QuestTimes(int? Compass, int? Done);

/// <summary>The bottom lane pair (you and your partner) against theirs at a minute: gold and XP, both summed.</summary>
public sealed record PairSnapshot(int Minute, int Gold, int Xp, int TheirGold, int TheirXp)
{
    public int GoldLead => Gold - TheirGold;
    public int XpLead => Xp - TheirXp;
}

/// <summary>
/// A roam: from <see cref="From"/> (the last minute you were seen on the bottom side) to <see cref="To"/> (back, or the
/// end of the laning phase), your takedowns and deaths, objectives your team took, and what it cost your partner:
/// their deaths, and their CS swing against the enemy bottom laner.
/// </summary>
public sealed record Roam(int From, int To, int Takedowns, int Deaths, int Objectives, int PartnerDeaths, int? PartnerCsSwing)
{
    /// <summary>A takedown or an objective came of it.</summary>
    public bool Paid => Takedowns > 0 || Objectives > 0;
}

/// <summary>A death in the river or the enemy's jungle with no fight around it: when, where, and the enemies in on it.</summary>
public sealed record CaughtOut(int T, bool River, IReadOnlyList<int> By);

/// <summary>An epic monster: when, which (Riot's name), whether your team took it, and the wards placed in the 90 s before.</summary>
public sealed record ObjectiveSetup(int T, string Monster, bool Ours, int YourWards, int TeamWards, int EnemyWards);

/// <summary>
/// A support's game from its timeline (version 3 for positions, wards and the quest; older ones give what they can):
/// the support quest race against the enemy support, the bottom lane pair against theirs at 10 and 15, wards placed
/// against the lane opponent minute by minute, roams in the laning phase, deaths caught out, and the wards placed before
/// each epic monster. Also reads the game's own figures (vision, control wards, healing and shielding, saves).
/// </summary>
public sealed class SupportReport
{
    /// <summary>Riot's map: about 14,870 units a side, the blue base at (0, 0); the river runs where x + y is about this.</summary>
    internal const int RiverLine = 14_870;
    /// <summary>How far either side of the river line counts as the river.</summary>
    internal const int RiverHalfWidth = 1_500;
    /// <summary>Seconds of ward placing counted before an epic monster.</summary>
    public const int SetupSeconds = 90;
    /// <summary>A kill this close in time (seconds) and space (units) to a death means it was a fight, not a pick.</summary>
    internal const int FightSeconds = 15, FightUnits = 2_500;
    /// <summary>Roams count from 3:00 (after the first back to lane) to the end of the laning phase.</summary>
    internal const int RoamFrom = 3 * 60;

    public static readonly IReadOnlySet<int> QuestItems = new HashSet<int> { 3865, 3866, 3867, 3869, 3870, 3871, 3872, 3873, 3874, 3875, 3876, 3877 };
    private static readonly IReadOnlySet<int> Finished = new HashSet<int> { 3869, 3870, 3871, 3872, 3873, 3874, 3875, 3876, 3877 };

    public SupportReport(RiotMatch match, RiotTimeline timeline, int me, int opponent)
    {
        Match = match;
        Me = me;
        Opponent = opponent;
        var players = match.Players;
        bool Valid(int p) => p >= 0 && p < players.Count;
        var myTeam = Valid(me) ? players[me].Team : 100;
        bool Ally(int p) => Valid(p) && p != me && players[p].Team == myTeam;
        bool Enemy(int p) => Valid(p) && players[p].Team != myTeam;
        int Find(Func<int, bool> who, Position role) => Enumerable.Range(0, players.Count).FirstOrDefault(i => who(i) && players[i].Role == role, -1);

        var role = Valid(me) ? players[me].Role : null;
        Partner = role == Position.Support ? Find(Ally, Position.Bottom) : role == Position.Bottom ? Find(Ally, Position.Support) : -1;
        var enemyBottom = Find(Enemy, Position.Bottom);
        var enemySupport = Find(Enemy, Position.Support);
        EnemyBottom = enemyBottom;

        // The support quest.
        MyQuest = Quest(timeline, me);
        OpponentQuest = Valid(opponent) ? Quest(timeline, opponent) : null;

        // The bottom lane pairs at 10 and 15.
        var pairs = new List<PairSnapshot>();
        if (Valid(Partner) && Valid(enemyBottom) && Valid(enemySupport))
            foreach (var minute in new[] { 10, 15 })
            {
                if (match.Duration < minute * 60 || timeline.Frames.FirstOrDefault(f => Math.Abs(f.T - minute * 60) <= 30) is not { } frame) continue;
                pairs.Add(new PairSnapshot(minute, frame.Gold(me) + frame.Gold(Partner), frame.Xp(me) + frame.Xp(Partner),
                    frame.Gold(enemyBottom) + frame.Gold(enemySupport), frame.Xp(enemyBottom) + frame.Xp(enemySupport)));
            }
        Pairs = pairs;

        // Wards (timeline version 3): placed against the lane opponent, minute by minute.
        var wards = timeline.Events.Where(e => e.K == "ward").ToList();
        HasWards = timeline.V >= 3;
        WardsPlaced = wards.Count(e => e.P == me);
        OpponentWardsPlaced = Valid(opponent) ? wards.Count(e => e.P == opponent) : 0;
        WardsCleared = timeline.Events.Count(e => e.K == "unward" && e.P == me);
        WardLead = HasWards && Valid(opponent)
            ? timeline.Frames.Select(f => (f.T, wards.Count(e => e.P == me && e.T <= f.T) - wards.Count(e => e.P == opponent && e.T <= f.T))).ToList()
            : [];

        // Wards before each epic monster (Void Grubs come in groups: one entry a group).
        var setups = new List<ObjectiveSetup>();
        if (HasWards)
            foreach (var m in timeline.Events.Where(e => e.K == "monster" && e.Monster is "DRAGON" or "RIFTHERALD" or "HORDE" or "BARON_NASHOR" or "ATAKHAN").OrderBy(e => e.T))
            {
                if (setups.Count > 0 && setups[^1].Monster == m.Monster && m.T - setups[^1].T < 90) continue;
                var before = wards.Where(e => e.T >= m.T - SetupSeconds && e.T < m.T).ToList();
                setups.Add(new ObjectiveSetup(m.T, m.Monster!, m.Team == myTeam, before.Count(e => e.P == me),
                    before.Count(e => e.P == me || Ally(e.P)), before.Count(e => Enemy(e.P))));
            }
        Setups = setups;

        // Roams (positions, version 3): minutes in the laning phase away from the bottom side and out of both bases.
        var roams = new List<Roam>();
        if (HasWards && role is Position.Support or Position.Bottom)
        {
            var frames = timeline.Frames;
            for (var i = 1; i < frames.Count; i++)
            {
                if (frames[i].T < RoamFrom || frames[i].T > LaneReport.EarlySeconds) continue;
                if (!Away(frames[i], me)) continue;
                var end = i;
                while (end + 1 < frames.Count && frames[end + 1].T <= LaneReport.EarlySeconds && Away(frames[end + 1], me)) end++;
                var from = frames[i - 1].T;
                var to = end + 1 < frames.Count ? frames[end + 1].T : frames[end].T;
                var inside = timeline.Events.Where(e => e.T > from && e.T <= to).ToList();
                var kills = inside.Where(e => e.K == "kill").ToList();
                int? swing = Valid(Partner) && Valid(enemyBottom) && end + 1 < frames.Count
                    ? (frames[end + 1].Cs(Partner) - frames[end + 1].Cs(enemyBottom)) - (frames[i - 1].Cs(Partner) - frames[i - 1].Cs(enemyBottom))
                    : null;
                roams.Add(new Roam(from, to,
                    kills.Count(e => Enemy(e.Victim) && (e.P == me || e.Assists?.Contains(me) == true)),
                    kills.Count(e => e.Victim == me),
                    inside.Count(e => (e.K == "monster" && e.Team == myTeam) || (e.K == "building" && e.Team != myTeam && e.Team != 0)),
                    Valid(Partner) ? kills.Count(e => e.Victim == Partner) : 0,
                    swing));
                i = end;
            }
        }
        Roams = roams;

        // Caught out (kill positions, version 3): your deaths in the river or their jungle with no other kill nearby.
        var caught = new List<CaughtOut>();
        if (HasWards)
        {
            var allKills = timeline.Events.Where(e => e.K == "kill").ToList();
            foreach (var d in allKills.Where(e => e.Victim == me && (e.X != 0 || e.Y != 0)))
            {
                // In a lane is a lane fight (the river line crosses the side lanes' corners and mid).
                if (InLane(d.X, d.Y)) continue;
                var side = d.X + d.Y - RiverLine;
                var river = Math.Abs(side) < RiverHalfWidth;
                var theirHalf = myTeam == 100 ? side >= RiverHalfWidth : side <= -RiverHalfWidth;
                if (!river && !theirHalf) continue;
                var fight = allKills.Any(k => !ReferenceEquals(k, d) && Math.Abs(k.T - d.T) <= FightSeconds
                    && (k.X != 0 || k.Y != 0) && Math.Sqrt(Math.Pow(k.X - d.X, 2) + Math.Pow(k.Y - d.Y, 2)) <= FightUnits);
                if (fight) continue;
                caught.Add(new CaughtOut(d.T, river, new[] { d.P }.Concat(d.Assists ?? []).Where(Enemy).Distinct().ToList()));
            }
        }
        CaughtOut = caught;

        var stats = Valid(me) ? players[me].Stats : null;
        Vision = Valid(me) ? players[me].Vision : 0;
        OpponentVision = Valid(opponent) ? players[opponent].Vision : null;
        ControlWards = stats?.ControlWards ?? 0;
        HealShield = (stats?.HealOnTeammates ?? 0) + (stats?.Shield ?? 0);
        Saves = stats?.Saves ?? 0;
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    public int Opponent { get; }
    /// <summary>Your bottom lane partner (the ADC for a support), as a player number; -1 when there's none.</summary>
    public int Partner { get; }
    public int EnemyBottom { get; }
    public QuestTimes MyQuest { get; }
    public QuestTimes? OpponentQuest { get; }

    /// <summary>Seconds you finished the quest before the enemy support (negative: after); null unless both did.</summary>
    public int? QuestLead => MyQuest.Done is { } m && OpponentQuest?.Done is { } o ? o - m : null;

    public IReadOnlyList<PairSnapshot> Pairs { get; }
    public PairSnapshot? PairAt(int minute) => Pairs.FirstOrDefault(p => p.Minute == minute);

    /// <summary>Whether the timeline has wards, positions and kill places (version 3).</summary>
    public bool HasWards { get; }
    public int WardsPlaced { get; }
    public int OpponentWardsPlaced { get; }
    public int WardsCleared { get; }
    /// <summary>Wards placed minus the lane opponent's, at each frame (seconds, lead); empty without either.</summary>
    public IReadOnlyList<(int T, int Lead)> WardLead { get; }
    public IReadOnlyList<ObjectiveSetup> Setups { get; }
    public IReadOnlyList<Roam> Roams { get; }
    public IReadOnlyList<CaughtOut> CaughtOut { get; }
    public int Vision { get; }
    public int? OpponentVision { get; }
    public int ControlWards { get; }
    public int HealShield { get; }
    public int Saves { get; }

    /// <summary>
    /// The quest from the timeline: the World Atlas going (it became the Runic Compass), then the Runic Compass going (the
    /// Bounty of Worlds: the quest is done). A finished item bought counts as done if the steps weren't recorded.
    /// </summary>
    public static QuestTimes Quest(RiotTimeline timeline, int player)
    {
        int? When(Func<RiotTimelineEvent, bool> match) => timeline.Events.Where(e => e.P == player && match(e)).MinBy(e => e.T)?.T;
        var compass = When(e => (e.K == "gone" && e.Item == 3865) || (e.K == "buy" && e.Item == 3866));
        var done = When(e => (e.K == "gone" && e.Item == 3866) || (e.K == "buy" && e.Item == 3867))
            ?? When(e => (e.K == "gone" && e.Item == 3867) || (e.K == "buy" && Finished.Contains(e.Item)));
        return new QuestTimes(compass, done);
    }

    /// <summary>In one of the three lanes (roughly: the map's edges and the strip along the diagonal).</summary>
    internal static bool InLane(int x, int y) => x < 3_000 || y < 3_000 || x > 11_870 || y > 11_870 || Math.Abs(x - y) < 1_200;

    /// <summary>Away from the bottom side (mid lane, the top half, or past them) and out of both bases; unknown places aren't.</summary>
    internal static bool Away(RiotTimelineFrame frame, int player)
    {
        var (x, y) = (frame.X(player), frame.Y(player));
        if (x == 0 && y == 0) return false;
        if ((x < 4_200 && y < 4_200) || (x > 10_600 && y > 10_600)) return false;
        return x - y < 2_500;
    }
}

/// <summary>One ADC (bottom lane champion) a support played with: games, wins, and the bottom lane's gold lead at 15.</summary>
public sealed record SupportPartner(int Champion, int Games, int Wins, double GoldLeadAt15)
{
    public double WinRate => Games == 0 ? 0 : (double)Wins / Games;
}

/// <summary>
/// Support over many games. The games' own figures (vision, control wards, kill participation, healing and shielding,
/// saves, the quest in time) come from every support game given; the timeline figures (quest race, the bottom lane's
/// leads, roams, caught out) from those with a report.
/// </summary>
public sealed class SupportTrends
{
    /// <summary>A partner champion needs this many games to be listed.</summary>
    public const int MinPartnerGames = 3;

    public SupportTrends(IReadOnlyList<(RiotMatch Match, int Me)> games, IReadOnlyList<SupportReport> reports)
    {
        Games = games.Count;
        Reports = reports.Count;
        var lines = games.Select(g => (g.Match, Me: g.Match.Players[g.Me], Opp: LaneReport.OpponentOf(g.Match, g.Me))).ToList();
        VisionPerMinute = Average(lines.Select(l => l.Me.Stats?.VisionPerMinute is > 0 and var v ? v : l.Match.Duration > 0 ? l.Me.Vision * 60.0 / l.Match.Duration : double.NaN));
        VisionLead = Average(lines.Where(l => l.Opp >= 0).Select(l => (double)(l.Me.Vision - l.Match.Players[l.Opp].Vision)));
        ControlWards = Average(lines.Select(l => (double)(l.Me.Stats?.ControlWards ?? 0)));
        KillParticipation = Average(lines.Where(l => l.Me.Stats is { KillParticipation: > 0 }).Select(l => l.Me.Stats!.KillParticipation));
        HealShield = Average(lines.Select(l => (double)((l.Me.Stats?.HealOnTeammates ?? 0) + (l.Me.Stats?.Shield ?? 0))));
        Saves = Average(lines.Select(l => (double)(l.Me.Stats?.Saves ?? 0)));
        var quest = lines.Where(l => l.Me.Stats is not null && l.Match.Duration >= 15 * 60).ToList();
        QuestInTime = quest.Count == 0 ? double.NaN : (double)quest.Count(l => l.Me.Stats!.QuestInTime) / quest.Count;

        QuestDone = Average(reports.Select(r => r.MyQuest.Done).OfType<int>().Select(v => (double)v));
        var races = reports.Where(r => r.QuestLead is not null).ToList();
        QuestRaces = races.Count;
        QuestFirst = races.Count == 0 ? double.NaN : (double)races.Count(r => r.QuestLead > 0) / races.Count;
        var at15 = reports.Select(r => r.PairAt(15)).OfType<PairSnapshot>().ToList();
        PairGoldAt15 = Average(at15.Select(p => (double)p.GoldLead));
        PairAheadAt15 = at15.Count == 0 ? double.NaN : (double)at15.Count(p => p.GoldLead > 0) / at15.Count;
        PairGames = at15.Count;
        var withPlaces = reports.Where(r => r.HasWards).ToList();
        PlacedGames = withPlaces.Count;
        RoamsPerGame = withPlaces.Count == 0 ? double.NaN : (double)withPlaces.Sum(r => r.Roams.Count) / withPlaces.Count;
        var roams = withPlaces.SelectMany(r => r.Roams).ToList();
        RoamsPaid = roams.Count == 0 ? double.NaN : (double)roams.Count(r => r.Paid) / roams.Count;
        RoamPartnerDeaths = roams.Sum(r => r.PartnerDeaths);
        CaughtPerGame = withPlaces.Count == 0 ? double.NaN : (double)withPlaces.Sum(r => r.CaughtOut.Count) / withPlaces.Count;
        var setups = withPlaces.SelectMany(r => r.Setups).Where(s => s.Monster == "DRAGON").ToList();
        DragonsWithWards = setups.Count == 0 ? double.NaN : (double)setups.Count(s => s.YourWards > 0) / setups.Count;
        Dragons = setups.Count;

        var byGame = reports.ToDictionary(r => r.Match.Id);
        Partners = lines
            .Select(l => (l.Match, l.Me, Partner: l.Match.Players.FirstOrDefault(p => p != l.Me && p.Team == l.Me.Team && p.Role == Position.Bottom)))
            .Where(x => x.Partner is not null)
            .GroupBy(x => x.Partner!.Champion)
            .Where(g => g.Count() >= MinPartnerGames)
            .Select(g => new SupportPartner(g.Key, g.Count(), g.Count(x => x.Me.Win),
                Average(g.Select(x => byGame.GetValueOrDefault(x.Match.Id)?.PairAt(15)?.GoldLead).OfType<int>().Select(v => (double)v))))
            .OrderByDescending(p => p.WinRate).ThenByDescending(p => p.Games).ToList();
    }

    public int Games { get; }
    public int Reports { get; }
    public double VisionPerMinute { get; }
    /// <summary>Vision score against the enemy support, on average.</summary>
    public double VisionLead { get; }
    public double ControlWards { get; }
    public double KillParticipation { get; }
    public double HealShield { get; }
    public double Saves { get; }
    /// <summary>The share of games (15 minutes or longer) with the support quest done in time (Riot's own measure).</summary>
    public double QuestInTime { get; }
    /// <summary>When the quest was done, in seconds, on average.</summary>
    public double QuestDone { get; }
    public int QuestRaces { get; }
    public double QuestFirst { get; }
    public double PairGoldAt15 { get; }
    public double PairAheadAt15 { get; }
    public int PairGames { get; }
    /// <summary>Games whose timelines have positions and wards (version 3).</summary>
    public int PlacedGames { get; }
    public double RoamsPerGame { get; }
    /// <summary>The share of roams with a takedown or an objective.</summary>
    public double RoamsPaid { get; }
    public int RoamPartnerDeaths { get; }
    public double CaughtPerGame { get; }
    /// <summary>The share of dragons with at least one of your wards placed in the 90 s before.</summary>
    public double DragonsWithWards { get; }
    public int Dragons { get; }
    /// <summary>Bottom lane champions played with at least <see cref="MinPartnerGames"/> times, best win rate first.</summary>
    public IReadOnlyList<SupportPartner> Partners { get; }

    private static double Average(IEnumerable<double> values)
    {
        var list = values.Where(v => !double.IsNaN(v)).ToList();
        return list.Count == 0 ? double.NaN : list.Average();
    }
}
