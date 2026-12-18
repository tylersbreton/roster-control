using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>A lane on Summoner's Rift (the bottom lane is the support and ADC's).</summary>
public enum RiftLane { Top, Mid, Bot }

/// <summary>How a gank went: a takedown with no death, a takedown for a death, only a death, or nothing.</summary>
public enum GankOutcome { Takedown, Traded, Died, Nothing }

/// <summary>
/// A gank before <see cref="LaneReport.EarlySeconds"/>: a jungler's kills, assists or death on a lane (kills within
/// <see cref="JungleReport.GankGapSeconds"/> of each other are one gank), or, with nothing to show for it, the jungler
/// seen in a lane next to an enemy laner (positions come once a minute).
/// </summary>
public sealed record Gank(int T, RiftLane Lane, int Takedowns, bool Died)
{
    public GankOutcome Outcome => Takedowns > 0 ? (Died ? GankOutcome.Traded : GankOutcome.Takedown) : Died ? GankOutcome.Died : GankOutcome.Nothing;
    public bool Paid => Takedowns > 0 && !Died;
}

/// <summary>
/// An epic monster taken: which (Riot's name: DRAGON, HORDE for the Void Grubs, RIFTHERALD, BARON_NASHOR, ATAKHAN),
/// when, whether the player's team took it, whether the player took it or helped (timeline version 4 names the helpers;
/// before, only who took it), and whether they were near (positions once a minute: within <see cref="JungleReport.NearDistance"/>
/// at the minute before or after). Void Grubs taken together are one, with <see cref="Count"/> grubs.
/// </summary>
public sealed record EpicTake(string Monster, int T, bool Ours, bool You, bool Near, int Count = 1);

/// <summary>Jungle CS for the player and the enemy jungler at a minute.</summary>
public sealed record JungleSnapshot(int Minute, int Cs, int? OpponentCs)
{
    public int? Lead => OpponentCs is { } o ? Cs - o : null;
}

/// <summary>
/// A jungler's game from its timeline and stats, against the enemy jungler (<paramref name="opponent"/>, -1 if none):
/// jungle CS at 4 (the first clear), 10 and 15 minutes and minute by minute; both junglers' ganks before 14 minutes,
/// lane by lane, and how they went; the epic monsters and the player's part in them; and (game format 5) the camps
/// taken on each side, scuttle crabs, buffs and epic monsters stolen, and epic monsters taken right as they spawned.
/// </summary>
public sealed class JungleReport
{
    /// <summary>Kills on a lane this close (seconds) to the one before are the same gank.</summary>
    public const int GankGapSeconds = 45;
    /// <summary>Map units: "near" an epic monster or an enemy laner.</summary>
    public const int NearDistance = 2_500;
    /// <summary>The first clear is usually done by now: jungle CS at this minute shows how it went.</summary>
    public const int FirstClearMinute = 4;

    public JungleReport(RiotMatch match, RiotTimeline timeline, int me, int opponent)
    {
        Match = match;
        Me = me;
        Opponent = opponent;
        HasPlaces = timeline.V >= 3;
        var players = match.Players;
        bool Valid(int p) => p >= 0 && p < players.Count;
        var myTeam = Valid(me) ? players[me].Team : 100;

        var snapshots = new List<JungleSnapshot>();
        foreach (var minute in new[] { FirstClearMinute, 10, 15 })
        {
            if (match.Duration < minute * 60 || timeline.Frames.FirstOrDefault(f => Math.Abs(f.T - minute * 60) <= 30) is not { } frame) continue;
            snapshots.Add(new JungleSnapshot(minute, frame.JungleCs(me), Valid(opponent) ? frame.JungleCs(opponent) : null));
        }
        Snapshots = snapshots;
        JungleCsLead = Valid(opponent) ? timeline.Frames.Select(f => (f.T, f.JungleCs(me) - f.JungleCs(opponent))).ToList() : [];

        MyGanks = Ganks(match, timeline, me);
        TheirGanks = Valid(opponent) ? Ganks(match, timeline, opponent) : [];

        Epics = EpicTakes(match, timeline, me);

        var mine = Valid(me) ? players[me].Stats : null;
        var theirs = Valid(opponent) ? players[opponent].Stats : null;
        HasStats = match.V >= 5 && mine is not null;
        EnemyCamps = mine?.EnemyJungle ?? 0;
        OpponentEnemyCamps = theirs?.EnemyJungle;
        Scuttles = mine?.Scuttles ?? 0;
        OpponentScuttles = theirs?.Scuttles;
        BuffsStolen = mine?.BuffsStolen ?? 0;
        EpicSteals = mine?.EpicSteals ?? 0;
        EpicOnSpawn = mine?.EpicOnSpawn ?? 0;
    }

