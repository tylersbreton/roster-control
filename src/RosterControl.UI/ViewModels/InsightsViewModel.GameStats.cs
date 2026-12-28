using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Roles page's cards from the games' timelines (a Summoner's Rift role picked): where you spend your time (a heat map
/// and each zone's share beside your lane opponents', by phase and for wins or losses), CS efficiency by phase with its
/// trend over your last 20 games, and where your gold comes from.
/// </summary>
public partial class InsightsViewModel
{
    /// <summary>Games in the CS efficiency trend.</summary>
    internal const int FarmTrendGames = 20;

    private IReadOnlyList<LaneReport> _statReports = [];

    [ObservableProperty] private bool _showMapTime;
    [ObservableProperty] private MapTimeViewModel? _mapTime;
    [ObservableProperty] private string _mapTimeText = "";
    [ObservableProperty] private string _mapTimeCoverageText = "";

    /// <summary>The time card's phase: null for the whole game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimeWholeGame), nameof(IsTimeEarly), nameof(IsTimeMid), nameof(IsTimeLate))]
    private GamePhase? _timePhase;

    /// <summary>The time card's games: null for all, true wins, false losses.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimeAllGames), nameof(IsTimeWins), nameof(IsTimeLosses))]
    private bool? _timeWins;

    public bool IsTimeWholeGame => TimePhase is null;
    public bool IsTimeEarly => TimePhase == GamePhase.Early;
    public bool IsTimeMid => TimePhase == GamePhase.Mid;
    public bool IsTimeLate => TimePhase == GamePhase.Late;
    public bool IsTimeAllGames => TimeWins is null;
    public bool IsTimeWins => TimeWins == true;
    public bool IsTimeLosses => TimeWins == false;

    [RelayCommand]
    private void SetTimePhase(string? phase)
    {
        TimePhase = phase switch { "early" => GamePhase.Early, "mid" => GamePhase.Mid, "late" => GamePhase.Late, _ => null };
        UpdateMapTime();
    }

    [RelayCommand]
    private void SetTimeGames(string? games)
    {
        TimeWins = games switch { "wins" => true, "losses" => false, _ => null };
        UpdateMapTime();
    }

    [ObservableProperty] private bool _showFarm;
    [ObservableProperty] private bool _hasFarm;
    [ObservableProperty] private string _farmText = "";
    [ObservableProperty] private string _farmCaption = "";
    [ObservableProperty] private string _farmCoverageText = "";
    [ObservableProperty] private IReadOnlyList<RowBarItem> _farmRows = [];
    [ObservableProperty] private IReadOnlyList<TrendPoint> _farmTrend = [];
    [ObservableProperty] private string _farmTrendText = "";
    [ObservableProperty] private IReadOnlyList<Choice<int?>> _farmChampions = [];
    [ObservableProperty] private Choice<int?>? _farmChampion;
    public Func<double, string> GameNumberFormat { get; } = v => v.ToString("0", L.Culture);

    partial void OnFarmChampionChanged(Choice<int?>? value) => UpdateFarmTrend();

    [ObservableProperty] private bool _showGoldSources;
    [ObservableProperty] private GoldSourcesViewModel? _goldSources;
    [ObservableProperty] private string _goldSourcesCoverageText = "";

    internal void RefreshGameStats()
    {
        var main = Main;
        if (!IsRolesPage || IsAramPicked || !HasGames || main is null || _shell.PlayerStats?.History is not { Account: { } account } history)
        {
            ShowMapTime = ShowFarm = ShowGoldSources = false;
            _statReports = [];
            return;
        }
        var role = Role;
        var ids = history.Matches.Where(m => InQueue(Queue, m) && MainWindowViewModel.HasLanes(m) && (role is null || m.Player(account.Puuid)?.Role == role))
            .Select(m => m.Id).ToHashSet();
        _statReports = main.LaneReports.Where(r => ids.Contains(r.Match.Id)).ToList();
        var pending = main.TimelinesPending > 0 && _statReports.Count < ids.Count ? " " + L.T("The newer timelines for the rest are on the way.") : "";
        string NotYet() => main.TimelinesPending > 0 ? L.T("Fetching your games' timelines…") : L.T("Play a few more games for this to say something.");

        // Where you spend your time.
        ShowMapTime = ids.Count > 0;
        var timed = _statReports.Count(r => r.Time is { Samples.Count: > 0 });
        MapTimeCoverageText = L.F("From {0} with places in the timeline.", L.P("{0} game", "{0} games", timed)) + pending;
        UpdateMapTime();

        // CS efficiency (not for supports).
        var farmed = _statReports.Where(r => r.Farm is not null).ToList();
        ShowFarm = ids.Count > 0 && role != Position.Support;
        HasFarm = farmed.Count >= Few;
        FarmCoverageText = L.F("From {0} with minion and camp CS in the timeline.", L.P("{0} game", "{0} games", farmed.Count)) + pending;
        if (!HasFarm)
        {
            FarmText = NotYet();
            FarmRows = [];
            FarmTrend = [];
        }
        else
        {
            var trends = new CsTrends(farmed.Select(r => (r.Match, r.Farm!, r.OpponentFarm)).ToList());
            FarmText = CsEfficiencyRows.Summary(trends.Mine, trends.IsJungle);
            FarmRows = CsEfficiencyRows.Rows(trends.Mine, trends.Theirs.Any(double.IsFinite) ? trends.Theirs : null, L.T("Lane opponents"));
            FarmCaption = CsEfficiencyRows.Caption(trends.IsJungle);
            var game = _shell.Game;
            var names = game.Champions.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Name);
            var picked = FarmChampion?.Value;
            FarmChampions = [new Choice<int?>(null, L.T("All champions")), .. farmed.GroupBy(r => r.Match.Players[r.Me].Champion).OrderByDescending(g => g.Count())
                .Where(g => names.ContainsKey(g.Key)).Select(g => new Choice<int?>(g.Key, names[g.Key]))];
            var choice = FarmChampions.FirstOrDefault(c => c.Value == picked) ?? FarmChampions[0];
            if (Equals(choice, FarmChampion)) UpdateFarmTrend();
            else FarmChampion = choice;
        }

        // Where your gold comes from.
        var golds = _statReports.Where(r => r.Gold is { Earned: > 0 }).ToList();
        ShowGoldSources = ids.Count > 0;
        GoldSourcesCoverageText = L.F("Average a game, from {0} with a timeline.", L.P("{0} game", "{0} games", golds.Count)) + pending;
        if (golds.Count < Few) GoldSources = null;
        else
        {
            var trends = new GoldSourceTrends(golds.Select(r => (r.Gold!, r.OpponentGold)).ToList());
            GoldSources = new GoldSourcesViewModel(s => Math.Round(trends.Mine[s]), trends.OpponentGames >= Few ? s => Math.Round(trends.Theirs[s]) : null,
                L.T("Lane opponents"), L.T("your lane opponents"), trends.Games, trends.FromRiot);
        }
        GoldSourcesText = golds.Count < Few ? NotYet() : GoldSources!.Summary;
    }

    [ObservableProperty] private string _goldSourcesText = "";

    private void UpdateMapTime()
    {
        var games = _statReports.Where(r => r.Time is { Samples.Count: > 0 })
            .Select(r => (r.Time!, r.OpponentTime, r.Match.Players[r.Me].Win)).ToList();
        if (games.Count < Few)
        {
            MapTime = null;
            MapTimeText = Main?.TimelinesPending > 0 ? L.T("Fetching your games' timelines…") : L.T("Play a few more games for this to say something.");
            return;
        }
        var trends = new MapTimeTrends(games, TimePhase, TimeWins);
        if (trends.Games == 0)
        {
            MapTime = null;
            MapTimeText = TimeWins == true ? L.T("No wins with places in these games.") : TimeWins == false ? L.T("No losses with places in these games.") : L.T("No games got this far.");
            return;
        }
        MapTime = new MapTimeViewModel(_shell.Game.Version, trends, L.T("Lane opponents"), L.T("your lane opponents"), true);
        MapTimeText = MapTime.Summary;
    }

    private void UpdateFarmTrend()
    {
        var champion = FarmChampion?.Value;
        var games = _statReports.Where(r => r.Farm is not null && (champion is null || r.Match.Players[r.Me].Champion == champion))
            .OrderBy(r => r.Match.Start).TakeLast(FarmTrendGames).ToList();
        FarmTrend = games.Select((r, i) => new TrendPoint(i + 1, r.Farm!.Overall,
            L.F("{0} · {1} of what there was", L.MonthDay(r.Match.StartedAt.ToLocalTime().DateTime), PlayerStatsFormat.Percent(r.Farm.Overall)))).ToList();
        if (games.Count < Few)
        {
            FarmTrendText = L.T("Play a few more games for this to say something.");
            return;
        }
        var half = games.Count / 2;
        var before = games.Take(half).Average(r => r.Farm!.Overall);
        var now = games.Skip(half).Average(r => r.Farm!.Overall);
        FarmTrendText = Math.Abs(now - before) < 0.03
            ? L.F("Your last {0} games: about the same, {1}.", games.Count, PlayerStatsFormat.Percent(now))
            : now > before ? L.F("Your last {0} games: up from {1} to {2}.", games.Count, PlayerStatsFormat.Percent(before), PlayerStatsFormat.Percent(now))
            : L.F("Your last {0} games: down from {1} to {2}.", games.Count, PlayerStatsFormat.Percent(before), PlayerStatsFormat.Percent(now));
    }
}
