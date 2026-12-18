namespace RosterControl.UI.ViewModels;

/// <summary>Insights → Roles (its own page and view): one role at a time, or ARAM.</summary>
public sealed class RoleInsightsViewModel(IShell shell) : InsightsViewModel(shell, InsightsPage.Roles);

/// <summary>Insights → Matchups (its own page and view): lane opponents, opponents beaten or lost to, players played with.</summary>
public sealed class MatchupInsightsViewModel(IShell shell) : InsightsViewModel(shell, InsightsPage.Matchups);
