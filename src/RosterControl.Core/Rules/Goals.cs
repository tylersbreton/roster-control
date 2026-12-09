using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

public enum GoalKind
{
    /// <summary>Reach a rank in a queue (optionally by a date).</summary>
    Rank,
    /// <summary>Average a stat over the last N games (optionally on one champion or role).</summary>
    Stat,
    /// <summary>Win a share of the last N games.</summary>
    WinRate,
    /// <summary>A playing habit: at most N games a day, or stop after N losses in a row.</summary>
    Habit,
}

public enum GoalStat
{
    CsPerMinute,
    Kda,
    Deaths,
    VisionPerMinute,
    KillParticipation,
    DamageShare,
}

public enum HabitKind
{
    MaxGamesPerDay,
    StopAfterLosses,
}

/// <summary>
/// A goal the player set (kept on the device, per account). Fields that don't apply to <see cref="Kind"/> are ignored.
/// <see cref="Queue"/>: a Riot queue id (420, 440, 400, 450) or 0 for any Summoner's Rift queue; ranks use
/// <see cref="RankQueue"/>.
/// </summary>
public sealed record Goal(
    string Id,
    string Puuid,
    GoalKind Kind,
    DateTimeOffset Created,
    string RankQueue = "RANKED_SOLO_5x5",
    string Tier = "",
    string Division = "",
    DateOnly? By = null,
    GoalStat Stat = GoalStat.CsPerMinute,
    double Target = 0,
    int LastGames = 20,
    int Queue = 0,
    int? Champion = null,
    Position? Role = null,
    HabitKind Habit = HabitKind.MaxGamesPerDay,
    int Limit = 0);

/// <summary>Where a goal stands.</summary>
/// <param name="Fraction">0–1 of the way there (1 = reached).</param>
/// <param name="Current">The value now (LP on the ladder, the stat's average, the win rate, today's games or losses).</param>
/// <param name="Points">The value game by game (a stat or win rate) or snapshot by snapshot (rank), oldest first, for a chart.</param>
/// <param name="GamesNeeded">For a rank: games at the current win rate to get there; null if not climbing.</param>
public sealed record GoalProgress(double Fraction, bool Reached, double Current, double Target, int Games, IReadOnlyList<(DateTimeOffset At, double Value)> Points, int? GamesNeeded = null);

/// <summary>How each kind of goal is measured from the games and the LP history.</summary>
public static class Goals
{
    /// <summary>LP a ranked win or loss is worth, roughly, for the "games to go" estimate.</summary>
    internal const double LpPerGame = 20;

    public static bool LowerIsBetter(GoalStat stat) => stat == GoalStat.Deaths;

    public static GoalProgress Progress(Goal goal, RiotHistory history, IReadOnlyList<RankSnapshot> snapshots, DateTimeOffset now, TimeZoneInfo? zone = null) => goal.Kind switch
    {
        GoalKind.Rank => RankProgress(goal, history, snapshots),
        GoalKind.Stat => StatProgress(goal, history),
        GoalKind.WinRate => WinRateProgress(goal, history),
        _ => HabitProgress(goal, history, now, zone ?? TimeZoneInfo.Local),
    };

    /// <summary>The goal's games, oldest first: its queue (or the Rift), champion and role, no remakes.</summary>
    public static IReadOnlyList<(RiotMatch Match, RiotPlayer Me)> Games(Goal goal, RiotHistory history) =>
        history.Matches
            .Where(m => !m.Remake && (goal.Queue == 0 ? RiotQueues.ModeOf(m.Queue) == RiotGameMode.Rift : m.Queue == goal.Queue))
            .Select(m => (Match: m, Me: m.Player(goal.Puuid)))
            .Where(g => g.Me is not null && (goal.Champion is null || g.Me.Champion == goal.Champion) && (goal.Role is null || g.Me.Role == goal.Role))
            .OrderBy(g => g.Match.Start)
            .Select(g => (g.Match, g.Me!))
            .ToList();

    public static double Value(GoalStat stat, RiotMatch match, RiotPlayer me) => stat switch
    {
        GoalStat.CsPerMinute => match.Duration > 0 ? me.Cs / (match.Duration / 60.0) : 0,
        GoalStat.Kda => (double)(me.Kills + me.Assists) / Math.Max(1, me.Deaths),
        GoalStat.Deaths => me.Deaths,
        GoalStat.VisionPerMinute => match.Duration > 0 ? me.Vision / (match.Duration / 60.0) : 0,
        GoalStat.KillParticipation => me.Stats?.KillParticipation ?? 0,
        _ => me.Stats?.DamageShare ?? 0,
    };

