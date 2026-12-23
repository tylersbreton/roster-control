using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Roles page's gold on hand card (a Summoner's Rift role picked): how often you died holding enough for the next item
/// you bought, the gold on hand at a death, and the trips to the shop leaving enough for the next item, from the timelines
/// with gold on hand (version 5) on the device.
/// </summary>
public partial class InsightsViewModel
{
    [ObservableProperty] private bool _showPurse;
    [ObservableProperty] private bool _hasPurse;
    [ObservableProperty] private string _purseText = "";
    [ObservableProperty] private string _purseCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _purseTiles = [];

    internal void RefreshPurse()
    {
        var main = Main;
        if (!IsRolesPage || IsAramPicked || !HasGames || main is null || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowPurse = HasPurse = false;
            return;
        }
        var role = Role;
        var ids = history.Matches.Where(m => InQueue(Queue, m) && MainWindowViewModel.HasLanes(m) && (role is null || m.Player(account.Puuid)?.Role == role))
            .Select(m => m.Id).ToHashSet();
        var reports = main.LaneReports.Where(r => ids.Contains(r.Match.Id)).ToList();
        var purses = reports.Where(r => r.Purse is not null).Select(r => r.Purse!).ToList();
        ShowPurse = ids.Count > 0;
        var trends = new PurseTrends(purses);
        PurseCoverageText = L.F("From {0} with gold on hand in the timeline.", L.P("{0} game", "{0} games", purses.Count))
            + (purses.Count < ids.Count && main.TimelinesPending > 0 ? " " + L.T("The newer timelines for the rest are on the way.") : "");
        HasPurse = trends.Deaths + trends.Trips > 0 && purses.Count >= Few;
        if (!HasPurse)
        {
            PurseText = main.TimelinesPending > 0 ? L.T("Fetching your games' timelines…") : L.T("Play a few more games for this to say something.");
            PurseTiles = [];
            return;
        }
        PurseText = trends.Deaths == 0 ? L.T("No deaths in these games.")
            : trends.DeathsHolding == 0 ? L.T("You never died holding enough for your next item.")
            : L.F("You died holding enough for your next item in {0} of your deaths.", Pct(trends.HoldingShare));
        var tiles = new List<InsightTileViewModel>();
        if (trends.Deaths > 0)
        {
            tiles.Add(new(L.T("Died holding an item's worth"), Pct(trends.HoldingShare), L.F("{0} of {1} deaths", trends.DeathsHolding, trends.Deaths),
                Palette.Hex(trends.HoldingShare >= 0.2 ? Palette.Bad : Palette.Muted)));
            tiles.Add(new(L.T("Gold on hand at a death"), Number(trends.AtDeath, "N0"), L.T("about, on average"), PlainBrush()));
        }
        if (trends.Trips > 0)
            tiles.Add(new(L.T("Left the shop with an item's worth"), Pct(trends.LeavingShare), L.F("{0} of {1} trips to the shop", trends.TripsLeavingGold, trends.Trips),
                Palette.Hex(trends.LeavingShare >= 0.2 ? Palette.Bad : Palette.Muted)));
        PurseTiles = tiles;
    }
}
