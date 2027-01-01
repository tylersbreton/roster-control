using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Data;
using RosterControl.UI.Services;
using RosterControl.Integrations;

namespace RosterControl.UI.ViewModels;

public enum Section
{
    Rosters,
    Champions,
    Counters,
    Settings,
    Champion,
    Compare,
    Review,
    // New sections go last: the section is saved by number.
    Items,
    Runes,
    Stats,
    Random,
    Draft,
    Games,
    Rank,
    Insights,
    Overlays,
    /// <summary>Insights → Roles: one role at a time (16 is free on main too).</summary>
    RoleInsights = 16,
    // 17 on main too, where 13–16 are kept free for the pages above.
    TierLists = 17,
    /// <summary>Insights → Matchups. 18 is taken here: main's next new page should be 20.</summary>
    MatchupInsights = 18,
    NextPatch = 19,
    /// <summary>A lane matchup at a glance: abilities, cooldowns and base stats.</summary>
    Matchup = 20,
    /// <summary>The build gallery: builds people published, every champion (1.18).</summary>
    Gallery = 21,
    /// <summary>My history → Discord integration: finished games posted to a channel (riot-match-history; main's Counter plan is 23).</summary>
    Discord = 22,
    /// <summary>The counter plan: when they play a champion in a role, the champions you answer with (1.21).</summary>
    CounterPlan = 23,
}

/// <summary>Application shell: loading, navigation, keyboard shortcuts, search palette, dialogs and toasts.</summary>
public sealed partial class MainWindowViewModel : ObservableObject, IShell
{
    private const string ChampionTabKey = "ui.championTab";
    private const string ScaleKey = "ui.scale";
    public static readonly IReadOnlyList<double> ScaleSteps = [0.8, 0.9, 1.0, 1.1, 1.25, 1.4, 1.5];

    private readonly IGameDataService _gameData;
    private readonly RosterRepository _repository;
    private readonly SaveCoordinator _saves;
    private readonly BackupService _backups;
    private readonly IShareCodeService _shares;
    private readonly IFeedbackService _feedbackService;
    private readonly PreferencesStore _preferences;
    private readonly IAppPaths _paths;
    private readonly ITipJar _tips;
    private readonly IHomeWidgets _homeWidgets;
    private readonly SyncEngine _syncEngine;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly Stack<(Section Section, object Page)> _history = new();
    private readonly List<string> _recentChampions = [];
    private GameDataSnapshot? _game;
    private Func<TopLevel?>? _topLevel;

    public MainWindowViewModel(IGameDataService gameData, RosterRepository repository, SaveCoordinator saves, BackupService backups,
        PreferencesStore preferences, IAppPaths paths, IAppUpdater updates, ISystemLauncher launcher, IFileSharer sharer, IMetaStatsService meta, IShareCodeService shares, IFeedbackService feedback, ITipJar tips, IHomeWidgets homeWidgets, ILeagueClient leagueClient, IRiotService riot, IErrorReportService errorReports, ILogger<MainWindowViewModel> logger,
        IPatchChangesService patchChanges, INextPatchService nextPatch, IBuildGallery gallery, SyncEngine syncEngine, IDiscordWebhook discord)
    {
        _syncEngine = syncEngine;
        _discord = discord;
        Gallery = gallery;
        _patchChanges = patchChanges;
        _nextPatch = nextPatch;
        _gameData = gameData;
        _errorReports = errorReports;
        _client = leagueClient;
        _shares = shares;
        _feedbackService = feedback;
        _tips = tips;
        _homeWidgets = homeWidgets;
        Meta = meta;
        _repository = repository;
        _saves = saves;
        _backups = backups;
        _preferences = preferences;
        _paths = paths;
        _updates = updates;
        Launcher = launcher;
        _sharer = sharer;
        _logger = logger;
        _saves.SavingChanged += (_, saving) => Dispatcher.UIThread.Post(() =>
        {
            IsSaving = saving;
            if (!saving) FlashSaved();
        });
        _repository.ActiveRosterId = preferences.Get<int?>(ActiveRosterKey, null);
        _repository.Written += (_, _) => Dispatcher.UIThread.Post(FlashSaved);
        // Both off by default (user's choice): animations on, and startup always opens Rosters.
        _reduceMotion = preferences.Get(ReduceMotionKey, false);
        _reopenLast = preferences.Get(ReopenLastKey, false);
        _quickLookHotkeyEnabled = preferences.Get(QuickLookHotkeyEnabledKey, true);
        _galleryPicksOn = preferences.Get(GalleryPicksOnKey, true);
        _quickLookHotkey = HotkeyText.TryParse(preferences.Get(QuickLookHotkeyKey, DefaultQuickLookHotkey), out var savedHotkey)
            ? HotkeyText.Format(savedHotkey)
            : DefaultQuickLookHotkey;
        // Read before startup navigation writes it: any earlier session saved the page it was on.
        _returningUser = preferences.Get<Section?>("ui.section", null) is not null;
        _updates.Changed += (_, _) => Dispatcher.UIThread.Post(OnUpdateStateChanged);
        _sidebarCollapsed = preferences.Get("ui.sidebarCollapsed", false);
        _portraitSidebar = preferences.Get("ui.portraitSidebar", false);
        _uiScale = Math.Clamp(preferences.Get(ScaleKey, 1.0), ScaleSteps[0], ScaleSteps[^1]);
        _recentChampions.AddRange(preferences.Get<List<string>>("ui.recentChampions", []).Take(6));
        LoadLanguage();
        LoadTheme();
        Palette = new CommandPaletteViewModel(this);
        Review = new PatchReviewState(OpenPatchReview);
        InitLeagueClient();
        InitRiot(riot);
        InitNotifications();
        InitOverlays();
        InitErrorReports();
        BuildTabs();
    }

