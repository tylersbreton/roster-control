using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.UI.Controls;

namespace RosterControl.UI.ViewModels;

/// <summary>A tier list in the list switcher.</summary>
public sealed record TierListChoice(int Id, string Name, string Detail, bool IsActive);

/// <summary>
/// Tier lists: any number of named lists, each optionally for one role, with ranked rows (S–D to start; rename, add,
/// remove and recolour them). Champions are dragged from the pool into a row, between rows, or back to the pool; on
/// touch, tapping one asks which row. A champion is in at most one row of a list. Saved as you go.
/// </summary>
public sealed partial class TierListsViewModel : ObservableObject, IPage, IDropTarget
{
    private const string ActiveKey = "tierlists.active";
    private readonly IShell _shell;
    private readonly HashSet<string> _placed = new(StringComparer.OrdinalIgnoreCase);
    private List<TierList> _lists = [];
    private TierList? _current;
    private bool _loaded;

    public TierListsViewModel(IShell shell)
    {
        _shell = shell;
        Pool = new ChampionBrowserViewModel(shell.Game);
        Pool.ExtraFilter = t => !HidePlaced || !_placed.Contains(t.Id);
        Pool.ExtraFiltersActive = () => HidePlaced;
        Pool.ResetExtraFilters = () => HidePlaced = false;
        _hidePlaced = shell.Preferences.Get("tierlists.hidePlaced", true);
        Pool.Remember(shell.Preferences, "tierlists.pool");
        RoleChoices = new[] { new FilterOption(L.T("All roles"), null, iconKind: "layout-grid") }
            .Concat(PositionInfo.All.Select(p => new FilterOption(p.DisplayName(), p, AssetUrls.PositionIcon(p)))).ToList();
    }

    public string Title => L.T("Tier lists");
    public IShell Shell => _shell;
    public GameDataSnapshot Game => _shell.Game;
    public ChampionBrowserViewModel Pool { get; }
    public ObservableCollection<TierListChoice> Lists { get; } = [];
    public ObservableCollection<TierRowViewModel> Tiers { get; } = [];
    public IReadOnlyList<FilterOption> RoleChoices { get; }

