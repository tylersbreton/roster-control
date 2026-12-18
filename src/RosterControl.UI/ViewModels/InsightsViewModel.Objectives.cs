using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// Insights → Objectives (Summoner's Rift, any role): your team's share of the dragons, Void Grubs, Rift Heralds, Barons
/// and Atakhans taken, how often your team took the first and your win rate either way (the games' own figures), and
/// how many of your team's you were in on or near (the timelines on the device).
/// </summary>
public partial class InsightsViewModel
{
    [ObservableProperty] private bool _showObjectives;
    [ObservableProperty] private bool _hasObjectives;
    [ObservableProperty] private string _objectivesText = "";
    [ObservableProperty] private string _objectivesCoverageText = "";
    [ObservableProperty] private IReadOnlyList<InsightTileViewModel> _objectiveTiles = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _objectiveBars = [];

    internal void RefreshObjectives()
    {
        var main = Main;
        if (Queue == InsightsQueue.Aram || !HasGames || main is null || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowObjectives = HasObjectives = false;
            return;
        }
        var role = Role;
        var epics = main.LaneReports.ToDictionary(r => r.Match.Id, r => r.Epics);
        var games = new List<(RiotMatch Match, int Me, IReadOnlyList<EpicTake>? Epics)>();
        foreach (var m in history.Matches)
        {
            if (m.Remake || m.Map != 11 || !InQueue(Queue, m)) continue;
            for (var i = 0; i < m.Players.Count; i++)
                if (m.Players[i].Puuid == account.Puuid && (role is null || m.Players[i].Role == role)) { games.Add((m, i, epics.GetValueOrDefault(m.Id))); break; }
        }
        ShowObjectives = games.Count > 0;
        if (!ShowObjectives) return;
        var timed = games.Count(g => g.Epics is not null);
        ObjectivesCoverageText = L.F("From {0}; where you were, from the {1} with timelines.", L.P("{0} game", "{0} games", games.Count), timed);
        var trends = Objectives.Trends(games);
        HasObjectives = games.Count >= Few && trends.Count > 0;
        if (!HasObjectives)
        {
            ObjectivesText = L.T("Play a few more games for this to say something.");
            ObjectiveTiles = [];
            ObjectiveBars = [];
            return;
        }

        ObjectiveTiles = trends.Select(t =>
        {
            var parts = new List<string> { L.F("your team's share of {0} taken", t.Taken) };
            if (!double.IsNaN(t.FirstRate)) parts.Add(L.F("the first in {0} of games", Pct(t.FirstRate)));
            if (!double.IsNaN(t.There)) parts.Add(L.F("you were there for {0} of your team's", Pct(t.There)));
            return new InsightTileViewModel(GameObjectiveViewModel.ObjectiveName(t.Kind), Pct(t.Share), string.Join(" · ", parts), Palette.Hex(Hex(t.Share)));
        }).ToList();

        // The win rate after your team took the first, against after theirs did.
        string Name(ObjectiveKind kind) => GameObjectiveViewModel.ObjectiveName(kind);
        ObjectiveBars = trends.Where(t => t.FirstGames > 0).Select(t => new BarItem(Name(t.Kind), t.WinAfterFirst, Pct(t.WinAfterFirst),
            Name(t.Kind) + " · " + L.F("your team took the first: {0} in {1}", Pct(t.WinAfterFirst), L.P("{0} game", "{0} games", t.FirstGames))
                + (t.TheirFirstGames > 0 ? " · " + L.F("theirs did: {0} in {1}", Pct(t.WinAfterTheirFirst), L.P("{0} game", "{0} games", t.TheirFirstGames)) : ""),
            Hex(t.WinAfterFirst), t.FirstGames < Few)).ToList();

        var swing = trends.Where(t => t.FirstGames >= Few && t.TheirFirstGames >= Few).MaxBy(t => t.WinAfterFirst - t.WinAfterTheirFirst);
        var there = trends.Where(t => t.OursTimed >= Few && !double.IsNaN(t.There)).MinBy(t => t.There);
        var lines = new List<string>();
        if (swing is not null && swing.WinAfterFirst - swing.WinAfterTheirFirst >= 0.05)
            lines.Add(L.F("{0} matters most: you win {1} when your team takes the first and {2} when theirs does.", Name(swing.Kind), Pct(swing.WinAfterFirst), Pct(swing.WinAfterTheirFirst)));
        if (there is not null && there.There < 0.5)
            lines.Add(L.F("Where you were least: {0}, there for {1} of your team's.", Name(there.Kind), Pct(there.There)));
        // Else the objective taken most often, as it stands.
        if (lines.Count == 0 && trends.MaxBy(t => t.Taken) is { } most)
            lines.Add(L.F("{0}: your team took {1} of those taken.", Name(most.Kind), Pct(most.Share)));
        ObjectivesText = string.Join(" ", lines);
    }
}