    /// <summary>Raised when every page is rebuilt (patch update, import) so cached views can be dropped.</summary>
    public event EventHandler? PagesReset;

    // ── IShell ─────────────────────────────────────────────────────────────────────────────────────

    public GameDataSnapshot Game => _game ?? throw new InvalidOperationException("Game data not loaded.");
    public RosterRepository Repository => _repository;
    public SaveCoordinator Saves => _saves;
    public IGameDataService GameData => _gameData;
    public PreferencesStore Preferences => _preferences;
    public IMetaStatsService Meta { get; }
    public IBuildGallery Gallery { get; }
    public ISystemLauncher Launcher { get; }

    private MetaIndex? _metaIndex;

    public async Task<MetaIndex?> GetMetaIndexAsync()
    {
        if (!Meta.IsConfigured) return null;
        try
        {
            // The newest day only: the older ones are read when a page charts them.
            if (await Meta.GetNewestDayAsync(false, CancellationToken.None) is not { } newest) return _metaIndex;
            // Reuse the index while the newest day is the same one (the history is checked at most hourly).
            if (_metaIndex is null || _metaIndex.Day.Day != newest.Day || _metaIndex.Day.UpdatedAt != newest.UpdatedAt)
            {
                // Indexing 13,000 matchups: off the UI thread. Pages asking meanwhile build their own; the newest one stays.
                var index = await Task.Run(() => new MetaIndex(newest));
                if (_metaIndex is null || _metaIndex.Day.Day != newest.Day || _metaIndex.Day.UpdatedAt != newest.UpdatedAt) _metaIndex = index;
            }
            return _metaIndex;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Couldn't read the OP.GG stats");
            return _metaIndex;
        }
    }
    public CommandPaletteViewModel Palette { get; }
    public IReadOnlyList<string> RecentChampions => _recentChampions;

    public void MarkDirty()
    {
        // Pages refresh their derived data (counts, memberships) every time they are shown.
    }

    // ── State ──────────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    private bool _isLoading = true;

    [ObservableProperty]
    private string _loadingText = "Starting…";

    [ObservableProperty]
    private string? _loadError;

