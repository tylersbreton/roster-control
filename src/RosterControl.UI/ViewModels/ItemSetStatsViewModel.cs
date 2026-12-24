using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;
using RosterControl.Core.Rules;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// An item set's base stats at every level, with or without the champion's own, its other benefits added up in a list
/// (ability power, haste, what passives can grant…) and its passives and actives (the build editor's Stats tab). With a
/// second set (the Compare page) it shows the differences instead: + or − per stat and level and per benefit, and the
/// passives and actives as a diff.
/// </summary>
public sealed partial class ItemSetStatsViewModel : ObservableObject
{
    private const string BasePrefsKey = "itemstats.base";
    private readonly IShell _shell;
    private readonly ItemSetSide _left;
    private readonly ItemSetSide? _right;

    public ItemSetStatsViewModel(IShell shell, bool compare = false)
    {
        _shell = shell;
        _includeBase = shell.Preferences.Get(BasePrefsKey, true);
        _left = new ItemSetSide(Refresh);
        if (compare) _right = new ItemSetSide(Refresh);
    }

    private GameDataSnapshot Game => _shell.Game;

    public bool IsCompare => _right is not null;
    public bool IsSingle => !IsCompare;

    /// <summary>The blocks the totals add up (the core block to start), one choice per block.</summary>
    public ObservableCollection<BlockChoiceViewModel> LeftBlocks => _left.Blocks;
    public ObservableCollection<BlockChoiceViewModel> RightBlocks => _right?.Blocks ?? [];
    public string LeftName => _left.Label;
    public string RightName => _right?.Label ?? "";

    /// <summary>Whether the champion's own stats are counted (a stat per level), or the items' alone.</summary>
    [ObservableProperty]
    private bool _includeBase;

    partial void OnIncludeBaseChanged(bool value)
    {
        _shell.Preferences.Set(BasePrefsKey, value);
        Refresh();
    }

    /// <summary>The level phones show (a slider in place of the table's 18 columns).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LevelText))]
    private int _level = ChampionMath.MaxLevel;

    partial void OnLevelChanged(int value) => Refresh();

    public string LevelText => L.F("Level {0}", Level);

    [RelayCommand]
    private void LevelDown() => Level = Math.Max(1, Level - 1);

    [RelayCommand]
    private void LevelUp() => Level = Math.Min(ChampionMath.MaxLevel, Level + 1);

    [ObservableProperty] private IReadOnlyList<string> _columns = [];
    [ObservableProperty] private IReadOnlyList<StatRowViewModel> _rows = [];
    [ObservableProperty] private IReadOnlyList<BenefitRowViewModel> _benefits = [];
    [ObservableProperty] private IReadOnlyList<AbilityLineViewModel> _abilities = [];
    [ObservableProperty] private string _goldText = "";
    [ObservableProperty] private string _note = "";
    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private bool _isPerLevel;

    public bool HasBenefits => Benefits.Count > 0;
    public bool HasAbilities => Abilities.Count > 0;
    public bool HasNote => Note.Length > 0;
    public bool ShowLevel => IsPerLevel;

    partial void OnBenefitsChanged(IReadOnlyList<BenefitRowViewModel> value) => OnPropertyChanged(nameof(HasBenefits));
    partial void OnAbilitiesChanged(IReadOnlyList<AbilityLineViewModel> value) => OnPropertyChanged(nameof(HasAbilities));
    partial void OnNoteChanged(string value) => OnPropertyChanged(nameof(HasNote));
    partial void OnIsPerLevelChanged(bool value) => OnPropertyChanged(nameof(ShowLevel));

    /// <summary>Sets the (left) item set: a champion's build, or nothing.</summary>
    public void SetLeft(string? championId, ItemSetData? items, string label = "") => Set(_left, championId, items, label);

    /// <summary>Sets the right item set of a comparison.</summary>
    public void SetRight(string? championId, ItemSetData? items, string label = "")
    {
        if (_right is not null) Set(_right, championId, items, label);
    }

    private void Set(ItemSetSide side, string? championId, ItemSetData? items, string label)
    {
        side.Set(Game.Champion(championId)?.Stats, items, label);
        OnPropertyChanged(nameof(LeftName));
        OnPropertyChanged(nameof(RightName));
        Refresh();
    }

    /// <summary>The items changed (an edit in the build editor): keeps the blocks chosen.</summary>
    public void ItemsChanged()
    {
        _left.Rebuild();
        _right?.Rebuild();
        Refresh();
    }

