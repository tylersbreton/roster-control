using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>One champion: splash header, roster placements, builds, matchups, notes and tags.</summary>
public sealed partial class ChampionDetailViewModel : ObservableObject, IPage, IKeyboardPage
{
    private readonly IShell _shell;
    private bool _loaded;
    private bool _profileLoading;

    private int? _initialBuildId;

    public ChampionDetailViewModel(IShell shell, ChampionInfo champion, ChampionTab tab, ChampionSequence? sequence = null, int? initialBuildId = null)
    {
        _shell = shell;
        _initialBuildId = initialBuildId;
        BuildDrop = new BuildListDropTarget(this);
        Champion = champion;
        _selectedTab = (int)tab;
        Sequence = sequence;
        SequenceIndex = sequence?.ChampionIds.ToList().FindIndex(id => string.Equals(id, champion.Id, StringComparison.OrdinalIgnoreCase)) ?? -1;
        PortraitUrl = AssetUrls.ChampionSquare(shell.Game.Version, champion.ImageFile);
        SplashUrl = AssetUrls.ChampionCentered(champion.Id);
        SplashFallbackUrl = AssetUrls.ChampionSplash(champion.Id);
        Matchups = new MatchupsViewModel(shell, champion);
        Abilities = new AbilitiesViewModel(shell, champion.Id, () => Builds.ToList(), () => SelectedBuild);
        Meta = new MetaViewModel(shell, champion);
        if (tab == ChampionTab.Abilities) _ = Abilities.EnsureLoadedAsync();
        if (tab == ChampionTab.Meta) _ = Meta.EnsureLoadedAsync();
    }

    public string Title => Champion.Name;
    public ChampionInfo Champion { get; }
    public string Name => Champion.Name.ToUpperDisplay();
    public string ChampionTitle => Champion.Title;
    /// <summary>The champion's classes (Data Dragon gives them in English), in the app's language.</summary>
    public IReadOnlyList<string> Tags => Champion.Tags.Select(L.T).ToList();
    public IReadOnlyList<RoleChoice> Positions => Champion.Positions.Select(p => new RoleChoice(p, p.DisplayName())).ToList();
    public bool HasPositions => Champion.Positions.Count > 0;
    public string PortraitUrl { get; }
    public string SplashUrl { get; }
    public string SplashFallbackUrl { get; }
    public MatchupsViewModel Matchups { get; }
    public AbilitiesViewModel Abilities { get; }
    public MetaViewModel Meta { get; }

    // ── Previous / next within the list the champion was opened from ─────────────────────────────

    public ChampionSequence? Sequence { get; }
    public int SequenceIndex { get; }
    public bool HasSequence => Sequence is { ChampionIds.Count: > 1 } && SequenceIndex >= 0;
    public string SequenceText => HasSequence ? $"{SequenceIndex + 1} / {Sequence!.ChampionIds.Count} · {Sequence.Label}" : "";
    public string? PreviousName => HasSequence ? _shell.Game.Champion(Sequence!.ChampionIds[(SequenceIndex - 1 + Sequence.ChampionIds.Count) % Sequence.ChampionIds.Count])?.Name : null;
    public string? NextName => HasSequence ? _shell.Game.Champion(Sequence!.ChampionIds[(SequenceIndex + 1) % Sequence.ChampionIds.Count])?.Name : null;

    [RelayCommand]
    private void Previous() => Step(-1);

    [RelayCommand]
    private void Next() => Step(+1);

    private void Step(int delta)
    {
        if (!HasSequence) return;
        var ids = Sequence!.ChampionIds;
        var id = ids[(SequenceIndex + delta + ids.Count) % ids.Count];
        _shell.ShowChampionInSequence(id, (ChampionTab)SelectedTab, Sequence);
    }

