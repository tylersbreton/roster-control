using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The build gallery: builds people published, most copied or newest first, by role and patch. One champion's on its
/// Builds tab (<see cref="FixedChampion"/>), or every champion's on the Build gallery page, with a champion search.
/// </summary>
public sealed partial class BuildGalleryViewModel : ObservableObject, IPage
{
    internal const string FiltersKey = "gallery.filters";
    private readonly IShell _shell;
    private int _generation;
    private bool _restoring;

    /// <param name="champion">The champion whose builds are shown (a champion page); null for the page with every champion.</param>
    public BuildGalleryViewModel(IShell shell, ChampionInfo? champion = null)
    {
        _shell = shell;
        FixedChampion = champion;
        _restoring = true;
        var saved = shell.Preferences.Get(FiltersKey, new GalleryFilters());
        _sortNewest = saved.Newest;
        _allPatches = saved.AllPatches;
        _restoring = false;
        RoleChoices = [new RoleChoice(null, L.T("All roles")), .. PositionInfo.All.Select(p => new RoleChoice(p, p.DisplayName()))];
        _selectedRole = RoleChoices[0];
    }

    public string Title => L.T("Build gallery");

    /// <summary>The champion page's champion; null on the gallery page.</summary>
    public ChampionInfo? FixedChampion { get; }
    public bool IsPage => FixedChampion is null;

    /// <summary>The champion picked on the gallery page (null: every champion).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPickedChampion), nameof(PickedName), nameof(PickedIconUrl), nameof(ShowChampionSearch))]
    private ChampionInfo? _pickedChampion;

