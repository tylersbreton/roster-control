using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

public enum SuggestionKind
{
    /// <summary>A roster champion doing well: up a priority (Learning → Pocket → Secondary → Main).</summary>
    Promote,
    /// <summary>A roster champion doing badly: down a priority (Main → Secondary → Pocket).</summary>
    Demote,
    /// <summary>A champion played often in a role, winning, but not in that role's group.</summary>
    Add,
    /// <summary>A lopsided record against a lane opponent, with no matchup note for the pair yet.</summary>
    Matchup,
}

/// <summary>
/// A change to the roster the player's games point to. <see cref="Key"/> names it, so the same one isn't suggested
/// again once it's been made, applied or dismissed. Champions are the app's ids ("Ahri"); <see cref="Games"/> and
/// <see cref="Wins"/> are the record it's based on.
/// </summary>
public sealed record RosterSuggestion(
    string Key,
    SuggestionKind Kind,
    string Champion,
    Position? Role,
    int Games,
    int Wins,
    int? EntryId = null,
    int? GroupId = null,
    ChampionPriority? From = null,
    ChampionPriority? To = null,
    string? Opponent = null,
    MatchupKind? Matchup = null);

/// <summary>
/// Roster suggestions from the player's Summoner's Rift games (remakes left out):
/// <list type="bullet">
/// <item>Priority: a roster champion's last <see cref="RecentGames"/> games in its group's role, at least
/// <see cref="MinPriorityGames"/>: up a step at <see cref="PromoteAt"/> or better, down at <see cref="DemoteAt"/> or worse.</item>
/// <item>Add: <see cref="AddMinGames"/>+ games in a role over the last <see cref="AddDays"/> days, at least
/// <see cref="AddWinRate"/>, and not in a group for that role (when the roster has one).</item>
/// <item>Matchup: a roster champion against the same lane opponent <see cref="MatchupMinGames"/>+ times, winning
/// <see cref="GoodAt"/> or more (good against) or <see cref="WeakAt"/> or less (weak against), with no note for the pair.</item>
/// </list>
/// </summary>
public static class RosterSuggestions
{
    public const int RecentGames = 15;
    public const int MinPriorityGames = 10;
    public const double PromoteAt = 0.6;
    public const double DemoteAt = 0.35;
    public const int AddMinGames = 5;
    public const int AddDays = 30;
    public const double AddWinRate = 0.5;
    public const int MatchupMinGames = 4;
    public const double GoodAt = 0.75;
    public const double WeakAt = 0.25;