    /// <summary>The list shown (null when there are none yet).</summary>
    public int? CurrentId => _current?.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty))]
    private bool _hasList;

    public bool ShowEmpty => !HasList && _loaded;

    [ObservableProperty]
    private string _listName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RoleLabel), nameof(RoleIconUrl), nameof(HasRole))]
    private Position? _listRole;

    public string RoleLabel => ListRole?.DisplayName() ?? L.T("All roles");
    public string? RoleIconUrl => ListRole is { } r ? AssetUrls.PositionIcon(r) : null;
    public bool HasRole => ListRole is not null;

    [ObservableProperty]
    private string _summary = "";

    /// <summary>The name typed for a new list (empty = "Tier list", numbered when taken).</summary>
    [ObservableProperty]
    private string _newListName = "";

    [ObservableProperty]
    private string _renameText = "";

    [ObservableProperty]
    private bool _hidePlaced;

    partial void OnHidePlacedChanged(bool value)
    {
        _shell.Preferences.Set("tierlists.hidePlaced", value);
        Pool.Refilter();
    }

    /// <summary>Narrow screens: the champion pool is open (a sheet).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PoolTitle))]
    private bool _showPool;

    /// <summary>The row the pool was opened for (a row's "Add champions"): tapping a champion toggles it there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PoolTitle), nameof(TapOpensPoolMenu))]
    private TierRowViewModel? _poolTarget;

    public string PoolTitle => PoolTarget is { } row ? L.F("Add to {0}", row.Name) : L.T("Add champions");

    /// <summary>Touch: tapping a pool champion asks which row, unless the pool was opened for one.</summary>
    public bool TapOpensPoolMenu => PoolTarget is null;

    partial void OnShowPoolChanged(bool value)
    {
        if (!value) PoolTarget = null;
    }

    partial void OnPoolTargetChanged(TierRowViewModel? value) => UpdatePlaced();

    [ObservableProperty]
    private bool _isNarrow;

    [RelayCommand]
    private void ShowView(string view) => ShowPool = view == "pool";

    [RelayCommand]
    private void AddChampionsTo(TierRowViewModel row)
    {
        PoolTarget = row;
        ShowPool = true;
    }

    // ── Loading and switching ────────────────────────────────────────────────────────────────────

    public async Task OnNavigatedToAsync()
    {
        if (_loaded) return;
        _loaded = true;
        await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        _lists = await _shell.Repository.GetTierListsAsync();
        var wanted = _shell.Preferences.Get<int?>(ActiveKey, null);
        Show(_lists.FirstOrDefault(l => l.Id == wanted) ?? _lists.FirstOrDefault());
        OnPropertyChanged(nameof(ShowEmpty));
    }

    /// <summary>Shows one list (the page is opened on it from a champion's tier pill).</summary>
    public async Task ShowListAsync(int listId)
    {
        await OnNavigatedToAsync();
        if (_current?.Id == listId) return;
        await _shell.Saves.FlushAsync();
        _lists = await _shell.Repository.GetTierListsAsync();
        if (_lists.FirstOrDefault(l => l.Id == listId) is { } list) Show(list);
    }

    private void Show(TierList? list)
    {
        _current = list;
        Tiers.Clear();
        HasList = list is not null;
        if (list is not null)
        {
            _shell.Preferences.Set<int?>(ActiveKey, list.Id);
            ListName = list.Name;
            RenameText = list.Name;
            ListRole = list.Role;
            foreach (var tier in list.Tiers) Tiers.Add(new TierRowViewModel(this, tier));
            // A list for one role shows that role's champions first; the filter can still be changed.
            if (list.Role is { } role) Pool.Role = role;
        }
        else
        {
            ListName = "";
            RenameText = "";
            ListRole = null;
        }
        PoolTarget = null;
        OnPropertyChanged(nameof(CurrentId));
        UpdatePlaced();
        UpdateChoices();
    }

    private void UpdateChoices()
    {
        Lists.Clear();
        foreach (var l in _lists)
        {
            var count = l.Tiers.Sum(t => t.Champions.Count);
            var detail = l.Role is { } role ? role.DisplayName() + " · " + count : count.ToString(L.Culture);
            Lists.Add(new TierListChoice(l.Id, l.Name, detail, l.Id == _current?.Id));
        }
    }

    /// <summary>Recomputes which champions are placed (pool checkmarks, "hide placed", the summary).</summary>
    internal void UpdatePlaced()
    {
        _placed.Clear();
        foreach (var row in Tiers)
            foreach (var c in row.Champions) _placed.Add(c.Id);
        var target = PoolTarget?.Champions.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Pool.All)
        {
            t.GroupCount = _placed.Contains(t.Id) ? 1 : 0;
            t.IsSelected = target?.Contains(t.Id) == true;
        }
        Summary = L.F("{0} in {1}", L.P("{0} champion", "{0} champions", _placed.Count), L.P("{0} tier", "{0} tiers", Tiers.Count));
        foreach (var row in Tiers) row.NotifyCount();
        if (HidePlaced) Pool.Refilter();
    }

    [RelayCommand]
    private async Task SwitchListAsync(TierListChoice choice)
    {
        if (choice.Id == _current?.Id) return;
        await _shell.Saves.FlushAsync();
        _lists = await _shell.Repository.GetTierListsAsync();
        Show(_lists.FirstOrDefault(l => l.Id == choice.Id) ?? _lists.FirstOrDefault());
    }

    /// <summary>A new list with S–D tiers. <paramref name="role"/>: a <see cref="Position"/> name, or null for any role.</summary>
    [RelayCommand]
    private async Task NewListAsync(string? role)
    {
        await _shell.Saves.FlushAsync();
        Position? position = Enum.TryParse<Position>(role, out var p) ? p : null;
        var name = NewListName.Trim();
        if (name.Length == 0) name = position is { } r ? L.F("{0} tier list", r.DisplayName()) : L.T("Tier list");
        var baseName = name;
        for (var n = 2; _lists.Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)); n++) name = $"{baseName} {n}";
        var list = await _shell.Repository.AddTierListAsync(name, position);
        NewListName = "";
        _lists = await _shell.Repository.GetTierListsAsync();
        Show(_lists.FirstOrDefault(l => l.Id == list.Id));
    }

    [RelayCommand]
    private void RenameList()
    {
        var name = RenameText.Trim();
        if (_current is null || name.Length == 0 || name == ListName) return;
        ListName = name.Length > Data.RosterRepository.TierListNameLength ? name[..Data.RosterRepository.TierListNameLength] : name;
        Save();
    }

    [RelayCommand]
    private void SetRole(FilterOption option)
    {
        if (_current is null) return;
        ListRole = option.Value as Position?;
        if (ListRole is { } role) Pool.Role = role;
        Save();
    }

    [RelayCommand]
    private async Task DeleteListAsync()
    {
        if (_current is not { } list) return;
        var count = _placed.Count;
        var ok = await _shell.ConfirmAsync(L.F("Delete \"{0}\"?", ListName),
            count == 0 ? L.T("The list is empty.") : L.P("Its {0} ranked champion will be removed.", "Its {0} ranked champions will be removed.", count),
            L.T("Delete list"));
        if (!ok) return;
        await _shell.Saves.FlushAsync();
        var snapshot = Snapshot();
        var index = _lists.FindIndex(l => l.Id == list.Id);
        await _shell.Repository.DeleteTierListAsync(list.Id);
        _lists = await _shell.Repository.GetTierListsAsync();
        Show(_lists.ElementAtOrDefault(Math.Max(0, index - 1)));
        _shell.ShowToast(L.F("Deleted \"{0}\"", snapshot.Name), ToastKind.Info, L.T("Undo"), async () =>
        {
            var restored = await _shell.Repository.RestoreTierListAsync(snapshot, index);
            _lists = await _shell.Repository.GetTierListsAsync();
            Show(_lists.FirstOrDefault(l => l.Id == restored.Id));
            _shell.ShowToast(L.F("Restored \"{0}\"", snapshot.Name), ToastKind.Success);
        });
    }

    // ── Rows ─────────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void AddTier()
    {
        if (_current is null) return;
        // The next letter after the last single-letter row (D → E), else a number.
        var last = Tiers.LastOrDefault()?.Name;
        var name = last is { Length: 1 } && char.IsLetter(last[0]) && last[0] is not ('Z' or 'z') ? ((char)(last[0] + 1)).ToString() : (Tiers.Count + 1).ToString(L.Culture);
        var used = Tiers.Select(t => t.ColorHex).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var color = TierRowViewModel.ColorChoices.FirstOrDefault(c => !used.Contains(c)) ?? Palette.Muted;
        var row = new TierRowViewModel(this, new TierData { Name = name, Color = color });
        Tiers.Add(row);
        Save();
        row.BeginRenameCommand.Execute(null);
    }

    internal void MoveRow(TierRowViewModel row, int delta)
    {
        var index = Tiers.IndexOf(row);
        var target = Math.Clamp(index + delta, 0, Tiers.Count - 1);
        if (index < 0 || target == index) return;
        Tiers.Move(index, target);
        Save();
    }

    internal async Task DeleteRowAsync(TierRowViewModel row)
    {
        if (row.Champions.Count > 0)
        {
            var ok = await _shell.ConfirmAsync(L.F("Delete tier \"{0}\"?", row.Name),
                L.P("Its {0} champion goes back to the pool.", "Its {0} champions go back to the pool.", row.Champions.Count), L.T("Delete tier"));
            if (!ok) return;
        }
        var index = Tiers.IndexOf(row);
        var snapshot = row.ToData();
        Tiers.Remove(row);
        if (ReferenceEquals(PoolTarget, row)) PoolTarget = null;
        Save();
        _shell.ShowToast(L.F("Deleted tier \"{0}\"", snapshot.Name), ToastKind.Info, L.T("Undo"), () =>
        {
            // Champions placed elsewhere since stay where they are now.
            snapshot.Champions.RemoveAll(_placed.Contains);
            Tiers.Insert(Math.Clamp(index, 0, Tiers.Count), new TierRowViewModel(this, snapshot));
            Save();
            return Task.CompletedTask;
        });
    }

    // ── Placing champions ─────────────────────────────────────────────────────────────────────────

    /// <summary>Puts a champion in a row (taking it out of any other), at <paramref name="index"/> or the end.</summary>
    public void Place(ChampionInfo champion, TierRowViewModel row, int? index = null)
    {
        if (!Tiers.Contains(row)) return;
        foreach (var other in Tiers)
            if (other.Find(champion.Id) is { } existing)
            {
                if (ReferenceEquals(other, row) && index is null) return; // already there
                var old = other.Champions.IndexOf(existing);
                other.Champions.Remove(existing);
                if (ReferenceEquals(other, row) && index is { } i && old < i) index = i - 1;
            }
        var item = new TierChampionViewModel(row, champion, AssetUrls.ChampionSquare(Game.Version, champion.ImageFile));
        row.Champions.Insert(Math.Clamp(index ?? row.Champions.Count, 0, row.Champions.Count), item);
        Save();
    }

    public void Remove(TierChampionViewModel item)
    {
        if (!item.Row.Champions.Remove(item)) return;
        Save();
    }

    /// <summary>The row a champion is in (null = unranked).</summary>
    public TierRowViewModel? RowOf(string championId) => Tiers.FirstOrDefault(r => r.Find(championId) is not null);

    /// <summary>A pool champion tapped or clicked: toggles it in the row the pool was opened for, else opens it.</summary>
    [RelayCommand]
    private void PoolTileClicked(ChampionTileViewModel tile)
    {
        if (PoolTarget is { } row)
        {
            if (row.Find(tile.Id) is { } item) Remove(item);
            else Place(tile.Champion, row);
            return;
        }
        OpenChampion(tile.Id);
    }

    public void OpenChampion(string championId)
    {
        var order = Tiers.SelectMany(r => r.Champions).Select(c => c.Id).ToList();
        _shell.OpenChampion(championId, null, order.Contains(championId, StringComparer.OrdinalIgnoreCase)
            ? new ChampionSequence(order, ListName, ListRole)
            : Pool.Sequence(L.T("Champion pool")));
    }

    // ── Saving ───────────────────────────────────────────────────────────────────────────────────

    private TierList Snapshot() => new()
    {
        Id = _current?.Id ?? 0,
        Name = ListName,
        Role = ListRole,
        Tiers = Tiers.Select(t => t.ToData()).ToList(),
        CreatedAt = _current?.CreatedAt ?? DateTimeOffset.UtcNow,
    };

    /// <summary>Saves the list shortly (edits in a row are batched) and refreshes what depends on it.</summary>
    internal void Save()
    {
        if (_current is null) return;
        var snapshot = Snapshot();
        _current.Name = snapshot.Name;
        _current.Role = snapshot.Role;
        _current.Tiers = snapshot.Tiers;
        _shell.Saves.Schedule(("tierlist", snapshot.Id), () => _shell.Repository.SaveTierListAsync(snapshot));
        UpdatePlaced();
        UpdateChoices();
    }

    // ── The pool is a drop target: dropping a ranked champion here takes it out of the list ──────

    public bool CanAccept(IDragPayload payload) => payload is ChampionDragData { Origin: TierChampionViewModel };

    public string? Describe(IDragPayload payload, bool copy) =>
        payload is ChampionDragData { Origin: TierChampionViewModel item } ? L.F("Remove from {0}", item.Row.Name) : null;

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is ChampionDragData { Origin: TierChampionViewModel item }) Remove(item);
    }
}

