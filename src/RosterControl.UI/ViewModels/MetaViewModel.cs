using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// A role the champion has OP.GG numbers for, e.g. "Middle · 96%" (share of the champion's games), or "Jungle ·
/// estimate" for a role OP.GG publishes no stats for, worked out from its matchups.
/// </summary>
public sealed partial class MetaRoleOption(Position position, string label, int games, bool isEstimated, string tip) : ObservableObject
{
    public Position Position { get; } = position;
    public string Label { get; } = label;
    public int Games { get; } = games;
    public bool IsEstimated { get; } = isEstimated;
    public string Tip { get; } = tip;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A lane opponent with the champion's head-to-head win rate against them (click to chart it over the days).</summary>
public sealed partial class MetaCounterRow(string championId, string name, string portraitUrl, double winRate, int games) : ObservableObject
{
    public string ChampionId { get; } = championId;
    public string Name { get; } = name;
    public string PortraitUrl { get; } = portraitUrl;
    public double WinRate { get; } = winRate;
    public int Games { get; } = games;
    public string WinRateText => (WinRate * 100).ToString("0.0", L.Culture) + "%";
    public string GamesText => L.P("{0:N0} game", "{0:N0} games", Games);

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>What the Meta tab's chart shows.</summary>
public enum MetaMetric
{
    WinRate,
    PickRate,
    BanRate,
}

/// <summary>A choice of <see cref="MetaMetric"/> (a segment above the chart).</summary>
public sealed partial class MetaMetricOption(MetaMetric metric, string label, string tip) : ObservableObject
{
    public MetaMetric Metric { get; } = metric;
    public string Label { get; } = label;
    public string Tip { get; } = tip;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The champion page's Meta tab: OP.GG's Emerald+ ranked win, pick or ban rate over the last 30 days and the champion's win rate
/// against every lane opponent OP.GG has data for, per role. Picking an opponent charts that head-to-head win rate over
/// the days next to the overall one. Numbers come from the nightly stats
/// (<see cref="Core.Abstractions.IMetaStatsService"/>), cached on disk.
/// </summary>
public sealed partial class MetaViewModel(IShell shell, ChampionInfo champion) : ObservableObject
{
    private MetaHistory _history = MetaHistory.Empty;
    private bool _loaded;

