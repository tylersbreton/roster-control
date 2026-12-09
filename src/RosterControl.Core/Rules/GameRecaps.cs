using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>
/// A post-game summary: "Victory as Ahri" / "8/2/10, your 4th win against Zed. First win against Zed in 12 days."
/// </summary>
public sealed record GameRecap(string MatchId, bool Win, string Title, string Text, DateTimeOffset PlayedAt);

/// <summary>The games found after time away that are too old for a summary each: one line for all of them.</summary>
public sealed record GameRollup(int Games, int Wins, DateTimeOffset Since, string Title, string Text);

/// <summary>
/// Post-game summaries for games new since the last check: one for each game from the last <see cref="RecentWindow"/>,
/// and one roll-up for older ones (after a week away, say). Each summary ends with the most interesting thing about the
/// game: a streak, a first win against that opponent in a while, a personal best on the champion, or the record against
/// them. Counted from the games saved on the device, in the same mode (ARAM apart from Summoner's Rift); remakes are left out.
/// </summary>
public static class GameRecaps
{
    public static readonly TimeSpan RecentWindow = TimeSpan.FromHours(24);

    /// <summary>Fewer earlier games on a champion than this and "best KDA on it" isn't worth saying.</summary>
    internal const int BestOfAtLeast = 5;

    /// <summary>Streaks from this long are mentioned.</summary>
    internal const int StreakFrom = 3;

    /// <summary>"First win against Zed in 12 days" from this many days.</summary>
    internal const int FirstWinInDays = 7;

    /// <param name="history">The account's games (newest first, as <see cref="RiotHistory.Matches"/>).</param>
    /// <param name="sinceMs">Games that started after this (epoch milliseconds) are new.</param>
    /// <param name="championName">A champion's name by Riot's numeric key.</param>
    public static (IReadOnlyList<GameRecap> Recaps, GameRollup? Rollup) For(RiotHistory history, long sinceMs, DateTimeOffset now, Func<int, string?> championName)
    {
        if (history.Account is not { } account) return ([], null);
        var counted = history.Matches
            .Where(m => !m.Remake && RiotQueues.ModeOf(m.Queue) is not null && m.Player(account.Puuid) is not null)
            .OrderBy(m => m.Start).ToList();
        var fresh = counted.Where(m => m.Start > sinceMs).ToList();
        var recent = fresh.Where(m => now - m.StartedAt <= RecentWindow).ToList();
        var older = fresh.Except(recent).ToList();
        var recaps = recent.Select(m => Recap(m, counted, account.Puuid, championName)).Reverse().ToList();
        GameRollup? rollup = null;
        if (older.Count > 0)
        {
            var wins = older.Count(m => m.Player(account.Puuid)!.Win);
            var since = older[0].StartedAt;
            var record = L.F("{0}W {1}L", wins, older.Count - wins);
            rollup = new GameRollup(older.Count, wins, since, L.T("While you were away"),
                L.P("{0} more game since {1}: {2}.", "{0} more games since {1}: {2}.", older.Count, L.MonthDay(since.ToLocalTime().DateTime), record));
        }
        return (recaps, rollup);
    }

    /// <summary>The lane opponent: the other team's player in the same role (none in ARAM, or when Riot couldn't tell).</summary>
    public static RiotPlayer? Opponent(RiotMatch match, RiotPlayer me) =>
        me.Role is { } role ? match.Players.FirstOrDefault(p => p.Team != me.Team && p.Role == role) : null;

    internal static GameRecap Recap(RiotMatch match, IReadOnlyList<RiotMatch> counted, string puuid, Func<int, string?> championName)
    {
        var me = match.Player(puuid)!;
        var mode = RiotQueues.ModeOf(match.Queue);
        var champion = championName(me.Champion) ?? "?";
        var opponent = mode == RiotGameMode.Rift ? Opponent(match, me) : null;
        var opponentName = opponent is null ? null : championName(opponent.Champion);
        // This game and the ones before it, same mode, oldest first.
        var games = counted.Where(m => RiotQueues.ModeOf(m.Queue) == mode && m.Start <= match.Start).ToList();
        var before = games.Take(games.Count - 1).ToList();

        var kda = $"{me.Kills}/{me.Deaths}/{me.Assists}";
        string text;
        if (opponent is not null && opponentName is not null)
        {
            var sameResult = games.Count(m => Versus(m, puuid, opponent.Champion) is { } p && p.Win == me.Win);
            text = me.Win ? L.F("{0}, your {1} win against {2}.", kda, L.Ordinal(sameResult), opponentName)
                : L.F("{0}, your {1} loss against {2}.", kda, L.Ordinal(sameResult), opponentName);
        }
        else
        {
            text = mode == RiotGameMode.Aram ? L.F("{0} in ARAM.", kda) : kda + ".";
        }
        var fact = Fact(match, me, before, games, puuid, champion, opponent, opponentName);
        if (fact is not null) text += " " + fact;
        var title = me.Win ? L.F("Victory as {0}", champion) : L.F("Defeat as {0}", champion);
        return new GameRecap(match.Id, me.Win, title, text, match.StartedAt);
    }

