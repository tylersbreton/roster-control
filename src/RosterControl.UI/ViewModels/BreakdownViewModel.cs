using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>A breakdown as a split bar: "Damage to champions" in physical, magic and true.</summary>
/// <param name="Recent">The same over your latest games, to compare with (Insights); empty for one game.</param>
public sealed record BreakdownViewModel(string Title, string TotalText, IReadOnlyList<BarSegment> Segments, IReadOnlyList<BarSegment>? Recent = null)
{
    public IReadOnlyList<BarSegment> RecentSegments => Recent ?? [];
    public bool HasRecent => RecentSegments.Count > 0;
    public string RecentLabel => L.F("Last {0}", InsightsViewModel.RecentGames);
    public string AllLabel => L.T("All");

    /// <summary>Over many games, with the latest <see cref="InsightsViewModel.RecentGames"/> beside the whole when there are more.</summary>
    public static IReadOnlyList<BreakdownViewModel> Over(IReadOnlyList<Core.GameData.RiotPlayer> games)
    {
        var all = From(Breakdowns.Of(games), games.Count);
        if (games.Count <= InsightsViewModel.RecentGames) return all;
        var latest = games.Skip(games.Count - InsightsViewModel.RecentGames).ToList();
        var recent = From(Breakdowns.Of(latest), latest.Count).ToDictionary(b => b.Title);
        return all.Select(b => b with { Recent = recent.GetValueOrDefault(b.Title)?.Segments }).ToList();
    }

    /// <summary>
    /// Labels and colours for each kind. A part keeps its colour slot everywhere (physical orange, magic blue, true
    /// aqua); <paramref name="games"/> over one shows the numbers a game.
    /// </summary>
    public static IReadOnlyList<BreakdownViewModel> From(IReadOnlyList<Breakdown> breakdowns, int games)
    {
        string Number(long total) => games > 1
            ? L.F("{0} a game", Math.Round((double)total / games).ToString("N0", L.Culture))
            : total.ToString("N0", L.Culture);
        return breakdowns.Select(b =>
        {
            var (title, parts) = b.Kind switch
            {
                BreakdownKind.Damage => (L.T("Damage to champions"), new[] { (L.T("Physical"), 1), (L.T("Magic"), 0), (L.T("True"), 2) }),
                BreakdownKind.Defence => (L.T("Damage coming at you"), new[] { (L.T("Taken"), 1), (L.T("Mitigated"), 0) }),
                BreakdownKind.Cs => (L.T("CS"), new[] { (L.T("Lane minions"), 0), (L.T("Jungle monsters"), 2) }),
                _ => (L.T("Healing and shields"), new[] { (L.T("Healing"), 2), (L.T("Shields on allies"), 0) }),
            };
            var segments = b.Parts.Select((v, i) => new BarSegment(parts[i].Item1, v, parts[i].Item2, Number(v))).ToList();
            return new BreakdownViewModel(title, Number(b.Total), segments);
        }).ToList();
    }
}