    internal void Refresh()
    {
        var left = _left.Summary(Game, IncludeBase);
        var right = _right?.Summary(Game, IncludeBase);
        HasItems = left is { IsEmpty: false } && (_right is null || right is { IsEmpty: false });
        if (!HasItems || left is null)
        {
            Columns = [];
            Rows = [];
            Benefits = [];
            Abilities = [];
            GoldText = "";
            Note = "";
            IsPerLevel = false;
            return;
        }
        var levels = right is null ? left.Levels : Math.Min(left.Levels, right.Levels);
        IsPerLevel = levels > 1;
        Columns = IsPerLevel ? Enumerable.Range(1, levels).Select(l => l.ToString(CultureInfo.InvariantCulture)).ToList() : [L.T("Every level")];
        if (right is null)
        {
            Rows = left.Lines.Where(l => l.IsShown).Select(l => StatRowViewModel.Single(l, levels, Level)).ToList();
            Benefits = left.Benefits.Select(BenefitRowViewModel.Single).ToList();
            Abilities = left.Abilities.Select(a => new AbilityLineViewModel(null, a)).ToList();
            GoldText = L.F("{0:N0} gold", left.Gold);
        }
        else
        {
            Rows = ItemSetStats.Pair(left.Lines, right.Lines).Select(p => StatRowViewModel.Compare(p.Left, p.Right, levels, Level)).ToList();
            Benefits = ItemSetStats.Pair(left.Benefits, right.Benefits).Select(p => BenefitRowViewModel.Compare(p.Left, p.Right)).ToList();
            Abilities = ItemSetStats.Diff(left.Abilities, right.Abilities).Select(d => new AbilityLineViewModel(d.Kind, d.Entry)).ToList();
            var gold = right.Gold - left.Gold;
            GoldText = L.F("{0:N0} gold", right.Gold) + " · " + (gold == 0 ? L.T("same cost") : gold > 0 ? L.F("{0:N0} gold more", gold) : L.F("{0:N0} gold less", -gold));
        }
        var notes = new List<string>();
        if (!IsPerLevel) notes.Add(IncludeBase ? L.T("No champion stats to add: the items' own stats, the same at every level.") : L.T("The items' own stats, the same at every level."));
        var missing = left.MissingItems + (right?.MissingItems ?? 0);
        if (missing > 0) notes.Add(L.P("{0} item no longer in the game isn't counted.", "{0} items no longer in the game aren't counted.", missing));
        // Tear items: by level they stack mana, then count as the item they become (an estimate).
        var upgrades = left.UpgradePlans.Concat(right?.UpgradePlans ?? []).DistinctBy(p => p.Item.Id).ToList();
        if (IsPerLevel && upgrades.Count > 0)
            notes.Add(string.Join(" ", upgrades.Select(p => L.F("{0} stacks mana from level {1} and counts as {2} from level {3}.", p.Item.Name, p.TearLevel, p.Upgrade.Name, p.Level)))
                      + L.T(" These levels are an estimate: the Tear at your first back, stacked about 6 levels later."));
        Note = string.Join(" ", notes);
    }
}

/// <summary>One item set being totalled: its champion, its blocks and which of them count.</summary>
internal sealed class ItemSetSide(Action changed)
{
    private ChampionStats? _champion;
    private ItemSetData? _items;

    public ObservableCollection<BlockChoiceViewModel> Blocks { get; } = [];
    public string Label { get; private set; } = "";

    public void Set(ChampionStats? champion, ItemSetData? items, string label)
    {
        _champion = champion;
        var sameSet = ReferenceEquals(items, _items);
        _items = items;
        Label = label;
        if (sameSet) Rebuild();
        else
        {
            Blocks.Clear();
            Rebuild();
        }
    }

    /// <summary>Matches the choices to the blocks; new blocks start unchecked, and the core block when none is chosen.</summary>
    public void Rebuild()
    {
        var blocks = _items?.Blocks ?? [];
        var checkedNames = Blocks.Where(b => b.IsChecked).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        var hadChoices = Blocks.Count > 0;
        Blocks.Clear();
        foreach (var block in blocks)
            Blocks.Add(new BlockChoiceViewModel(block, hadChoices && checkedNames.Contains(block.Name), changed));
        if (Blocks.Any(b => b.IsChecked)) return;
        var core = Blocks.FirstOrDefault(b => BuildSelection.IsCoreBlock(b.Name) && b.Block.Items.Count > 0) ?? Blocks.FirstOrDefault(b => b.Block.Items.Count > 0);
        core?.Check();
    }

    public ItemSetSummary? Summary(GameDataSnapshot game, bool includeBase) => _items is null
        ? null
        : ItemSetStats.Of(Blocks.Where(b => b.IsChecked).SelectMany(b => b.Block.Items), game, _champion, includeBase);
}

/// <summary>A block of the item set, counted in the totals or not.</summary>
public sealed partial class BlockChoiceViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _silent;

    internal BlockChoiceViewModel(ItemBlockData block, bool isChecked, Action changed)
    {
        Block = block;
        _isChecked = isChecked;
        _changed = changed;
    }

    public ItemBlockData Block { get; }
    public string Name => Block.Name;
    public string Text => Block.Items.Count == 0 ? Block.Name : $"{Block.Name} ({Block.Items.Count})";

    [ObservableProperty]
    private bool _isChecked;

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_silent) _changed();
    }

    /// <summary>Checks it without recounting (while the choices are being set up).</summary>
    internal void Check()
    {
        _silent = true;
        IsChecked = true;
        _silent = false;
    }
}