    [ObservableProperty]
    private object? _currentPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRostersSection), nameof(IsChampionsSection), nameof(IsItemsSection), nameof(IsRunesSection), nameof(IsStatsSection), nameof(IsRandomSection), nameof(IsCountersSection), nameof(IsDraftSection), nameof(IsGamesSection), nameof(IsRankSection), nameof(IsInsightsSection), nameof(IsRoleInsightsSection), nameof(IsMatchupInsightsSection), nameof(IsOverlaysSection), nameof(IsTierListsSection), nameof(IsNextPatchSection), nameof(IsMatchupSection), nameof(IsSettingsSection), nameof(IsGallerySection), nameof(IsDiscordSection), nameof(IsCounterPlanSection))]
    private Section _currentSection;

    [ObservableProperty]
    private bool _canGoBack;

    [ObservableProperty]
    private ConfirmDialogViewModel? _dialog;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SidebarWidth), nameof(ShowSidebarLabels), nameof(ShowSidebarHeadings), nameof(IsRail))]
    private bool _sidebarCollapsed;

    [ObservableProperty]
    private string _pageTitle = "";

    /// <summary>Interface zoom (separate from Windows display scaling).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScaleTransform), nameof(ScaleText))]
    private double _uiScale;

    public ITransform ScaleTransform => new ScaleTransform(UiScale, UiScale);
    public string ScaleText => $"{UiScale * 100:0}%";

    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    public bool HasError => LoadError is not null;
    /// <summary>Android's rail is Material's 80 dp plus the sidebar's padding; its drawer a little wider than the desktop's.</summary>
    public double SidebarWidth => IsRail ? 92 : ShowSidebarLabels ? (Services.DeviceInfo.IsAndroid ? 248 : 212) : 64;
    public bool IsRostersSection => CurrentSection == Section.Rosters;
    public bool IsChampionsSection => CurrentSection is Section.Champions;
    public bool IsItemsSection => CurrentSection == Section.Items;
    public bool IsRunesSection => CurrentSection == Section.Runes;
    public bool IsStatsSection => CurrentSection == Section.Stats;
    public bool IsRandomSection => CurrentSection == Section.Random;
    public bool IsCountersSection => CurrentSection == Section.Counters;
    public bool IsDraftSection => CurrentSection == Section.Draft;
    public bool IsGamesSection => CurrentSection == Section.Games;
    public bool IsRankSection => CurrentSection == Section.Rank;
    public bool IsInsightsSection => CurrentSection == Section.Insights;
    public bool IsRoleInsightsSection => CurrentSection == Section.RoleInsights;
    public bool IsMatchupInsightsSection => CurrentSection == Section.MatchupInsights;
    public bool IsOverlaysSection => CurrentSection == Section.Overlays;
    public bool IsDiscordSection => CurrentSection == Section.Discord;
    public bool IsTierListsSection => CurrentSection == Section.TierLists;
    public bool IsMatchupSection => CurrentSection == Section.Matchup;
    public bool IsCounterPlanSection => CurrentSection == Section.CounterPlan;
    public bool IsSettingsSection => CurrentSection == Section.Settings;
    public string PatchText => _game is null ? "" : L.F("Patch data {0}", _game.Version);

    partial void OnUiScaleChanged(double value) => _preferences.Set(ScaleKey, value);

    [RelayCommand]
    private void ZoomIn() => UiScale = ScaleSteps.FirstOrDefault(s => s > UiScale + 0.001, ScaleSteps[^1]);

    [RelayCommand]
    private void ZoomOut() => UiScale = ScaleSteps.LastOrDefault(s => s < UiScale - 0.001, ScaleSteps[0]);

    [RelayCommand]
    private void ResetZoom() => UiScale = 1.0;

    /// <summary>A newer patch published while the app is running (offered as an "Update" button, never forced mid-edit).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewPatch), nameof(NewPatchText))]
    private string? _newPatchVersion;

    public bool HasNewPatch => NewPatchVersion is not null;
    public string NewPatchText => NewPatchVersion is null ? "" : L.F("Patch {0} is out", NewPatchVersion);

    /// <summary>How often to look for a new patch while running (more often when the last load was offline).</summary>
    private static readonly TimeSpan PatchCheckInterval = TimeSpan.FromHours(2);
    private static readonly TimeSpan OfflinePatchCheckInterval = TimeSpan.FromMinutes(10);
    private DispatcherTimer? _patchTimer;

    private void StartPatchWatcher()
    {
        _patchTimer?.Stop();
        var offline = _gameData.Status?.Source == GameDataSource.Cache;
        _patchTimer = new DispatcherTimer(offline ? OfflinePatchCheckInterval : PatchCheckInterval, DispatcherPriority.Background, async (_, _) => await CheckForNewPatchAsync());
        _patchTimer.Start();
    }

    public async Task CheckForNewPatchAsync()
    {
        if (_game is null || IsLoading) return;
        var newer = await _gameData.CheckForNewPatchAsync(CancellationToken.None);
        Settings?.RefreshGameDataStatus();
        if (newer is null || newer == NewPatchVersion) return;
        _logger.LogInformation("New patch {Version} available", newer);
        NewPatchVersion = newer;
        ShowToast(L.F("Patch {0} is out — {1} “Update” in the title bar to load the new champions, items and runes.", newer, Services.DeviceInfo.Click), ToastKind.Info);
        Notify(NotificationKind.Patch, NewPatchText, L.T("Load the new patch's champions, items and runes. Your rosters and builds are kept."), toast: false);
    }

    [RelayCommand]
    private Task UpdatePatchAsync() => ReloadGameDataAsync(force: false);

    public RostersViewModel? Rosters { get; private set; }
    public LibraryViewModel? Library { get; private set; }
    /// <summary>
    /// Made on first use (the Items page, or opening an item from search): it reads and measures every shop item, which
    /// was a tenth of a second of each start, needed only once the page is opened.
    /// </summary>
    public ItemsViewModel? Items => _game is null ? null : _items ??= new ItemsViewModel(this);

    private ItemsViewModel? _items;
    public RunesViewModel? Runes { get; private set; }
    public ChampionStatsViewModel? Stats { get; private set; }
    public RandomPickViewModel? RandomPick { get; private set; }
    public CounterPicksViewModel? Counters { get; private set; }
    public DraftViewModel? Draft { get; private set; }
    public GamesViewModel? Games { get; private set; }
    public RankViewModel? Rank { get; private set; }
    public InsightsViewModel? Insights { get; private set; }
    public RoleInsightsViewModel? RoleInsights { get; private set; }
    public MatchupInsightsViewModel? MatchupInsights { get; private set; }
    public OverlaysViewModel? Overlays { get; private set; }
    public TierListsViewModel? TierLists { get; private set; }
    public MatchupViewModel? Matchup { get; private set; }
    public CounterPlanViewModel? CounterPlan { get; private set; }
    public SettingsViewModel? Settings { get; private set; }

    partial void OnLoadErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));
    partial void OnSidebarCollapsedChanged(bool value) => _preferences.Set("ui.sidebarCollapsed", value);

    public void AttachTopLevel(Func<TopLevel?> topLevel) => _topLevel = topLevel;

    // ── Saved indicator ────────────────────────────────────────────────────────────────────────────

    private DispatcherTimer? _savedTimer;

    /// <summary>"Saved ✓" shows briefly after each change reaches the database.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSaved))]
    private bool _isSavedVisible;

    public bool ShowSaved => IsSavedVisible && !IsSaving;

    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(ShowSaved));

    private void FlashSaved()
    {
        if (IsLoading) return;
        IsSavedVisible = true;
        _savedTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1.8), DispatcherPriority.Background, (_, _) =>
        {
            IsSavedVisible = false;
            _savedTimer?.Stop();
        });
        _savedTimer.Stop();
        _savedTimer.Start();
    }

    // ── Display options ────────────────────────────────────────────────────────────────────────────

    private const string ReduceMotionKey = "ui.reduceMotion";
    private const string ReopenLastKey = "ui.reopenLast";
    private const string LastChampionKey = "ui.lastChampion";
    private const string ActiveRosterKey = "roster.active";
    private const string LastSeenVersionKey = "app.lastSeenVersion";
    private readonly bool _returningUser;

    /// <summary>No transitions and no background glow (off by default).</summary>
    [ObservableProperty]
    private bool _reduceMotion;

    partial void OnReduceMotionChanged(bool value) => _preferences.Set(ReduceMotionKey, value);

    /// <summary>Reopen the last page (including the champion that was open) at startup; off = always start on Rosters.</summary>
    [ObservableProperty]
    private bool _reopenLast;

    partial void OnReopenLastChanged(bool value) => _preferences.Set(ReopenLastKey, value);

    private sealed record LastChampion(string Id, ChampionTab Tab);

    // ── Rosters, compare, files ────────────────────────────────────────────────────────────────────

    public async Task SwitchRosterAsync(int rosterId)
    {
        await _saves.FlushAsync();
        _repository.ActiveRosterId = rosterId;
        _preferences.Set(ActiveRosterKey, rosterId);
        MarkDirty();
        if (Rosters is { } rosters)
        {
            rosters.ClearSelection();
            await rosters.ReloadAsync();
        }
        if (CurrentSection != Section.Rosters) await NavigateAsync(Section.Rosters);
    }

    // ── Patch review ───────────────────────────────────────────────────────────────────────────────

    public PatchReviewState Review { get; }
    private int _reviewScan;

    public async Task RefreshPatchReviewAsync()
    {
        if (_game is null) return;
        var scan = ++_reviewScan;
        try
        {
            await _saves.FlushAsync();
            var entries = await PatchReviewState.ScanAsync(this, CancellationToken.None);
            if (scan != _reviewScan) return; // a newer scan started meanwhile
            Review.Patch = _game.Version;
            Review.Entries = entries;
            await RefreshPatchImpactAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Patch review scan failed");
        }
    }

    public void OpenPatchReview() => _ = OpenPatchReviewAsync();

    private async Task OpenPatchReviewAsync()
    {
        if (_game is null) return;
        await _saves.FlushAsync();
        if (CurrentPage is not null && CurrentSection != Section.Review) _history.Push((CurrentSection, CurrentPage));
        CanGoBack = _history.Count > 0;
        var page = new PatchReviewViewModel(this, TakePatchReviewFocus());
        CurrentSection = Section.Review;
        CurrentPage = page;
        PageTitle = page.Title;
        await page.OnNavigatedToAsync();
    }

    /// <summary>One of the main pages (a view model for the app's life, until the pages are made again), not one opened on top.</summary>
    public bool IsSectionPage(object page) =>
        page is not null && (ReferenceEquals(page, Rosters) || ReferenceEquals(page, Library) || ReferenceEquals(page, _items) ||
            ReferenceEquals(page, Runes) || ReferenceEquals(page, Stats) || ReferenceEquals(page, RandomPick) || ReferenceEquals(page, Counters) ||
            ReferenceEquals(page, Draft) || ReferenceEquals(page, Games) || ReferenceEquals(page, Rank) || ReferenceEquals(page, Insights) ||
            ReferenceEquals(page, RoleInsights) || ReferenceEquals(page, MatchupInsights) || ReferenceEquals(page, Overlays) || ReferenceEquals(page, DiscordPage) ||
            ReferenceEquals(page, TierLists) || ReferenceEquals(page, Settings));

    /// <summary>Pages opened on top of a section (not restored at startup, not remembered).</summary>
    private static bool IsTransient(Section section) => section is Section.Champion or Section.Compare or Section.Review;

    public void OpenCompare(string? leftChampionId, string? rightChampionId) => _ = OpenCompareAsync(leftChampionId, rightChampionId);

    private async Task OpenCompareAsync(string? left, string? right)
    {
        if (_game is null) return;
        await _saves.FlushAsync();
        if (CurrentPage is not null) _history.Push((CurrentSection, CurrentPage));
        CanGoBack = _history.Count > 0;
        var page = new CompareViewModel(this, left, right);
        CurrentSection = Section.Compare;
        CurrentPage = page;
        PageTitle = page.Title;
        await page.OnNavigatedToAsync();
    }

    // ── Startup ────────────────────────────────────────────────────────────────────────────────────

    public async Task InitializeAsync()
    {
        IsLoading = true;
        LoadError = null;
        try
        {
            LoadingText = L.T("Opening your rosters…");
            await _repository.InitializeAsync();
            if (_repository.DatabaseFromNewerVersion)
                ShowToast(L.T("This data was last used by a newer version of Roster Control. Update this copy (Settings → App updates) so nothing goes missing."), ToastKind.Warning);
            var progress = new Progress<string>(t => LoadingText = t);
            // Fast start: open with cached game data and check for a new patch in the background.
            var cached = await _gameData.LoadCachedAsync(progress, CancellationToken.None);
            _game = cached ?? await _gameData.LoadAsync(false, progress, CancellationToken.None);
            OnPropertyChanged(nameof(PatchText));
            CreatePages();
            IsLoading = false;
            await RestoreLastPageAsync();
            await OpenPendingFilesAsync();
            await OpenPendingCodeAsync();
            ShowWhatsNewAfterUpdate();
            AskAboutLeagueClientOnce();
            StartRiot();
            ApplyOverlayServer();
            OfferCrashReport();
            _ = Task.Run(() => _backups.RunAutomaticBackupAsync(_game.Version));
            _ = Task.Run(CleanExchangeFolder);
            foreach (var warning in _gameData.Status?.Warnings ?? []) ShowToast(warning, ToastKind.Warning);
            if (_game.NewChampionIds.Count > 0)
                ShowToast(L.F("New this patch: {0}", string.Join(", ", _game.NewChampionIds.Select(id => _game.Champion(id)?.Name ?? id))), ToastKind.Success);
            if (cached is not null) DispatcherTimer.RunOnce(() => _ = CheckForNewPatchAsync(), TimeSpan.FromSeconds(1.5));
            StartPatchWatcher();
            StartUpdateChecks();
            DispatcherTimer.RunOnce(() => _ = RefreshPatchReviewAsync(), TimeSpan.FromSeconds(3));
            StartNextPatchChecks();
            InitSync();
            // Updates to builds copied from the gallery: asked once per start (the cards show them), then every 6 hours.
            DispatcherTimer.RunOnce(() => _ = CheckGalleryCopiesAsync(force: true), TimeSpan.FromSeconds(5));
            RefreshYourFeedback();
            DispatcherTimer.RunOnce(() => _ = CheckFeedbackAsync(), TimeSpan.FromSeconds(8));
            // This week's gallery picks for your rosters, worked out once a week (from Monday).
            DispatcherTimer.RunOnce(() => _ = CheckGalleryPicksAsync(), TimeSpan.FromSeconds(11));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Startup failed");
            LoadError = ex is GameDataUnavailableException ? ex.Message : L.T("Something went wrong while starting: ") + ex.Message;
        }
    }

    [RelayCommand]
    private Task RetryAsync() => InitializeAsync();

    private async Task RestoreLastPageAsync()
    {
        var section = ReopenLast ? _preferences.Get("ui.section", Section.Rosters) : Section.Rosters;
        if (section == Section.Champion && _preferences.Get<LastChampion?>(LastChampionKey, null) is { } last && _game?.Champion(last.Id) is not null)
        {
            await NavigateAsync(Section.Rosters);
            await OpenChampionAsync(last.Id, last.Tab, null, replace: false);
            return;
        }
        await NavigateAsync(IsTransient(section) ? Section.Rosters : section);
    }

    private void CreatePages()
    {
        Rosters = new RostersViewModel(this);
        Rosters.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RostersViewModel.HasSelection)) OnPropertyChanged(nameof(ShowSelectionTools));
        };
        SyncSelectionInNavigation();
        Library = new LibraryViewModel(this);
        _items = null;
        Runes = new RunesViewModel(this);
        Stats = new ChampionStatsViewModel(this);
        RandomPick = new RandomPickViewModel(this);
        Counters = new CounterPicksViewModel(this);
        Draft = new DraftViewModel(this);
        Games = new GamesViewModel(this);
        Rank = new RankViewModel(this);
        Insights = new InsightsViewModel(this);
        RoleInsights = new RoleInsightsViewModel(this);
        MatchupInsights = new MatchupInsightsViewModel(this);
        Overlays = OverlaysSupported ? new OverlaysViewModel(this) : null;
        DiscordPage = new DiscordViewModel(this);
        TierLists = new TierListsViewModel(this);
        Matchup = new MatchupViewModel(this);
        CounterPlan = new CounterPlanViewModel(this);
        GalleryPage = new BuildGalleryViewModel(this);
        NextPatchPage = new NextPatchViewModel(this, _nextPatch, MarkNextPatchSeen);
        Settings = new SettingsViewModel(this, _paths, _backups);
        _history.Clear();
        CanGoBack = false;
        PagesReset?.Invoke(this, EventArgs.Empty);
        HookDraftToLeagueClient();
    }

    /// <summary>Re-downloads game data (Settings → Refresh, or a new patch) and rebuilds every page.</summary>
    public async Task ReloadGameDataAsync(bool force)
    {
        await _saves.FlushAsync();
        var section = IsTransient(CurrentSection) ? Section.Rosters : CurrentSection;
        IsLoading = true;
        try
        {
            var progress = new Progress<string>(t => LoadingText = t);
            // Every reload re-checks the patch list; force also re-downloads Community Dragon / Meraki documents.
            _game = await _gameData.LoadAsync(force, progress, CancellationToken.None);
            OnPropertyChanged(nameof(PatchText));
            NewPatchVersion = null;
            CreatePages();
            IsLoading = false;
            await NavigateAsync(section);
            StartPatchWatcher();
            ShowToast(L.F("Game data is up to date (patch {0})", _game.Version), ToastKind.Success);
            Review.HiddenThisSession = false;
            _ = RefreshPatchReviewAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh failed");
            IsLoading = false;
            ShowToast(ex is GameDataUnavailableException ? ex.Message : L.T("Refresh failed: ") + NetworkErrors.Describe(ex, "Data Dragon"), ToastKind.Error);
        }
    }

    /// <summary>After an import: rebuild pages from the database.</summary>
    public async Task ResetPagesAsync()
    {
        CreatePages();
        await NavigateAsync(Section.Settings);
    }

    // ── Navigation ─────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private Task Navigate(Section section) => NavigateAsync(section);

    public async Task NavigateAsync(Section section, bool pushHistory = false)
    {
        if (_game is null) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await _saves.FlushAsync();
        var saved = watch.ElapsedMilliseconds;
        object? page = section switch
        {
            Section.Rosters => Rosters,
            Section.Champions => Library,
            Section.Items => Items,
            Section.Runes => Runes,
            Section.Stats => Stats,
            Section.Random => RandomPick,
            Section.Counters => Counters,
            Section.Draft => Draft,
            Section.Games => Games,
            Section.Rank => Rank,
            Section.Insights => Insights,
            Section.RoleInsights => RoleInsights,
            Section.MatchupInsights => MatchupInsights,
            Section.Overlays => ShowOverlays ? Overlays : null,
            Section.Discord => ShowDiscord ? DiscordPage : null,
            Section.TierLists => TierLists,
            Section.Matchup => Matchup,
            Section.CounterPlan => CounterPlan,
            Section.Gallery => GalleryPage,
            Section.NextPatch => NextPatchPage,
            Section.Settings => Settings,
            _ => CurrentPage,
        };
        if (page is null) return;
        if (!pushHistory)
        {
            _history.Clear();
            CanGoBack = false;
        }
        CurrentSection = section;
        CurrentPage = page;
        PageTitle = (page as IPage)?.Title ?? "";
        if (!IsTransient(section)) _preferences.Set("ui.section", section);
        var shown = watch.ElapsedMilliseconds;
        if (page is IPage p) await p.OnNavigatedToAsync();
        var loaded = watch.ElapsedMilliseconds;
        LogSlowNavigation(section, watch, saved, shown, loaded);
        if (section == Section.Draft) await OfferLeagueClientDraftAsync();
    }

    /// <summary>
    /// Logs a page change that took over 250 ms to reach the screen: the time spent waiting for saves, switching the
    /// page, the page's own refresh, and until the next frame was drawn (layout and rendering).
    /// </summary>
    private void LogSlowNavigation(Section section, System.Diagnostics.Stopwatch watch, long saved, long shown, long loaded)
    {
        if (_topLevel?.Invoke() is not { } top) return;
        // A frame callback runs before that frame's layout and drawing: the one after it means the page is on screen.
        top.RequestAnimationFrame(_ =>
        {
            var frame = watch.ElapsedMilliseconds;
            // The frame's layout pass, run here to time it apart from drawing (it would run next anyway).
            top.UpdateLayout();
            var laidOut = watch.ElapsedMilliseconds;
            top.RequestAnimationFrame(_ =>
            {
                var drawn = watch.ElapsedMilliseconds;
                if (drawn > 250)
                    _logger.LogInformation("Slow page change to {Section}: {Total} ms (saves {Saves}, switch {Switch}, page refresh {Refresh}, until the next frame {Wait}, layout and drawing {Draw}, of it layout {Layout})",
                        section, drawn, saved, shown - saved, loaded - shown, frame - loaded, drawn - frame, laidOut - frame);
            });
        });
    }

    public void OpenMatchup(string? mineId, string? theirsId) => _ = OpenMatchupAsync(mineId, theirsId);

    /// <summary>Opens the Lane matchup page on a pair (your champion may be null).</summary>
    public async Task OpenMatchupAsync(string? mineId, string? theirsId)
    {
        if (Matchup is null || _game is null) return;
        if (CurrentPage is not null && !ReferenceEquals(CurrentPage, Matchup)) _history.Push((CurrentSection, CurrentPage));
        await Matchup.ShowAsync(mineId, theirsId);
        await NavigateAsync(Section.Matchup, pushHistory: true);
        CanGoBack = _history.Count > 0;
    }

    public void OpenCounterPlan(Position role, string enemyId) => _ = OpenCounterPlanAsync(role, enemyId);

    /// <summary>Opens the Counter plan on one enemy in a role (Back returns to where it was opened from).</summary>
    public async Task OpenCounterPlanAsync(Position role, string enemyId)
    {
        if (CounterPlan is null || _game is null) return;
        if (CurrentPage is not null && !ReferenceEquals(CurrentPage, CounterPlan)) _history.Push((CurrentSection, CurrentPage));
        await NavigateAsync(Section.CounterPlan, pushHistory: true);
        CanGoBack = _history.Count > 0;
        await CounterPlan.ShowAsync(role, enemyId);
    }

    public async Task OpenTierListAsync(int listId)
    {
        if (TierLists is null || _game is null) return;
        // Back returns to the page the pill was on (the champion).
        if (CurrentPage is not null && !ReferenceEquals(CurrentPage, TierLists)) _history.Push((CurrentSection, CurrentPage));
        await NavigateAsync(Section.TierLists, pushHistory: true);
        CanGoBack = _history.Count > 0;
        await TierLists.ShowListAsync(listId);
    }

    public void OpenChampion(string championId, ChampionTab? tab = null, ChampionSequence? sequence = null, int? buildId = null) =>
        _ = OpenChampionAsync(championId, tab, sequence, replace: false, buildId);

    /// <summary>Previous/next within a sequence: replaces the current champion page (Back still returns to the list).</summary>
    public void ShowChampionInSequence(string championId, ChampionTab tab, ChampionSequence sequence) =>
        _ = OpenChampionAsync(championId, tab, sequence, replace: true);

    private async Task OpenChampionAsync(string championId, ChampionTab? tab, ChampionSequence? sequence, bool replace, int? buildId = null)
    {
        if (_game?.Champion(championId) is not { } champion) return;
        await _saves.FlushAsync();
        if (!replace || CurrentSection != Section.Champion)
        {
            if (CurrentPage is not null) _history.Push((CurrentSection, CurrentPage));
        }
        CanGoBack = _history.Count > 0;
        var page = new ChampionDetailViewModel(this, champion, tab ?? _preferences.Get(ChampionTabKey, ChampionTab.Builds), sequence, buildId);
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ChampionDetailViewModel.SelectedTab)) return;
            _preferences.Set(ChampionTabKey, (ChampionTab)page.SelectedTab);
            if (ReferenceEquals(CurrentPage, page)) _preferences.Set(LastChampionKey, new LastChampion(page.Champion.Id, (ChampionTab)page.SelectedTab));
        };
        _preferences.Set("ui.section", Section.Champion);
        _preferences.Set(LastChampionKey, new LastChampion(champion.Id, (ChampionTab)page.SelectedTab));
        CurrentSection = Section.Champion;
        CurrentPage = page;
        PageTitle = champion.Name;
        _recentChampions.RemoveAll(id => string.Equals(id, champion.Id, StringComparison.OrdinalIgnoreCase));
        _recentChampions.Insert(0, champion.Id);
        if (_recentChampions.Count > 6) _recentChampions.RemoveRange(6, _recentChampions.Count - 6);
        _preferences.Set("ui.recentChampions", _recentChampions);
        await page.OnNavigatedToAsync();
    }

    /// <summary>Opens the Runes page with <paramref name="runeId"/> selected (from search).</summary>
    public async Task OpenRuneAsync(int runeId)
    {
        await NavigateAsync(Section.Runes);
        Runes?.Show(runeId);
    }

    /// <summary>Opens the Items page with <paramref name="itemId"/> selected (from search).</summary>
    public async Task OpenItemAsync(string itemId)
    {
        await NavigateAsync(Section.Items);
        Items?.Show(itemId);
    }

    [RelayCommand]
    private async Task GoBackAsync()
    {
        if (_history.Count == 0) return;
        await _saves.FlushAsync();
        var (section, page) = _history.Pop();
        CanGoBack = _history.Count > 0;
        CurrentSection = section;
        CurrentPage = page;
        PageTitle = (page as IPage)?.Title ?? "";
        if (page is IPage p) await p.OnNavigatedToAsync();
    }

    /// <summary>The sidebar button: on a portrait tablet it swaps the top tab bar for the sidebar; elsewhere it collapses it.</summary>
    [RelayCommand]
    private void ToggleSidebar()
    {
        if (IsPortraitTablet) PortraitSidebar = !PortraitSidebar;
        else SidebarCollapsed = !SidebarCollapsed;
    }

    [RelayCommand]
    private void OpenPalette()
    {
        if (!IsLoading) Palette.Open();
    }

    // ── Keyboard shortcuts ─────────────────────────────────────────────────────────────────────────

    /// <summary>Global shortcuts. <paramref name="typing"/> is true while a text box has focus.</summary>
    public bool HandleShortcut(Key key, KeyModifiers modifiers, bool typing)
    {
        if (IsLoading || Dialog is not null) return false;
        var ctrl = modifiers.HasFlag(Services.DeviceInfo.CommandKey); // ⌘ on a Mac
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        if (ctrl && key is Key.K or Key.P)
        {
            Palette.Open();
            return true;
        }
        if (Palette.IsOpen) return false;
        if (ctrl && !shift)
        {
            switch (key)
            {
                case Key.D1 or Key.NumPad1:
                    _ = NavigateAsync(Section.Rosters);
                    return true;
                case Key.D2 or Key.NumPad2:
                    _ = NavigateAsync(Section.Champions);
                    return true;
                case Key.D3 or Key.NumPad3:
                    _ = NavigateAsync(Section.Counters);
                    return true;
                case Key.D4 or Key.NumPad4:
                    _ = NavigateAsync(Section.Settings);
                    return true;
                case Key.D5 or Key.NumPad5:
                    _ = NavigateAsync(Section.Items);
                    return true;
                case Key.D6 or Key.NumPad6:
                    _ = NavigateAsync(Section.Runes);
                    return true;
                case Key.D7 or Key.NumPad7:
                    _ = NavigateAsync(Section.Stats);
                    return true;
                case Key.D8 or Key.NumPad8:
                    _ = NavigateAsync(Section.Random);
                    return true;
                case Key.D9 or Key.NumPad9:
                    _ = NavigateAsync(Section.Draft);
                    return true;
                case Key.OemPlus or Key.Add:
                    ZoomIn();
                    return true;
                case Key.OemMinus or Key.Subtract:
                    ZoomOut();
                    return true;
                case Key.D0 or Key.NumPad0:
                    ResetZoom();
                    return true;
                case Key.Z when !typing:
                    return UndoLast();
            }
        }
        if ((modifiers == KeyModifiers.Alt && key == Key.Left) || (Services.DeviceInfo.IsMac && modifiers == KeyModifiers.Meta && key == Key.OemOpenBrackets))
        {
            GoBackCommand.Execute(null);
            return true;
        }
        return CurrentPage is IKeyboardPage page && page.HandleKey(key, modifiers, typing);
    }
}
