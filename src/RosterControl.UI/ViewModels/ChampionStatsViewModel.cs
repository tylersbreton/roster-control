using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The Champion stats page: every champion's base stats at a level (1–18) and OP.GG's win, pick and ban rates (in the
/// role filter's role, else each champion's main role), sortable by any column, with your roster's champions marked.
/// The top and bottom tenth of each column (among the champions shown) are coloured.
/// </summary>
public sealed partial class ChampionStatsViewModel : ObservableObject, IPage
{
    private const string PrefsKey = "stats.table";
    // Option keys, shown translated (ComboBox.tr): L.N("Any role"), L.N("Any class"), L.N("Melee and ranged"), L.N("Melee"), L.N("Ranged")
    public const string AnyRole = "Any role";
    public const string AnyClass = "Any class";
    public const string AnyRange = "Melee and ranged";
    public const string Melee = "Melee";
    public const string Ranged = "Ranged";

    private readonly IShell _shell;
    private readonly List<ChampionInfo> _champions;
    private HashSet<string> _roster = new(StringComparer.OrdinalIgnoreCase);
    private MetaIndex? _meta;
    private bool _restoring;

    public ChampionStatsViewModel(IShell shell)
    {
        _shell = shell;
        var game = shell.Game;
        _champions = game.Champions.Where(c => c.Stats is not null).ToList();
        ClassOptions = [AnyClass, .. _champions.SelectMany(c => c.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        RoleOptions = game.PositionsAvailable ? [AnyRole, .. PositionInfo.All.Select(p => p.DisplayName())] : [AnyRole];
        Columns = StatColumn.All.Select(c => new StatColumnHeader(c, SortBy)).ToList();

        _restoring = true;
        var prefs = shell.Preferences.Get(PrefsKey, new StatsPrefs());
        _level = Math.Clamp(prefs.Level, 1, ChampionMath.MaxLevel);
        _selectedRole = RoleOptions.Contains(prefs.Role) ? prefs.Role : AnyRole;
        _selectedClass = ClassOptions.Contains(prefs.Class) ? prefs.Class : AnyClass;
        _selectedRange = RangeOptions.Contains(prefs.Range) ? prefs.Range : AnyRange;
        _onlyRoster = prefs.OnlyRoster;
        _sortKey = prefs.Sort is { } key && (key == NameKey || StatColumn.All.Any(c => c.Key == key)) ? key : NameKey;
        _descending = prefs.Descending;
        RestoreMovers();
        _restoring = false;
        Refresh();
    }

    public string Title => L.T("Champion stats");
    public const string NameKey = "name";

    public IReadOnlyList<StatColumnHeader> Columns { get; }
    public IReadOnlyList<string> RoleOptions { get; }
    public IReadOnlyList<string> ClassOptions { get; }
    public IReadOnlyList<string> RangeOptions { get; } = [AnyRange, Melee, Ranged];

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelText))]
    private int _level;

    public string LevelText => L.F("Level {0}", Level);

    [ObservableProperty]
    private string _selectedRole;

    [ObservableProperty]
    private string _selectedClass;

    [ObservableProperty]
    private string _selectedRange;

    [ObservableProperty]
    private bool _onlyRoster;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameSortGlyph))]
    private string _sortKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameSortGlyph))]
    private bool _descending;

    public string NameSortGlyph => SortKey == NameKey ? (Descending ? " ▼" : " ▲") : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(IsEmpty))]
    private IReadOnlyList<ChampionStatRow> _rows = [];

    public string CountText => L.P("{0} champion", "{0} champions", Rows.Count);
    public bool IsEmpty => Rows.Count == 0;
    public bool HasActiveFilters => Search.Length > 0 || SelectedRole != AnyRole || SelectedClass != AnyClass || SelectedRange != AnyRange || OnlyRoster;

    // ── Phones: a list showing the stat it's sorted by, a sort picker, filters in a sheet, details in a sheet ──────

    /// <summary>What the phone list can be sorted by: the name, then every column.</summary>
    public IReadOnlyList<StatSortOption> SortOptions => _sortOptions ??=
        [new StatSortOption(NameKey, L.T("Name")), .. StatColumn.All.Select(c => new StatSortOption(c.Key, c.Header))];

    private IReadOnlyList<StatSortOption>? _sortOptions;

    public StatSortOption SelectedSortOption
    {
        get => SortOptions.FirstOrDefault(o => o.Key == SortKey) ?? SortOptions[0];
        set
        {
            if (value is null || value.Key == SortKey) return;
            SortBy(value.Key);
        }
    }

    /// <summary>The column the phone list shows beside each champion: the one it's sorted by (Health when by name).</summary>
    public string ShownHeader => StatColumn.All[ShownIndex].Header;

    private int ShownIndex => Math.Max(0, StatColumn.All.ToList().FindIndex(c => c.Key == SortKey));

    public string DirectionGlyph => Descending ? "arrow-down-wide-narrow" : "arrow-up-down";
    public string DirectionText => Descending ? (SortKey == NameKey ? "Z–A" : L.T("Highest")) : (SortKey == NameKey ? "A–Z" : L.T("Lowest"));

    [RelayCommand]
    private void ToggleDirection()
    {
        _restoring = true;
        Descending = !Descending;
        _restoring = false;
        Refresh();
    }

    /// <summary>The filters in use (not the search), as chips that remove them (phones).</summary>
    [ObservableProperty]
    private IReadOnlyList<FilterChip> _filterChips = [];

    private List<FilterChip> BuildFilterChips()
    {
        var chips = new List<FilterChip>();
        if (SelectedRole != AnyRole) chips.Add(new FilterChip(SelectedRole, () => SelectedRole = AnyRole));
        if (SelectedClass != AnyClass) chips.Add(new FilterChip(SelectedClass, () => SelectedClass = AnyClass));
        if (SelectedRange != AnyRange) chips.Add(new FilterChip(SelectedRange, () => SelectedRange = AnyRange));
        if (OnlyRoster) chips.Add(new FilterChip(L.T("In my roster"), () => OnlyRoster = false));
        return chips;
    }

    /// <summary>The champion whose stats are shown in a sheet (phones: tapping a row).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(DetailStats))]
    private ChampionStatRow? _detail;

    public bool HasDetail => Detail is not null;

    public IReadOnlyList<StatDetailRow> DetailStats => Detail is { } row
        ? StatColumn.All.Select((c, i) => new StatDetailRow(c.Header, row.Cells[i])).ToList()
        : [];

    [RelayCommand]
    private void ShowDetail(ChampionStatRow row) => Detail = row;

    [RelayCommand]
    private void OpenDetail()
    {
        if (Detail is not { } row) return;
        Detail = null;
        Open(row);
    }

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnLevelChanged(int value) => Refresh();
    partial void OnSelectedRoleChanged(string value)
    {
        Refresh();
        UpdateMovers();
    }
    partial void OnSelectedClassChanged(string value) => Refresh();
    partial void OnSelectedRangeChanged(string value) => Refresh();
    partial void OnOnlyRosterChanged(bool value) => Refresh();

    public async Task OnNavigatedToAsync()
    {
        var groups = await _shell.Repository.GetGroupsAsync();
        _roster = groups.SelectMany(g => g.Entries).Select(e => e.ChampionId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Refresh();
        var meta = await _shell.GetMetaIndexAsync();
        if (!ReferenceEquals(meta, _meta))
        {
            _meta = meta;
            Refresh();
        }
        await LoadMoversAsync();
    }

    [RelayCommand]
    private void LevelDown() => Level = Math.Max(1, Level - 1);

    [RelayCommand]
    private void LevelUp() => Level = Math.Min(ChampionMath.MaxLevel, Level + 1);

    [RelayCommand]
    private void SortByName() => SortBy(NameKey);

    /// <summary>Patch review's "Find alternatives": the role's champions, best OP.GG win rate first.</summary>
    internal void ShowBestInRole(Position role)
    {
        _restoring = true;
        SortKey = "winrate";
        Descending = true;
        _restoring = false;
        var name = role.DisplayName();
        if (RoleOptions.Contains(name) && SelectedRole != name) SelectedRole = name;
        else Refresh();
    }

    private void SortBy(string key)
    {
        _restoring = true;
        if (SortKey == key) Descending = !Descending;
        else
        {
            SortKey = key;
            // Big numbers first for stats, A–Z for names.
            Descending = key != NameKey;
        }
        _restoring = false;
        Refresh();
    }

    [RelayCommand]
    private void Open(ChampionStatRow row) => _shell.OpenChampion(row.Champion.Id, ChampionTab.Abilities);

    /// <summary>The table as shown (filters, sort and level) as a spreadsheet.</summary>
    internal string ToCsv() => CsvExports.Stats(Rows, Level);

    [RelayCommand]
    private Task ExportCsvAsync() => CsvExports.SaveAsync(_shell, L.T("Export champion stats"), L.F("Champion stats - level {0}", Level), ToCsv());

    [RelayCommand]
    private void ClearFilters()
    {
        _restoring = true;
        Search = "";
        SelectedRole = AnyRole;
        SelectedClass = AnyClass;
        SelectedRange = AnyRange;
        OnlyRoster = false;
        _restoring = false;
        Refresh();
    }

    private void Refresh()
    {
        if (_restoring) return;
        var game = _shell.Game;
        var role = PositionInfo.All.FirstOrDefault(p => p.DisplayName() == SelectedRole);
        var context = new StatContext(_meta, SelectedRole == AnyRole ? null : role);
        var visible = _champions.Where(c =>
            c.Matches(Search) &&
            (SelectedRole == AnyRole || c.Positions.Contains(role)) &&
            (SelectedClass == AnyClass || c.Tags.Contains(SelectedClass, StringComparer.OrdinalIgnoreCase)) &&
            (SelectedRange == AnyRange || (SelectedRange == Ranged) == c.Stats!.IsRanged) &&
            (!OnlyRoster || _roster.Contains(c.Id))).ToList();

        var blocks = visible.ToDictionary(c => c.Id, c => ChampionMath.Compute(c.Stats!, Level, []), StringComparer.OrdinalIgnoreCase);
        // The sorted values of each column, for colouring the top and bottom tenth (only with enough champions to compare).
        var sortedValues = StatColumn.All.ToDictionary(col => col.Key, col =>
            visible.Select(c => col.Value(c, blocks[c.Id], context)).OfType<double>().Order().ToArray());

        var rows = visible.Select(c => new ChampionStatRow(c, AssetUrls.ChampionSquare(game.Version, c.ImageFile), _roster.Contains(c.Id),
            StatColumn.All.Select(col => Cell(col, col.Value(c, blocks[c.Id], context), sortedValues[col.Key], c, context)).ToList())).ToList();

        IEnumerable<ChampionStatRow> sorted;
        if (SortKey == NameKey)
            sorted = Descending ? rows.OrderByDescending(r => r.Name, StringComparer.OrdinalIgnoreCase) : rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
        else
        {
            var index = StatColumn.All.ToList().FindIndex(c => c.Key == SortKey);
            // Champions without the stat (no mana) always go last.
            sorted = Descending
                ? rows.OrderBy(r => r.Cells[index].Value is null).ThenByDescending(r => r.Cells[index].Value).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                : rows.OrderBy(r => r.Cells[index].Value is null).ThenBy(r => r.Cells[index].Value).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
        }
        var shown = ShownIndex;
        Rows = sorted.Select(r => r with { ShownIndex = shown }).ToList();
        foreach (var h in Columns) h.SetSort(SortKey == h.Column.Key, Descending);
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(SelectedSortOption));
        OnPropertyChanged(nameof(ShownHeader));
        OnPropertyChanged(nameof(DirectionGlyph));
        OnPropertyChanged(nameof(DirectionText));
        FilterChips = BuildFilterChips();
        if (Detail is { } detail) Detail = Rows.FirstOrDefault(r => r.Champion.Id == detail.Champion.Id); // the new level's numbers
        _shell.Preferences.Set(PrefsKey, new StatsPrefs
        {
            Level = Level, Role = SelectedRole, Class = SelectedClass, Range = SelectedRange, OnlyRoster = OnlyRoster, Sort = SortKey, Descending = Descending,
        });
    }

    /// <summary>
    /// A cell; it's in the top tenth when the champions with at least this value are no more than a tenth of those shown
    /// (so a value shared by many champions, like 550 range, isn't highlighted), and likewise for the bottom tenth.
    /// </summary>
    internal static StatCell Cell(StatColumn column, double? value, double[] sorted, ChampionInfo champion, StatContext? context = null)
    {
        context ??= StatContext.None;
        if (value is not { } v) return new StatCell(null, "—", -1, column.MissingTip(champion, context));
        var tone = 0;
        if (sorted.Length >= 10)
        {
            var tenth = Math.Max(1, (int)Math.Floor(sorted.Length * 0.1));
            var atLeast = sorted.Length - LowerBound(sorted, v - 1e-9);
            var atMost = LowerBound(sorted, v + 1e-9);
            tone = atLeast <= tenth ? 1 : atMost <= tenth ? -1 : 0;
        }
        return new StatCell(v, column.Format(v), tone, column.IsMeta && context.Meta is { } meta && meta.RoleFor(champion.Id, context.Role) is { } r
            ? L.F("{0} in {1} ({2})", champion.Name, r.DisplayName(), MetaFormat.Source(meta))
            : "");
    }

    /// <summary>The number of values below <paramref name="value"/> in an ascending array.</summary>
    private static int LowerBound(double[] sorted, double value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (sorted[mid] < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    public sealed class StatsPrefs
    {
        public int Level { get; set; } = 1;
        public string Role { get; set; } = AnyRole;
        public string Class { get; set; } = AnyClass;
        public string Range { get; set; } = AnyRange;
        public bool OnlyRoster { get; set; }
        public string? Sort { get; set; }
        public bool Descending { get; set; }
    }
}

/// <summary>What a column's value can depend on besides the champion and level: OP.GG's numbers and the role filter.</summary>
/// <param name="Role">The role filter (null = each champion's main role).</param>
public sealed record StatContext(MetaIndex? Meta, Position? Role)
{
    public static readonly StatContext None = new(null, null);

    /// <summary>OP.GG's published numbers for the champion in the role (estimated roles have no pick or ban rate).</summary>
    public MetaStat? Stat(ChampionInfo champion) =>
        Meta is not null && Meta.RoleFor(champion.Id, Role) is { } r && Meta.Stat(champion.Id, r) is { Estimated: false } s ? s : null;
}

/// <summary>A numeric column of the stats table.</summary>
public sealed record StatColumn(string Key, string HeaderText, string TipText, Func<ChampionInfo, ChampionStatBlock, StatContext, double?> Value, Func<double, string> Format)
{
    /// <summary>Translated when shown (the columns are made once, in English).</summary>
    public string Header => L.T(HeaderText);
    public string Tip => L.T(TipText);

    private static string Whole(double v) => ChampionMath.Number(v, 0);
    private static string Percent(double v) => v.ToString("0.0", L.Culture) + "%";

    /// <summary>OP.GG's numbers (in percent), not base stats.</summary>
    public bool IsMeta => Key is "winrate" or "pickrate" or "banrate";

    public string MissingTip(ChampionInfo champion, StatContext context) => Key switch
    {
        _ when IsMeta && context.Meta is null => L.T("OP.GG's stats haven't been downloaded (check your internet connection)"),
        _ when IsMeta => context.Role is { } r ? L.F("OP.GG publishes no {0} stats for {1}", r.DisplayName(), champion.Name) : L.F("OP.GG has no stats for {0}", champion.Name),
        "mana" when champion.Stats is { } s => string.IsNullOrWhiteSpace(s.Resource) || s.Resource.Equals("None", StringComparison.OrdinalIgnoreCase) ? L.T("No resource") : L.T(s.Resource),
        // Data Dragon reports 0 for every champion since 16.22; the growth comes from Meraki, which may not have a new champion yet.
        "adgrowth" => L.T("Not published for this champion yet (AD below doesn't grow with level until it is)"),
        _ => "",
    };

    public static IReadOnlyList<StatColumn> All { get; } =
    [
        new("health", L.N("Health"), L.N("Health at this level"), (_, s, _) => s.Health, Whole),
        new("mana", L.N("Mana"), L.N("Mana at this level (champions with energy, fury or no resource show —)"),
            (c, s, _) => c.Stats!.Resource.Equals("Mana", StringComparison.OrdinalIgnoreCase) ? s.Mana : null, Whole),
        new("ad", L.N("AD"), L.N("Attack damage"), (_, s, _) => s.AttackDamage, v => ChampionMath.Number(v, 1)),
        new("as", L.N("Att. speed"), L.N("Attacks per second"), (_, s, _) => s.AttackSpeed, v => ChampionMath.Number(v, 3)),
        new("armor", L.N("Armor"), L.N("Armor"), (_, s, _) => s.Armor, v => ChampionMath.Number(v, 1)),
        new("mr", L.N("Magic res."), L.N("Magic resist"), (_, s, _) => s.MagicResist, v => ChampionMath.Number(v, 1)),
        new("ms", L.N("Move spd"), L.N("Move speed"), (_, s, _) => s.MoveSpeed, Whole),
        new("range", L.N("Range"), L.N("Attack range"), (_, s, _) => s.AttackRange, Whole),
        new("hpgrowth", L.N("HP / level"), L.N("Health gained per level"), (c, _, _) => c.Stats!.HealthPerLevel, Whole),
        new("adgrowth", L.N("AD / level"), L.N("Attack damage gained per level"), (c, _, _) => c.Stats!.AttackDamageGrowthUnknown ? null : c.Stats.AttackDamagePerLevel, v => ChampionMath.Number(v, 2)),
        new("winrate", L.N("Win rate"), L.N("OP.GG Emerald+ win rate in the role filter's role (else the champion's main role)"),
            (c, _, x) => x.Stat(c)?.WinRate * 100, Percent),
        new("pickrate", L.N("Pick rate"), L.N("OP.GG Emerald+ pick rate in the role filter's role (else the champion's main role)"),
            (c, _, x) => x.Stat(c)?.PickRate * 100, Percent),
        new("banrate", L.N("Ban rate"), L.N("OP.GG Emerald+ ban rate (any role)"),
            (c, _, x) => x.Stat(c)?.BanRate * 100, Percent),
    ];
}

/// <summary>A column header: click to sort by it (again to flip the order).</summary>
public sealed partial class StatColumnHeader(StatColumn column, Action<string> sort) : ObservableObject
{
    public StatColumn Column { get; } = column;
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

/// <param name="Tone">1 = in the top tenth of the column, −1 = bottom tenth (or no value), 0 = in between.</param>
public sealed record StatCell(double? Value, string Text, int Tone, string Tip)
{
    public bool IsHigh => Tone > 0;
    public bool IsLow => Tone < 0;
    public string? ToolTipText => Tip.Length > 0 ? Tip : null;
}

public sealed record ChampionStatRow(ChampionInfo Champion, string IconUrl, bool IsInRoster, IReadOnlyList<StatCell> Cells)
{
    /// <summary>The column a phone list shows (the one it's sorted by).</summary>
    public int ShownIndex { get; init; }

    public StatCell ShownCell => Cells[ShownIndex];

    public string Name => Champion.Name;
    public string ClassText => string.Join(" · ", Champion.Tags.Select(L.T));
    public string RangeText => Champion.Stats!.IsRanged ? L.T("Ranged") : L.T("Melee");
    public string Tip => IsInRoster ? L.F("{0} (in your roster) — open the Abilities tab", Name) : L.F("{0} — open the Abilities tab", Name);
}

/// <summary>A sort choice on phones (a picker rather than column headers).</summary>
public sealed record StatSortOption(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One of a champion's stats in the details sheet (phones).</summary>
public sealed record StatDetailRow(string Label, StatCell Cell);
