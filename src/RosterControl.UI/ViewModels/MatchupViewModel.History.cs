namespace RosterControl.UI.ViewModels;

/// <summary>The Matchup page's games against the opponent follow the match history (see <see cref="MatchupOverviewViewModel.RefreshHistory"/>).</summary>
public sealed partial class MatchupViewModel : IPlayerStatsPage
{
    public void OnPlayerStatsChanged() => Overview.RefreshHistory();

    partial void OnShown() => Overview.RefreshHistory();
}
