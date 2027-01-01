using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Data;
using RosterControl.UI.Controls;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

public enum ChampionTab
{
    Builds = 0,
    Matchups = 1,
    Notes = 2,
    Abilities = 3,
    /// <summary>OP.GG win rate over 30 days and lane matchups (1.9).</summary>
    Meta = 4,
}

/// <summary>Application services and navigation available to every page.</summary>
public interface IShell
{
    GameDataSnapshot Game { get; }
    RosterRepository Repository { get; }
    SaveCoordinator Saves { get; }
    IGameDataService GameData { get; }
    PreferencesStore Preferences { get; }
    /// <summary>Nightly OP.GG stats (Meta tab).</summary>
    IMetaStatsService Meta { get; }
    /// <summary>The build gallery: builds people published, to browse and copy.</summary>
    IBuildGallery Gallery { get; }

    /// <summary>Opens links, files and folders with the system's apps.</summary>
    ISystemLauncher Launcher { get; }

    /// <summary>
    /// The newest day of OP.GG stats, indexed (Counter Picks, roster win rates, sorting by win rate); null until loaded,
    /// or when there are none. The stats are checked for a new day at most hourly.
    /// </summary>
    Task<MetaIndex?> GetMetaIndexAsync();

    /// <summary>The player's own games by champion (Settings → Riot account); null without an account.</summary>
    Core.Rules.PlayerStatsIndex? PlayerStats { get; }

    /// <param name="tab">Tab to show; null = the tab used last.</param>
    /// <param name="sequence">The list the champion was opened from, for previous/next navigation.</param>
    /// <param name="buildId">Build to select (e.g. one just added); null = the default build.</param>
    void OpenChampion(string championId, ChampionTab? tab = null, ChampionSequence? sequence = null, int? buildId = null);

    /// <summary>Previous/next within a sequence: replaces the current champion page.</summary>
    void ShowChampionInSequence(string championId, ChampionTab tab, ChampionSequence sequence);

    /// <param name="actionText">Optional button on the toast (e.g. "Undo"); Ctrl+Z runs the newest one.</param>
    void ShowToast(string message, ToastKind kind = ToastKind.Info, string? actionText = null, Func<Task>? action = null);

    /// <param name="cancelText">The other button (default "Cancel").</param>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger = true, string? cancelText = null);

    Task<bool> CopyTextAsync(string text);

    /// <summary>Shares <paramref name="content"/> (JSON of a <see cref="Core.Rules.ShareCode"/> kind) with a code: opens the code dialog.</summary>
    Task ShareByCodeAsync(string kind, string what, Func<Task<string>> content);

    /// <summary>Opens the dialog for entering a share code.</summary>
    Task EnterShareCodeAsync(string? code = null);

    /// <summary>Makes another roster (Solo/Duo, Flex…) the one shown and used everywhere.</summary>
    Task SwitchRosterAsync(int rosterId);

    /// <summary>Builds affected by patch changes (banner on Rosters, Patch review page).</summary>
    PatchReviewState Review { get; }

    /// <summary>Re-scans builds for patch changes (after edits, a new patch or marking builds reviewed).</summary>
    Task RefreshPatchReviewAsync();

    void OpenPatchReview();

    /// <summary>Opens Patch review scrolled to the champion's changes (a champion page's patch pill).</summary>
    void OpenPatchReviewAt(string championId);

    /// <summary>"Find alternatives" on Patch review: the Meta table for the role, best win rate first.</summary>
    Task OpenBestInRoleAsync(Position role);

    /// <summary>Opens the side-by-side comparison (either side may be empty and picked there).</summary>
    void OpenCompare(string? leftChampionId, string? rightChampionId);

    /// <summary>Opens the Lane matchup page: your champion (optional) against a lane opponent.</summary>
    void OpenMatchup(string? mineId, string? theirsId);

    /// <summary>Opens the Counter plan on one enemy in a role.</summary>
    void OpenCounterPlan(Position role, string enemyId);

