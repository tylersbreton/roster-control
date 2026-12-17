using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Items page: every shop item, filtered by stat (with optional minimums), effect, tier and map, sorted by any stat
/// (or per 1,000 gold), as tiles or a table, with gold efficiency, what changed this patch and the builds that use it.
/// </summary>
public sealed partial class ItemsViewModel : ObservableObject, IPage
{
    private const string PrefsKey = "items.filters";
    public const string AllTiers = "All tiers"; // shown translated (ComboBox.tr); L.N("All tiers"), L.N("Any map")
    public const string AnyMap = "Any map";
    public const string SummonersRift = "Summoner's Rift";
    public const string Aram = "ARAM";

    // Sort keys; a stat column's key sorts by that stat. Saved, so never renamed.
    internal const string CostKey = "Cost";
    internal const string NameKey = "Name";
    internal const string EfficiencyKey = "Gold efficiency";
    internal const string BuildsKey = "Used in builds";
    internal const string ChangedKey = "Changed this patch";

    private readonly IShell _shell;
    private readonly IReadOnlyDictionary<(string Name, bool IsPercent), StatGoldValue> _references;
    private readonly List<ItemTileViewModel> _all;
    private Dictionary<string, List<ItemUsage>> _usage = [];
    private bool _restoring;
    private bool _changesLoaded;

    public ItemsViewModel(IShell shell)
    {
        _shell = shell;
        var game = shell.Game;
        _references = GoldEfficiency.References(game);
        _all = game.ShopItems.Select(i => new ItemTileViewModel(i, game.Version, GoldEfficiency.Of(i, _references))).ToList();

        Columns = [.. MakeColumns(_all.SelectMany(t => t.Stats), passive: false), .. MakeColumns(_all.SelectMany(t => t.PassiveStats), passive: true)];
        StatColumns = Columns.Where(c => !c.FromPassive).ToList();
        StatFilters = StatColumns.Select(c => new ItemStatFilter(c, Refresh)).ToList();
        var effects = _all.SelectMany(t => t.Effects).ToHashSet();
        EffectFilters = ItemTraits.EffectInfo.Where(e => effects.Contains(e.Effect)).Select(e => new ItemEffectFilter(e.Effect, Refresh)).ToList();
        SortOptions =
        [
            new(CostKey, L.T("Cost")), new(NameKey, L.T("Name")), new(EfficiencyKey, L.T("Gold efficiency")), new(BuildsKey, L.T("Used in builds")),
            new(ChangedKey, L.T("Changed this patch")),
            .. Columns.Select(c => new StatSortOption(c.Key, c.SortLabel)),
        ];
        Headers = Columns.Select(c => new ItemColumnHeader(c, SortBy)).ToList();
        ColumnChoices = Columns.Select(c => new ItemColumnChoice(c, Refresh)).ToList();
        ReferenceText = L.T("Gold values from basic items: ") + string.Join(", ", _references.Values
            .OrderBy(r => ItemStatColumn.OrderOf(r.Name)).Select(r => r.Text)) + ".";

        _restoring = true;
        var prefs = shell.Preferences.Get(PrefsKey, new ItemFilterPrefs());
        _selectedTier = TierOptions.Contains(prefs.Tier) ? prefs.Tier : AllTiers;
        _selectedMap = MapOptions.Contains(prefs.Map) ? prefs.Map : SummonersRift;
        _sortKey = SortOptions.Any(o => o.Key == prefs.Sort) ? prefs.Sort : CostKey;
        _descending = prefs.Descending ?? DescendingByDefault(_sortKey);
        _perThousandGold = prefs.PerThousandGold;
        _isTableView = prefs.View == "table";
        _onlyInBuilds = prefs.OnlyInBuilds;
        _showModeItems = prefs.ModeItems;
        foreach (var f in StatFilters)
        {
            // Before 1.17 a stat was saved by name (Move Speed meant flat or %).
            f.IsOn = prefs.Stats.Contains(f.Column.Key) || prefs.Stats.Contains(f.Column.Name, StringComparer.OrdinalIgnoreCase);
            if (prefs.Minimums.TryGetValue(f.Column.Key, out var min)) f.MinimumText = min.ToString("0.##", L.Culture);
        }
        foreach (var f in EffectFilters) f.IsOn = prefs.Effects.Contains(f.Effect.ToString());
        IReadOnlyCollection<string> chosen = prefs.Columns ?? [.. DefaultColumns];
        foreach (var c in ColumnChoices) c.IsOn = chosen.Contains(c.Column.Key);
        _restoring = false;
        Refresh();
    }

