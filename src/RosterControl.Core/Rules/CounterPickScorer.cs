using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>A roster entry together with the role of the group it is in (drives which matchups apply).</summary>
public sealed record ScopedEntry(RosterEntry Entry, Position? Role);

/// <summary>Why a candidate is good or bad into one enemy.</summary>
/// <param name="Inferred">True when derived from the enemy's own matchup list ("Enemy is weak against Candidate").</param>
/// <param name="Role">Role the matchup was recorded for (null = all roles); for OP.GG's, the role it was looked up in.</param>
/// <param name="WinRate">OP.GG's win rate for the pair in that role, when it has one (also shown next to your notes).</param>
/// <param name="Games">The games behind <paramref name="WinRate"/>.</param>
/// <param name="FromMeta">No note of yours: OP.GG's win rate decides (good at 52% or more, weak at 48% or less).</param>
public sealed record CounterReason(string EnemyId, bool Favorable, string Note, bool Inferred, Position? Role = null,
    double? WinRate = null, int Games = 0, bool FromMeta = false);

/// <summary>A champion you could pick (in one role, when it comes from a roster group), with its reasons.</summary>
/// <param name="MetaWinRate">Average OP.GG win rate against the enemies it has numbers for (breaks ties).</param>
public sealed record CounterCandidate(string ChampionId, Position? Role, IReadOnlyList<CounterReason> Reasons, RosterEntry? Entry, double? MetaWinRate = null)
{
    public int Favorable => Reasons.Count(r => r.Favorable);
    public int Unfavorable => Reasons.Count(r => !r.Favorable);
    public int Score => Favorable - Unfavorable;
    public bool InRoster => Entry is not null;
}

/// <summary>
/// Which recorded matchups apply to a champion in a role: a matchup recorded for that role overrides the all-roles
/// matchup for the same opponent; matchups recorded for other roles don't apply. With no role (champion outside the
/// roster, "all groups") every matchup applies, preferring the all-roles one.
/// </summary>
public static class MatchupResolver
{
    /// <param name="relevant">Matchups between the same two champions (any roles).</param>
    public static Matchup? Pick(IEnumerable<Matchup> relevant, Position? role)
    {
        var list = relevant.ToList();
        if (role is { } r)
            return list.FirstOrDefault(m => m.Role == r) ?? list.FirstOrDefault(m => m.Role is null);
        return list.FirstOrDefault(m => m.Role is null) ?? list.FirstOrDefault();
    }

    /// <summary>The applicable reason (explicit, or inferred from the opponent's own list) for champion vs opponent.</summary>
    public static CounterReason? Reason(string championId, string opponentId, Position? role, ILookup<(string, string), Matchup> byPair)
    {
        if (Pick(byPair[Key(championId, opponentId)], role) is { } own)
            return new CounterReason(opponentId, own.Kind == MatchupKind.GoodAgainst, own.Note, Inferred: false, own.Role);
        // "Opponent is weak against Champion" => Champion is good into Opponent (and vice versa).
        if (Pick(byPair[Key(opponentId, championId)], role) is { } theirs)
            return new CounterReason(opponentId, theirs.Kind == MatchupKind.WeakAgainst, theirs.Note, Inferred: true, theirs.Role);
        return null;
    }

    public static ILookup<(string, string), Matchup> Index(IEnumerable<Matchup> matchups) =>
        matchups.ToLookup(m => Key(m.ChampionId, m.OpponentId));

    public static (string, string) Key(string champion, string opponent) => (champion.ToLowerInvariant(), opponent.ToLowerInvariant());

    /// <summary>
    /// Your note for the pair if there is one (with OP.GG's win rate attached when known), else OP.GG's verdict: good at
    /// <see cref="MetaIndex.Good"/> or more, weak at <see cref="MetaIndex.Weak"/> or less, nothing in between.
    /// </summary>
    /// <param name="metaRole">The role to look OP.GG's numbers up in (null = none).</param>
    public static CounterReason? Combined(string championId, string opponentId, Position? role, ILookup<(string, string), Matchup> byPair,
        MetaIndex? meta, Position? metaRole)
    {
        var versus = meta is not null && metaRole is { } p ? meta.Versus(championId, p, opponentId) : null;
        if (Reason(championId, opponentId, role, byPair) is { } note)
            return versus is null ? note : note with { WinRate = versus.WinRate, Games = versus.Games };
        if (versus is null || (versus.WinRate < MetaIndex.Good && versus.WinRate > MetaIndex.Weak)) return null;
        return new CounterReason(opponentId, versus.WinRate >= MetaIndex.Good, "", Inferred: false, metaRole, versus.WinRate, versus.Games, FromMeta: true);
    }
}