/// <summary>How a cell reads: a plain value, or a difference that's more, less or the same.</summary>
public enum CellTone
{
    Plain,
    More,
    Less,
    Same,
}

public sealed record StatCellViewModel(string Text, string Tip, CellTone Tone)
{
    public bool IsMore => Tone == CellTone.More;
    public bool IsLess => Tone == CellTone.Less;
    public bool IsSame => Tone == CellTone.Same;
    public bool HasTip => Tip.Length > 0;
}

/// <summary>A stat with a cell per level (or one cell), and the cell for the level phones show.</summary>
public sealed record StatRowViewModel(string Name, IReadOnlyList<StatCellViewModel> Cells, StatCellViewModel Current)
{
    private static string Name0(StatLine line) => L.T(line.Name);

    internal static StatRowViewModel Single(StatLine line, int levels, int level)
    {
        var cells = Enumerable.Range(1, levels).Select(l => new StatCellViewModel(line.Format(line.At(l)), "", CellTone.Plain)).ToList();
        return new StatRowViewModel(Name0(line), cells, cells[Math.Clamp(level, 1, levels) - 1]);
    }

    internal static StatRowViewModel Compare(StatLine? left, StatLine? right, int levels, int level)
    {
        var line = (left ?? right)!;
        StatCellViewModel Cell(int l)
        {
            double a = left?.At(l) ?? 0, b = right?.At(l) ?? 0;
            var delta = b - a;
            var tone = !line.Differs(delta) ? CellTone.Same : delta > 0 ? CellTone.More : CellTone.Less;
            return new StatCellViewModel(line.FormatDelta(delta), $"{line.Format(a)} → {line.Format(b)}", tone);
        }
        var cells = Enumerable.Range(1, levels).Select(Cell).ToList();
        return new StatRowViewModel(Name0(line), cells, cells[Math.Clamp(level, 1, levels) - 1]);
    }
}

/// <summary>
/// A benefit of the set: "+445 Ability Power" with the items that give it ("up to" for what passives can grant), or on
/// the Compare page its difference with both values.
/// </summary>
public sealed record BenefitRowViewModel(string Name, string ItemsText, string ValueText, StatCellViewModel? Change)
{
    public bool HasItems => ItemsText.Length > 0;
    public bool IsChange => Change is not null;
    public bool IsValue => Change is null;

    private static string Items(StatLine line, IEnumerable<string> names)
    {
        var list = string.Join(", ", names.Distinct());
        return line.FromPassive ? L.F("Passive · {0}", list) : list;
    }

    private static string Signed(StatLine line, double value) => line.FromPassive
        ? L.F("up to {0}", "+" + line.Format(value))
        : "+" + line.Format(value);

    internal static BenefitRowViewModel Single(StatLine line) =>
        new(L.T(line.Name), Items(line, line.ItemNames), Signed(line, line.At(1)), null);

    internal static BenefitRowViewModel Compare(StatLine? left, StatLine? right)
    {
        var line = (left ?? right)!;
        double a = left?.At(1) ?? 0, b = right?.At(1) ?? 0;
        var delta = b - a;
        var tone = !line.Differs(delta) ? CellTone.Same : delta > 0 ? CellTone.More : CellTone.Less;
        var name = line.FromPassive ? L.F("{0} (up to)", L.T(line.Name)) : L.T(line.Name);
        var cell = new StatCellViewModel(line.FormatDelta(delta), $"{line.Format(a)} → {line.Format(b)}", tone);
        return new BenefitRowViewModel(name, Items(line, (left?.ItemNames ?? []).Concat(right?.ItemNames ?? [])), "", cell);
    }
}

/// <summary>A passive or active as a bullet, or as a diff line (+ only in the right set, − only in the left).</summary>
public sealed record AbilityLineViewModel(DiffKind? Diff, SetAbility Entry)
{
    public string Mark => Diff switch
    {
        DiffKind.Added => "+",
        DiffKind.Removed => "−",
        DiffKind.Same => " ",
        _ => "•",
    };
    public bool IsAdded => Diff == DiffKind.Added;
    public bool IsRemoved => Diff == DiffKind.Removed;
    public string Name => Entry.Ability.Name.Length > 0 ? Entry.Ability.Name : Kind;
    public string Kind => Entry.Ability.Kind == ItemAbilityKind.Active ? L.T("Active") : L.T("Passive");
    public string Items => Entry.ItemsText;
    public string Text => Entry.Ability.Text;
    public bool HasText => Text.Length > 0;
    public string Tip => Diff switch
    {
        DiffKind.Added => L.T("Only in the second build"),
        DiffKind.Removed => L.T("Only in the first build"),
        DiffKind.Same => L.T("In both builds"),
        _ => "",
    };
}