    public string Title => L.T("Items");

    /// <summary>The stats shown, in this order; others (Gold Per 10 Seconds, old ARAM regen…) aren't.</summary>
    internal static readonly string[] StatOrder =
    [
        L.N("Attack Damage"), L.N("Ability Power"), L.N("Attack Speed"), L.N("Critical Strike Chance"), L.N("Critical Strike Damage"), L.N("Lethality"), L.N("Armor Penetration"),
        L.N("Magic Penetration"), L.N("Ability Haste"), L.N("Health"), L.N("Armor"), L.N("Magic Resist"), L.N("Mana"), L.N("Move Speed"), L.N("Life Steal"), L.N("Omnivamp"),
        L.N("Heal and Shield Power"), L.N("Tenacity"), L.N("Base Health Regen"), L.N("Base Mana Regen"),
    ];

    /// <summary>The table's columns until some are picked.</summary>
    private static readonly string[] DefaultColumns =
        ["Attack Damage", "Ability Power", "Attack Speed %", "Critical Strike Chance %", "Lethality", "Ability Haste", "Health", "Armor", "Magic Resist", "Move Speed"];

    private static List<ItemStatColumn> MakeColumns(IEnumerable<StatTotal> stats, bool passive)
    {
        var kinds = stats.Where(s => StatOrder.Contains(s.Name)).Select(s => (s.Name, s.IsPercent)).Distinct().ToList();
        return kinds
            .OrderBy(k => ItemStatColumn.OrderOf(k.Name)).ThenBy(k => k.IsPercent)
            .Select(k => new ItemStatColumn(k.Name, k.IsPercent, passive, BothForms: kinds.Contains((k.Name, !k.IsPercent))))
            .ToList();
    }

    public IReadOnlyList<string> TierOptions { get; } = [AllTiers, L.N("Legendary"), L.N("Epic"), L.N("Basic"), L.N("Boots"), L.N("Starter"), L.N("Consumables")];
    public IReadOnlyList<string> MapOptions { get; } = [SummonersRift, Aram, AnyMap];

    /// <summary>Every stat (the stat list's, then the passives'), as table columns and sorts.</summary>
    public IReadOnlyList<ItemStatColumn> Columns { get; }
    public IReadOnlyList<ItemStatColumn> StatColumns { get; }
    public IReadOnlyList<ItemStatFilter> StatFilters { get; }
    public IReadOnlyList<ItemEffectFilter> EffectFilters { get; }
    public bool HasEffectFilters => EffectFilters.Count > 0;
    public IReadOnlyList<StatSortOption> SortOptions { get; }
    public IReadOnlyList<ItemColumnHeader> Headers { get; }
    /// <summary>The table's column picker.</summary>
    public IReadOnlyList<ItemColumnChoice> ColumnChoices { get; }
    public string ReferenceText { get; }

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private string _selectedTier;

    [ObservableProperty]
    private string _selectedMap;

    [ObservableProperty]
    private bool _onlyInBuilds;

    /// <summary>Items sold only in Arena, ARAM events and other special modes (off by default).</summary>
    [ObservableProperty]
    private bool _showModeItems;

    [ObservableProperty]
    private string _sortKey;

    [ObservableProperty]
    private bool _descending;

    /// <summary>Stats per 1,000 gold (the cost) instead of per item, in the table and when sorting by a stat.</summary>
    [ObservableProperty]
    private bool _perThousandGold;

    /// <summary>A table with a column per stat instead of tiles (not on phones).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTileView), nameof(ShowPerThousandGold))]
    private bool _isTableView;