    public bool HandleKey(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers, bool typing)
    {
        var ctrl = modifiers.HasFlag(Services.DeviceInfo.CommandKey);
        var shift = modifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift);
        // Tabs: Ctrl+Tab everywhere (a Mac's tabs use ⌃Tab too).
        if (modifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) && key == Avalonia.Input.Key.Tab)
        {
            SelectedTab = (SelectedTab + (shift ? TabCount - 1 : 1)) % TabCount;
            return true;
        }
        if (ctrl && !shift && key == Avalonia.Input.Key.N)
        {
            SelectedTab = (int)ChampionTab.Builds;
            AddBuildCommand.Execute(null);
            return true;
        }
        if (!typing && ctrl && key is Avalonia.Input.Key.Left or Avalonia.Input.Key.Right && HasSequence)
        {
            Step(key == Avalonia.Input.Key.Left ? -1 : 1);
            return true;
        }
        return false;
    }

    // ── Copy a build to another champion ──────────────────────────────────────────────────────────

    [ObservableProperty]
    private string _copyQuery = "";

    [ObservableProperty]
    private IReadOnlyList<CopyTarget> _copyTargets = [];

    partial void OnCopyQueryChanged(string value)
    {
        var query = ChampionInfo.Normalize(value);
        CopyTargets = query.Length == 0
            ? []
            : _shell.Game.Champions.Where(c => c.Id != Champion.Id && c.Matches(value))
                .OrderBy(c => !ChampionInfo.Normalize(c.Name).StartsWith(query, StringComparison.Ordinal))
                .Take(8)
                .Select(c => new CopyTarget(c, AssetUrls.ChampionSquare(_shell.Game.Version, c.ImageFile)))
                .ToList();
    }

    /// <summary>Copies the selected build (runes, items, spells, notes; not the skill order) to another champion.</summary>
    [RelayCommand]
    private async Task CopyBuildToAsync(CopyTarget target)
    {
        if (SelectedBuild is not { } build) return;
        await _shell.Saves.FlushAsync();
        var copy = build.Model.CloneAsNew(build.Name);
        copy.ChampionId = target.Champion.Id;
        copy.SkillOrder = ""; // abilities differ between champions
        await _shell.Repository.SaveBuildAsync(copy);
        CopyQuery = "";
        _shell.MarkDirty();
        _shell.ShowToast(L.F("Copied \"{0}\" to {1}", build.Name, target.Champion.Name), ToastKind.Success, L.T("Open"),
            () => { _shell.OpenChampion(target.Champion.Id, ChampionTab.Builds); return Task.CompletedTask; });
    }

    public ObservableCollection<PlacementViewModel> Placements { get; } = [];
    public ObservableCollection<GroupChoice> AvailableGroups { get; } = [];
    public ObservableCollection<BuildViewModel> Builds { get; } = [];
    public ObservableCollection<string> UserTags { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBuildsTab), nameof(IsMatchupsTab), nameof(IsNotesTab), nameof(IsAbilitiesTab), nameof(IsMetaTab))]
    private int _selectedTab;

    private const int TabCount = 5;

    partial void OnSelectedTabChanged(int value)
    {
        if (value == (int)ChampionTab.Meta) _ = Meta.EnsureLoadedAsync();
        if (value != (int)ChampionTab.Abilities) return;
        _ = Abilities.EnsureLoadedAsync();
        Abilities.Refresh();
    }

    public bool IsBuildsTab { get => SelectedTab == 0; set { if (value) SelectedTab = 0; } }
    public bool IsMatchupsTab { get => SelectedTab == 1; set { if (value) SelectedTab = 1; } }
    public bool IsNotesTab { get => SelectedTab == 2; set { if (value) SelectedTab = 2; } }
    public bool IsAbilitiesTab { get => SelectedTab == 3; set { if (value) SelectedTab = 3; } }
    public bool IsMetaTab { get => SelectedTab == 4; set { if (value) SelectedTab = 4; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedBuild), nameof(ShowEditor))]
    private BuildViewModel? _selectedBuild;

    public bool HasSelectedBuild => SelectedBuild is not null;

    [ObservableProperty]
    private string _notes = "";

    [ObservableProperty]
    private string _newTag = "";

    [ObservableProperty]
    private bool _hasPlacements;

    [ObservableProperty]
    private bool _canAddToGroup;

    public bool HasBuilds => Builds.Count > 0;
    public string BuildsTabText => Builds.Count == 0 ? L.T("BUILDS") : L.F("BUILDS  {0}", Builds.Count);

    partial void OnSelectedBuildChanged(BuildViewModel? oldValue, BuildViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null)
        {
            newValue.IsSelected = true;
            if (oldValue is not null) newValue.EditorTab = oldValue.EditorTab; // keep the same editor tab when switching builds
        }
        _yourRunes?.MarkBuild(newValue?.Model.Runes);
    }

    partial void OnNotesChanged(string value) => SaveProfile();

    /// <summary>The champion's tier in each tier list that ranks it (pills by the name).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTierBadges))]
    private IReadOnlyList<TierBadge> _tierBadges = [];

    public bool HasTierBadges => TierBadges.Count > 0;

    /// <summary>What changed in the champion's numbers in the newest patch (a pill by the name); null when nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPatchChange), nameof(PatchChangeText), nameof(PatchChangeIcon), nameof(PatchIsBuff), nameof(PatchIsNerf), nameof(PatchChangeTip))]
    private ChampionPatchChange? _patchChange;

    private string _changePatch = "";

    public bool HasPatchChange => PatchChange is not null;
    public bool PatchIsBuff => PatchChange?.Overall == ChangeDirection.Buff;
    public bool PatchIsNerf => PatchChange?.Overall == ChangeDirection.Nerf;
    public string PatchChangeIcon => ChampionImpact.DirectionIcon(PatchChange?.Overall ?? ChangeDirection.Adjusted);
    public string PatchChangeText => PatchChange?.Overall switch
    {
        ChangeDirection.Buff => L.F("Buffed in patch {0}", _changePatch),
        ChangeDirection.Nerf => L.F("Nerfed in patch {0}", _changePatch),
        null => "",
        _ => L.F("Changed in patch {0}", _changePatch),
    };

    /// <summary>The first few changes, then where to see them all.</summary>
    public string PatchChangeTip
    {
        get
        {
            if (PatchChange is not { } change) return "";
            const int shown = 6;
            var lines = change.Lines.Take(shown).Select(l => new ChangeLineRow(l, Champion)).Select(r => $"{r.SlotText} · {r.Label}: {r.ChangeText}").ToList();
            if (change.Lines.Count > shown) lines.Add(L.P("…and {0} more", "…and {0} more", change.Lines.Count - shown));
            lines.Add(Services.DeviceInfo.IsTouch ? L.T("Tap for Patch review.") : L.T("Click for Patch review."));
            return string.Join("\n", lines);
        }
    }

    [RelayCommand]
    private void OpenPatchChanges() => _shell.OpenPatchReviewAt(Champion.Id);

    [RelayCommand]
    private Task OpenTierListAsync(TierBadge badge) => _shell.OpenTierListAsync(badge.ListId);

    public async Task OnNavigatedToAsync()
    {
        // Every time: the lists may have changed while away (Back from the tier list).
        TierBadges = TierBadge.For(await _shell.Repository.GetTierListsAsync(), Champion.Id);
        _changePatch = _shell.Review.Changes?.Patch ?? "";
        PatchChange = _shell.Review.Changes?.For(Champion.Id);
        if (_loaded) return;
        _loaded = true;
        await LoadPlacementsAsync();

        _profileLoading = true;
        var profile = await _shell.Repository.GetProfileAsync(Champion.Id);
        Notes = profile.Notes;
        UserTags.Clear();
        foreach (var t in profile.Tags) UserTags.Add(t);
        _profileLoading = false;

        var builds = await _shell.Repository.GetBuildsAsync(Champion.Id);
        Builds.Clear();
        foreach (var b in builds) Builds.Add(Track(new BuildViewModel(_shell, b)));
        SelectedBuild = (_initialBuildId is { } id ? Builds.FirstOrDefault(b => b.Model.Id == id) : null) ?? PickInitialBuild();
        _initialBuildId = null;
        NotifyBuilds();
        if (IsAbilitiesTab) Abilities.Refresh();

        await Matchups.LoadAsync();
        OnPlayerStatsChanged();
    }

    private async Task LoadPlacementsAsync()
    {
        var groups = await _shell.Repository.GetGroupsAsync();
        Placements.Clear();
        AvailableGroups.Clear();
        foreach (var g in groups)
        {
            var entry = g.Entries.FirstOrDefault(e => string.Equals(e.ChampionId, Champion.Id, StringComparison.OrdinalIgnoreCase));
            if (entry is not null) Placements.Add(new PlacementViewModel(this, g, entry));
            else AvailableGroups.Add(new GroupChoice(g.Id, g.Name, g.Color ?? Palette.RoleHex(g.Role), g.Role));
        }
        HasPlacements = Placements.Count > 0;
        CanAddToGroup = AvailableGroups.Count > 0;
    }

    internal IShell Shell => _shell;

    [RelayCommand]
    private async Task AddToGroupAsync(GroupChoice group)
    {
        var groups = await _shell.Repository.GetGroupsAsync();
        var count = groups.FirstOrDefault(g => g.Id == group.Id)?.Entries.Count ?? 0;
        await _shell.Repository.AddEntryAsync(group.Id, Champion.Id, 0, count == 0 ? ChampionPriority.Main : ChampionPriority.Secondary);
        await LoadPlacementsAsync();
        _shell.MarkDirty();
        _shell.ShowToast(L.F("Added {0} to {1}", Champion.Name, group.Name), ToastKind.Success);
    }

    internal async Task RemovePlacementAsync(PlacementViewModel placement)
    {
        await _shell.Repository.DeleteEntryAsync(placement.EntryId);
        await LoadPlacementsAsync();
        _shell.MarkDirty();
        _shell.ShowToast(L.F("Removed {0} from {1}", Champion.Name, placement.GroupName), ToastKind.Info, L.T("Undo"), async () =>
        {
            await _shell.Repository.AddEntryAsync(placement.GroupId, Champion.Id, placement.Proficiency, placement.Priority);
            await LoadPlacementsAsync();
            _shell.MarkDirty();
        });
    }

    // ── Builds ─────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task AddBuildAsync()
    {
        var role = Placements.Count == 1 ? Placements[0].Role : null;
        var build = new Build
        {
            ChampionId = Champion.Id,
            Name = Builds.Count == 0 ? L.T("Standard") : L.F("Build {0}", Builds.Count + 1),
            Role = role,
            GameVersion = _shell.Game.Version,
            Items = ItemSetData.CreateDefault(),
        };
        build.Id = await _shell.Repository.SaveBuildAsync(build);
        var vm = Track(new BuildViewModel(_shell, build));
        Builds.Add(vm);
        SelectedBuild = vm;
        NotifyBuilds();
        _shell.MarkDirty();
    }

    [RelayCommand]
    private async Task DuplicateBuildAsync(BuildViewModel build)
    {
        await _shell.Saves.FlushAsync();
        var copy = build.Model.CloneAsNew(build.Name + L.T(" (copy)"));
        copy.Id = await _shell.Repository.SaveBuildAsync(copy);
        var vm = Track(new BuildViewModel(_shell, copy));
        Builds.Insert(Builds.IndexOf(build) + 1, vm);
        await _shell.Repository.ReorderBuildsAsync(Builds.Select(b => b.Model.Id).ToList());
        SelectedBuild = vm;
        NotifyBuilds();
        _shell.MarkDirty();
    }

    [RelayCommand]
    private async Task DeleteBuildAsync(BuildViewModel build)
    {
        // No confirmation: the toast offers Undo (also Ctrl+Z).
        await _shell.Saves.FlushAsync();
        var index = Builds.IndexOf(build);
        await _shell.Repository.DeleteBuildAsync(build.Model.Id);
        Builds.Remove(build);
        SelectedBuild = Builds.ElementAtOrDefault(Math.Max(0, index - 1));
        NotifyBuilds();
        _shell.MarkDirty();
        var snapshot = build.Model.CloneAsNew(build.Name);
        snapshot.GameVersion = build.Model.GameVersion;
        snapshot.IsDefault = build.Model.IsDefault;
        (snapshot.CopiedFromId, snapshot.CopiedVersion, snapshot.CopiedContent) = (build.Model.CopiedFromId, build.Model.CopiedVersion, build.Model.CopiedContent);
        _shell.ShowToast(L.F("Deleted build \"{0}\"", build.Name), ToastKind.Info, L.T("Undo"), async () =>
        {
            snapshot.Id = await _shell.Repository.SaveBuildAsync(snapshot);
            var vm = Track(new BuildViewModel(_shell, snapshot));
            Builds.Insert(Math.Clamp(index, 0, Builds.Count), vm);
            await _shell.Repository.ReorderBuildsAsync(Builds.Select(b => b.Model.Id).ToList());
            SelectedBuild = vm;
            NotifyBuilds();
            _shell.MarkDirty();
        });
    }

    [RelayCommand]
    private async Task MoveBuildUpAsync(BuildViewModel build)
    {
        var i = Builds.IndexOf(build);
        if (i <= 0) return;
        Builds.Move(i, i - 1);
        await _shell.Repository.ReorderBuildsAsync(Builds.Select(b => b.Model.Id).ToList());
    }

    [RelayCommand]
    private async Task MoveBuildDownAsync(BuildViewModel build)
    {
        var i = Builds.IndexOf(build);
        if (i < 0 || i >= Builds.Count - 1) return;
        Builds.Move(i, i + 1);
        await _shell.Repository.ReorderBuildsAsync(Builds.Select(b => b.Model.Id).ToList());
    }

    [RelayCommand]
    private void SelectBuild(BuildViewModel build)
    {
        SelectedBuild = build;
        IsGalleryOpen = false;
    }

    // ── Build gallery ──────────────────────────────────────────────────────────────────────────────

    private BuildGalleryViewModel? _gallery;

    /// <summary>This champion's builds in the gallery (made when first opened).</summary>
    public BuildGalleryViewModel Gallery
    {
        get
        {
            if (_gallery is not null) return _gallery;
            _gallery = new BuildGalleryViewModel(_shell, Champion);
            _gallery.CopiedBuild += async (_, build) =>
            {
                if (build.ChampionId != Champion.Id) return;
                var vm = Track(new BuildViewModel(_shell, build));
                Builds.Add(vm);
                NotifyBuilds();
                await Task.CompletedTask;
            };
            return _gallery;
        }
    }

    /// <summary>The gallery shows where the editor is (a build in the list is picked to go back).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEditor), nameof(ShowNoBuilds))]
    private bool _isGalleryOpen;

    public bool ShowEditor => HasSelectedBuild && !IsGalleryOpen;
    public bool ShowNoBuilds => !HasBuilds && !IsGalleryOpen;

    partial void OnIsGalleryOpenChanged(bool value)
    {
        if (value) _ = Gallery.OnNavigatedToAsync();
    }

    [RelayCommand]
    private void OpenGallery() => IsGalleryOpen = true;

    [RelayCommand]
    private Task PublishBuildAsync(BuildViewModel build) =>
        _shell is MainWindowViewModel main ? main.OpenPublishAsync(build.Model, _ => build.NotifyGallery()) : Task.CompletedTask;

    [RelayCommand]
    private Task UnpublishBuildAsync(BuildViewModel build) =>
        _shell is MainWindowViewModel main ? main.UnpublishAsync(build.Model, _ => build.NotifyGallery()) : Task.CompletedTask;

    [RelayCommand]
    private Task UpdateFromGalleryAsync(BuildViewModel build) =>
        _shell is MainWindowViewModel main
            ? main.ApplyGalleryUpdateAsync(build.Model, _ => build.Reload(), added =>
            {
                var vm = Track(new BuildViewModel(_shell, added));
                Builds.Insert(Builds.IndexOf(build) + 1, vm);
                _ = _shell.Repository.ReorderBuildsAsync(Builds.Select(b => b.Model.Id).ToList());
                SelectedBuild = vm;
                NotifyBuilds();
            })
            : Task.CompletedTask;

    /// <summary>The gallery was checked for updates to copied builds: the cards show them.</summary>
    public void NotifyGalleryUpdates()
    {
        foreach (var b in Builds) b.NotifyGallery();
    }

    [RelayCommand]
    private void Compare() => _shell.OpenCompare(Champion.Id, null);

    [RelayCommand]
    private void QuickLook() => _shell.OpenQuickLook(Champion.Id, buildId: SelectedBuild?.Model.Id);

    /// <summary>Selects a build by id (e.g. from a notes search result).</summary>
    public void SelectBuildById(int buildId)
    {
        if (!_loaded) _initialBuildId = buildId;
        else if (Builds.FirstOrDefault(b => b.Model.Id == buildId) is { } build) SelectedBuild = build;
    }

    // ── Default build per role ─────────────────────────────────────────────────────────────────────

    /// <summary>The role the champion was opened for: the group it was opened from, or its only placement.</summary>
    private Position? ContextRole => Sequence?.Role ?? (Placements.Count == 1 ? Placements[0].Role : null);

    /// <summary>Default for the context role, then the any-role default, then the first build for that role, then the first.</summary>
    internal BuildViewModel? PickInitialBuild() => Core.Rules.BuildSelection.PickDefault(Builds, ContextRole, b => b.Model);

    [RelayCommand]
    private async Task ToggleDefaultAsync(BuildViewModel build)
    {
        var make = !build.IsDefault;
        await _shell.Saves.FlushAsync();
        if (make)
            foreach (var other in Builds.Where(b => !ReferenceEquals(b, build) && b.IsDefault && b.Role == build.Role))
                other.SetDefault(false);
        build.SetDefault(make);
        await _shell.Repository.SetDefaultBuildAsync(build.Model.Id, make);
        _shell.MarkDirty();
    }

    /// <summary>A default build moved to another role takes over as that role's default.</summary>
    private BuildViewModel Track(BuildViewModel build)
    {
        build.RunesChanged += () =>
        {
            if (ReferenceEquals(build, SelectedBuild)) _yourRunes?.MarkBuild(build.Model.Runes);
        };
        build.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName != nameof(BuildViewModel.Role) || !build.IsDefault) return;
            foreach (var other in Builds.Where(b => !ReferenceEquals(b, build) && b.IsDefault && b.Role == build.Role))
                other.SetDefault(false);
            await _shell.Saves.FlushAsync();
            await _shell.Repository.SetDefaultBuildAsync(build.Model.Id, true);
        };
        return build;
    }

    // ── Reorder by dragging ────────────────────────────────────────────────────────────────────────

    public BuildListDropTarget BuildDrop { get; }

    internal async Task MoveBuildAsync(BuildViewModel build, BuildViewModel? relativeTo, bool after)
    {
        var from = Builds.IndexOf(build);
        if (from < 0) return;
        int to;
        if (relativeTo is null) to = Builds.Count - 1; // dropped below the list: move to the end
        else
        {
            var insertAt = Builds.IndexOf(relativeTo) + (after ? 1 : 0);
            to = insertAt > from ? insertAt - 1 : insertAt; // removing the build shifts the later ones up
        }
        to = Math.Clamp(to, 0, Builds.Count - 1);
        if (to == from) return;
        Builds.Move(from, to);
        await _shell.Repository.ReorderBuildsAsync(Builds.Select(b => b.Model.Id).ToList());
    }

    // ── Share codes ────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task CopyShareCodeAsync(BuildViewModel? build)
    {
        build ??= SelectedBuild;
        if (build is null) return;
        await _shell.Saves.FlushAsync();
        var code = Core.Rules.BuildShareCode.Encode(build.Model);
        var text = L.F("{0} · {1} — Roster Control build: {2}", Champion.Name, build.Name, code);
        if (await _shell.CopyTextAsync(text))
            _shell.ShowToast(L.F("Build code for \"{0}\" copied. Share it anywhere; others add it with Paste build code.", build.Name), ToastKind.Success);
        else
            _shell.ShowToast(L.T("Couldn't access the clipboard."), ToastKind.Error);
    }

    /// <summary>Copies the build's items in the League client's item set format (paste it in the client's item set editor).</summary>
    [RelayCommand]
    private async Task CopyItemSetAsync(BuildViewModel? build)
    {
        build ??= SelectedBuild;
        if (build is null) return;
        await _shell.Saves.FlushAsync();
        await ItemSetClipboard.CopyAsync(_shell, build.Model, Champion);
    }

    [RelayCommand]
    private async Task PasteShareCodeAsync()
    {
        var build = await _shell.ImportSharedBuildAsync(Champion.Id);
        if (build is null) return;
        if (string.Equals(build.ChampionId, Champion.Id, StringComparison.OrdinalIgnoreCase))
        {
            var vm = Track(new BuildViewModel(_shell, build));
            Builds.Add(vm);
            SelectedBuild = vm;
            SelectedTab = (int)ChampionTab.Builds;
            NotifyBuilds();
            _shell.ShowToast(L.F("Added build \"{0}\"", build.Name), ToastKind.Success);
        }
        else
        {
            var name = _shell.Game.Champion(build.ChampionId)?.Name ?? build.ChampionId;
            _shell.ShowToast(L.F("Added \"{0}\" to {1}", build.Name, name), ToastKind.Success, L.T("Open"),
                () => { _shell.OpenChampion(build.ChampionId, ChampionTab.Builds, buildId: build.Id); return Task.CompletedTask; });
        }
    }

    private void NotifyBuilds()
    {
        OnPropertyChanged(nameof(HasBuilds));
        OnPropertyChanged(nameof(BuildsTabText));
        OnPropertyChanged(nameof(ShowNoBuilds));
    }

    // ── Notes & tags ───────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void AddTag()
    {
        var tag = (NewTag ?? "").Trim();
        NewTag = "";
        if (tag.Length == 0 || UserTags.Contains(tag, StringComparer.OrdinalIgnoreCase)) return;
        UserTags.Add(tag.Length > 32 ? tag[..32] : tag);
        SaveProfile();
    }

    [RelayCommand]
    private void RemoveTag(string tag)
    {
        UserTags.Remove(tag);
        SaveProfile();
    }

    private void SaveProfile()
    {
        if (_profileLoading) return;
        var notes = Notes;
        var tags = UserTags.ToList();
        _shell.Saves.Schedule(("profile", Champion.Id), () => _shell.Repository.SaveProfileAsync(Champion.Id, notes, tags));
        _shell.MarkDirty();
    }
}