    /// <summary>Your line in a game where your lane opponent played <paramref name="enemyChampion"/>.</summary>
    private static RiotPlayer? Versus(RiotMatch match, string puuid, int enemyChampion) =>
        match.Player(puuid) is { } me && Opponent(match, me) is { } o && o.Champion == enemyChampion ? me : null;

    private static double Kda(RiotPlayer p) => (double)(p.Kills + p.Assists) / Math.Max(1, p.Deaths);

    /// <summary>The most interesting thing about the game, in order of interest; null when nothing stands out.</summary>
    internal static string? Fact(RiotMatch match, RiotPlayer me, IReadOnlyList<RiotMatch> before, IReadOnlyList<RiotMatch> games, string puuid,
        string champion, RiotPlayer? opponent, string? opponentName)
    {
        // A streak, this game included (same mode).
        var results = games.Select(m => m.Player(puuid)!.Win).Reverse().ToList();
        var streak = results.TakeWhile(w => w == me.Win).Count();
        if (streak >= StreakFrom) return me.Win ? L.F("{0} wins in a row.", streak) : L.F("{0} losses in a row.", streak);
        // A win that ends a losing streak.
        var lostBefore = results.Skip(1).TakeWhile(w => !w).Count();
        if (me.Win && lostBefore >= StreakFrom) return L.F("Ends a {0}-game losing streak.", lostBefore);

        if (opponent is not null && opponentName is not null)
        {
            var versus = before.Select(m => Versus(m, puuid, opponent.Champion) is { } p ? (Match: m, Me: p) : default).Where(v => v.Me is not null).ToList();
            if (me.Win && versus.Count > 0)
            {
                var lastWin = versus.LastOrDefault(v => v.Me.Win);
                if (lastWin.Me is null) return L.F("Your first win against {0}.", opponentName);
                var days = (int)(match.StartedAt - lastWin.Match.StartedAt).TotalDays;
                if (days >= FirstWinInDays) return L.F("First win against {0} in {1} days.", opponentName, days);
            }
        }

        // A personal best on the champion.
        var onChampion = before.Select(m => m.Player(puuid)!).Where(p => p.Champion == me.Champion).ToList();
        if (onChampion.Count == 0 && before.Count >= 10) return L.F("Your first game as {0} in your last {1} games.", champion, before.Count);
        if (onChampion.Count >= BestOfAtLeast && Kda(me) > onChampion.Max(Kda) && me.Deaths + me.Kills + me.Assists > 0)
            return L.F("Your best KDA on {0} in {1} games.", champion, onChampion.Count + 1);
        if (RiotQueues.ModeOf(match.Queue) == RiotGameMode.Rift && onChampion.Count >= BestOfAtLeast && match.Duration > 0)
        {
            double PerMinute(RiotPlayer p, RiotMatch m) => p.Cs / (m.Duration / 60.0);
            var best = before.Where(m => m.Player(puuid)!.Champion == me.Champion && m.Duration > 0).Max(m => PerMinute(m.Player(puuid)!, m));
            var now = PerMinute(me, match);
            if (now > best) return L.F("Your best CS per minute on {0}: {1}.", champion, now.ToString("0.0", L.Culture));
        }

        // Otherwise the record: against the opponent, or on the champion.
        if (opponent is not null && opponentName is not null)
        {
            var versus = games.Select(m => Versus(m, puuid, opponent.Champion)).OfType<RiotPlayer>().ToList();
            if (versus.Count > 1) return L.F("You're {0} against {1} now.", L.F("{0}W {1}L", versus.Count(p => p.Win), versus.Count(p => !p.Win)), opponentName);
        }
        var all = onChampion.Append(me).ToList();
        return all.Count > 1 ? L.F("You're {0} on {1}.", L.F("{0}W {1}L", all.Count(p => p.Win), all.Count(p => !p.Win)), champion) : null;
    }
}