    /// <summary>The always-on-top quick-look window's content.</summary>
    QuickLookViewModel QuickLook { get; }

    /// <summary>Settings → Display: no animations.</summary>
    bool ReduceMotion { get; }

    /// <summary>A roll on the Random pick page: the randomizer stream overlays show it (spinning, then the pick).</summary>
    void ShowRollOnOverlays(RandomRoll roll);

    /// <summary>Shows the quick-look window, with <paramref name="championId"/> (default build for <paramref name="role"/>) or the search box.</summary>
    void OpenQuickLook(string? championId = null, Position? role = null, int? buildId = null);

    /// <summary>Brings the main window to the front (e.g. "Open in app" from the quick-look window).</summary>
    void BringToFront();

    /// <summary>
    /// Saves a file: a save dialog on desktop, the share sheet (with Save to Files) on iOS. <paramref name="write"/>
    /// writes it to the path it's given; its exceptions are the caller's to report.
    /// </summary>
    /// <returns>Where it went, or null when cancelled.</returns>
    Task<SavedFile?> SaveFileAsync(string title, string suggestedName, string extension, string typeName, Func<string, Task> write, string? startFolder = null);

    /// <returns>A path the app can read (a copy on phones), or null when cancelled.</returns>
    Task<string?> PickOpenFileAsync(string title, string extension, string typeName, string? startFolder = null);

    /// <summary>
    /// Reads a build share code from the clipboard and saves it. When it's for a different champion than
    /// <paramref name="targetChampionId"/>, asks first. Returns the saved build, or null (with a toast saying why).
    /// </summary>
    Task<Build?> ImportSharedBuildAsync(string? targetChampionId);
    Task NavigateAsync(Section section, bool pushHistory = false);
    /// <summary>Opens the Tier lists page on one list (from a champion's tier pill; Back returns).</summary>
    Task OpenTierListAsync(int listId);
    /// <summary>Roster/builds/matchups changed: pages refresh their derived data when next shown.</summary>
    void MarkDirty();
}

/// <summary>Implemented by pages that refresh when navigated to.</summary>
public interface IPage
{
    string Title { get; }
    Task OnNavigatedToAsync();
}

/// <summary>Pages showing the player's own games: told when <see cref="IShell.PlayerStats"/> changes while they're shown.</summary>
public interface IPlayerStatsPage
{
    void OnPlayerStatsChanged();
}

/// <summary>Pages that react to keyboard shortcuts. <c>typing</c> is true while a text box has focus.</summary>
public interface IKeyboardPage
{
    bool HandleKey(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers, bool typing);
}

/// <summary>An ordered list of champions (a roster group, a filtered grid…) for previous/next on the champion page.</summary>
/// <param name="Role">The group's role, if any: the champion page opens that role's default build.</param>
public sealed record ChampionSequence(IReadOnlyList<string> ChampionIds, string Label, Position? Role = null);

/// <summary>Small helpers for remembering UI state in preferences.</summary>
public static class UiState
{
    public static T Load<T>(PreferencesStore prefs, string key, T fallback) => prefs.Get(key, fallback);
    public static void Save<T>(PreferencesStore prefs, string key, T value) => prefs.Set(key, value);
}

public sealed record ChampionDragData(ChampionInfo Champion, string ImageUrl, object? Origin) : IDragPayload
{
    public string Label => Champion.Name;
}

public sealed record ItemDragData(string ItemId, ItemInfo? Item, string ImageUrl, object? Origin) : IDragPayload
{
    public string Label => Item?.Name ?? L.F("Item {0}", ItemId);
}