    public RiotMatch Match { get; }
    public int Me { get; }
    public int Opponent { get; }
    public bool HasOpponent => Opponent >= 0;
    /// <summary>The timeline has places (version 3 on): ganks that came to nothing and being near an epic monster need them.</summary>
    public bool HasPlaces { get; }
    public IReadOnlyList<JungleSnapshot> Snapshots { get; }
    public JungleSnapshot? At(int minute) => Snapshots.FirstOrDefault(s => s.Minute == minute);
    public IReadOnlyList<(int T, int Lead)> JungleCsLead { get; }
    public IReadOnlyList<Gank> MyGanks { get; }
    public IReadOnlyList<Gank> TheirGanks { get; }
    public IReadOnlyList<EpicTake> Epics { get; }
    /// <summary>The game has the jungle figures (format 5).</summary>
    public bool HasStats { get; }
    /// <summary>Camps you took on the enemy's side (and the enemy jungler on yours).</summary>
    public int EnemyCamps { get; }
    public int? OpponentEnemyCamps { get; }
    public int Scuttles { get; }
    public int? OpponentScuttles { get; }
    public int BuffsStolen { get; }
    public int EpicSteals { get; }
    public int EpicOnSpawn { get; }

    /// <summary>The epic monsters taken in a game, and the player's part in each (the grubs taken together are one).</summary>
    public static IReadOnlyList<EpicTake> EpicTakes(RiotMatch match, RiotTimeline timeline, int me)
    {
        var myTeam = me >= 0 && me < match.Players.Count ? match.Players[me].Team : 100;
        var epics = new List<EpicTake>();
        foreach (var e in timeline.Events.Where(e => e.K == "monster").OrderBy(e => e.T))
        {
            var ours = e.Team == myTeam;
            var you = e.P == me || e.Assists?.Contains(me) == true;
            var near = you || Near(timeline, me, e);
            if (e.Monster == "HORDE" && epics.Count > 0 && epics[^1] is { Monster: "HORDE" } last && last.Ours == ours && e.T - last.T <= 90)
            {
                epics[^1] = last with { You = last.You || you, Near = last.Near || near, Count = last.Count + 1 };
                continue;
            }
            epics.Add(new EpicTake(e.Monster ?? "", e.T, ours, you, near));
        }
        return epics;
    }

    /// <summary>The lane at a place on the map, or null in the jungle, the river or a base.</summary>
    public static RiftLane? LaneAt(int x, int y)
    {
        if (x == 0 && y == 0) return null;
        if (x + y < 4_600 || x + y > 25_100) return null; // the bases
        if (Math.Abs(x - y) < 1_200) return RiftLane.Mid;
        if (x < 3_000 || y > 11_870) return RiftLane.Top;
        if (y < 3_000 || x > 11_870) return RiftLane.Bot;
        return null;
    }

    private static RiftLane? LaneOf(Position? role) => role switch
    {
        Position.Top => RiftLane.Top,
        Position.Middle => RiftLane.Mid,
        Position.Bottom or Position.Support => RiftLane.Bot,
        _ => null,
    };

    internal static double Distance(int x1, int y1, int x2, int y2) => Math.Sqrt(((double)x1 - x2) * (x1 - x2) + ((double)y1 - y2) * (y1 - y2));

