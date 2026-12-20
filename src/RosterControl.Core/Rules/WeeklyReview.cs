using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>A stat the weekly review compares with the games before.</summary>
public enum WeekStat
{
    CsPerMinute,
    Kda,
    Deaths,
    VisionPerMinute,
    KillParticipation,
    DamageShare,
    GoldPerMinute,
}

/// <summary>A champion's week: games and wins.</summary>
public sealed record ChampionWeek(int Champion, int Games, int Wins)
{
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>A stat this week against the same roles' games before it (<see cref="BeforeGames"/> of them). <see cref="Change"/> is relative, better when positive.</summary>
public sealed record WeekStatChange(WeekStat Stat, double Week, double Before, int BeforeGames)
{
    public double Change => Before == 0 ? 0 : Stat == WeekStat.Deaths ? (Before - Week) / Before : (Week - Before) / Before;
}

/// <summary>
/// One week, Monday to Sunday (local time): games and record (Summoner's Rift and ARAM), the LP it brought in the ranked
/// queue played most (<see cref="LpQueue"/>; <see cref="LpEstimated"/> when the rank wasn't checked after every game, so
/// some of it spans games), the best and worst champion (two games or more), and on the Rift the stat that improved most
/// and the one that slipped most against the games before.
/// </summary>
public sealed record WeekReview(
    DateOnly Monday,
    int Games,
    int Wins,
    int RiftGames,
    int AramGames,
    string? LpQueue,
    int? Lp,
    bool LpEstimated,
    ChampionWeek? Best,
    ChampionWeek? Worst,
    WeekStatChange? Better,
    WeekStatChange? WorkOn,
    IReadOnlyList<WeekStatChange> Stats,
    IReadOnlyList<IReadOnlyList<bool>>? Days = null)
{
    /// <summary>Monday to Sunday: each day's games in order, won or lost.</summary>
    public IReadOnlyList<IReadOnlyList<bool>> ByDay => Days ?? [];

    public int Losses => Games - Wins;
    public double WinRate => Games == 0 ? double.NaN : (double)Wins / Games;
}

/// <summary>The weekly review (Insights' WEEK IN REVIEW, and a notification each Monday for the week before).</summary>
public static class WeeklyReview
{
    /// <summary>Games before the week the stats are compared with, at most (the latest ones in the week's roles).</summary>
    public const int BeforeGames = 30;
    /// <summary>The fewest games, in the week and before it, for a stat to be compared; and the smallest change worth naming.</summary>
    public const int MinWeekGames = 3, MinBeforeGames = 5;
    public const double MinChange = 0.05;