/// <summary>
/// Colours that depend on data (priorities, roles, matchup kinds). Static colours live in Styles/Tokens.axaml. The values
/// below are the dark theme's; <see cref="Hex"/> gives the theme's own: <see cref="Gold"/> and <see cref="GoldLight"/>
/// follow the accent, and on the light theme every colour too faint to read there is darkened (same hue). Brushes
/// handed out on the UI thread change with the theme and accent; ones asked for elsewhere keep the colours of the moment.
/// <see cref="Fixed"/> is for places that stay dark whatever the theme (the rune page, share images, stream overlays).
/// </summary>
public static class Palette
{
    private static readonly Dictionary<string, SolidColorBrush> Live = [];
    private static readonly Dictionary<string, IBrush> Frozen = [];
    private static readonly Dictionary<string, IBrush> FixedCache = [];
    private static volatile bool _light;
    private static AppTheme.Palette _accent = AppTheme.Derive(Color.Parse(AppTheme.DefaultAccent), dark: true);

    /// <summary>The theme's brush for a colour (#RRGGBB or #AARRGGBB, given in its dark-theme value).</summary>
    public static IBrush Hex(string hex)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            if (!Live.TryGetValue(hex, out var live)) Live[hex] = live = new SolidColorBrush(Themed(hex));
            return live;
        }
        lock (Frozen)
        {
            var key = $"{(_light ? 'L' : 'D')}{_accent.Gold}{hex}";
            if (!Frozen.TryGetValue(key, out var b)) Frozen[key] = b = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Themed(hex));
            return b;
        }
    }

    public static IBrush Soft(string hex, byte alpha = 0x26) => Hex(WithAlpha(hex, alpha));

    /// <summary>A brush that never changes with the theme, for surfaces that are dark in both.</summary>
    public static IBrush Fixed(string hex)
    {
        lock (FixedCache)
        {
            if (!FixedCache.TryGetValue(hex, out var b)) FixedCache[hex] = b = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse(hex));
            return b;
        }
    }

    public static IBrush FixedSoft(string hex, byte alpha = 0x26) => Fixed(WithAlpha(hex, alpha));

    /// <summary>The theme's value of a colour given in its dark-theme value.</summary>
    public static Color Themed(string hex)
    {
        var c = Color.Parse(hex);
        var rgb = Color.FromRgb(c.R, c.G, c.B);
        var themed = rgb == GoldColor ? _accent.Gold
            : rgb == GoldLightColor ? _accent.Light
            : _light ? AppTheme.ForLightBackground(rgb) : rgb;
        return Color.FromArgb(c.A, themed.R, themed.G, themed.B);
    }

    /// <summary>Called on the UI thread when the theme or the accent changes: every live brush takes the new colours.</summary>
    public static void Restyle(bool light)
    {
        _light = light;
        _accent = AppTheme.Derive(AppTheme.Accent, dark: !light);
        foreach (var (hex, brush) in Live) brush.Color = Themed(hex);
    }

    private static string WithAlpha(string hex, byte alpha)
    {
        var c = Color.Parse(hex);
        return $"#{alpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private static readonly Color GoldColor = Color.Parse(Gold);
    private static readonly Color GoldLightColor = Color.Parse(GoldLight);

    public const string Gold = "#C8AA6E";
    public const string GoldLight = "#F0E6D2";
    public const string Teal = "#0AC8B9";
    public const string Good = "#4CD98A";
    public const string Bad = "#EE5A6F";
    public const string Muted = "#7D7A70";

    public static string PriorityHex(ChampionPriority p) => p switch
    {
        ChampionPriority.Main => "#E8C26A",
        ChampionPriority.Secondary => "#0AC8B9",
        ChampionPriority.Pocket => "#B98CFF",
        _ => "#8C99AD",
    };

    public static string RoleHex(Position? role) => role switch
    {
        Position.Top => "#E0815A",
        Position.Jungle => "#6FCB74",
        Position.Middle => "#6FA8F5",
        Position.Bottom => "#E5C35C",
        Position.Support => "#5FD3C9",
        _ => Gold,
    };

    public static readonly IReadOnlyList<string> GroupColors =
        ["#E0815A", "#6FCB74", "#6FA8F5", "#E5C35C", "#5FD3C9", "#B98CFF", "#EE5A6F", "#C8AA6E", "#8C99AD"];
}