    public bool IsTileView
    {
        get => !IsTableView;
        set => IsTableView = !value;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(IsEmpty))]
    private IReadOnlyList<ItemTileViewModel> _tiles = [];

    /// <summary>The table's stat columns: the ones picked, the ones filtered by and the one sorted by.</summary>
    [ObservableProperty]
    private IReadOnlyList<ItemColumnHeader> _shownHeaders = [];

    public string CountText => L.P("{0} item", "{0} items", Tiles.Count);
    public bool IsEmpty => Tiles.Count == 0;

    public StatSortOption SelectedSortOption
    {
        get => SortOptions.FirstOrDefault(o => o.Key == SortKey) ?? SortOptions[0];
        set
        {
            if (value is null || value.Key == SortKey) return;
            _restoring = true;
            SortKey = value.Key;
            Descending = DescendingByDefault(value.Key);
            _restoring = false;
            Refresh();
        }
    }

    /// <summary>The stat sorted by, if any.</summary>
    public ItemStatColumn? SortColumn => Columns.FirstOrDefault(c => c.Key == SortKey);
    public bool IsStatSort => SortColumn is not null;
    public bool ShowPerThousandGold => IsStatSort || IsTableView;

    public string DirectionGlyph => Descending ? "arrow-down-wide-narrow" : "arrow-up-narrow-wide";
    public string DirectionText => SortKey == NameKey ? (Descending ? "Z–A" : "A–Z") : Descending ? L.T("Highest first") : L.T("Lowest first");
    public string NameHeaderText => L.T("ITEM") + Glyph(NameKey);
    public string CostHeaderText => L.T("COST") + Glyph(CostKey);
    public string EfficiencyHeaderText => L.T("GOLD EFF.") + Glyph(EfficiencyKey);
    private string Glyph(string key) => SortKey == key ? Descending ? " ▼" : " ▲" : "";

    private static bool DescendingByDefault(string key) => key != NameKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private ItemTileViewModel? _selected;

    public bool HasSelection => Selected is not null;

    [ObservableProperty]
    private ItemDetailsViewModel? _details;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEfficiency))]
    private IReadOnlyList<ItemWorthRow> _worthRows = [];

    public bool HasEfficiency => WorthRows.Count > 0;

    [ObservableProperty]
    private string _efficiencyText = "";

    [ObservableProperty]
    private string _unvaluedText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsage), nameof(UsageTitle))]
    private IReadOnlyList<ItemUsage> _usageRows = [];

    public bool HasUsage => UsageRows.Count > 0;
    public string UsageTitle => UsageRows.Count == 0 ? L.T("IN YOUR BUILDS") : L.F("IN YOUR BUILDS · {0}", UsageRows.Count);

    public bool HasActiveFilters => Search.Length > 0 || SelectedTier != AllTiers || SelectedMap != SummonersRift || OnlyInBuilds || ShowModeItems
        || StatFilters.Any(f => f.IsOn) || EffectFilters.Any(f => f.IsOn);

    /// <summary>The filters in use (not the search), as chips that remove them (phones).</summary>
    [ObservableProperty]
    private IReadOnlyList<FilterChip> _filterChips = [];

    private List<FilterChip> BuildFilterChips()
    {
        var chips = new List<FilterChip>();
        if (SelectedTier != AllTiers) chips.Add(new FilterChip(L.T(SelectedTier), () => SelectedTier = AllTiers));
        if (SelectedMap != SummonersRift) chips.Add(new FilterChip(L.T(SelectedMap), () => SelectedMap = SummonersRift));
        if (OnlyInBuilds) chips.Add(new FilterChip(L.T("In my builds"), () => OnlyInBuilds = false));
        if (ShowModeItems) chips.Add(new FilterChip(L.T("Special-mode items"), () => ShowModeItems = false));
        foreach (var f in StatFilters.Where(f => f.IsOn)) chips.Add(new FilterChip(f.ChipText, () => f.IsOn = false));
        foreach (var f in EffectFilters.Where(f => f.IsOn)) chips.Add(new FilterChip(f.Label, () => f.IsOn = false));
        return chips;
    }

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnSelectedTierChanged(string value) => Refresh();
    partial void OnSelectedMapChanged(string value) => Refresh();
    partial void OnOnlyInBuildsChanged(bool value) => Refresh();
    partial void OnShowModeItemsChanged(bool value) => Refresh();
    partial void OnPerThousandGoldChanged(bool value) => Refresh();
    partial void OnIsTableViewChanged(bool value) => Refresh();

    partial void OnSelectedChanged(ItemTileViewModel? oldValue, ItemTileViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
        ShowDetails();
    }

    /// <summary>The items as shown (filters and sort) as a spreadsheet.</summary>
    internal string ToCsv() => CsvExports.Items(Tiles, _usage, _shell.Game.PreviousPatch);

    [RelayCommand]
    private Task ExportCsvAsync() => CsvExports.SaveAsync(_shell, L.T("Export items"), L.F("Items - patch {0}", _shell.Game.Version), ToCsv());

    public async Task OnNavigatedToAsync()
    {
        // Builds may have changed since the last visit.
        var builds = await _shell.Repository.GetAllBuildsAsync();
        var game = _shell.Game;
        var usage = new Dictionary<string, List<ItemUsage>>();
        foreach (var b in builds.OrderBy(b => game.Champion(b.ChampionId)?.Name ?? b.ChampionId, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.SortOrder))
        {
            if (game.Champion(b.ChampionId) is not { } champion) continue;
            foreach (var block in b.Items.Blocks)
                foreach (var id in block.Items.Distinct())
                {
                    if (!usage.TryGetValue(id, out var list)) usage[id] = list = [];
                    if (list.Any(u => u.BuildId == b.Id)) continue;
                    list.Add(new ItemUsage(champion.Id, champion.Name, AssetUrls.ChampionSquare(game.Version, champion.ImageFile), b.Id, b.Name, block.Name));
                }
        }
        _usage = usage;
        foreach (var t in _all) t.BuildCount = usage.TryGetValue(t.Item.Id, out var u) ? u.Count : 0;
        Refresh();
        ShowDetails();
        await LoadChangesAsync();
    }

    /// <summary>Compares the items with the previous patch's (downloaded once; nothing is marked when it can't be).</summary>
    private async Task LoadChangesAsync()
    {
        if (_changesLoaded || _shell.Game.PreviousPatch is not { } previous) return;
        var before = await _shell.GameData.GetItemsForVersionAsync(previous, CancellationToken.None);
        if (before is null) return;
        _changesLoaded = true;
        ApplyChanges(previous, before);
    }

    /// <summary>Marks the items that are new or changed since <paramref name="previous"/>.</summary>
    internal void ApplyChanges(string previous, IReadOnlyDictionary<string, ItemInfo> before)
    {
        foreach (var t in _all)
            t.ChangeText = before.GetValueOrDefault(t.Item.Id) is { } old
                ? ItemCatalog.DescribeChange(old, t.Item) is { } change ? L.F("Changed since patch {0}: {1}", Patch(previous), change) : null
                : L.F("New since patch {0}", Patch(previous));
        Refresh();
        ShowDetails();
    }

    /// <summary>"16.23.1" → "16.23", as players say it.</summary>
    private static string Patch(string version) => string.Join('.', version.Split('.').Take(2));

    /// <summary>Selects an item (from search); clears filters that would hide it.</summary>
    public void Show(string itemId)
    {
        var tile = _all.FirstOrDefault(t => t.Item.Id == itemId);
        if (tile is null) return;
        if (!Tiles.Contains(tile))
        {
            ClearFilters();
            if (ItemCatalog.IsModeItem(tile.Item)) ShowModeItems = true;
        }
        Selected = tile;
    }

    [RelayCommand]
    private void Select(ItemTileViewModel tile) => Selected = tile;

    /// <summary>Back to the list (narrow screens show the details instead of the list).</summary>
    [RelayCommand]
    private void ClearSelection() => Selected = null;

    [RelayCommand]
    private void SelectFirst()
    {
        // An item named like the search before one that only mentions it in its text.
        var query = ChampionInfo.Normalize(Search.Trim());
        var first = Tiles.FirstOrDefault(t => query.Length > 0 && t.Item.SearchKey.Contains(query, StringComparison.Ordinal)) ?? Tiles.FirstOrDefault();
        if (first is not null) Selected = first;
    }

    [RelayCommand]
    private void OpenUsage(ItemUsage usage) => _shell.OpenChampion(usage.ChampionId, ChampionTab.Builds, buildId: usage.BuildId);

    [RelayCommand]
    private void ToggleDirection()
    {
        _restoring = true;
        Descending = !Descending;
        _restoring = false;
        Refresh();
    }

    /// <summary>A column header: sorts by it, or flips the order when it's already sorted by it.</summary>
    [RelayCommand]
    private void SortBy(string key)
    {
        _restoring = true;
        if (SortKey == key) Descending = !Descending;
        else
        {
            SortKey = key;
            Descending = DescendingByDefault(key);
        }
        _restoring = false;
        Refresh();
    }

    [RelayCommand]
    private void ResetColumns()
    {
        _restoring = true;
        foreach (var c in ColumnChoices) c.IsOn = DefaultColumns.Contains(c.Column.Key);
        _restoring = false;
        Refresh();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _restoring = true;
        Search = "";
        SelectedTier = AllTiers;
        SelectedMap = SummonersRift;
        OnlyInBuilds = false;
        ShowModeItems = false;
        foreach (var f in StatFilters)
        {
            f.IsOn = false;
            f.MinimumText = "";
        }
        foreach (var f in EffectFilters) f.IsOn = false;
        _restoring = false;
        Refresh();
    }

    private void Refresh()
    {
        if (_restoring) return;
        var query = ChampionInfo.Normalize(Search.Trim());
        var stats = StatFilters.Where(f => f.IsOn).ToList();
        var effects = EffectFilters.Where(f => f.IsOn).Select(f => f.Effect).ToList();
        var visible = _all.Where(t =>
            (query.Length == 0 || t.Item.SearchKey.Contains(query, StringComparison.Ordinal) || t.SearchText.Contains(query, StringComparison.Ordinal)) &&
            TierMatches(t.Item) &&
            (SelectedMap switch { SummonersRift => t.Item.OnSummonersRift, Aram => t.Item.OnAram, _ => true }) &&
            (ShowModeItems || !ItemCatalog.IsModeItem(t.Item)) &&
            (!OnlyInBuilds || t.BuildCount > 0) &&
            stats.All(f => t.Value(f.Column) is { } v && v >= (f.Minimum ?? double.Epsilon)) &&
            effects.All(t.Effects.Contains)).ToList();

        var sortColumn = SortColumn;
        var perGold = PerThousandGold;
        var ordered = SortKey switch
        {
            NameKey => Order(visible, t => t.Name),
            EfficiencyKey => Order(visible, t => t.Efficiency?.Percent),
            BuildsKey => Order(visible, t => t.BuildCount, t => t.Item.TotalGold),
            ChangedKey => Order(visible, t => t.IsChanged ? 1 : 0, t => t.Item.TotalGold),
            _ when sortColumn is not null => Order(visible, t => t.Value(sortColumn, perGold)),
            _ => Order(visible, t => t.Item.TotalGold),
        };

        // The table's columns: picked, filtered by or sorted by.
        var shown = Headers.Where((h, i) => ColumnChoices[i].IsOn || stats.Any(f => f.Column == h.Column) || h.Column == sortColumn).ToList();
        foreach (var h in Headers) h.SetSort(h.Column == sortColumn, Descending);
        // The top tenth of each column is highlighted, as on the Champion stats page.
        var tops = shown.ToDictionary(h => h.Column, h => TopTenth(visible.Select(t => t.Value(h.Column, perGold)).OfType<double>().ToList()));
        foreach (var t in visible)
        {
            // A new list only when a cell changed: each new list rebuilds the row's cells, which is slow on phones.
            var cells = shown.Select(h => t.Cell(h.Column, perGold, tops[h.Column])).ToList();
            if (!cells.SequenceEqual(t.Cells)) t.Cells = cells;
            t.SortValueText = sortColumn is null ? "" : t.Cell(sortColumn, perGold, double.MaxValue) is not { Value: not null } c ? "—"
                : perGold ? L.F("{0} {1} per 1k gold", c.Text, sortColumn.Short) : $"{c.Text} {sortColumn.Short}";
        }
        if (!shown.SequenceEqual(ShownHeaders)) ShownHeaders = shown;
        // Kept when nothing moved (a page visit refreshes): a new list regenerates every row.
        var tiles = ordered.ToList();
        if (!tiles.SequenceEqual(Tiles)) Tiles = tiles;

        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(SelectedSortOption));
        OnPropertyChanged(nameof(IsStatSort));
        OnPropertyChanged(nameof(ShowPerThousandGold));
        OnPropertyChanged(nameof(DirectionGlyph));
        OnPropertyChanged(nameof(DirectionText));
        OnPropertyChanged(nameof(NameHeaderText));
        OnPropertyChanged(nameof(CostHeaderText));
        OnPropertyChanged(nameof(EfficiencyHeaderText));
        FilterChips = BuildFilterChips();
        _shell.Preferences.Set(PrefsKey, new ItemFilterPrefs
        {
            Tier = SelectedTier,
            Map = SelectedMap,
            Sort = SortKey,
            Descending = Descending,
            PerThousandGold = PerThousandGold,
            View = IsTableView ? "table" : "tiles",
            OnlyInBuilds = OnlyInBuilds,
            ModeItems = ShowModeItems,
            Stats = stats.Select(f => f.Column.Key).ToList(),
            Minimums = stats.Where(f => f.Minimum is not null).ToDictionary(f => f.Column.Key, f => f.Minimum!.Value),
            Effects = effects.Select(e => e.ToString()).ToList(),
            Columns = ColumnChoices.Where(c => c.IsOn).Select(c => c.Column.Key).ToList(),
        });
    }

    /// <summary>Sorted by <paramref name="key"/> in the chosen direction; items without it last, then by name.</summary>
    private IEnumerable<ItemTileViewModel> Order<T>(IEnumerable<ItemTileViewModel> items, Func<ItemTileViewModel, T?> key, Func<ItemTileViewModel, int>? then = null)
    {
        var comparer = typeof(T) == typeof(string) ? (IComparer<T?>)(object)StringComparer.CurrentCultureIgnoreCase : Comparer<T?>.Default;
        var sorted = items.OrderBy(t => key(t) is null);
        sorted = Descending ? sorted.ThenByDescending(key, comparer) : sorted.ThenBy(key, comparer);
        if (then is not null) sorted = Descending ? sorted.ThenByDescending(then) : sorted.ThenBy(then);
        return sorted.ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    /// <summary>The smallest value in the top tenth (nothing is highlighted with fewer than 10 values).</summary>
    private static double TopTenth(List<double> values)
    {
        if (values.Count < 10) return double.MaxValue;
        values.Sort();
        return values[values.Count - Math.Max(1, values.Count / 10)];
    }

    private bool TierMatches(ItemInfo item) => SelectedTier switch
    {
        "Legendary" => item.Tier == ItemTier.Legendary,
        "Epic" => item.Tier == ItemTier.Epic,
        "Basic" => item.Tier == ItemTier.Basic,
        "Boots" => item.Tier == ItemTier.Boots,
        "Starter" => item.Tier == ItemTier.Starter,
        "Consumables" => item.Tier is ItemTier.Consumable or ItemTier.Trinket,
        _ => true,
    };

    private void ShowDetails()
    {
        if (Selected is not { } tile)
        {
            Details = null;
            WorthRows = [];
            UsageRows = [];
            EfficiencyText = "";
            UnvaluedText = "";
            return;
        }
        Details = new ItemDetailsViewModel(_shell.Game, tile.Item);
        if (tile.Efficiency is { } e)
        {
            WorthRows = e.Parts.Select(p => new ItemWorthRow(p.Stat.Text, ChampionMath.Number(p.Gold, 0) + " g")).ToList();
            EfficiencyText = L.F("Stats worth {0} of {1:N0} gold: {2} gold efficient", ChampionMath.Number(e.Worth, 0), e.Cost, e.PercentText);
            UnvaluedText = e.Unvalued.Count > 0 ? L.T("Not valued (no basic item gives only this): ") + string.Join(", ", e.Unvalued.Select(s => s.Text)) + L.T(". Passives aren't valued either.") : L.T("Passives aren't valued.");
        }
        else
        {
            WorthRows = [];
            EfficiencyText = "";
            UnvaluedText = "";
        }
        UsageRows = _usage.TryGetValue(tile.Item.Id, out var u) ? u : [];
    }

    public sealed class ItemFilterPrefs
    {
        public string Tier { get; set; } = AllTiers;
        public string Map { get; set; } = SummonersRift;
        public string Sort { get; set; } = CostKey;
        /// <summary>Null before 1.17: the sort's usual direction.</summary>
        public bool? Descending { get; set; }
        public bool PerThousandGold { get; set; }
        public string View { get; set; } = "tiles";
        public bool OnlyInBuilds { get; set; }
        /// <summary>Special-mode items shown (before 1.17 they always were; now off unless turned on).</summary>
        public bool ModeItems { get; set; }
        /// <summary>Stat column keys (before 1.17, stat names).</summary>
        public List<string> Stats { get; set; } = [];
        public Dictionary<string, double> Minimums { get; set; } = [];
        public List<string> Effects { get; set; } = [];
        /// <summary>The table's picked columns; null until changed (the defaults).</summary>
        public List<string>? Columns { get; set; }
    }
}

