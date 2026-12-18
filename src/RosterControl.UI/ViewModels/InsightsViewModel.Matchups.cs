using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Matchups page's lane duels: each lane opponent faced in two games or more, with your record, CS lead at 10,
/// gold lead at 15 and how often you were ahead at 15 (the timelines on the device), most faced first.
/// </summary>
public partial class InsightsViewModel
{
    public ObservableCollection<LaneOpponentViewModel> LaneOpponents { get; } = [];
    public bool HasLaneOpponents => LaneOpponents.Count > 0;

    private void RefreshLaneOpponents()
    {
        LaneOpponents.Clear();
        var main = Main;
        if (IsMatchupsPage && Queue != InsightsQueue.Aram && main is not null && _shell.PlayerStats?.History is { Account: { } account } history)
        {
            var role = Role;
            var ids = history.Matches.Where(m => InQueue(Queue, m) && MainWindowViewModel.HasLanes(m) && (role is null || m.Player(account.Puuid)?.Role == role))
                .Select(m => m.Id).ToHashSet();
            var reports = main.LaneReports.Where(r => ids.Contains(r.Match.Id) && r.Opponent >= 0).ToList();
            var game = _shell.Game;
            var byKey = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First());
            foreach (var group in reports.GroupBy(r => r.Match.Players[r.Opponent].Champion).Where(g => g.Count() >= 2)
                         .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Count(r => r.Match.Players[r.Me].Win)).Take(15))
            {
                if (byKey.GetValueOrDefault(group.Key) is not { } info) continue;
                var list = group.ToList();
                double Average(IEnumerable<int?> values) => values.OfType<int>().Select(v => (double)v).DefaultIfEmpty(double.NaN).Average();
                var cs = Average(list.Select(r => r.At(10) is { OpponentCs: { } o } at ? at.Cs - o : (int?)null));
                var gold = Average(list.Select(r => r.At(15) is { OpponentGold: { } o } at ? at.Gold - o : (int?)null));
                var at15 = list.Where(r => r.At(15)?.OpponentGold is not null).ToList();
                var ahead = at15.Count == 0 ? double.NaN : (double)at15.Count(r => r.At(15)!.Gold > r.At(15)!.OpponentGold) / at15.Count;
                var wins = list.Count(r => r.Match.Players[r.Me].Win);
                // Your champion most played into them: clicking opens its matchups.
                var yours = list.GroupBy(r => r.Match.Players[r.Me].Champion).OrderByDescending(g => g.Count()).Select(g => byKey.GetValueOrDefault(g.Key)?.Id).FirstOrDefault();
                LaneOpponents.Add(new LaneOpponentViewModel(_shell, info, yours, AssetUrls.ChampionSquare(game.Version, info.ImageFile), list.Count,
                    PlayerStatsFormat.Record(wins, list.Count - wins), (double)wins / list.Count, Signed(cs, "0.0"), Signed(gold, "N0"), Pct(ahead),
                    Palette.Hex(double.IsNaN(gold) ? Palette.Muted : gold > 0 ? Palette.Good : gold < 0 ? Palette.Bad : Palette.Muted)));
            }
        }
        OnPropertyChanged(nameof(HasLaneOpponents));
    }
}

/// <summary>A lane opponent: games, record, CS lead at 10, gold lead at 15, ahead at 15; click opens your champion's matchups against them.</summary>
public sealed partial class LaneOpponentViewModel(IShell shell, ChampionInfo opponent, string? yourChampion, string iconUrl, int games, string recordText,
    double winRate, string csText, string goldText, string aheadText, IBrush goldBrush)
{
    public string Name => opponent.Name;
    public string IconUrl { get; } = iconUrl;
    public string GamesText { get; } = L.P("{0} game", "{0} games", games);
    public string RecordText { get; } = recordText;
    public string WinRateText { get; } = PlayerStatsFormat.Percent(winRate);
    public IBrush WinRateBrush { get; } = PlayerStatsFormat.Brush(winRate);
    public string CsText { get; } = csText;
    public string GoldText { get; } = goldText;
    public IBrush GoldBrush { get; } = goldBrush;
    public string AheadText { get; } = aheadText;

    [RelayCommand]
    private void Open() => shell.OpenChampion(yourChampion ?? opponent.Id, ChampionTab.Matchups);
}