/// <summary>A champion portrait in a grid (pool, library, pickers).</summary>
public sealed partial class ChampionTileViewModel : ObservableObject
{
    public ChampionTileViewModel(ChampionInfo champion, string version, bool isNew = false)
    {
        Champion = champion;
        IsNew = isNew;
        IconUrl = AssetUrls.ChampionSquare(version, champion.ImageFile);
        DragData = new ChampionDragData(champion, IconUrl, null);
    }

    public ChampionInfo Champion { get; }
    /// <summary>Released in the current patch.</summary>
    public bool IsNew { get; }
    public string Name => Champion.Name;
    public string Id => Champion.Id;
    public string IconUrl { get; }
    public ChampionDragData DragData { get; }
    public string Tooltip => Champion.Name + " — " + Champion.Title + (Champion.Tags.Count > 0 ? "\n" + string.Join(" · ", Champion.Tags.Select(L.T)) : "")
                             + (Champion.Positions.Count > 0 ? "\n" + string.Join(", ", Champion.Positions.Select(p => p.DisplayName())) : "");

    /// <summary>Number of roster groups containing the champion.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInRoster))]
    private int _groupCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBuilds))]
    private int _buildCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatchups))]
    private int _matchupCount;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>The OP.GG number the list is sorted by (e.g. "52.4% · Middle"); empty for other sorts.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMetaText))]
    private string _metaText = "";

    public bool HasMetaText => MetaText.Length > 0;

    public bool IsInRoster => GroupCount > 0;
    public bool HasBuilds => BuildCount > 0;
    public bool HasMatchups => MatchupCount > 0;
}

public sealed partial class FilterOption : ObservableObject
{
    public FilterOption(string label, object? value, string? iconUrl = null, string? iconKind = null)
    {
        _label = label;
        Value = value;
        IconUrl = iconUrl;
        IconKind = iconKind;
    }

    private readonly string _label;

    /// <summary>Translated when shown (option lists made in English, e.g. stat names, are translated here).</summary>
    public string Label => L.T(_label);
    public object? Value { get; }

    /// <summary>A role: selected, its chip takes the role's colour (<see cref="Tint"/>, <see cref="TintSoft"/>).</summary>
    public bool IsRole => Value is Position;
    public IBrush? Tint => Value is Position p ? Palette.Hex(Palette.RoleHex(p)) : null;
    public IBrush? TintSoft => Value is Position p ? Palette.Soft(Palette.RoleHex(p), 0x30) : null;
    public string? IconUrl { get; }
    public string? IconKind { get; }
    public bool HasIconUrl => IconUrl is not null;
    public bool HasIconKind => IconKind is not null;
    /// <summary>No icon: the label is shown.</summary>
    public bool IsTextOnly => IconUrl is null && IconKind is null;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Searchable, filterable champion grid used by the pool, the library and the pickers.</summary>
public sealed partial class ChampionBrowserViewModel : ObservableObject
{
    private readonly IReadOnlyList<ChampionTileViewModel> _all;
    private PreferencesStore? _prefs;
    private string? _stateKey;
    private bool _restoring;

    public ChampionBrowserViewModel(GameDataSnapshot game, IReadOnlyList<ChampionTileViewModel>? tiles = null)
    {
        _all = tiles ?? game.Champions.Select(c => new ChampionTileViewModel(c, game.Version, game.NewChampionIds.Contains(c.Id))).ToList();
        PositionsAvailable = game.PositionsAvailable;
        RoleOptions = new ObservableCollection<FilterOption>(
            new[] { new FilterOption(L.T("All roles"), null, iconKind: "layout-grid") { IsSelected = true } }
                .Concat(PositionInfo.All.Select(p => new FilterOption(p.DisplayName(), p, AssetUrls.PositionIcon(p)))));
        ClassOptions = [L.N("All classes"), L.N("Assassin"), L.N("Fighter"), L.N("Mage"), L.N("Marksman"), L.N("Support"), L.N("Tank")];
        _selectedClass = ClassOptions[0];
        _sort = SortOptions[0];
        Refilter();
    }