    /// <param name="games">The player's games (any order).</param>
    /// <param name="championId">Riot's numeric key → the app's champion id (null if unknown).</param>
    /// <param name="groups">The active roster's groups, with their entries.</param>
    /// <param name="matchups">Every matchup note.</param>
    /// <param name="seen">Keys already suggested (applied, dismissed or still waiting): not suggested again.</param>
    public static IReadOnlyList<RosterSuggestion> For(IEnumerable<(RiotMatch Match, RiotPlayer Me)> games, Func<int, string?> championId,
        IReadOnlyList<RosterGroup> groups, IReadOnlyList<Matchup> matchups, IReadOnlySet<string> seen, DateTimeOffset now)
    {
        var rift = games.Where(g => !g.Match.Remake && g.Me.Role is not null && championId(g.Me.Champion) is not null)
            .Select(g => (g.Match, g.Me, Champion: championId(g.Me.Champion)!, Role: g.Me.Role!.Value))
            .OrderByDescending(g => g.Match.Start).ToList();
        var suggestions = new List<RosterSuggestion>();
        void Suggest(RosterSuggestion s)
        {
            if (!seen.Contains(s.Key) && suggestions.All(x => x.Key != s.Key)) suggestions.Add(s);
        }

        // Priority, entry by entry.
        foreach (var group in groups)
        foreach (var entry in group.Entries)
        {
            var recent = rift.Where(g => g.Champion == entry.ChampionId && (group.Role is null || g.Role == group.Role)).Take(RecentGames).ToList();
            if (recent.Count < MinPriorityGames) continue;
            var wins = recent.Count(g => g.Me.Win);
            var rate = (double)wins / recent.Count;
            var to = rate >= PromoteAt ? Up(entry.Priority) : rate <= DemoteAt ? Down(entry.Priority) : null;
            if (to is not { } target) continue;
            Suggest(new RosterSuggestion($"priority:{group.Id}:{entry.ChampionId}:{target}", rate >= PromoteAt ? SuggestionKind.Promote : SuggestionKind.Demote,
                entry.ChampionId, group.Role, recent.Count, wins, entry.Id, group.Id, entry.Priority, target));
        }

        // Champions to add, role by role (only roles the roster has a group for).
        var since = now - TimeSpan.FromDays(AddDays);
        foreach (var byRole in rift.Where(g => g.Match.StartedAt >= since).GroupBy(g => g.Role))
        {
            if (groups.FirstOrDefault(g => g.Role == byRole.Key) is not { } group) continue;
            var inRole = groups.Where(g => g.Role == byRole.Key).SelectMany(g => g.Entries).Select(e => e.ChampionId).ToHashSet();
            foreach (var champion in byRole.GroupBy(g => g.Champion))
            {
                var played = champion.Count();
                var wins = champion.Count(g => g.Me.Win);
                if (played < AddMinGames || (double)wins / played < AddWinRate || inRole.Contains(champion.Key)) continue;
                Suggest(new RosterSuggestion($"add:{byRole.Key}:{champion.Key}", SuggestionKind.Add, champion.Key, byRole.Key, played, wins,
                    GroupId: group.Id, To: ChampionPriority.Pocket));
            }
        }

        // Matchup notes for roster champions against the same lane opponent; in the bottom lane, against either enemy
        // there (the ADC and the support both face both).
        var rostered = groups.SelectMany(g => g.Entries).Select(e => e.ChampionId).ToHashSet();
        var noted = matchups.Select(m => (m.ChampionId, m.OpponentId)).ToHashSet();
        static bool Faces(Position me, Position? them) =>
            them == me || (me is Position.Bottom or Position.Support && them is Position.Bottom or Position.Support);
        var lanes = rift.Where(g => rostered.Contains(g.Champion))
            .SelectMany(g => g.Match.Players.Where(p => p.Team != g.Me.Team && Faces(g.Role, p.Role)).Select(o => (g.Champion, g.Role, g.Me.Win, Opponent: o)))
            .Where(g => championId(g.Opponent.Champion) is not null)
            .GroupBy(g => (g.Champion, Opponent: championId(g.Opponent.Champion)!, g.Role));
        foreach (var pair in lanes)
        {
            var played = pair.Count();
            var wins = pair.Count(g => g.Win);
            if (played < MatchupMinGames || noted.Contains((pair.Key.Champion, pair.Key.Opponent))) continue;
            var rate = (double)wins / played;
            MatchupKind? kind = rate >= GoodAt ? MatchupKind.GoodAgainst : rate <= WeakAt ? MatchupKind.WeakAgainst : null;
            if (kind is not { } k) continue;
            Suggest(new RosterSuggestion($"matchup:{pair.Key.Champion}:{pair.Key.Opponent}:{pair.Key.Role}:{k}", SuggestionKind.Matchup,
                pair.Key.Champion, pair.Key.Role, played, wins, Opponent: pair.Key.Opponent, Matchup: k));
        }

        return suggestions.OrderByDescending(s => s.Games).ToList();
    }

    /// <summary>A step up: Learning → Pocket → Secondary → Main; null at Main.</summary>
    public static ChampionPriority? Up(ChampionPriority p) => p switch
    {
        ChampionPriority.Learning => ChampionPriority.Pocket,
        ChampionPriority.Pocket => ChampionPriority.Secondary,
        ChampionPriority.Secondary => ChampionPriority.Main,
        _ => null,
    };

    /// <summary>A step down: Main → Secondary → Pocket; null at Pocket (and Learning, which is its own thing).</summary>
    public static ChampionPriority? Down(ChampionPriority p) => p switch
    {
        ChampionPriority.Main => ChampionPriority.Secondary,
        ChampionPriority.Secondary => ChampionPriority.Pocket,
        _ => null,
    };
}
