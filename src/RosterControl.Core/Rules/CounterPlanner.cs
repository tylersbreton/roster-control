using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>A champion OP.GG sees doing well against the enemy in the role (for the counter plan).</summary>
/// <param name="InRoster">In your roster for the role (these come first).</param>
public sealed record CounterSuggestion(string ChampionId, double WinRate, int Games, bool InRoster);

/// <summary>Suggestions for the counter plan: who to answer an enemy with in a role.</summary>
public static class CounterPlanner
{
    /// <summary>Pairs with fewer games than this aren't suggested (a handful of games says little).</summary>
    public const int MinGames = 100;

    /// <summary>How many suggestions an enemy gets at most.</summary>
    public const int Count = 6;

    /// <summary>
    /// The best champions into <paramref name="enemyId"/> in <paramref name="role"/> by OP.GG's win rate, leaving out
    /// the enemy and <paramref name="exclude"/> (the answers you already have). Only champions that win more than they
    /// lose: your roster's for the role first (up to half), then the rest, best first.
    /// </summary>
    public static IReadOnlyList<CounterSuggestion> Suggest(MetaIndex meta, Position role, string enemyId, IReadOnlyCollection<string> roster,
        IReadOnlyCollection<string> exclude, int count = Count)
    {
        var rosterSet = new HashSet<string>(roster, StringComparer.OrdinalIgnoreCase);
        var skip = new HashSet<string>(exclude, StringComparer.OrdinalIgnoreCase) { enemyId };
        var found = new List<CounterSuggestion>();
        foreach (var champion in meta.Champions)
        {
            if (skip.Contains(champion)) continue;
            if (meta.Versus(champion, role, enemyId) is not { } versus || versus.Games < MinGames || versus.WinRate <= 0.5) continue;
            found.Add(new CounterSuggestion(champion, versus.WinRate, versus.Games, rosterSet.Contains(champion)));
        }
        var best = found.OrderByDescending(s => s.WinRate).ThenByDescending(s => s.Games).ToList();
        // Up to half from your roster first, so the best of the rest still show.
        var mine = best.Where(s => s.InRoster).Take(Math.Max(1, count / 2)).ToList();
        return [.. mine, .. best.Except(mine).Take(count - mine.Count)];
    }
}