    /// <summary>Whether the player was within <see cref="NearDistance"/> of a monster taken, at the minute before or after.</summary>
    internal static bool Near(RiotTimeline timeline, int me, RiotTimelineEvent e)
    {
        if (e.X == 0 && e.Y == 0) return false;
        return timeline.Frames.Where(f => Math.Abs(f.T - e.T) <= 60 && f.HasPlace(me)).Any(f => Distance(f.X(me), f.Y(me), e.X, e.Y) <= NearDistance);
    }

    /// <summary>
    /// A jungler's ganks before 14 minutes: their takedowns of enemy laners and their deaths, on a lane (the place of the
    /// kill, else the laner's role), close kills together; then minutes they were seen in a lane by an enemy laner with
    /// nothing else on that lane within a minute.
    /// </summary>
    public static IReadOnlyList<Gank> Ganks(RiotMatch match, RiotTimeline timeline, int jungler)
    {
        var players = match.Players;
        if (jungler < 0 || jungler >= players.Count) return [];
        var team = players[jungler].Team;
        bool Enemy(int p) => p >= 0 && p < players.Count && players[p].Team != team;
        bool Laner(int p) => p >= 0 && p < players.Count && players[p].Role is not (null or Position.Jungle);
        var ganks = new List<Gank>();
        foreach (var e in timeline.Events.Where(e => e.K == "kill" && e.T < LaneReport.EarlySeconds).OrderBy(e => e.T))
        {
            var takedown = Enemy(e.Victim) && Laner(e.Victim) && (e.P == jungler || e.Assists?.Contains(jungler) == true);
            var died = e.Victim == jungler && (e.P >= 0 ? Laner(e.P) || e.Assists?.Any(Laner) == true : false);
            if (!takedown && !died) continue;
            var lane = LaneAt(e.X, e.Y) ?? (takedown ? LaneOf(players[e.Victim].Role) : LaneOf(Enemy(e.P) ? players[e.P].Role : null));
            if (lane is not { } l) continue;
            if (ganks.Count > 0 && ganks[^1].Lane == l && e.T - ganks[^1].T <= GankGapSeconds)
                ganks[^1] = ganks[^1] with { Takedowns = ganks[^1].Takedowns + (takedown ? 1 : 0), Died = ganks[^1].Died || died };
            else ganks.Add(new Gank(e.T, l, takedown ? 1 : 0, died));
        }

        // Seen in a lane by an enemy laner, nothing happening there within a minute: a gank that came to nothing.
        if (timeline.V >= 3)
            foreach (var f in timeline.Frames.Where(f => f.T is >= 150 and < LaneReport.EarlySeconds && f.HasPlace(jungler)))
            {
                if (LaneAt(f.X(jungler), f.Y(jungler)) is not { } lane) continue;
                var byLaner = Enumerable.Range(0, players.Count).Any(p => Enemy(p) && Laner(p) && f.HasPlace(p) && Distance(f.X(p), f.Y(p), f.X(jungler), f.Y(jungler)) <= NearDistance);
                if (!byLaner || ganks.Any(g => g.Lane == lane && Math.Abs(g.T - f.T) <= 60)) continue;
                ganks.Add(new Gank(f.T, lane, 0, false));
            }
        return ganks.OrderBy(g => g.T).ToList();
    }
}

/// <summary>Ganks on a lane: how many, and how many paid (a takedown without dying).</summary>
public sealed record LaneGanks(RiftLane Lane, int Ganks, int Paid)
{
    public double PaidShare => Ganks == 0 ? double.NaN : (double)Paid / Ganks;
}