/// <summary>The tier a champion is in, in one tier list (a pill on the champion page).</summary>
public sealed record TierBadge(int ListId, string ListName, string TierName, string ColorHex)
{
    public IBrush Accent => Palette.Hex(ColorHex);
    public string Tip => L.F("{0} in {1} · open the tier list", TierName, ListName);

    /// <summary>The champion's tier in each list that ranks it, in list order.</summary>
    public static IReadOnlyList<TierBadge> For(IEnumerable<TierList> lists, string championId) =>
        lists.SelectMany(l => l.Tiers
                .Where(t => t.Champions.Contains(championId, StringComparer.OrdinalIgnoreCase))
                .Take(1)
                .Select(t => new TierBadge(l.Id, l.Name, t.Name, t.Color)))
            .ToList();
}

/// <summary>One row of the tier list shown (a drop zone).</summary>
public sealed partial class TierRowViewModel : ObservableObject, IDropTarget
{
    private readonly TierListsViewModel _owner;
    /// <summary>Champions saved in the row that this patch doesn't have (kept, not shown).</summary>
    private readonly List<string> _unknown = [];

    public TierRowViewModel(TierListsViewModel owner, TierData data)
    {
        _owner = owner;
        _name = data.Name;
        _colorHex = data.Color;
        foreach (var id in data.Champions)
        {
            if (owner.Game.Champion(id) is { } champion)
                Champions.Add(new TierChampionViewModel(this, champion, AssetUrls.ChampionSquare(owner.Game.Version, champion.ImageFile)));
            else _unknown.Add(id);
        }
    }