    public bool HasPickedChampion => PickedChampion is not null;
    public bool ShowChampionSearch => IsPage && PickedChampion is null;
    public string PickedName => PickedChampion?.Name ?? "";
    public string? PickedIconUrl => PickedChampion is { } c ? AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile) : null;
    private ChampionInfo? Champion => FixedChampion ?? PickedChampion;

    [ObservableProperty] private string _championQuery = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChampionResults))]
    private IReadOnlyList<QuickLookResult> _championResults = [];

    public bool HasChampionResults => ChampionResults.Count > 0;

    partial void OnChampionQueryChanged(string value)
    {
        var query = value.Trim();
        if (query.Length == 0)
        {
            ChampionResults = [];
            return;
        }
        var normalized = ChampionInfo.Normalize(query);
        ChampionResults = _shell.Game.Champions.Where(c => c.Matches(query))
            .OrderBy(c => ChampionInfo.Normalize(c.Name).StartsWith(normalized, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .Select(c => new QuickLookResult(c.Id, c.Name, AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile)))
            .ToList();
    }

    [RelayCommand]
    private Task PickChampionAsync(QuickLookResult result)
    {
        ChampionQuery = "";
        PickedChampion = _shell.Game.Champion(result.Id);
        return LoadAsync();
    }

    [RelayCommand]
    private Task PickFirstChampionAsync() => ChampionResults.Count > 0 ? PickChampionAsync(ChampionResults[0]) : Task.CompletedTask;

    [RelayCommand]
    private Task ClearChampionAsync()
    {
        PickedChampion = null;
        return LoadAsync();
    }

    // ── Filters ────────────────────────────────────────────────────────────────────────────────────

    public IReadOnlyList<RoleChoice> RoleChoices { get; }

    [ObservableProperty] private RoleChoice _selectedRole;

    partial void OnSelectedRoleChanged(RoleChoice value) => _ = LoadAsync();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortCopies))]
    private bool _sortNewest;

    public bool SortCopies { get => !SortNewest; set => SortNewest = !value; }

    partial void OnSortNewestChanged(bool value) => FiltersChanged();

    /// <summary>Off: the current patch and the two before it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PatchesTip))]
    private bool _allPatches;

    partial void OnAllPatchesChanged(bool value) => FiltersChanged();

    public string PatchesTip => L.F("Off: builds from patch {0} and the two before it.", CurrentPatch);
    private string CurrentPatch => GalleryRules.PatchOf(_shell.Game.Version) ?? _shell.Game.Version;

    private void FiltersChanged()
    {
        if (_restoring) return;
        _shell.Preferences.Set(FiltersKey, new GalleryFilters { Newest = SortNewest, AllPatches = AllPatches });
        _ = LoadAsync();
    }

    // ── The list ───────────────────────────────────────────────────────────────────────────────────

    public ObservableCollection<GalleryCardViewModel> Builds { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(ShowEmpty))]
    private string? _error;

    [ObservableProperty] private bool _hasMore;

    public bool HasError => Error is not null;
    public bool ShowEmpty => !IsLoading && !HasError && Builds.Count == 0;

    public string EmptyText => Champion is { } c
        ? L.F("No shared builds for {0} with these filters yet. Publish one of yours from its menu on the Builds tab.", c.Name)
        : L.T("No shared builds with these filters yet. Publish one of yours from its menu on a champion's Builds tab.");

    public string Intro => L.T("Builds people chose to share. Copy one into your own builds to use or change it; nothing you have changes until you do.");

    private bool _loaded;

    public async Task OnNavigatedToAsync()
    {
        RefreshPicks();
        if (_loaded) return;
        _loaded = true;
        await LoadAsync();
    }

    /// <summary>Loads the first page again (after a filter changes, Refresh, or publishing).</summary>
    [RelayCommand]
    public Task RefreshAsync() => LoadAsync();

    private async Task LoadAsync(bool more = false)
    {
        var generation = ++_generation;
        IsLoading = true;
        Error = null;
        if (!more) HasMore = false;
        try
        {
            var query = new GalleryQuery(Champion?.Id, SelectedRole.Role, AllPatches ? null : GalleryRules.RecentPatches(CurrentPatch),
                SortNewest ? GallerySort.Newest : GallerySort.Copies, more ? Builds.Count : 0);
            var page = await _shell.Gallery.ListAsync(query);
            if (generation != _generation) return;
            if (!more) Builds.Clear();
            var mine = (await _shell.Repository.GetAllBuildsAsync()).Where(b => b.GalleryId is not null).Select(b => b.GalleryId!).ToHashSet(StringComparer.Ordinal);
            foreach (var b in page.Builds) Builds.Add(new GalleryCardViewModel(_shell, b, IsPage && PickedChampion is null, mine.Contains(b.Id), CopyAsync, ReportAsync));
            HasMore = page.More;
        }
        catch (GalleryException ex)
        {
            if (generation == _generation) Error = GalleryText.Failure(ex);
        }
        finally
        {
            if (generation == _generation)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(ShowEmpty));
                OnPropertyChanged(nameof(EmptyText));
            }
        }
    }

    [RelayCommand]
    private Task LoadMoreAsync() => LoadAsync(more: true);

    // ── New for your rosters (the gallery page only) ───────────────────────────────────────────────

    /// <summary>This week's gallery picks for your rosters (MainWindowViewModel.CheckGalleryPicksAsync).</summary>
    public ObservableCollection<GalleryCardViewModel> Picks { get; } = [];

    public bool HasPicks => Picks.Count > 0;

    /// <summary>Shows this week's picks, unless they're switched off, hidden, or from an earlier week.</summary>
    public void RefreshPicks()
    {
        Picks.Clear();
        var state = _shell.Preferences.Get(GalleryPicksState.Key, new GalleryPicksState());
        if (IsPage && _shell.Preferences.Get(MainWindowViewModel.GalleryPicksOnKey, true) && !state.Hidden && state.Week == GalleryPicks.WeekOf(DateTime.Now))
            foreach (var b in state.Builds) Picks.Add(new GalleryCardViewModel(_shell, b, showChampion: true, isMine: false, CopyAsync, ReportAsync));
        OnPropertyChanged(nameof(HasPicks));
    }

    /// <summary>Hides the picks until next week's (Settings can switch them off for good).</summary>
    [RelayCommand]
    private void HidePicks()
    {
        var state = _shell.Preferences.Get(GalleryPicksState.Key, new GalleryPicksState());
        state.Hidden = true;
        _shell.Preferences.Set(GalleryPicksState.Key, state);
        RefreshPicks();
    }

    /// <summary>Saves a copy in your builds for its champion (counted in the gallery) and offers to open it.</summary>
    internal async Task CopyAsync(GalleryCardViewModel card)
    {
        var b = card.Model;
        var build = new Build
        {
            ChampionId = b.Champion,
            Name = b.Name,
            Role = b.Role,
            GameVersion = _shell.Game.Version,
            Runes = b.Build.Runes.Clone(),
            Items = b.Build.Items.Clone(),
            SummonerSpells = [.. b.Build.SummonerSpells],
            SkillOrder = b.Build.SkillOrder,
            Notes = string.IsNullOrWhiteSpace(b.Description) ? "" : b.Description,
            // Followed for its author's updates (MainWindowViewModel.CheckGalleryCopiesAsync).
            CopiedFromId = b.Id,
            CopiedVersion = b.UpdatedAt,
            CopiedContent = b.Build.ToJson(),
        };
        build.Id = await _shell.Repository.SaveBuildAsync(build);
        _shell.MarkDirty();
        CopiedBuild?.Invoke(this, build);
        var champion = _shell.Game.Champion(b.Champion)?.Name ?? b.Champion;
        _shell.ShowToast(L.F("Copied \"{0}\" to {1}'s builds.", b.Name, champion), ToastKind.Success, L.T("Open"), () =>
        {
            _shell.OpenChampion(b.Champion, ChampionTab.Builds, buildId: build.Id);
            return Task.CompletedTask;
        });
        try
        {
            card.Copies = await _shell.Gallery.CopyAsync(b.Id);
        }
        catch (GalleryException)
        {
            // The copy is saved; only the gallery's count missed it.
        }
    }

    /// <summary>Raised after a build is copied into your builds (the champion page adds it to its list).</summary>
    public event EventHandler<Build>? CopiedBuild;

    internal async Task ReportAsync(GalleryCardViewModel card, GalleryReportReason reason)
    {
        try
        {
            await _shell.Gallery.ReportAsync(card.Model.Id, reason);
            card.IsReported = true;
            _shell.ShowToast(L.T("Thanks. The build will be reviewed."), ToastKind.Success);
        }
        catch (GalleryException ex)
        {
            _shell.ShowToast(GalleryText.Failure(ex), ToastKind.Error);
        }
    }
}

