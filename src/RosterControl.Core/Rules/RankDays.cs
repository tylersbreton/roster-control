using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// One day on the Rank page's bars: the LP the app saw the rank change by that day, and the ranked games played that day
/// (in the same queue). The LP is counted on the day the app saw the change, which for games played while it wasn't
/// running is the next day it checked: a snapshot can span several games and days.
/// </summary>
/// <param name="SeasonReset">A change that day was a season reset, left out of <see cref="Lp"/>.</param>
/// <param name="Tracked">The LP history had started (the app had seen the rank by the end of the day).</param>
public sealed record RankDay(DateOnly Day, int Lp, bool Changed, int Games, int Wins, bool SeasonReset = false, bool Tracked = true)
{
    public int Losses => Games - Wins;
}

public static class RankDays
{
    /// <summary>Riot's queue id for a rank queue ("RANKED_SOLO_5x5" → 420).</summary>
    public static int QueueId(string rankQueue) => rankQueue == "RANKED_FLEX_SR" ? RiotQueues.RankedFlex : RiotQueues.RankedSolo;

    /// <summary>
    /// The last <paramref name="days"/> days up to <paramref name="today"/>, from the first day with a snapshot or a game
    /// (none before it). <paramref name="snapshots"/> are one queue's, any order.
    /// </summary>
    public static IReadOnlyList<RankDay> For(IEnumerable<RankSnapshot> snapshots, RiotHistory history, string puuid, string rankQueue,
        DateOnly today, int days = 14, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        DateOnly Local(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var ordered = snapshots.Where(s => s.Queue == rankQueue).OrderBy(s => s.At).ToList();
        var queue = QueueId(rankQueue);
        var games = history.Matches.Where(m => m.Queue == queue && !m.Remake)
            .Select(m => (Day: Local(m.StartedAt), Me: m.Player(puuid))).Where(g => g.Me is not null).ToList();

        var first = ordered.Select(s => Local(s.At)).Concat(games.Select(g => g.Day)).DefaultIfEmpty(today).Min();
        var start = today.AddDays(1 - days);
        if (first > start) start = first;
        if (start > today) return [];

        var lp = new Dictionary<DateOnly, (int Lp, bool Reset)>();
        for (var i = 1; i < ordered.Count; i++)
        {
            var day = Local(ordered[i].At);
            var (sum, reset) = lp.GetValueOrDefault(day);
            if (RankHistory.IsNewSeason(ordered[i - 1], ordered[i])) lp[day] = (sum, true);
            else lp[day] = (sum + ordered[i].Ladder - ordered[i - 1].Ladder, reset);
        }
        var played = games.GroupBy(g => g.Day).ToDictionary(g => g.Key, g => (Games: g.Count(), Wins: g.Count(x => x.Me!.Win)));

        var tracking = ordered.Count > 0 ? Local(ordered[0].At) : (DateOnly?)null;
        var result = new List<RankDay>();
        for (var day = start; day <= today; day = day.AddDays(1))
        {
            var change = lp.TryGetValue(day, out var c) ? c : ((int Lp, bool Reset)?)null;
            var (count, wins) = played.GetValueOrDefault(day);
            result.Add(new RankDay(day, change?.Lp ?? 0, change is not null, count, wins, change?.Reset ?? false, tracking <= day));
        }
        return result;
    }
}