/// <summary>A stat as a table column, a sort and a filter: flat or percent, from the stat list or from passives.</summary>
/// <param name="BothForms">The stat comes both flat and in percent (Move Speed), so the percent one is marked.</param>
public sealed record ItemStatColumn(string Name, bool IsPercent, bool FromPassive, bool BothForms)
{
    /// <summary>Saved in preferences: "Move Speed %", "passive:Move Speed".</summary>
    public string Key => (FromPassive ? "passive:" : "") + Name + (IsPercent ? " %" : "");

    /// <summary>"AP", "MS %".</summary>
    public string Short => L.T(ItemStats.ShortName(Name)) + (BothForms && IsPercent ? " %" : "");

    public string Header => FromPassive ? L.F("{0} (passive)", Short) : Short;
    public string FullName => L.T(Name) + (BothForms && IsPercent ? " %" : "");
    public string SortLabel => FromPassive ? L.F("{0} from passives", FullName) : FullName;

    public string Tip => FromPassive
        ? L.F("{0} an item's passive grants, often for a while or under a condition (not part of its stats or gold value)", FullName)
        : FullName;

    internal static int OrderOf(string name) => Array.IndexOf(ItemsViewModel.StatOrder, name) is var i && i >= 0 ? i : 99;
}

/// <summary>A table column header: click to sort by it (again to flip the order).</summary>
public sealed partial class ItemColumnHeader(ItemStatColumn column, Action<string> sort) : ObservableObject
{
    public ItemStatColumn Column { get; } = column;
    public string Tip => L.F("{0} — click to sort", Column.Tip);