/// <summary>The gallery filters kept between visits.</summary>
public sealed class GalleryFilters
{
    public bool Newest { get; set; }
    public bool AllPatches { get; set; }
}

/// <summary>One build in the gallery.</summary>
public sealed partial class GalleryCardViewModel : ObservableObject
{
    private readonly Func<GalleryCardViewModel, Task> _copy;
    private readonly Func<GalleryCardViewModel, GalleryReportReason, Task> _report;

    public GalleryCardViewModel(IShell shell, GalleryBuild model, bool showChampion, bool isMine,
        Func<GalleryCardViewModel, Task> copy, Func<GalleryCardViewModel, GalleryReportReason, Task> report)
    {
        _copy = copy;
        _report = report;
        Model = model;
        ShowChampion = showChampion;
        IsMine = isMine;
        _copies = model.Copies;
        var game = shell.Game;
        var page = model.Build.Runes;
        var keystone = game.Rune(page.PrimaryPerks.ElementAtOrDefault(0));
        KeystoneIconUrl = keystone is not null ? AssetUrls.Rune(keystone.IconPath) : game.Tree(page.PrimaryStyleId) is { } pt ? AssetUrls.Rune(pt.IconPath) : null;
        SubTreeIconUrl = game.Tree(page.SubStyleId) is { } st ? AssetUrls.Rune(st.IconPath) : null;
        RuneSummary = string.Join(" · ", new[] { keystone?.Name ?? game.Tree(page.PrimaryStyleId)?.Name, game.Tree(page.SubStyleId)?.Name }.Where(n => n is not null));
        if (RuneSummary.Length == 0) RuneSummary = L.T("No runes");
        Spells = model.Build.SummonerSpells.Select(id => game.Spell(id)).Where(s => s is not null).Select(s => AssetUrls.Spell(game.Version, s!.ImageFile)).ToList();
        // Items removed since the build's patch are drawn from that patch, faded.
        var version = model.Patch + ".1";
        Blocks = model.Build.Items.Blocks.Where(b => b.Items.Count > 0)
            .Select(b => new GalleryItemBlock(string.IsNullOrWhiteSpace(b.Name) ? L.T("Items") : b.Name,
                b.Items.Select(id => game.Item(id) is { } item ? new GalleryItem(AssetUrls.Item(game.Version, id), item.Name, false)
                                                                : new GalleryItem(AssetUrls.Item(version, id), L.T("Not in the game anymore"), true)).ToList()))
            .ToList();
        var order = SkillOrderRules.MaxOrder(model.Build.SkillOrder);
        SkillSummary = order.Count == 0 ? "" : string.Join(" › ", order);
        var champion = game.Champion(model.Champion);
        ChampionName = champion?.Name ?? model.Champion;
        ChampionIconUrl = champion is not null ? AssetUrls.ChampionSquare(game.Version, champion.ImageFile) : null;
        var current = GalleryRules.PatchOf(game.Version);
        IsOlderPatch = current is not null && model.Patch != current;
    }