    public TierListsViewModel Owner => _owner;
    public ObservableCollection<TierChampionViewModel> Champions { get; } = [];

    /// <summary>The colours a row can have: the default tiers' and the group colours.</summary>
    public static IReadOnlyList<string> ColorChoices { get; } =
        TierList.DefaultTiers().Select(t => t.Color).Concat(Palette.GroupColors).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public IReadOnlyList<string> Colors => ColorChoices;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Accent), nameof(AccentSoft))]
    private string _colorHex;

    public IBrush Accent => Palette.Hex(ColorHex);
    public IBrush AccentSoft => Palette.Soft(ColorHex, 0x22);

    [ObservableProperty]
    private bool _isEditing;

    [ObservableProperty]
    private string _editName = "";

    public bool IsEmpty => Champions.Count == 0;
    public string CountText => Champions.Count.ToString(L.Culture);
    public bool IsFirst => _owner.Tiers.FirstOrDefault() == this;
    public bool IsLast => _owner.Tiers.LastOrDefault() == this;

    internal void NotifyCount()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsFirst));
        OnPropertyChanged(nameof(IsLast));
    }

    public TierChampionViewModel? Find(string championId) =>
        Champions.FirstOrDefault(c => string.Equals(c.Id, championId, StringComparison.OrdinalIgnoreCase));

    public TierData ToData() => new() { Name = Name, Color = ColorHex, Champions = [.. Champions.Select(c => c.Id), .. _unknown] };

    [RelayCommand]
    private void BeginRename()
    {
        EditName = Name;
        IsEditing = true;
    }

    [RelayCommand]
    private void CommitRename()
    {
        if (!IsEditing) return;
        IsEditing = false;
        var name = (EditName ?? "").Trim();
        if (name.Length > Data.RosterRepository.TierNameLength) name = name[..Data.RosterRepository.TierNameLength];
        if (name.Length == 0 || name == Name) return;
        Name = name;
        _owner.Save();
    }

    [RelayCommand]
    private void CancelRename()
    {
        IsEditing = false;
        EditName = Name;
    }

    [RelayCommand]
    private void SetColor(string hex)
    {
        if (string.Equals(hex, ColorHex, StringComparison.OrdinalIgnoreCase)) return;
        ColorHex = hex;
        _owner.Save();
    }

    [RelayCommand]
    private void MoveUp() => _owner.MoveRow(this, -1);

    [RelayCommand]
    private void MoveDown() => _owner.MoveRow(this, 1);

    [RelayCommand]
    private void Clear()
    {
        if (Champions.Count == 0) return;
        var removed = Champions.ToList();
        Champions.Clear();
        _owner.Save();
        _owner.Shell.ShowToast(L.F("Cleared \"{0}\"", Name), ToastKind.Info, L.T("Undo"), () =>
        {
            foreach (var c in removed.Where(c => _owner.RowOf(c.Id) is null)) Champions.Add(c);
            _owner.Save();
            return Task.CompletedTask;
        });
    }

    [RelayCommand]
    private Task DeleteAsync() => _owner.DeleteRowAsync(this);

    [RelayCommand]
    private void AddChampions() => _owner.AddChampionsToCommand.Execute(this);

    // ── Drop target ──────────────────────────────────────────────────────────────────────────────

    public bool CanAccept(IDragPayload payload) => payload is ChampionDragData;

    public string? Describe(IDragPayload payload, bool copy)
    {
        if (payload is not ChampionDragData data) return null;
        if (data.Origin is TierChampionViewModel item && ReferenceEquals(item.Row, this)) return L.T("Reorder");
        return _owner.RowOf(data.Champion.Id) is null ? L.F("Add to {0}", Name) : L.F("Move to {0}", Name);
    }

    public void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy)
    {
        if (payload is not ChampionDragData data) return;
        int? index = relativeTo is TierChampionViewModel other && Champions.Contains(other) ? Champions.IndexOf(other) + (after ? 1 : 0) : null;
        if (data.Origin is TierChampionViewModel item && ReferenceEquals(item.Row, this))
        {
            var old = Champions.IndexOf(item);
            var to = index ?? Champions.Count;
            if (to > old) to--;
            to = Math.Clamp(to, 0, Champions.Count - 1);
            if (old < 0 || to == old) return;
            Champions.Move(old, to);
            _owner.Save();
            return;
        }
        _owner.Place(data.Champion, this, index);
    }
}

/// <summary>A champion placed in a tier.</summary>
public sealed partial class TierChampionViewModel : ObservableObject
{
    public TierChampionViewModel(TierRowViewModel row, ChampionInfo champion, string iconUrl)
    {
        Row = row;
        Champion = champion;
        IconUrl = iconUrl;
        DragData = new ChampionDragData(champion, iconUrl, this);
    }

    public TierRowViewModel Row { get; }
    public ChampionInfo Champion { get; }
    public string Id => Champion.Id;
    public string Name => Champion.Name;
    public string IconUrl { get; }
    public ChampionDragData DragData { get; }

    [RelayCommand]
    private void Open() => Row.Owner.OpenChampion(Id);

    [RelayCommand]
    private void Remove() => Row.Owner.Remove(this);
}