    [ObservableProperty]
    private string _text = column.Header;

    [ObservableProperty]
    private bool _isSorted;

    internal void SetSort(bool sorted, bool descending)
    {
        IsSorted = sorted;
        Text = Column.Header + (sorted ? descending ? " ▼" : " ▲" : "");
    }

    [RelayCommand]
    private void Sort() => sort(Column.Key);
}

/// <summary>A column in the table's column picker.</summary>
public sealed partial class ItemColumnChoice(ItemStatColumn column, Action changed) : ObservableObject
{
    public ItemStatColumn Column { get; } = column;
    public string Label => Column.FromPassive ? L.F("{0} from passives", Column.FullName) : Column.FullName;

    [ObservableProperty]
    private bool _isOn;

    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>An item tile on the Items page (also a table row).</summary>
public sealed partial class ItemTileViewModel : ObservableObject
{
    public ItemTileViewModel(ItemInfo item, string version, ItemEfficiency? efficiency)
    {
        Item = item;
        IconUrl = AssetUrls.Item(version, item.Id);
        Efficiency = efficiency;
        Stats = ItemStats.Parse(item.StatsDescription);
        PassiveStats = ItemTraits.PassiveStats(item.StatsDescription);
        Effects = ItemTraits.Effects(item);
        EffectsText = string.Join(" · ", ItemTraits.EffectInfo.Where(e => Effects.Contains(e.Effect)).Select(e => e.Effect.Name()));
        PassiveText = string.Join(", ", PassiveStats.OrderBy(s => ItemStatColumn.OrderOf(s.Name)).Select(s => s.Text));
        SearchText = ChampionInfo.Normalize(string.Join(" ", item.PlainText, Controls.RiotText.ToPlainText(item.Description), Controls.RiotText.ToPlainText(item.EnglishDescription)));
    }