    private static GoalProgress StatProgress(Goal goal, RiotHistory history)
    {
        var games = Games(goal, history);
        var values = games.Select(g => (g.Match.StartedAt, Value: Value(goal.Stat, g.Match, g.Me))).ToList();
        var last = values.TakeLast(Math.Max(1, goal.LastGames)).ToList();
        var current = last.Count == 0 ? 0 : last.Average(v => v.Value);
        // The chart: the average over the last N games, at each game.
        var points = values.Select((v, i) => (v.StartedAt, values.Skip(Math.Max(0, i - goal.LastGames + 1)).Take(Math.Min(i + 1, goal.LastGames)).Average(x => x.Value))).ToList();
        var lower = LowerIsBetter(goal.Stat);
        var reached = last.Count > 0 && (lower ? current <= goal.Target : current >= goal.Target);
        var fraction = goal.Target <= 0 || last.Count == 0 ? 0 : lower ? Math.Min(1, goal.Target / Math.Max(0.01, current)) : Math.Min(1, current / goal.Target);
        return new GoalProgress(fraction, reached, current, goal.Target, last.Count, points);
    }

    private static GoalProgress WinRateProgress(Goal goal, RiotHistory history)
    {
        var games = Games(goal, history);
        var last = games.TakeLast(Math.Max(1, goal.LastGames)).ToList();
        var current = last.Count == 0 ? 0 : (double)last.Count(g => g.Me.Win) / last.Count;
        var points = games.Select((g, i) =>
        {
            var window = games.Skip(Math.Max(0, i - goal.LastGames + 1)).Take(Math.Min(i + 1, goal.LastGames)).ToList();
            return (g.Match.StartedAt, (double)window.Count(x => x.Me.Win) / window.Count);
        }).ToList();
        return new GoalProgress(goal.Target <= 0 ? 0 : Math.Min(1, current / goal.Target), last.Count > 0 && current >= goal.Target, current, goal.Target, last.Count, points);
    }

    private static GoalProgress RankProgress(Goal goal, RiotHistory history, IReadOnlyList<RankSnapshot> snapshots)
    {
        var target = RankLadder.Value(goal.Tier, goal.Division, 0);
        var mine = snapshots.Where(s => s.Puuid == goal.Puuid && s.Queue == goal.RankQueue).OrderBy(s => s.At).ToList();
        var current = history.Ranks.FirstOrDefault(r => r.Queue == goal.RankQueue) is { Tier.Length: > 0 } r ? RankLadder.Value(r.Tier, r.Division, r.Lp) : (int?)null;
        if (current is null) return new GoalProgress(0, false, 0, target, 0, []);
        // Progress from where the player stood when the goal was set (or the first snapshot after).
        var start = mine.FirstOrDefault(s => s.At >= goal.Created)?.Ladder ?? mine.LastOrDefault()?.Ladder ?? current.Value;
        start = Math.Min(start, current.Value);
        var fraction = current >= target ? 1 : target <= start ? 0 : (double)(current.Value - start) / (target - start);
        // Games to go at the recent ranked win rate in that queue: each game is worth about (2w − 1) × 20 LP.
        var queueId = goal.RankQueue == "RANKED_SOLO_5x5" ? RiotQueues.RankedSolo : RiotQueues.RankedFlex;
        var recent = history.Matches.Where(m => !m.Remake && m.Queue == queueId && m.Player(goal.Puuid) is not null)
            .OrderByDescending(m => m.Start).Take(30).ToList();
        int? needed = null;
        if (current < target && recent.Count >= 5)
        {
            var rate = (double)recent.Count(m => m.Player(goal.Puuid)!.Win) / recent.Count;
            var perGame = (2 * rate - 1) * LpPerGame;
            if (perGame > 0.5) needed = (int)Math.Ceiling((target - current.Value) / perGame);
        }
        return new GoalProgress(Math.Clamp(fraction, 0, 1), current >= target, current.Value, target, recent.Count,
            mine.Select(s => (s.At, (double)s.Ladder)).ToList(), needed);
    }

    private static GoalProgress HabitProgress(Goal goal, RiotHistory history, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var todays = history.Matches
            .Where(m => !m.Remake && RiotQueues.ModeOf(m.Queue) is not null && m.Player(goal.Puuid) is not null
                        && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(m.StartedAt, zone).DateTime) == today)
            .OrderBy(m => m.Start).Select(m => m.Player(goal.Puuid)!.Win).ToList();
        double current = goal.Habit == HabitKind.MaxGamesPerDay ? todays.Count : todays.AsEnumerable().Reverse().TakeWhile(w => !w).Count();
        var over = goal.Limit > 0 && (goal.Habit == HabitKind.MaxGamesPerDay ? current > goal.Limit : current >= goal.Limit);
        // "Reached" for a habit means kept today; the fraction is how much of today's allowance is used.
        return new GoalProgress(goal.Limit <= 0 ? 0 : Math.Min(1, current / goal.Limit), !over, current, goal.Limit, todays.Count, []);
    }

    /// <summary>Whether a habit was just broken by the newest game (for a once-a-day nudge).</summary>
    public static bool HabitBroken(Goal goal, RiotHistory history, DateTimeOffset now, TimeZoneInfo? zone = null) =>
        goal.Kind == GoalKind.Habit && !HabitProgress(goal, history, now, zone ?? TimeZoneInfo.Local).Reached;
}