/// <summary>
/// Ranks the player's champions against a set of enemy picks using the recorded matchups and, where there is no note
/// for a pair, OP.GG's win rate for it (in the group's role; the champion's main role for groups without one).
/// </summary>
public static class CounterPickScorer
{
    /// <summary>How many champions outside the roster OP.GG may suggest (besides those your notes mention).</summary>
    public const int OutsideSuggestions = 10;

    /// <param name="enemyIds">Enemy champion ids (any number).</param>
    /// <param name="matchups">All recorded matchups.</param>
    /// <param name="entries">Roster entries in scope with their group's role; each placement is ranked separately.</param>
    /// <param name="includeOutsideRoster">
    /// Also return champions outside the scope: those your matchups mention with the enemies, and the
    /// <see cref="OutsideSuggestions"/> best others by OP.GG.
    /// </param>
    /// <param name="outsideRole">Role used for champions outside the roster (the scope's role, if any).</param>
    /// <param name="meta">OP.GG's numbers (null = notes only).</param>
    public static IReadOnlyList<CounterCandidate> Rank(
        IReadOnlyCollection<string> enemyIds,
        IReadOnlyCollection<Matchup> matchups,
        IReadOnlyCollection<ScopedEntry> entries,
        bool includeOutsideRoster,
        Position? outsideRole = null,
        MetaIndex? meta = null)
    {
        var enemies = new HashSet<string>(enemyIds, StringComparer.OrdinalIgnoreCase);
        var byPair = MatchupResolver.Index(matchups);

        CounterCandidate Candidate(string championId, Position? role, RosterEntry? entry, Position? metaRole)
        {
            var reasons = enemies.Select(e => MatchupResolver.Combined(championId, e, role, byPair, meta, metaRole)).OfType<CounterReason>().ToList();
            var rates = meta is not null && metaRole is { } p
                ? enemies.Select(e => meta.Versus(championId, p, e)).OfType<MetaVersus>().Select(v => v.WinRate).ToList()
                : [];
            return new CounterCandidate(championId, role, reasons, entry, rates.Count > 0 ? rates.Average() : null);
        }

        var candidates = new List<CounterCandidate>();
        var rostered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scoped in entries)
        {
            var id = scoped.Entry.ChampionId;
            rostered.Add(id);
            if (enemies.Contains(id)) continue; // an enemy pick can't be your pick
            candidates.Add(Candidate(id, scoped.Role, scoped.Entry, meta?.RoleFor(id, scoped.Role)));
        }

        if (includeOutsideRoster)
        {
            // Champions mentioned in matchups with the enemies (either side).
            var mentioned = matchups
                .SelectMany(m => enemies.Contains(m.OpponentId) ? [m.ChampionId] : enemies.Contains(m.ChampionId) ? new[] { m.OpponentId } : [])
                .Where(id => !rostered.Contains(id) && !enemies.Contains(id))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var id in mentioned.Order(StringComparer.OrdinalIgnoreCase))
            {
                var candidate = Candidate(id, outsideRole, null, meta?.RoleFor(id, outsideRole));
                if (candidate.Reasons.Count > 0) candidates.Add(candidate);
            }