    public ItemInfo Item { get; }
    public string Name => Item.Name;
    /// <summary>Everything the item says (summary, stats, passives, actives), in the app's language and English, for search.</summary>
    internal string SearchText { get; }
    public string IconUrl { get; }
    public string CostText => Item.TotalGold == 0 ? L.T("Free") : Item.TotalGold.ToString("N0", L.Culture);
    public ItemEfficiency? Efficiency { get; }
    public IReadOnlyList<StatTotal> Stats { get; }
    /// <summary>Stats its passives grant (kept apart: usually temporary or conditional).</summary>
    public IReadOnlyList<StatTotal> PassiveStats { get; }
    public IReadOnlySet<ItemEffect> Effects { get; }
    public string EffectsText { get; }
    public bool HasEffects => Effects.Count > 0;
    public IReadOnlyList<string> EffectNames => ItemTraits.EffectInfo.Where(e => Effects.Contains(e.Effect)).Select(e => e.Effect.Name()).ToList();
    public string PassiveText { get; }
    public bool HasPassiveStats => PassiveStats.Count > 0;
    public bool HasEfficiency => Efficiency is not null;
    public string EfficiencyText => Efficiency?.PercentText ?? "";
    public IBrush EfficiencyBrush => Palette.Hex(Efficiency?.Percent switch { >= 100 => Palette.Good, >= 85 => Palette.Gold, _ => Palette.Muted });
    public string Tooltip => (Efficiency is { } e ? L.F("{0} · {1} gold · {2} gold efficient", Name, CostText, e.PercentText) : L.F("{0} · {1} gold", Name, CostText))
        + (ChangeText is { } c ? "\n" + c : "");