/// <summary>
/// The jungle over many games: jungle CS at 4 and 10 against the enemy jungler, ganks a game (yours and theirs) and how
/// they went, lane by lane, your team's share of dragons, grubs, Heralds and Barons and how many you were in on; and from
/// the games' own figures (format 5), camps taken on their side and yours, scuttles, buffs stolen, epic monsters on spawn.
/// </summary>
public sealed class JungleTrends
{
    public JungleTrends(IReadOnlyList<(RiotMatch Match, int Me)> games, IReadOnlyList<JungleReport> reports)
    {
        Games = games.Count;
        Reports = reports.Count;
        double Average(IEnumerable<double> values) => values.ToList() is { Count: > 0 } list ? list.Average() : double.NaN;
        ClearLead = Average(reports.Select(r => r.At(JungleReport.FirstClearMinute)?.Lead).OfType<int>().Select(v => (double)v));
        CsLeadAt10 = Average(reports.Select(r => r.At(10)?.Lead).OfType<int>().Select(v => (double)v));
        GanksPerGame = Average(reports.Select(r => (double)r.MyGanks.Count));
        TheirGanksPerGame = Average(reports.Where(r => r.HasOpponent).Select(r => (double)r.TheirGanks.Count));
        var ganks = reports.SelectMany(r => r.MyGanks).ToList();
        GanksPaid = ganks.Count == 0 ? double.NaN : (double)ganks.Count(g => g.Paid) / ganks.Count;
        ByLane = Enum.GetValues<RiftLane>().Select(l => new LaneGanks(l, ganks.Count(g => g.Lane == l), ganks.Count(g => g.Lane == l && g.Paid))).ToList();
        Outcomes = Enum.GetValues<GankOutcome>().ToDictionary(o => o, o => ganks.Count(g => g.Outcome == o));
        HasPlaces = reports.Count(r => r.HasPlaces);

        (double Ours, double You, int Taken) Share(string monster)
        {
            var taken = reports.SelectMany(r => r.Epics).Where(e => e.Monster == monster).ToList();
            return taken.Count == 0 ? (double.NaN, double.NaN, 0) : ((double)taken.Count(e => e.Ours) / taken.Count, (double)taken.Count(e => e.Ours && (e.You || e.Near)) / Math.Max(1, taken.Count(e => e.Ours)), taken.Count);
        }
        Dragons = Share("DRAGON");
        Grubs = Share("HORDE");
        Heralds = Share("RIFTHERALD");
        Barons = Share("BARON_NASHOR");

        var withStats = games.Where(g => g.Match.V >= 5 && g.Match.Players[g.Me].Stats is not null).Select(g => g.Match.Players[g.Me].Stats!).ToList();
        StatGames = withStats.Count;
        EnemyCamps = Average(withStats.Select(s => (double)s.EnemyJungle));
        Scuttles = Average(withStats.Select(s => (double)s.Scuttles));
        BuffsStolen = Average(withStats.Select(s => (double)s.BuffsStolen));
        EpicOnSpawn = Average(withStats.Select(s => (double)s.EpicOnSpawn));
        EarlyGankKills = Average(withStats.Select(s => (double)s.EarlyGankKills));
        var invaded = reports.Where(r => r.OpponentEnemyCamps is not null && r.HasStats).ToList();
        CampsLost = Average(invaded.Select(r => (double)r.OpponentEnemyCamps!.Value));
    }

    public int Games { get; }
    public int Reports { get; }
    /// <summary>Reports with places (ganks that came to nothing are only seen in those).</summary>
    public int HasPlaces { get; }
    public double ClearLead { get; }
    public double CsLeadAt10 { get; }
    public double GanksPerGame { get; }
    public double TheirGanksPerGame { get; }
    /// <summary>The share of your ganks with a takedown and no death.</summary>
    public double GanksPaid { get; }
    public IReadOnlyList<LaneGanks> ByLane { get; }
    public IReadOnlyDictionary<GankOutcome, int> Outcomes { get; }
    /// <summary>Your team's share of the dragons taken in your games, and the share of yours you were in on or near.</summary>
    public (double Ours, double You, int Taken) Dragons { get; }
    public (double Ours, double You, int Taken) Grubs { get; }
    public (double Ours, double You, int Taken) Heralds { get; }
    public (double Ours, double You, int Taken) Barons { get; }
    public int StatGames { get; }
    public double EnemyCamps { get; }
    /// <summary>Camps the enemy jungler took on your side, a game.</summary>
    public double CampsLost { get; }
    public double Scuttles { get; }
    public double BuffsStolen { get; }
    public double EpicOnSpawn { get; }
    public double EarlyGankKills { get; }
}