/// <summary>The build list: accepts this champion's builds dragged to a new position.</summary>
public sealed class BuildListDropTarget(ChampionDetailViewModel owner) : IDropTarget
{
    public bool CanAccept(IDragPayload payload) => payload is BuildDragData d && owner.Builds.Contains(d.Build);
    public string? Describe(IDragPayload payload, bool copy) => L.T("Move here");

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is BuildDragData d) _ = owner.MoveBuildAsync(d.Build, relativeTo as BuildViewModel, after);
    }
}

public sealed record CopyTarget(ChampionInfo Champion, string IconUrl)
{
    public string Name => Champion.Name;
}

public sealed record GroupChoice(int Id, string Name, string ColorHex, Position? Role)
{
    public IBrush Accent => Palette.Hex(ColorHex);
}

public sealed partial class PlacementViewModel : ObservableObject
{
    private readonly ChampionDetailViewModel _owner;
    private readonly bool _ready;

    public PlacementViewModel(ChampionDetailViewModel owner, RosterGroup group, RosterEntry entry)
    {
        _owner = owner;
        EntryId = entry.Id;
        GroupId = group.Id;
        GroupName = group.Name;
        Role = group.Role;
        Accent = Palette.Hex(group.Color ?? Palette.RoleHex(group.Role));
        RoleIconUrl = group.Role is { } r ? AssetUrls.PositionIcon(r) : null;
        _proficiency = entry.Proficiency;
        _priority = entry.Priority;
        _ready = true;
    }