    /// <summary>The item's amount of the column's stat (per 1,000 gold of its cost when asked); null when it has none.</summary>
    public double? Value(ItemStatColumn column, bool perThousandGold = false)
    {
        var total = (column.FromPassive ? PassiveStats : Stats).Where(s => s.Name == column.Name && s.IsPercent == column.IsPercent).Sum(s => s.Value);
        if (total == 0) return null;
        if (!perThousandGold) return total;
        return Item.TotalGold > 0 ? total * 1000 / Item.TotalGold : null;
    }

    internal StatCell Cell(ItemStatColumn column, bool perThousandGold, double top)
    {
        if (Value(column, perThousandGold) is not { } v) return new StatCell(null, "—", -1, "");
        var text = perThousandGold ? v.ToString(v >= 100 ? "N0" : "0.0", L.Culture) : new StatTotal(column.Name, v, column.IsPercent).ValueText;
        if (perThousandGold && column.IsPercent) text += "%";
        return new StatCell(v, text, v >= top ? 1 : 0, "");
    }

    /// <summary>The table row's stat cells (the shown columns).</summary>
    [ObservableProperty]
    private IReadOnlyList<StatCell> _cells = [];

    /// <summary>The value of the stat sorted by, on the tile ("60 AP").</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSortValue))]
    private string _sortValueText = "";

