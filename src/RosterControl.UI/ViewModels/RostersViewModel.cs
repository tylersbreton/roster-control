using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>The main page: champion pool on the left, roster groups as columns. Drag champions between them.</summary>
public sealed partial class RostersViewModel : ObservableObject, IPage, IDropTarget, IKeyboardPage
{
    private readonly IShell _shell;
    private bool _loaded;

    public RostersViewModel(IShell shell)
    {
        _shell = shell;
        Pool = new ChampionBrowserViewModel(shell.Game);
        Pool.ExtraFilter = t => !HideAssigned || !t.IsInRoster;
        Pool.ExtraFiltersActive = () => HideAssigned;
        Pool.ResetExtraFilters = () => HideAssigned = false;
        _hideAssigned = shell.Preferences.Get("rosters.hideAssigned", false);
        _compact = shell.Preferences.Get("rosters.compact", false);
        _tipsDismissed = shell.Preferences.Get("rosters.tipsDismissed", false);
        _showWinRates = shell.Preferences.Get(ShowWinRatesKey, true);
        _showSuggestions = shell.Preferences.Get(SuggestionsOpenKey, true);
        Pool.Remember(shell.Preferences, "rosters.pool");
    }

    public string Title => L.T("Rosters");
    public IShell Shell => _shell;
    public GameDataSnapshot Game => _shell.Game;
    public ChampionBrowserViewModel Pool { get; }
    public ObservableCollection<RosterGroupViewModel> Groups { get; } = [];

    [ObservableProperty]
    private bool _hideAssigned;