    public IReadOnlyList<ChampionTileViewModel> All => _all;
    public ObservableCollection<FilterOption> RoleOptions { get; }
    public IReadOnlyList<string> ClassOptions { get; }
    public bool PositionsAvailable { get; }

    /// <summary>Additional filter supplied by the page (e.g. "only champions in my roster").</summary>
    public Func<ChampionTileViewModel, bool>? ExtraFilter { get; set; }

    /// <summary>Reports whether the page's own filters are active, and resets them (for "Clear filters").</summary>
    public Func<bool>? ExtraFiltersActive { get; set; }
    public Action? ResetExtraFilters { get; set; }

    /// <summary>The page's own filters in use, as chips (phones; see <see cref="FilterChips"/>).</summary>
    public Func<IEnumerable<FilterChip>>? ExtraChips { get; set; }

    /// <summary>The filters in use (not the search), as chips that remove them (phones, where the filters are in a sheet).</summary>
    [ObservableProperty]
    private IReadOnlyList<FilterChip> _filterChips = [];

    private List<FilterChip> BuildFilterChips()
    {
        var chips = new List<FilterChip>();
        if (Role is not null && RoleOptions.FirstOrDefault(o => o.IsSelected) is { } role) chips.Add(new FilterChip(role.Label, () => Role = null));
        if (SelectedClass != ClassOptions[0]) chips.Add(new FilterChip(L.T(SelectedClass), () => SelectedClass = ClassOptions[0]));
        if (ExtraChips is not null) chips.AddRange(ExtraChips());
        return chips;
    }


    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private string _selectedClass;

    [ObservableProperty]
    private Position? _role;

    /// <summary>
    /// A–Z, Newest (by Riot's champion key, which follows release order), Class, or OP.GG's win, pick or ban rate (in the
    /// role filter's role, else each champion's main role; champions without numbers last).
    /// </summary>
    public IReadOnlyList<string> SortOptions { get; } = ["A–Z", L.N("Newest"), L.N("Class"), WinRateSort, PickRateSort, BanRateSort];

    // Sort keys, shown translated (ComboBox.tr): L.N("Win rate"), L.N("Pick rate"), L.N("Ban rate")
    public const string WinRateSort = "Win rate";
    public const string PickRateSort = "Pick rate";
    public const string BanRateSort = "Ban rate";

    /// <summary>OP.GG's numbers for the win/pick/ban rate sorts (set by the page once loaded).</summary>
    public MetaIndex? Meta
    {
        get => _meta;
        set
        {
            if (ReferenceEquals(_meta, value)) return;
            _meta = value;
            Refilter();
        }
    }

    private MetaIndex? _meta;

    public bool IsMetaSort => Sort is WinRateSort or PickRateSort or BanRateSort;

