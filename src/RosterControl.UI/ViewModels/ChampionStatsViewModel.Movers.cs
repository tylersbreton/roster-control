using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.UI.ViewModels;

/// <summary>A champion whose rate moved over the patch: its line, how far it moved, and from what to what.</summary>
public sealed class MetaMoverRow(MetaMover mover, ChampionInfo? champion, string portraitUrl, MetaMetric metric)
{
    public MetaMover Mover { get; } = mover;
    public string ChampionId { get; } = champion?.Id ?? mover.Champion;
    public string Name { get; } = champion?.Name ?? mover.Champion;
    public string PortraitUrl { get; } = portraitUrl;
    public IReadOnlyList<double> Values { get; } = mover.Values.Select(v => v.Value).ToList();
    public bool IsUp => Mover.Change > 0;
    public string ChangeText => (Mover.Change > 0 ? "+" : "−") + Math.Abs(Mover.Change * 100).ToString("0.0#", L.Culture) + " " + L.T("pts");
    public string FromToText => Percent(Mover.From) + " → " + Percent(Mover.To);

    public string Tip => L.F("{0} in {1}: {2} on {3}, {4} now ({5})", Name, Mover.Position.DisplayName(), Percent(Mover.From), L.MonthDay(Mover.Since), Percent(Mover.To),
        L.P("{0:N0} game", "{0:N0} games", Mover.Games));

    private string Percent(double v) => (v * 100).ToString(metric == MetaMetric.WinRate ? "0.0" : "0.0#", L.Culture) + "%";
}

/// <summary>
/// The Champion stats page's movers: the champions whose OP.GG win or pick rate rose and fell most since the current
/// patch's first day, in the role filter's role (else each champion's main role). Folds to its title (remembered).
/// </summary>
public sealed partial class ChampionStatsViewModel
{
    private const string MoversOpenKey = "stats.movers.open";
    private const string MoversMetricKey = "stats.movers.metric";

    /// <summary>A champion needs this many games on the newest day to be a mover (fewer move on noise).</summary>
    internal const int MoverMinGames = 2000;

    private MetaHistory _history = MetaHistory.Empty;

    [ObservableProperty]
    private bool _showMovers = true;

    partial void OnShowMoversChanged(bool value) => _shell.Preferences.Set(MoversOpenKey, value);

    [RelayCommand]
    private void ToggleMovers() => ShowMovers = !ShowMovers;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoversByWinRate), nameof(MoversByPickRate))]
    private MetaMetric _moversMetric = MetaMetric.WinRate;

    public bool MoversByWinRate => MoversMetric == MetaMetric.WinRate;
    public bool MoversByPickRate => MoversMetric == MetaMetric.PickRate;

    partial void OnMoversMetricChanged(MetaMetric value)
    {
        _shell.Preferences.Set(MoversMetricKey, value);
        UpdateMovers();
    }

    [RelayCommand]
    private void SetMoversMetric(string metric) => MoversMetric = metric == "pick" ? MetaMetric.PickRate : MetaMetric.WinRate;

    [ObservableProperty] private IReadOnlyList<MetaMoverRow> _risers = [];
    [ObservableProperty] private IReadOnlyList<MetaMoverRow> _fallers = [];
    [ObservableProperty] private string _moversTitle = L.T("MOVERS THIS PATCH");
    [ObservableProperty] private string _moversCaption = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMovers))]
    private string _moversEmptyText = "";

    public bool HasMovers => MoversEmptyText.Length == 0;
    public bool HasRisers => Risers.Count > 0;
    public bool HasFallers => Fallers.Count > 0;

    partial void OnRisersChanged(IReadOnlyList<MetaMoverRow> value) => OnPropertyChanged(nameof(HasRisers));
    partial void OnFallersChanged(IReadOnlyList<MetaMoverRow> value) => OnPropertyChanged(nameof(HasFallers));

    private void RestoreMovers()
    {
        _showMovers = _shell.Preferences.Get(MoversOpenKey, true);
        _moversMetric = _shell.Preferences.Get(MoversMetricKey, MetaMetric.WinRate);
    }

    private async Task LoadMoversAsync()
    {
        if (!_shell.Meta.IsConfigured) return;
        try
        {
            _history = await _shell.Meta.GetHistoryAsync(false, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Meta history for the movers failed");
        }
        UpdateMovers();
    }

    private void UpdateMovers()
    {
        var role = PositionInfo.All.FirstOrDefault(p => p.DisplayName() == SelectedRole);
        var anyRole = SelectedRole == AnyRole;
        var main = MetaIndex.Latest(_history);
        var metric = MoversMetric;
        var list = MetaMovers.For(_history, s => metric == MetaMetric.PickRate ? s.PickRate : s.WinRate,
            champion => anyRole ? main?.MainRole(champion) : role, MoverMinGames);
        var game = _shell.Game;
        MetaMoverRow Row(MetaMover m)
        {
            var info = game.Champion(m.Champion);
            return new MetaMoverRow(m, info, info is null ? "" : AssetUrls.ChampionSquare(game.Version, info.ImageFile), metric);
        }
        Risers = list.Risers.Select(Row).ToList();
        Fallers = list.Fallers.Select(Row).ToList();
        MoversTitle = list.Patch is { } patch ? L.F("MOVERS IN PATCH {0}", patch) : L.T("MOVERS THIS PATCH");
        MoversCaption = list.Since is { } since
            ? L.F("Since {0}, {1}, champions with {2:N0}+ games. Emerald+ ranked, from OP.GG.", L.MonthDay(since),
                anyRole ? L.T("each in its main role") : L.F("in {0}", role.DisplayName()), MoverMinGames)
            : "";
        MoversEmptyText = !_shell.Meta.IsConfigured ? L.T("This copy of Roster Control has no address for the nightly OP.GG stats.")
            : _history.Days.Count == 0 ? L.T("OP.GG's stats haven't been downloaded (check your internet connection)")
            : Risers.Count + Fallers.Count == 0 && list.Since == _history.Days[^1].Day ? L.T("The patch is one day old: movers show from its second day.")
            : Risers.Count + Fallers.Count == 0 ? L.T("No champion has moved yet this patch.")
            : "";
    }

    /// <summary>Opens the champion's Meta tab on the same role and rate.</summary>
    [RelayCommand]
    private void OpenMover(MetaMoverRow row)
    {
        _shell.Preferences.Set("meta.role." + row.ChampionId, row.Mover.Position);
        _shell.Preferences.Set("meta.metric", MoversMetric);
        _shell.OpenChampion(row.ChampionId, ChampionTab.Meta);
    }
}