    public bool HasSortValue => SortValueText.Length > 0;

    /// <summary>What changed since the previous patch (or that it's new), else null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged), nameof(Tooltip))]
    private string? _changeText;

    public bool IsChanged => ChangeText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBuilds))]
    private int _buildCount;

    public bool HasBuilds => BuildCount > 0;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A stat filter chip: items with the stat, optionally at least <see cref="Minimum"/>.</summary>
public sealed partial class ItemStatFilter(ItemStatColumn column, Action changed) : ObservableObject
{
    public ItemStatColumn Column { get; } = column;
    public string Name => Column.FullName;
    public string Label => Column.Short;
    public string Tip => L.F("Items with {0} (pick several to combine; type a minimum after turning it on)", Column.FullName);

    /// <summary>"AP ≥ 60" (phones' filter chips).</summary>
    public string ChipText => Minimum is { } m ? $"{Column.Short} ≥ {m.ToString("0.##", L.Culture)}" : Column.Short;

    [ObservableProperty]
    private bool _isOn;

    /// <summary>Typed minimum; empty for any amount.</summary>
    [ObservableProperty]
    private string _minimumText = "";

    public double? Minimum =>
        double.TryParse(MinimumText.Trim().TrimEnd('%'), NumberStyles.Float, L.Culture, out var v) && v > 0 ? v : null;

    partial void OnIsOnChanged(bool value) => changed();

    partial void OnMinimumTextChanged(string value)
    {
        if (IsOn) changed();
    }
}

/// <summary>An effect filter chip (on-hit, shield…).</summary>
public sealed partial class ItemEffectFilter(ItemEffect effect, Action changed) : ObservableObject
{
    public ItemEffect Effect { get; } = effect;
    public string Label => Effect.Name();
    public string Tip => Effect.Tip();

    [ObservableProperty]
    private bool _isOn;

    partial void OnIsOnChanged(bool value) => changed();
}

public sealed record ItemWorthRow(string Stat, string Gold);

/// <summary>A build that uses the selected item.</summary>
public sealed record ItemUsage(string ChampionId, string ChampionName, string IconUrl, int BuildId, string BuildName, string BlockName)
{
    public string Text => $"{ChampionName} · {BuildName}";
    public string Detail => string.IsNullOrWhiteSpace(BlockName) ? "" : BlockName;
}