    public bool IsConfigured => shell.Meta.IsConfigured;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowContent))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowContent), nameof(HasRoleChoice))]
    private IReadOnlyList<MetaRoleOption> _roles = [];

    public bool HasRoleChoice => Roles.Count > 1;
    public bool ShowContent => Roles.Count > 0;
    public bool ShowEmpty => IsConfigured && !IsLoading && Roles.Count == 0;

    public string EmptyText => _history.Days.Count == 0
        ? L.T("No stats yet. They're published every night at midnight Eastern; check your internet connection if this stays empty.")
        : L.F("OP.GG has no Emerald+ ranked numbers for {0} in any role.", champion.Name);

    [ObservableProperty]
    private MetaRoleOption? _selectedRole;

    partial void OnSelectedRoleChanged(MetaRoleOption? value)
    {
        foreach (var r in Roles) r.IsSelected = ReferenceEquals(r, value);
        if (value is not null) shell.Preferences.Set(RoleKey, value.Position);
        Update();
    }

    [RelayCommand]
    private void SelectRole(MetaRoleOption role) => SelectedRole = role;

    private string RoleKey => "meta.role." + champion.Id;
    private const string SortKey = "meta.sortByGames";
    private const string MetricKey = "meta.metric";

    /// <summary>Win, pick and ban rate; only win rate for an estimated role (OP.GG gives no rates there).</summary>
    public IReadOnlyList<MetaMetricOption> Metrics { get; } =
    [
        new(MetaMetric.WinRate, L.T("Win rate"), L.T("How often it wins")),
        new(MetaMetric.PickRate, L.T("Pick rate"), L.T("How often it's picked: the share of games it's in")),
        new(MetaMetric.BanRate, L.T("Ban rate"), L.T("How often it's banned: the share of games it's banned in")),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetricTitle), nameof(ChartReference), nameof(ChartMinSpan), nameof(IsWinRate))]
    private MetaMetric _metric = shell.Preferences.Get(MetricKey, MetaMetric.WinRate);

    public bool IsWinRate => Metric == MetaMetric.WinRate;

    /// <summary>Win rate only for an estimated role.</summary>
    public bool HasMetricChoice => !IsEstimatedRole;

    public string MetricTitle => Metric switch
    {
        MetaMetric.PickRate => L.T("PICK RATE"),
        MetaMetric.BanRate => L.T("BAN RATE"),
        _ => L.T("WIN RATE"),
    };

    /// <summary>50% is the line that matters for win rates; pick and ban rates have none.</summary>
    public double ChartReference => IsWinRate ? 0.5 : double.NaN;

    /// <summary>The value axis's span when the values barely move: 4 points for win rates, 1 for the smaller rates.</summary>
    public double ChartMinSpan => IsWinRate ? 0.04 : 0.01;

    partial void OnMetricChanged(MetaMetric value)
    {
        shell.Preferences.Set(MetricKey, value);
        if (value != MetaMetric.WinRate && SelectedOpponentId is not null)
        {
            SelectedOpponentId = null; // a matchup has only a win rate
            UpdateOpponent();
        }
        Update();
    }

    [RelayCommand]
    private void SelectMetric(MetaMetricOption option) => Metric = option.Metric;

    private static double? Value(MetaStat s, MetaMetric metric) => metric switch
    {
        MetaMetric.PickRate => s.PickRate,
        MetaMetric.BanRate => s.BanRate,
        _ => s.WinRate,
    };

    /// <summary>e.g. "27% of Brand's games are in roles OP.GG doesn't publish stats for…"; empty when roles cover ~all games.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCoverageText))]
    private string _coverageText = "";

    public bool HasCoverageText => CoverageText.Length > 0;

    /// <summary>Shown when an estimated role is selected: what the number is made of.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEstimatedRole), nameof(HasMetricChoice))]
    private string _estimateNote = "";

    public bool IsEstimatedRole => EstimateNote.Length > 0;

    /// <summary>Shown when the newest day is old: the nightly collection seems to have stopped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStale))]
    private string _staleText = "";

    public bool IsStale => StaleText.Length > 0;

    /// <summary>"Now" for the stale check (tests set it).</summary>
    internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>Deletes the saved stats and downloads them again (also when a day was collected again).</summary>
    [RelayCommand]
    private async Task RedownloadAsync()
    {
        try
        {
            await shell.Meta.ClearCacheAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            shell.ShowToast(L.T("The saved stats couldn't be deleted: ") + ex.Message, ToastKind.Error);
            return;
        }
        await LoadAsync(true);
        if (!HasError) shell.ShowToast(L.T("OP.GG stats downloaded again"), ToastKind.Success);
    }

    [ObservableProperty] private IReadOnlyList<DayPoint> _winRatePoints = [];
    [ObservableProperty] private string _winRateText = "";
    [ObservableProperty] private string _gamesText = "";
    [ObservableProperty] private string _changeText = "";
    [ObservableProperty] private bool _changeIsUp;
    [ObservableProperty] private bool _changeIsDown;
    [ObservableProperty] private bool _hasChange;
    [ObservableProperty] private string _chartCaption = "";
    [ObservableProperty] private string _sourceText = "";
    [ObservableProperty] private IReadOnlyList<MetaCounterRow> _strongAgainst = [];
    [ObservableProperty] private IReadOnlyList<MetaCounterRow> _weakAgainst = [];
    public bool HasStrong => StrongAgainst.Count > 0;
    public bool HasWeak => WeakAgainst.Count > 0;
    public string StrongTitle => L.F("STRONG AGAINST  {0}", StrongAgainst.Count);
    public string WeakTitle => L.F("COUNTERED BY  {0}", WeakAgainst.Count);

    partial void OnStrongAgainstChanged(IReadOnlyList<MetaCounterRow> value)
    {
        OnPropertyChanged(nameof(HasStrong));
        OnPropertyChanged(nameof(StrongTitle));
    }

    partial void OnWeakAgainstChanged(IReadOnlyList<MetaCounterRow> value)
    {
        OnPropertyChanged(nameof(HasWeak));
        OnPropertyChanged(nameof(WeakTitle));
    }

    // ── Every opponent: search, sort, and one charted over the days ───────────────────────────────

    private List<MetaCounterRow> _allMatchups = [];

    /// <summary>e.g. "52 opponents · 27 favourable", or why there are none.</summary>
    [ObservableProperty] private string _matchupSummary = "";

    [ObservableProperty]
    private string _matchupSearch = "";

    partial void OnMatchupSearchChanged(string value) => ApplyMatchups();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortByWinRate))]
    private bool _sortByGames = shell.Preferences.Get(SortKey, false);

    public bool SortByWinRate => !SortByGames;

    partial void OnSortByGamesChanged(bool value)
    {
        shell.Preferences.Set(SortKey, value);
        ApplyMatchups();
    }

    [RelayCommand]
    private void SortMatchups(string by) => SortByGames = by == "games";

    /// <summary>The opponent charted next to the overall win rate (kept when switching role if they're there too).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpponent))]
    private string? _selectedOpponentId;

    public bool HasOpponent => SelectedOpponentId is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChartComparePoints))]
    private IReadOnlyList<DayPoint> _opponentPoints = [];

    /// <summary>The opponent's line, on the win-rate chart only (a matchup has no pick or ban rate).</summary>
    public IReadOnlyList<DayPoint> ChartComparePoints => IsWinRate ? OpponentPoints : [];
    [ObservableProperty] private string _opponentLabel = "";
    [ObservableProperty] private string _opponentText = "";
    public string ChartLabel => L.F("{0} overall", champion.Name);

    [RelayCommand]
    private void SelectOpponent(MetaCounterRow row)
    {
        SelectedOpponentId = SelectedOpponentId == row.ChampionId ? null : row.ChampionId;
        if (SelectedOpponentId is not null) Metric = MetaMetric.WinRate; // a matchup is charted as a win rate
        UpdateOpponent();
    }

    [RelayCommand]
    private void ClearOpponent()
    {
        SelectedOpponentId = null;
        UpdateOpponent();
    }

    private void ApplyMatchups()
    {
        var query = ChampionInfo.Normalize(MatchupSearch);
        var rows = _allMatchups.Where(r => query.Length == 0 || ChampionInfo.Normalize(r.Name).Contains(query, StringComparison.Ordinal));
        StrongAgainst = (SortByGames ? rows.Where(r => r.WinRate >= 0.5).OrderByDescending(r => r.Games) : rows.Where(r => r.WinRate >= 0.5).OrderByDescending(r => r.WinRate)).ToList();
        WeakAgainst = (SortByGames ? rows.Where(r => r.WinRate < 0.5).OrderByDescending(r => r.Games) : rows.Where(r => r.WinRate < 0.5).OrderBy(r => r.WinRate)).ToList();
    }

    private void UpdateOpponent()
    {
        foreach (var r in _allMatchups) r.IsSelected = r.ChampionId == SelectedOpponentId;
        var points = new List<DayPoint>();
        if (SelectedOpponentId is { } id && SelectedRole is { } role)
        {
            foreach (var day in _history.Days)
            {
                if (day.Matchups.FirstOrDefault(m => IsMine(m.Champion) && m.Position == role.Position && string.Equals(m.Opponent, id, StringComparison.OrdinalIgnoreCase)) is { } m)
                    points.Add(new DayPoint(day.Day, m.WinRate, L.P("{0:N0} game against them", "{0:N0} games against them", m.Games)));
            }
        }
        var row = _allMatchups.FirstOrDefault(r => r.ChampionId == SelectedOpponentId);
        OpponentPoints = points;
        OpponentLabel = row is null ? "" : L.T("vs ") + row.Name;
        OpponentText = row is null ? "" : L.F("{0} against {1} · {2}", row.WinRateText, row.Name, row.GamesText);
    }

    public string Name => champion.Name;

    /// <summary>Loads once per champion page (the service itself caches per day).</summary>
    public Task EnsureLoadedAsync() => _loaded ? Task.CompletedTask : LoadAsync(false);

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(true);

    private async Task LoadAsync(bool force)
    {
        _loaded = true;
        if (!IsConfigured)
        {
            OnPropertyChanged(nameof(ShowEmpty));
            return;
        }
        IsLoading = true;
        try
        {
            _history = await shell.Meta.GetHistoryAsync(force, CancellationToken.None);
            Error = _history.Error;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Meta stats failed");
            Error = L.T("The stats couldn't be loaded.");
        }
        finally
        {
            IsLoading = false;
        }

        StaleText = MetaIndex.Latest(_history) is { } newest && newest.IsStale(Now())
            ? L.F("The newest stats are from {0}. They're normally collected every night, ", L.MonthDay(newest.Day.Day)) +
              L.T("so the nightly collection may have stopped: these numbers may be out of date.")
            : "";

        var latest = _history.Days.LastOrDefault(d => d.Stats.Any(IsMine));
        var mine = latest?.Stats.Where(IsMine).ToList() ?? [];
        var published = mine.Where(s => !s.Estimated).ToList();
        var total = published.Sum(s => s.Games);
        string Percent(double v) => v.ToString("0%", L.Culture);
        var roles = published.OrderByDescending(s => s.Games)
            .Select(s =>
            {
                var share = s.RoleRate ?? (double)s.Games / Math.Max(1, total);
                return new MetaRoleOption(s.Position, L.F("{0} · {1}", s.Position.DisplayName(), Percent(share)), s.Games, false,
                    L.F("{0} of {1}'s ranked games are played in {2}", Percent(share), champion.Name, s.Position.DisplayName()));
            })
            .Concat(mine.Where(s => s.Estimated).OrderByDescending(s => s.Games).Select(s => new MetaRoleOption(s.Position,
                L.F("{0} · estimate", s.Position.DisplayName()), s.Games, true,
                L.F("OP.GG publishes no stats for {0} in {1} (too few games); the win rate is worked out from the matchups it lists", champion.Name, s.Position.DisplayName()))))
            .ToList();
        var covered = published.Sum(s => s.RoleRate ?? 0);
        CoverageText = published.Count > 0 && published.All(s => s.RoleRate is not null) && covered < 0.95
            ? L.F("{0} of {1}'s games are in roles OP.GG doesn't publish stats for (too few games).", Percent(1 - covered), champion.Name) +
              (mine.Any(s => s.Estimated) ? L.T(" Roles marked estimate are worked out from their matchups.") : "")
            : "";
        var keep = SelectedRole?.Position ?? shell.Preferences.Get<Position?>(RoleKey, null);
        Roles = roles;
        OnPropertyChanged(nameof(EmptyText));
        SelectedRole = roles.FirstOrDefault(r => r.Position == keep) ?? roles.FirstOrDefault();
        Update();
    }

    private bool IsMine(MetaStat s) => IsMine(s.Champion);
    private bool IsMine(string id) => string.Equals(id, champion.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>The win rate's change is measured over at most this many days (the chart's span).</summary>
    public const int MaxChangeDays = 30;

    /// <summary>
    /// The win rate's change in points, to the hundredth like the chart (changes are often a few hundredths over a
    /// patch). Rounded before the sign is taken, so a change too small to show reads "No change" (never "−0.00").
    /// </summary>
    public static (string Text, int Sign) DescribeChange(double fromRate, double toRate, string since)
    {
        var delta = Math.Round((toRate - fromRate) * 100, 2);
        return delta == 0
            ? (L.F("No change since {0}", since), 0)
            : (L.F("{0}{1} pts since {2}", (delta > 0 ? "+" : "−"), Math.Abs(delta).ToString("0.0#", L.Culture), since), Math.Sign(delta));
    }

    private void Update()
    {
        if (SelectedRole is not { } role)
        {
            WinRatePoints = [];
            EstimateNote = "";
            _allMatchups = [];
            ApplyMatchups();
            UpdateOpponent();
            return;
        }
        // An estimated role has no pick or ban rate: win rate there.
        var metric = role.IsEstimated ? MetaMetric.WinRate : Metric;
        foreach (var m in Metrics) m.IsSelected = m.Metric == metric;
        var points = new List<DayPoint>();
        MetaDay? latest = null;
        MetaStat? current = null;
        foreach (var day in _history.Days)
        {
            if (day.Stats.FirstOrDefault(s => IsMine(s) && s.Position == role.Position) is not { } stat) continue;
            latest = day;
            current = stat;
            if (Value(stat, metric) is not { } value) continue;
            points.Add(new DayPoint(day.Day, value, L.P("{0:N0} game", "{0:N0} games", stat.Games) + (day.Patch is { } p ? L.F(" · patch {0}", p) : "")));
        }
        WinRatePoints = points;
        OnPropertyChanged(nameof(ChartComparePoints));
        var estimated = current?.Estimated == true;
        var shown = current is null ? null : Value(current, metric);
        WinRateText = shown is not { } v ? "—" : (estimated ? "≈" : "") + (v * 100).ToString(metric == MetaMetric.WinRate ? "0.0" : "0.0#", L.Culture) + "%";
        GamesText = current is null ? "" : (estimated ? L.P("{0:N0} game against listed opponents", "{0:N0} games against listed opponents", current.Games) : L.P("{0:N0} game", "{0:N0} games", current.Games));
        EstimateNote = estimated
            ? L.F("OP.GG publishes no stats for {0} in {1}: too few games. This is {2}'s record against the ", champion.Name, role.Position.DisplayName(), champion.Name) +
              L.F("{0} opponents OP.GG lists, so it's an estimate from fewer games.", role.Position.DisplayName())
            : "";

        HasChange = points.Count >= 2;
        if (HasChange)
        {
            // Since the earliest day there is, up to 30 days back: OP.GG's numbers cover the patch so far, so they barely
            // move from one day to the next.
            var start = points.First(p => p.Day >= points[^1].Day.AddDays(-(MaxChangeDays - 1)));
            (ChangeText, var sign) = DescribeChange(start.Value, points[^1].Value, L.MonthDay(start.Day));
            ChangeIsUp = sign > 0;
            ChangeIsDown = sign < 0;
        }
        ChartCaption = points.Count switch
        {
            0 => "",
            1 => L.T("One day so far. A point is added every night, up to the last 30 days."),
            _ => L.F("Last {0} days. OP.GG's numbers cover the patch so far, so they change slowly.", points[^1].Day.DayNumber - points[0].Day.DayNumber + 1),
        };
        SourceText = latest is null ? "" : string.Join(" · ", new[]
        {
            L.T("Emerald+ ranked"),
            latest.Patch is { } patch ? L.F("patch {0}", patch) : null,
            latest.UpdatedAt == default ? null : L.F("updated {0}", latest.UpdatedAt.ToLocalTime().ToString("g", L.Culture)),
        }.Where(s => s is not null));

        var matchups = latest?.Matchups.Where(m => IsMine(m.Champion) && m.Position == role.Position).ToList() ?? [];
        _allMatchups = matchups.Select(m =>
        {
            var info = shell.Game.Champion(m.Opponent);
            return new MetaCounterRow(info?.Id ?? m.Opponent, info?.Name ?? m.Opponent,
                info is null ? "" : AssetUrls.ChampionSquare(shell.Game.Version, info.ImageFile), m.WinRate, m.Games);
        }).ToList();
        var favourable = _allMatchups.Count(r => r.WinRate >= 0.5);
        MatchupSummary = _allMatchups.Count == 0
            ? L.T("OP.GG lists no lane matchups for this role.")
            : L.F("{0} opponents · {1} favourable · {2} unfavourable. {3} one to chart it.", _allMatchups.Count, favourable, _allMatchups.Count - favourable, Services.DeviceInfo.ClickCap);
        if (SelectedOpponentId is { } keep && _allMatchups.All(r => r.ChampionId != keep)) SelectedOpponentId = null;
        ApplyMatchups();
        UpdateOpponent();
    }

    /// <summary>OP.GG's own page for the champion in the selected role (credit and the full numbers).</summary>
    public string OpggUrl => $"https://op.gg/lol/champions/{champion.Id.ToLowerInvariant()}/build/{OpggPosition(SelectedRole?.Position)}";

    internal static string OpggPosition(Position? position) => position switch
    {
        Position.Top => "top",
        Position.Jungle => "jungle",
        Position.Middle => "mid",
        Position.Bottom => "adc",
        Position.Support => "support",
        _ => "",
    };

    [RelayCommand]
    private void OpenOpgg() => shell.Launcher.OpenUrl(OpggUrl);

    [RelayCommand]
    private void OpenCounter(MetaCounterRow row)
    {
        if (shell.Game.Champion(row.ChampionId) is not null) shell.OpenChampion(row.ChampionId, ChampionTab.Meta);
    }
}