    public int EntryId { get; }
    public int GroupId { get; }
    public string GroupName { get; }
    public Position? Role { get; }
    public IBrush Accent { get; }
    public string? RoleIconUrl { get; }
    public bool HasRoleIcon => RoleIconUrl is not null;
    public static IReadOnlyList<ChampionPriority> PriorityChoices => PriorityInfo.All;

    [ObservableProperty]
    private int _proficiency;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PriorityBrush), nameof(PrioritySoftBrush), nameof(PriorityLabel))]
    private ChampionPriority _priority;

    public string PriorityLabel => Priority.Label().ToUpperDisplay();
    public IBrush PriorityBrush => Palette.Hex(Palette.PriorityHex(Priority));
    public IBrush PrioritySoftBrush => Palette.Soft(Palette.PriorityHex(Priority), 0x2A);

    partial void OnProficiencyChanged(int value) => Save();
    partial void OnPriorityChanged(ChampionPriority value) => Save();

    private void Save()
    {
        if (!_ready) return;
        var shell = _owner.Shell;
        shell.Saves.Schedule(("entry", EntryId), () => shell.Repository.UpdateEntryAsync(EntryId, Proficiency, Priority));
        shell.MarkDirty();
    }

    [RelayCommand]
    private void SetPriority(ChampionPriority priority) => Priority = priority;

    [RelayCommand]
    private Task RemoveAsync() => _owner.RemovePlacementAsync(this);
}