    [RelayCommand]
    private Task CopyAsync() => _copy(this);

    /// <param name="reason">A <see cref="GalleryReportReason"/> name (the report menu's items).</param>
    [RelayCommand]
    private Task ReportAsync(string reason) => Enum.TryParse<GalleryReportReason>(reason, out var r) ? _report(this, r) : Task.CompletedTask;

    public GalleryBuild Model { get; }
    public string Name => Model.Name;
    public bool ShowChampion { get; }
    public string ChampionName { get; }
    public string? ChampionIconUrl { get; }
    public bool IsMine { get; }
    public string ByText => IsMine ? L.T("Published by you")
        : string.IsNullOrWhiteSpace(Model.Nickname) ? L.T("Anonymous") : L.F("by {0}", Model.Nickname);
    public string Description => Model.Description;
    public bool HasDescription => !string.IsNullOrWhiteSpace(Model.Description);
    public string PatchText => L.F("Patch {0}", Model.Patch);
    public bool IsOlderPatch { get; }
    public string? RoleIconUrl => Model.Role is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasRole => Model.Role is not null;
    public string RoleTip => Model.Role is { } r ? r.DisplayName() : L.T("Any role");
    public string? KeystoneIconUrl { get; }
    public string? SubTreeIconUrl { get; }
    public string RuneSummary { get; }
    public IReadOnlyList<string> Spells { get; }
    public IReadOnlyList<GalleryItemBlock> Blocks { get; }
    public string SkillSummary { get; }
    public bool HasSkillSummary => SkillSummary.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopiesText))]
    private int _copies;

    public string CopiesText => L.P("{0} copy", "{0} copies", Copies);

    [ObservableProperty] private bool _isReported;
}

public sealed record GalleryItemBlock(string Name, IReadOnlyList<GalleryItem> Items);
public sealed record GalleryItem(string IconUrl, string Name, bool IsRemoved);

/// <summary>What to tell people when the gallery fails.</summary>
public static class GalleryText
{
    public static string Failure(GalleryException ex) => ex.Failure switch
    {
        GalleryFailure.Network => L.T("Couldn't reach the build gallery. Check the internet connection and try again."),
        GalleryFailure.NotFound => L.T("That build isn't in the gallery anymore."),
        GalleryFailure.NotOwner => L.T("Only the device that published this build can change it."),
        GalleryFailure.TooMany => L.T("Too many changes from here for now. Try again in an hour."),
        _ => L.F("The gallery didn't take it: {0}", ex.Message),
    };
}
