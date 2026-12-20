using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Matchups page's lane duels: the 15 lane opponents faced most (two games or more), with your record, CS lead at
/// 10, gold lead at 15 and how often you were ahead at 15 (the timelines on the device), as bars of the gold lead, best
/// first, with a square for each game.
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
            var rows = new List<Func<double, LaneOpponentViewModel>>();
            var leads = new List<double>();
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
                // A square per game, oldest first, with its gold lead at 15 when known.
                var pips = list.OrderBy(r => r.Match.Start).Select(r =>
                {
                    var won = r.Match.Players[r.Me].Win;
                    var day = L.MonthDay(DateTimeOffset.FromUnixTimeMilliseconds(r.Match.Start).ToLocalTime().DateTime);
                    var detail = r.At(15) is { OpponentGold: { } o } at
                        ? L.F("{0} · {1} · {2} gold at 15", day, won ? L.T("Victory") : L.T("Defeat"), Signed(at.Gold - o, "N0"))
                        : L.F("{0} · {1}", day, won ? L.T("Victory") : L.T("Defeat"));
                    return new Controls.Pip(won, detail);
                }).ToList();
                var (csText, goldText, aheadText, record, rate) = (Signed(cs, "0.0"), Signed(gold, "N0"), Pct(ahead), PlayerStatsFormat.Record(wins, list.Count - wins), (double)wins / list.Count);
                var icon = AssetUrls.ChampionSquare(game.Version, info.ImageFile);
                var count = list.Count;
                leads.Add(gold);
                rows.Add(range => new LaneOpponentViewModel(_shell, info, yours, icon, count, record, rate, csText, goldText, aheadText,
                    Palette.Hex(double.IsNaN(gold) ? Palette.Muted : gold > 0 ? Palette.Good : gold < 0 ? Palette.Bad : Palette.Muted), gold, range, pips));
            }
            // One scale for every bar, so they compare; best lead first, unknown leads last.
            var shared = Controls.DeltaBar.RangeOf(leads, 500);
            foreach (var row in rows.Select(make => make(shared)).OrderByDescending(r => double.IsNaN(r.GoldLead) ? double.MinValue : r.GoldLead))
                LaneOpponents.Add(row);
        }
        OnPropertyChanged(nameof(HasLaneOpponents));
    }
}

/// <summary>A lane opponent: games, record, CS lead at 10, gold lead at 15, ahead at 15; click opens your champion's matchups against them.</summary>
public sealed partial class LaneOpponentViewModel(IShell shell, ChampionInfo opponent, string? yourChampion, string iconUrl, int games, string recordText,
    double winRate, string csText, string goldText, string aheadText, IBrush goldBrush, double goldLead = double.NaN, double goldRange = 1000,
    IReadOnlyList<Controls.Pip>? pips = null)
{
    public double GoldLead { get; } = goldLead;
    public double GoldRange { get; } = goldRange;
    public int Games { get; } = games;
    public IReadOnlyList<Controls.Pip> Pips { get; } = pips ?? [];
    public string DetailText { get; } = L.F("CS at 10: {0} · Ahead at 15: {1}", csText, aheadText);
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