            // OP.GG's best other picks: champions played in the scope's role (or each in its main role).
            if (meta is not null)
            {
                var pool = outsideRole is { } r
                    ? meta.Published(r).Select(s => (s.Champion, Role: (Position?)r))
                    : meta.Champions.Select(c => (Champion: c, Role: meta.MainRole(c)));
                candidates.AddRange(pool
                    .Where(x => !rostered.Contains(x.Champion) && !enemies.Contains(x.Champion) && !mentioned.Contains(x.Champion))
                    .Select(x => Candidate(x.Champion, x.Role, null, x.Role))
                    .Where(c => c.Score > 0)
                    .OrderByDescending(c => c.Score)
                    .ThenByDescending(c => c.MetaWinRate ?? 0)
                    .ThenBy(c => c.ChampionId, StringComparer.OrdinalIgnoreCase)
                    .Take(OutsideSuggestions));
            }
        }

        return candidates
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.Favorable)
            .ThenByDescending(c => c.InRoster)
            .ThenByDescending(c => c.MetaWinRate ?? 0)
            .ThenBy(c => c.Entry?.Priority ?? ChampionPriority.Learning + 1)
            .ThenByDescending(c => c.Entry?.Proficiency ?? 0)
            .ThenBy(c => c.ChampionId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>One of your champions threatened by a ban candidate.</summary>
/// <param name="WinRate">OP.GG's win rate for your champion against the ban candidate, when known.</param>
/// <param name="FromMeta">No note of yours: OP.GG's win rate (48% or less) makes it a threat.</param>
public sealed record ThreatenedEntry(ScopedEntry Scoped, string Note, bool Inferred, double Weight, double? WinRate = null, bool FromMeta = false);

public sealed record BanSuggestion(string OpponentId, IReadOnlyList<ThreatenedEntry> Threatened, int Answers)
{
    /// <summary>Priority-weighted number of your champions it counters, minus a little for each of your answers to it.</summary>
    public double Score => Threatened.Sum(t => t.Weight) - 0.5 * Answers;
}

/// <summary>
/// Suggests bans: opponents that counter the most (and most important) of your champions, according to your matchups
/// and, where you have no note, OP.GG's win rates (only against opponents commonly played in that role). Mains weigh
/// most; proficiency adds a little. Champions you have good answers to rank lower.
/// </summary>
public static class BanSuggester
{
    public static double Weight(RosterEntry entry) => entry.Priority switch
    {
        ChampionPriority.Main => 3,
        ChampionPriority.Secondary => 2,
        ChampionPriority.Pocket => 1.25,
        _ => 1,
    } + entry.Proficiency * 0.1;

    public static IReadOnlyList<BanSuggestion> Suggest(IReadOnlyCollection<Matchup> matchups, IReadOnlyCollection<ScopedEntry> entries, int count = 5,
        MetaIndex? meta = null)
    {
        var byPair = MatchupResolver.Index(matchups);
        var yours = entries.Select(e => e.Entry.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Every champion that appears in a matchup with one of your champions (yours, or OP.GG's) is a potential threat.
        var opponents = matchups
            .SelectMany(m => yours.Contains(m.ChampionId) ? [m.OpponentId] : yours.Contains(m.OpponentId) ? new[] { m.ChampionId } : [])
            .Concat(meta is null ? [] : entries.SelectMany(e => meta.RoleFor(e.Entry.ChampionId, e.Role) is { } p
                ? meta.Matchups(e.Entry.ChampionId, p).Select(m => m.Opponent)
                : []))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var suggestions = new List<BanSuggestion>();
        foreach (var opponent in opponents)
        {
            var threatened = new List<ThreatenedEntry>();
            var answers = 0;
            foreach (var scoped in entries)
            {
                if (string.Equals(scoped.Entry.ChampionId, opponent, StringComparison.OrdinalIgnoreCase)) continue;
                // OP.GG's numbers count only against opponents commonly played in that role (who you'll actually meet).
                var metaRole = meta?.RoleFor(scoped.Entry.ChampionId, scoped.Role);
                var common = metaRole is { } p && meta!.Stat(opponent, p) is { Estimated: false };
                var reason = MatchupResolver.Combined(scoped.Entry.ChampionId, opponent, scoped.Role, byPair, common ? meta : null, metaRole);
                if (reason is null) continue;
                if (reason.Favorable) answers++;
                else threatened.Add(new ThreatenedEntry(scoped, reason.Note, reason.Inferred, Weight(scoped.Entry), reason.WinRate, reason.FromMeta));
            }
            if (threatened.Count == 0) continue;
            suggestions.Add(new BanSuggestion(opponent,
                threatened.OrderByDescending(t => t.Weight).ThenBy(t => t.Scoped.Entry.ChampionId, StringComparer.OrdinalIgnoreCase).ToList(), answers));
        }

        return suggestions
            .OrderByDescending(s => s.Score)
            .ThenByDescending(s => s.Threatened.Count)
            .ThenBy(s => s.Threatened.Select(t => t.WinRate).OfType<double>().DefaultIfEmpty(0.5).Average())
            .ThenBy(s => s.OpponentId, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToList();
    }
}