    /// <summary>The number a meta sort orders by, and the tile's label for it.</summary>
    private (double? Value, string Text) MetaValue(ChampionTileViewModel t)
    {
        if (_meta is null || _meta.RoleFor(t.Id, Role) is not { } role || _meta.Stat(t.Id, role) is not { Estimated: false } s) return (null, "");
        var value = Sort switch { WinRateSort => s.WinRate, PickRateSort => s.PickRate, _ => s.BanRate };
        return value is { } v ? (v, MetaFormat.Percent(v) + (Role is null ? " · " + role.DisplayName() : "")) : (null, "");
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortLabel))]
    private string _sort;

    public string SortLabel => Sort;

    partial void OnSortChanged(string value) => Changed();

    [RelayCommand]
    private void SetSort(string sort)
    {
        if (SortOptions.Contains(sort)) Sort = sort;
    }

    [ObservableProperty]
    private IReadOnlyList<ChampionTileViewModel> _tiles = [];

    public string CountText => Tiles.Count == _all.Count ? $"{_all.Count}" : $"{Tiles.Count} / {_all.Count}";
    public bool IsEmpty => Tiles.Count == 0;
    public bool HasActiveFilters => Search.Length > 0 || Role is not null || SelectedClass != ClassOptions[0] || (ExtraFiltersActive?.Invoke() ?? false);
    public ChampionTileViewModel? FirstTile => Tiles.Count > 0 ? Tiles[0] : null;

    partial void OnSearchChanged(string value) => Changed();
    partial void OnSelectedClassChanged(string value) => Changed();
    partial void OnRoleChanged(Position? value)
    {
        foreach (var o in RoleOptions) o.IsSelected = Equals(o.Value as Position?, value);
        Changed();
    }

    partial void OnTilesChanged(IReadOnlyList<ChampionTileViewModel> value)
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(FirstTile));
        FilterChips = BuildFilterChips();
    }

    private void Changed()
    {
        Refilter();
        if (_restoring || _prefs is null || _stateKey is null) return;
        _prefs.Set(_stateKey, new BrowserState(Search, Role, SelectedClass, Sort));
    }

    private sealed record BrowserState(string Search, Position? Role, string Class, string? Sort = null);

    /// <summary>Restores the last search and filters, and keeps them saved under <paramref name="key"/>.</summary>
    public void Remember(PreferencesStore prefs, string key)
    {
        _prefs = prefs;
        _stateKey = key;
        if (prefs.Get<BrowserState?>(key, null) is not { } state) return;
        _restoring = true;
        Search = state.Search ?? "";
        Role = state.Role;
        SelectedClass = ClassOptions.Contains(state.Class) ? state.Class : ClassOptions[0];
        Sort = state.Sort is { } sort && SortOptions.Contains(sort) ? sort : SortOptions[0];
        _restoring = false;
        Refilter();
    }

    [RelayCommand]
    private void SelectRole(FilterOption option) => Role = option.Value as Position?;

    [RelayCommand]
    private void ClearSearch() => Search = "";

    [RelayCommand]
    private void ClearFilters()
    {
        _restoring = true;
        Search = "";
        Role = null;
        SelectedClass = ClassOptions[0];
        ResetExtraFilters?.Invoke();
        _restoring = false;
        Changed();
    }

    public ChampionTileViewModel? Find(string championId) => _all.FirstOrDefault(t => string.Equals(t.Id, championId, StringComparison.OrdinalIgnoreCase));

    public ChampionSequence Sequence(string label) => new(Tiles.Select(t => t.Id).ToList(), label);

    public void Refilter()
    {
        var cls = SelectedClass == ClassOptions[0] ? null : SelectedClass;
        // Best matches first when searching: names starting with the query, then the rest alphabetically.
        var query = ChampionInfo.Normalize(Search);
        var matches = _all.Where(t =>
            t.Champion.Matches(Search)
            && (Role is null || t.Champion.Positions.Contains(Role.Value))
            && (cls is null || t.Champion.Tags.Contains(cls))
            && (ExtraFilter?.Invoke(t) ?? true));
        var meta = IsMetaSort ? _all.ToDictionary(t => t, MetaValue) : null;
        foreach (var t in _all) t.MetaText = meta?[t].Text ?? "";
        IEnumerable<ChampionTileViewModel> sorted = Sort switch
        {
            _ when meta is not null => matches.OrderBy(t => meta[t].Value is null).ThenByDescending(t => meta[t].Value).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase),
            "Newest" => matches.OrderByDescending(t => t.Champion.Key),
            "Class" => matches.OrderBy(t => t.Champion.Tags.FirstOrDefault() ?? "~").ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase),
            _ => matches.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase),
        };
        // OrderBy is stable: names starting with the search come first, each part keeping the chosen order.
        var tiles = sorted.OrderBy(t => query.Length > 0 && !ChampionInfo.Normalize(t.Name).StartsWith(query, StringComparison.Ordinal)).ToList();
        // Kept when nothing moved (each page visit refilters): a new list regenerates every tile, which is slow on phones.
        if (!tiles.SequenceEqual(Tiles)) Tiles = tiles;
        else
        {
            OnPropertyChanged(nameof(HasActiveFilters));
            FilterChips = BuildFilterChips();
        }
    }
}