    public static DateOnly Monday(DateTime local) => DateOnly.FromDateTime(local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)));

    private static DateTime Local(RiotMatch m, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(m.StartedAt, zone).DateTime;

    private static IEnumerable<(RiotMatch Match, RiotPlayer Me)> Played(RiotHistory history, string puuid) =>
        history.Matches.Where(m => !m.Remake && RiotQueues.ModeOf(m.Queue) is not null)
            .Select(m => (Match: m, Me: m.Player(puuid))).Where(g => g.Me is not null).Select(g => (g.Match, g.Me!));

    /// <summary>The weeks with games, newest first.</summary>
    public static IReadOnlyList<DateOnly> Weeks(RiotHistory history, string puuid, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        return Played(history, puuid).Select(g => Monday(Local(g.Match, zone))).Distinct().OrderByDescending(d => d).ToList();
    }

    /// <summary>The week before <paramref name="now"/>'s, if it hasn't been reviewed yet (<paramref name="lastReviewed"/>: its Monday).</summary>
    public static DateOnly? Due(DateTimeOffset now, DateOnly? lastReviewed, TimeZoneInfo? zone = null)
    {
        var last = Monday(TimeZoneInfo.ConvertTime(now, zone ?? TimeZoneInfo.Local).DateTime).AddDays(-7);
        return lastReviewed is { } reviewed && reviewed >= last ? null : last;
    }

    /// <summary>The week starting <paramref name="monday"/>; null without games in it.</summary>
    public static WeekReview? For(RiotHistory history, string puuid, DateOnly monday, IReadOnlyDictionary<string, GameLp> lp, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var from = monday.ToDateTime(TimeOnly.MinValue);
        var to = from.AddDays(7);
        var all = Played(history, puuid).ToList();
        var week = all.Where(g => Local(g.Match, zone) is var t && t >= from && t < to).ToList();
        if (week.Count == 0) return null;
        var wins = week.Count(g => g.Me.Win);
        var rift = week.Where(g => RiotQueues.ModeOf(g.Match.Queue) == RiotGameMode.Rift).ToList();

        // LP: the ranked queue played most.
        string? lpQueue = null;
        int? lpTotal = null;
        var estimated = false;
        var ranked = week.Where(g => g.Match.Queue is RiotQueues.RankedSolo or RiotQueues.RankedFlex).GroupBy(g => g.Match.Queue)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key == RiotQueues.RankedSolo ? 0 : 1).FirstOrDefault();
        if (ranked is not null)
        {
            var changes = ranked.Select(g => lp.GetValueOrDefault(g.Match.Id)).OfType<GameLp>().ToList();
            if (changes.Count > 0)
            {
                lpQueue = ranked.Key == RiotQueues.RankedSolo ? "RANKED_SOLO_5x5" : "RANKED_FLEX_SR";
                lpTotal = changes.Sum(c => c.Change);
                estimated = changes.Any(c => c.Estimated) || changes.Count < ranked.Count();
            }
        }

        // Champions with two games or more.
        var champions = week.GroupBy(g => g.Me.Champion).Select(g => new ChampionWeek(g.Key, g.Count(), g.Count(x => x.Me.Win)))
            .Where(c => c.Games >= 2).ToList();
        var best = champions.OrderByDescending(c => c.WinRate).ThenByDescending(c => c.Games).FirstOrDefault();
        var worst = champions.Where(c => c.WinRate < 0.5 && c.Champion != best?.Champion).OrderBy(c => c.WinRate).ThenByDescending(c => c.Games).FirstOrDefault();

        // Stats on the Rift against the games before in the same roles.
        var stats = new List<WeekStatChange>();
        if (rift.Count >= MinWeekGames)
        {
            var roles = rift.Select(g => g.Me.Role).ToHashSet();
            var before = all.Where(g => RiotQueues.ModeOf(g.Match.Queue) == RiotGameMode.Rift && Local(g.Match, zone) < from && roles.Contains(g.Me.Role))
                .OrderByDescending(g => g.Match.Start).Take(BeforeGames).ToList();
            if (before.Count >= MinBeforeGames)
                foreach (var stat in Enum.GetValues<WeekStat>())
                {
                    var (w, b) = (Value(stat, rift), Value(stat, before));
                    if (double.IsFinite(w) && double.IsFinite(b)) stats.Add(new WeekStatChange(stat, w, b, before.Count));
                }
        }
        var better = stats.Where(s => s.Change >= MinChange).MaxBy(s => s.Change);
        var workOn = stats.Where(s => s.Change <= -MinChange).MinBy(s => s.Change);
        var days = Enumerable.Range(0, 7).Select(d => (IReadOnlyList<bool>)week.Where(g => (Local(g.Match, zone) - from).Days == d)
            .OrderBy(g => g.Match.Start).Select(g => g.Me.Win).ToList()).ToList();
        return new WeekReview(monday, week.Count, wins, rift.Count, week.Count - rift.Count, lpQueue, lpTotal, estimated, best, worst, better, workOn, stats, days);
    }

    /// <summary>A stat over games: pooled like <see cref="StatTrends"/>; deaths a game.</summary>
    public static double Value(WeekStat stat, IReadOnlyCollection<(RiotMatch Match, RiotPlayer Me)> games) => stat switch
    {
        WeekStat.CsPerMinute => StatTrends.Of(TrendStat.CsPerMinute, games),
        WeekStat.Kda => StatTrends.Of(TrendStat.Kda, games),
        WeekStat.VisionPerMinute => StatTrends.Of(TrendStat.VisionPerMinute, games),
        WeekStat.KillParticipation => StatTrends.Of(TrendStat.KillParticipation, games),
        WeekStat.DamageShare => StatTrends.Of(TrendStat.DamageShare, games),
        WeekStat.GoldPerMinute => StatTrends.Of(TrendStat.GoldPerMinute, games),
        WeekStat.Deaths => games.Count == 0 ? double.NaN : games.Average(g => (double)g.Me.Deaths),
        _ => double.NaN,
    };
}