    /// <summary>Width of each group column; the view divides the available width between the groups.</summary>
    [ObservableProperty]
    private double _columnWidth = 240;

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTips))]
    private bool _isEmpty;

    /// <summary>Denser cards that fit more champions per column.</summary>
    [ObservableProperty]
    private bool _compact;

    /// <summary>Narrow screens: the champion pool is open (a sheet, from "Add champions" or an empty group).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PoolTitle))]
    private bool _showPool;

    [RelayCommand]
    private void ShowView(string view) => ShowPool = view == "pool";

    /// <summary>
    /// The group the pool was opened for (an empty group's "Add champions" on touch): tapping a champion adds it there
    /// straight away, instead of asking which group.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PoolTitle), nameof(TapOpensPoolMenu))]
    private RosterGroupViewModel? _poolTarget;

    public string PoolTitle => PoolTarget is { } g ? L.F("Add to {0}", g.Name) : L.T("Add champions");

    /// <summary>Touch: tapping a pool champion asks which group to add it to, unless the pool was opened for one.</summary>
    public bool TapOpensPoolMenu => PoolTarget is null;

    partial void OnShowPoolChanged(bool value)
    {
        if (!value) PoolTarget = null;
    }

    [RelayCommand]
    private void AddChampionsTo(RosterGroupViewModel group)
    {
        PoolTarget = group;
        ShowPool = true;
    }

    /// <summary>
    /// A pool champion tapped or clicked: when the pool was opened for a group, it toggles the champion in that group (a
    /// second tap takes it out again, like a picker); otherwise it opens the champion.
    /// </summary>
    [RelayCommand]
    private async Task PoolTileClickedAsync(ChampionTileViewModel tile)
    {
        if (PoolTarget is { } group)
        {
            if (group.Entries.FirstOrDefault(x => string.Equals(x.ChampionId, tile.Id, StringComparison.OrdinalIgnoreCase)) is { } entry)
                await group.RemoveAsync(entry, toast: false);
            else
                AddToGroup(tile.Champion, group);
            return;
        }
        OpenChampion(tile);
    }

    partial void OnPoolTargetChanged(RosterGroupViewModel? value) => UpdateMembership();

    /// <summary>The page is narrow (set by the view): groups stack top to bottom.</summary>
    [ObservableProperty]
    private bool _isNarrow;

    partial void OnIsNarrowChanged(bool value)
    {
        foreach (var group in Groups) group.NotifyLayoutChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTips))]
    private bool _tipsDismissed;

    /// <summary>First-run guidance, shown until dismissed or until the first champion is added.</summary>
    public bool ShowTips => !TipsDismissed && IsEmpty && !HasSelection;

    /// <summary>The roster card under the mouse (keyboard shortcuts 0–5 and Delete act on it).</summary>
    public RosterEntryViewModel? HoveredEntry { get; set; }

    // ── Right-click actions (same behaviour as dragging) ──────────────────────────────────────────

    public void AddToGroup(ChampionInfo champion, RosterGroupViewModel group) =>
        group.Drop(new ChampionDragData(champion, AssetUrls.ChampionSquare(Game.Version, champion.ImageFile), null), null, false, copy: false);

    public void MoveOrCopy(RosterEntryViewModel entry, RosterGroupViewModel group, bool copy) =>
        group.Drop(entry.DragData, null, false, copy);

    public async Task OnNavigatedToAsync()
    {
        _ = _shell.RefreshPatchReviewAsync();
        if (_loaded) await RefreshCountsAsync();
        else
        {
            _loaded = true;
            await ReloadAsync();
        }
        await LoadMetaAsync();
    }

    public async Task ReloadAsync()
    {
        await LoadRostersAsync();
        var groups = await _shell.Repository.GetGroupsAsync();
        Groups.Clear();
        foreach (var g in groups) Groups.Add(new RosterGroupViewModel(this, g));
        _selectionAnchor = null;
        UpdateSelection();
        await RefreshCountsAsync();
    }

    private async Task RefreshCountsAsync()
    {
        var counts = await _shell.Repository.GetChampionCountsAsync();
        foreach (var g in Groups)
            foreach (var e in g.Entries)
            {
                counts.TryGetValue(e.ChampionId, out var c);
                e.BuildCount = c.Builds;
                e.MatchupCount = c.Matchups;
                e.InvalidatePreview(); // builds may have changed while away
            }
        foreach (var t in Pool.All)
        {
            counts.TryGetValue(t.Id, out var c);
            t.BuildCount = c.Builds;
            t.MatchupCount = c.Matchups;
        }
        UpdateMembership();
    }

    /// <summary>Recomputes which champions are in which groups (pool badges, summary).</summary>
    internal void UpdateMembership()
    {
        var membership = Groups.SelectMany(g => g.Entries).GroupBy(e => e.ChampionId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var target = PoolTarget?.Entries.Select(e => e.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Pool.All)
        {
            t.GroupCount = membership.TryGetValue(t.Id, out var n) ? n : 0;
            t.IsSelected = target?.Contains(t.Id) == true; // in the group the pool was opened for
        }
        var champions = membership.Count;
        Summary = L.F("{0} across {1}", L.P("{0} champion", "{0} champions", champions), L.P("{0} group", "{0} groups", Groups.Count));
        if (Rosters.FirstOrDefault(r => r.IsActive) is { } active && active.ChampionCount != champions)
            Rosters[Rosters.IndexOf(active)] = active with { ChampionCount = champions };
        IsEmpty = champions == 0;
        foreach (var g in Groups) g.NotifyCount();
        if (HideAssigned) Pool.Refilter();
        RefreshSuggestions();
    }

    internal void OnRosterChanged()
    {
        UpdateMembership();
        _shell.MarkDirty();
    }

    [RelayCommand]
    private void OpenChampion(object? item)
    {
        switch (item)
        {
            case ChampionTileViewModel t:
                _shell.OpenChampion(t.Id, null, Pool.Sequence(L.T("Champion pool")));
                break;
            case RosterEntryViewModel e:
                e.OpenCommand.Execute(null);
                break;
        }
    }

    [RelayCommand]
    private async Task AddGroupAsync()
    {
        var used = Groups.Select(g => g.ColorHex).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var color = Palette.GroupColors.FirstOrDefault(c => !used.Contains(c)) ?? Palette.GroupColors[Groups.Count % Palette.GroupColors.Count];
        var name = L.T("New group");
        for (var n = 2; Groups.Any(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)); n++) name = L.F("New group {0}", n);
        var group = await _shell.Repository.AddGroupAsync(name, null, color);
        var vm = new RosterGroupViewModel(this, group);
        Groups.Add(vm);
        vm.BeginRenameCommand.Execute(null);
        UpdateMembership();
    }

    internal async Task MoveGroupAsync(RosterGroupViewModel group, int delta)
    {
        var index = Groups.IndexOf(group);
        var target = Math.Clamp(index + delta, 0, Groups.Count - 1);
        if (index < 0 || target == index) return;
        Groups.Move(index, target);
        await _shell.Repository.ReorderGroupsAsync(Groups.Select(g => g.Id).ToList());
    }

    internal async Task DeleteGroupAsync(RosterGroupViewModel group)
    {
        var count = group.Entries.Count;
        var ok = await _shell.ConfirmAsync(L.F("Delete \"{0}\"?", group.Name),
            count == 0
                ? L.T("The group is empty.")
                : L.P("The group's {0} champion placement will be removed. Builds, matchups and notes are kept.", "The group's {0} champion placements will be removed. Builds, matchups and notes are kept.", count),
            L.T("Delete group"));
        if (!ok) return;
        var index = Groups.IndexOf(group);
        var snapshot = (group.Name, group.Role, group.ColorHex,
            Entries: group.Entries.Select(e => (e.ChampionId, e.Proficiency, e.Priority)).ToList());
        await _shell.Repository.DeleteGroupAsync(group.Id);
        Groups.Remove(group);
        OnRosterChanged();
        _shell.ShowToast(L.F("Deleted \"{0}\"", group.Name), ToastKind.Info, L.T("Undo"), async () =>
        {
            var restored = await _shell.Repository.AddGroupAsync(snapshot.Name, snapshot.Role, snapshot.ColorHex);
            foreach (var (championId, proficiency, priority) in snapshot.Entries)
                await _shell.Repository.AddEntryAsync(restored.Id, championId, proficiency, priority);
            var ids = Groups.Select(g => g.Id).ToList();
            ids.Insert(Math.Clamp(index, 0, ids.Count), restored.Id);
            await _shell.Repository.ReorderGroupsAsync(ids);
            await ReloadAsync();
            _shell.ShowToast(L.F("Restored \"{0}\"", snapshot.Name), ToastKind.Success);
        });
    }

    // ── The pool is a drop target: dropping a roster card here removes it from its group ──────────

    public bool CanAccept(IDragPayload payload) => payload is ChampionDragData { Origin: RosterEntryViewModel };

    public string? Describe(IDragPayload payload, bool copy) => payload switch
    {
        ChampionDragData { Origin: RosterEntryViewModel { IsSelected: true } } when SelectionCount > 1 => L.F("Remove {0} from the roster", SelectionCount),
        ChampionDragData { Origin: RosterEntryViewModel e } => L.F("Remove from {0}", e.Group.Name),
        _ => null,
    };

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is ChampionDragData { Origin: RosterEntryViewModel { IsSelected: true } } && SelectionCount > 1) _ = RemoveSelectionAsync();
        else if (payload is ChampionDragData { Origin: RosterEntryViewModel e }) _ = e.Group.RemoveAsync(e);
    }
}