/// <summary>An in-window confirmation dialog.</summary>
public sealed partial class ConfirmDialogViewModel : ObservableObject
{
    private readonly TaskCompletionSource<bool> _result = new();

    public ConfirmDialogViewModel(string title, string message, string confirmText, bool danger, string? cancelText = null, string? altText = null)
    {
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        IsDanger = danger;
        CancelText = cancelText ?? L.T("Cancel");
        AltText = altText;
    }

    /// <summary>A third choice (MainWindowViewModel.ChooseAsync), shown when set.</summary>
    public string? AltText { get; }
    public bool HasAlt => AltText is not null;
    /// <summary>The third choice was picked (the result is then true).</summary>
    public bool PickedAlt { get; private set; }

    [RelayCommand]
    private void Alt()
    {
        PickedAlt = true;
        _result.TrySetResult(true);
    }

    public string Title { get; }
    public string CancelText { get; }
    public string Message { get; }
    public string ConfirmText { get; }
    public bool IsDanger { get; }
    public Task<bool> Result => _result.Task;

    [RelayCommand]
    private void Confirm() => _result.TrySetResult(true);

    [RelayCommand]
    private void Cancel() => _result.TrySetResult(false);
}

public enum DialogChoice { Cancel, Confirm, Alt }

public sealed partial class ToastViewModel : ObservableObject
{
    public ToastViewModel(string message, ToastKind kind, string? actionText = null, Func<Task>? action = null)
    {
        Message = message;
        Kind = kind;
        ActionText = actionText;
        Action = action;
    }

    public string Message { get; }
    public ToastKind Kind { get; }
    /// <summary>Optional action button (e.g. "Undo").</summary>
    public string? ActionText { get; }
    public Func<Task>? Action { get; }
    public bool HasAction => Action is not null;
    public string IconKind => Kind switch
    {
        ToastKind.Success => "circle-check",
        ToastKind.Warning => "triangle-alert",
        ToastKind.Error => "circle-x",
        _ => "info",
    };
    public IBrush Accent => Palette.Hex(Kind switch
    {
        ToastKind.Success => Palette.Good,
        ToastKind.Warning => "#E6B85C",
        ToastKind.Error => Palette.Bad,
        _ => Palette.Teal,
    });
}

/// <summary>Puts a build's items on the clipboard as a League client item set.</summary>
public static class ItemSetClipboard
{
    public static async Task CopyAsync(IShell shell, Build build, ChampionInfo champion)
    {
        if (build.Items.Blocks.All(b => b.Items.Count == 0))
        {
            shell.ShowToast(L.F("\"{0}\" has no items yet.", build.Name), ToastKind.Warning);
            return;
        }
        var json = Core.Rules.ItemSetExport.ToClientJson(build, champion, shell.Game, out var skipped);
        if (!await shell.CopyTextAsync(json))
        {
            shell.ShowToast(L.T("Couldn't access the clipboard."), ToastKind.Error);
            return;
        }
        var missing = skipped > 0 ? " " + L.P("{0} item is no longer in the game and left out.", "{0} items are no longer in the game and left out.", skipped) : "";
        shell.ShowToast(L.F("Item set \"{0}\" copied. In the League client, open Collection → Items, then import the item set from the clipboard.{1}", Core.Rules.ItemSetExport.Title(champion, build), missing),
            ToastKind.Success);
    }
}

/// <summary>
/// A filter in use, shown as a removable chip under the search field on phones (where the filters themselves are in a
/// sheet behind the Filters button).
/// </summary>
public sealed class FilterChip(string label, Action clear)
{
    public string Label { get; } = label;
    public IRelayCommand ClearCommand { get; } = new RelayCommand(clear);
}
