using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>Your best answer to one enemy in a role.</summary>
/// <param name="WinRate">OP.GG's win rate for your champion against the enemy, when known.</param>
/// <param name="Note">Your Good/Weak note for the pair, when there is one (it decides over OP.GG).</param>
public sealed record PoolAnswer(RosterEntry Entry, double? WinRate, CounterReason? Note)
{
    /// <summary>Beats the enemy: your note says good, or (with no note) OP.GG has it above 50%.</summary>
    public bool Beats => Note is { } n ? n.Favorable : WinRate > 0.5;
}

/// <summary>One enemy commonly played in the role, with your best answer to it.</summary>
/// <param name="Enemy">OP.GG's numbers for the enemy in the role (how often it's picked).</param>
/// <param name="Best">Your best answer, even one that doesn't beat it; null when nothing is known about any.</param>
public sealed record PoolCheckRow(MetaStat Enemy, PoolAnswer? Best)
{
    public bool Covered => Best?.Beats == true;
}

/// <summary>
/// Which enemies commonly played in a role none of your champions in that group beat, by your notes and OP.GG's
/// win rates (your note decides when there is one).
/// </summary>
public static class PoolCheck
{
    /// <summary>The priorities counted by default: the champions you actually pick.</summary>
    public static bool CountsByDefault(ChampionPriority priority) => priority is ChampionPriority.Main or ChampionPriority.Secondary;

    /// <param name="entries">The group's champions to count.</param>
    /// <returns>Every enemy OP.GG publishes numbers for in the role, most picked first.</returns>
    public static IReadOnlyList<PoolCheckRow> Run(MetaIndex meta, Position role, IReadOnlyCollection<RosterEntry> entries, IReadOnlyCollection<Matchup> matchups)
    {
        var byPair = MatchupResolver.Index(matchups);
        var rows = new List<PoolCheckRow>();
        foreach (var enemy in meta.Published(role))
        {
            var answers = entries
                .Where(e => !string.Equals(e.ChampionId, enemy.Champion, StringComparison.OrdinalIgnoreCase))
                .Select(e => new PoolAnswer(e, meta.Versus(e.ChampionId, role, enemy.Champion)?.WinRate, MatchupResolver.Reason(e.ChampionId, enemy.Champion, role, byPair)))
                .Where(a => a.WinRate is not null || a.Note is not null)
                .ToList();
            var best = answers
                .OrderByDescending(a => a.Beats)
                .ThenByDescending(a => a.Note?.Favorable == true)
                .ThenByDescending(a => a.WinRate ?? 0)
                .ThenBy(a => a.Entry.Priority)
                .ThenByDescending(a => a.Entry.Proficiency)
                .FirstOrDefault();
            rows.Add(new PoolCheckRow(enemy, best));
        }
        return rows;
    }
}
