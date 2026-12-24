using System.Globalization;
using System.Text.RegularExpressions;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

public enum ItemAbilityKind
{
    Passive,
    Active,
}

/// <summary>
/// One passive or active of an item ("Spellblade: After using an Ability, your next Attack…"), in the game data's
/// language. <see cref="Key"/> is its English name and text, the same in every language, so two sets can be compared.
/// </summary>
public sealed record ItemAbility(ItemAbilityKind Kind, string Name, string Text, string Key);

/// <summary>A passive or active of an item set, with the items that have it (unique passives don't stack).</summary>
public sealed record SetAbility(ItemAbility Ability, IReadOnlyList<string> Items)
{
    public string ItemsText => string.Join(", ", Items);
}

public enum DiffKind
{
    Same,
    Removed,
    Added,
}

/// <summary>One line of a diff between two sets' passives and actives.</summary>
public sealed record AbilityDiff(DiffKind Kind, SetAbility Entry);

public enum StatUnit
{
    /// <summary>A whole number: health, armor, lethality.</summary>
    Number,
    Percent,
    /// <summary>Attacks per second.</summary>
    Rate,
}

/// <summary>
/// One stat of an item set: a value at each level 1–18 (with the champion's base stats) or one value for every level
/// (the items alone). <paramref name="Name"/> is English, translated when shown.
/// </summary>
/// <param name="IsShown">False for a stat no item adds to (bonus mana for a champion without mana): left out unless the other set has it.</param>
/// <param name="Items">The items that give it (benefits).</param>
/// <param name="FromPassive">Granted by a passive, usually for a while or under a condition: the most it gives.</param>
public sealed record StatLine(string Key, string Name, IReadOnlyList<double> Values, StatUnit Unit, bool IsShown = true,
    IReadOnlyList<string>? Items = null, bool FromPassive = false)
{
    public IReadOnlyList<string> ItemNames => Items ?? [];

    public bool IsPerLevel => Values.Count > 1;

    /// <summary>The value at <paramref name="level"/> (the one value when it's the same at every level).</summary>
    public double At(int level) => Values.Count == 1 ? Values[0] : Values[Math.Clamp(level, 1, Values.Count) - 1];

    public string Format(double value) => Unit switch
    {
        StatUnit.Rate => value.ToString("0.000", CultureInfo.InvariantCulture),
        StatUnit.Percent => StatTotal.Format(value) + "%",
        _ => Math.Round(value).ToString("N0", CultureInfo.InvariantCulture),
    };

    /// <summary>"+45", "−12", "+0.125", "+5%"; "0" when the same (after rounding).</summary>
    public string FormatDelta(double delta)
    {
        var text = Format(Math.Abs(delta));
        if (text.TrimEnd('%').All(c => c is '0' or '.' or ',')) return "0";
        return (delta > 0 ? "+" : "−") + text;
    }

    /// <summary>Whether the difference shows as a number other than 0.</summary>
    public bool Differs(double delta) => FormatDelta(delta) != "0";
}

/// <summary>
/// What a set of items adds up to for a champion: gold, the base stats (health, mana, attack damage, armor, magic
/// resist, attack speed, move speed: the champion's own at every level plus the items', or the items' alone), every
/// other benefit added up in a list (ability power, haste, penetration…, and what passives can grant, which is often
/// conditional), and the items' passives and actives.
/// </summary>
/// <param name="Levels">18 with the champion's base stats, 1 for the items alone (the same at every level).</param>
/// <param name="Lines">The base stats.</param>
/// <param name="Benefits">Everything else, one value each, never added to the base stats: the items' other stats, then passives'.</param>
public sealed record ItemSetSummary(
    int Gold,
    int ItemCount,
    int MissingItems,
    int Levels,
    IReadOnlyList<StatLine> Lines,
    IReadOnlyList<StatLine> Benefits,
    IReadOnlyList<SetAbility> Abilities,
    IReadOnlyList<UpgradePlan>? Upgrades = null)
{
    public bool IsEmpty => ItemCount == 0;

    /// <summary>The set's Tear items and when they're estimated to transform (counted in the base stats by level).</summary>
    public IReadOnlyList<UpgradePlan> UpgradePlans => Upgrades ?? [];
}

/// <summary>Item set totals level by level, item passives and actives, and the differences between two sets.</summary>
public static partial class ItemSetStats
{
    [GeneratedRegex("<stats>.*?</stats>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StatsBlock();

    [GeneratedRegex("<rules>.*?</rules>|<flavorText>.*?</flavorText>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Notes();

    // A passive or active heading starts a line (after a line break, a list mark or the stat list); the same tag in a
    // sentence ("Takedowns grant <passive>Glory</passive>") only mentions it.
    [GeneratedRegex(@"(?<=(?:<br\s*/?>|<li>|<mainText>|^)\s*)<(passive|active)>(.*?)</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Heading();

    [GeneratedRegex(@"<br\s*/?>|<li>", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>The item's passives and actives, in the game data's language (English where the two don't line up).</summary>
    public static IReadOnlyList<ItemAbility> Abilities(ItemInfo item)
    {
        var english = Sections(item.StatsDescription);
        var shown = item.EnglishDescription is null ? english : Sections(item.Description);
        var aligned = shown.Count == english.Count && shown.Zip(english).All(p => p.First.Kind == p.Second.Kind);
        return english.Select((e, i) =>
        {
            var s = aligned ? shown[i] : e;
            return new ItemAbility(e.Kind, s.Name, s.Text, $"{e.Kind}|{e.Name}|{e.Text}");
        }).ToList();
    }

    private static List<(ItemAbilityKind Kind, string Name, string Text)> Sections(string? description)
    {
        var list = new List<(ItemAbilityKind, string, string)>();
        if (string.IsNullOrEmpty(description)) return list;
        var text = Notes().Replace(StatsBlock().Replace(description, "<br>"), " ");
        var headings = Heading().Matches(text);
        for (var i = 0; i < headings.Count; i++)
        {
            var m = headings[i];
            var end = i + 1 < headings.Count ? headings[i + 1].Index : text.Length;
            var name = Plain(m.Groups[2].Value).TrimEnd(':', '-', ' ').Trim();
            var body = Plain(text[(m.Index + m.Length)..end]).TrimStart(':', ' ');
            var kind = m.Groups[1].Value.Equals("active", StringComparison.OrdinalIgnoreCase) ? ItemAbilityKind.Active : ItemAbilityKind.Passive;
            if (name.Length > 0 || body.Length > 0) list.Add((kind, name, body));
        }
        return list;
    }

    private static string Plain(string html) => Spaces().Replace(Tag().Replace(Breaks().Replace(html, " "), ""), " ").Trim();

    /// <summary>The stats a champion has at level 1 and grows (or keeps) with levels; the rest are benefits.</summary>
    private static readonly HashSet<string> BaseStatNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Health", "Mana", "Attack Damage", "Armor", "Magic Resist", "Attack Speed", "Move Speed",
    };

    /// <summary>Whether an item stat is one of the champion's base stats (shown by level) rather than a benefit.</summary>
    public static bool IsBaseStat(string name) => BaseStatNames.Contains(name.Trim());

    /// <summary>
    /// What <paramref name="itemIds"/> add up to for <paramref name="champion"/>. With <paramref name="includeBase"/> and
    /// a champion, the base stats are the champion's at each level plus the items'; otherwise the items' alone. By level,
    /// Tear items stack mana and then count as the item they become (<paramref name="upgrades"/>, else the estimate), and
    /// the passives and actives include the upgraded item's.
    /// </summary>
    public static ItemSetSummary Of(IEnumerable<string> itemIds, GameDataSnapshot game, ChampionStats? champion, bool includeBase,
        IReadOnlyDictionary<string, UpgradePlan>? upgrades = null)
    {
        var ids = itemIds.ToList();
        var totals = ItemStats.Sum(ids, game);
        var items = ids.Select(game.Item).OfType<ItemInfo>().ToList();
        var plans = upgrades ?? ItemUpgrades.DefaultPlans(items, game);
        var sources = Sources(items);
        var withBase = includeBase && champion is not null;
        Func<int, IReadOnlyList<StatTotal>> statsAt = plans.Count == 0
            ? _ => totals.Stats
            : level => items.SelectMany(i => BuildCalculator.StatsOf(i, level, plans)).ToList();
        var lines = withBase ? WithBase(champion!, statsAt) : ItemsAlone(totals.Stats.Where(s => IsBaseStat(s.Name)), sources);
        var benefits = ItemsAlone(totals.Stats.Where(s => !IsBaseStat(s.Name)), sources).Concat(PassiveStatLines(items)).ToList();
        var upgraded = items.Select(i => plans.TryGetValue(i.Id, out var p) ? p.Upgrade : null).OfType<ItemInfo>();
        return new ItemSetSummary(totals.Gold, totals.ItemCount, totals.MissingItems, withBase ? ChampionMath.MaxLevel : 1, lines, benefits,
            SetAbilities([.. items, .. upgraded]), items.Select(i => plans.GetValueOrDefault(i.Id)).OfType<UpgradePlan>().DistinctBy(p => p.Item.Id).ToList());
    }

    /// <summary>The items listing each stat, by stat.</summary>
    private static Dictionary<string, List<string>> Sources(IReadOnlyList<ItemInfo> items)
    {
        var sources = new Dictionary<string, List<string>>();
        foreach (var item in items)
            foreach (var s in BuildCalculator.StatsOf(item))
            {
                var key = ItemKey(s);
                if (!sources.TryGetValue(key, out var names)) sources[key] = names = [];
                if (!names.Contains(item.Name)) names.Add(item.Name);
            }
        return sources;
    }

    private static List<StatLine> ItemsAlone(IEnumerable<StatTotal> stats, IReadOnlyDictionary<string, List<string>> sources) =>
        stats.Select(s => new StatLine(ItemKey(s), s.Name, [s.Value], s.IsPercent ? StatUnit.Percent : StatUnit.Number,
            Items: sources.GetValueOrDefault(ItemKey(s)))).ToList();

    private static string ItemKey(StatTotal s) => $"item:{s.Name}|{(s.IsPercent ? "%" : "")}".ToLowerInvariant();

    private static List<StatLine> WithBase(ChampionStats champion, Func<int, IReadOnlyList<StatTotal>> statsAt)
    {
        var blocks = Enumerable.Range(1, ChampionMath.MaxLevel).Select(level => ChampionMath.Compute(champion, level, statsAt(level))).ToList();
        var lines = new List<StatLine>();
        void Add(string key, string name, Func<ChampionStatBlock, double> value, StatUnit unit, bool always = true)
        {
            var values = blocks.Select(value).ToList();
            lines.Add(new StatLine(key, name, values, unit, always || values.Any(v => Math.Abs(v) > 1e-9)));
        }
        var usesMana = champion.Resource.Equals("Mana", StringComparison.OrdinalIgnoreCase);

        Add("stat:health", L.N("Health"), b => b.Health, StatUnit.Number);
        // A champion without mana (energy, fury…) shows only the mana items add, if any.
        if (usesMana) Add("stat:mana", L.N("Mana"), b => b.Mana, StatUnit.Number);
        else Add("stat:mana", L.N("Mana"), b => b.BonusMana, StatUnit.Number, always: false);
        Add("stat:ad", L.N("Attack Damage"), b => b.AttackDamage, StatUnit.Number);
        Add("stat:armor", L.N("Armor"), b => b.Armor, StatUnit.Number);
        Add("stat:mr", L.N("Magic Resist"), b => b.MagicResist, StatUnit.Number);
        Add("stat:as", L.N("Attack Speed"), b => b.AttackSpeed, StatUnit.Rate);
        Add("stat:ms", L.N("Move Speed"), b => b.MoveSpeed, StatUnit.Number);
        return lines;
    }

    /// <summary>The stats the items' passives can grant, added up over different items ("up to"), with the items.</summary>
    private static List<StatLine> PassiveStatLines(IReadOnlyList<ItemInfo> items)
    {
        var sums = new Dictionary<(string Name, bool Percent), (double Value, List<string> Items)>();
        foreach (var item in items.DistinctBy(i => i.Id))
            foreach (var s in ItemTraits.PassiveStats(item.StatsDescription))
            {
                var key = (s.Name, s.IsPercent);
                var (value, names) = sums.TryGetValue(key, out var found) ? found : (0, []);
                if (!names.Contains(item.Name)) names.Add(item.Name);
                sums[key] = (value + s.Value, names);
            }
        return sums.Select(kv => new StatLine($"passive:{kv.Key.Name}|{(kv.Key.Percent ? "%" : "")}".ToLowerInvariant(), kv.Key.Name, [kv.Value.Value],
                kv.Key.Percent ? StatUnit.Percent : StatUnit.Number, Items: kv.Value.Items, FromPassive: true))
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Unit).ToList();
    }

    /// <summary>Each passive and active once, in item order, with the items that have it.</summary>
    private static List<SetAbility> SetAbilities(IReadOnlyList<ItemInfo> items)
    {
        var order = new List<ItemAbility>();
        var owners = new Dictionary<string, List<string>>();
        foreach (var item in items)
            foreach (var ability in Abilities(item))
            {
                if (!owners.TryGetValue(ability.Key, out var names))
                {
                    owners[ability.Key] = names = [];
                    order.Add(ability);
                }
                if (!names.Contains(item.Name)) names.Add(item.Name);
            }
        return order.Select(a => new SetAbility(a, owners[a.Key])).ToList();
    }

    /// <summary>
    /// The lines of both sets' stats, matched by stat: each with the left and right line (null when a set doesn't have
    /// it, which then counts as 0). Left's order first, then stats only the right has; stats neither set shows are left out.
    /// </summary>
    public static IReadOnlyList<(StatLine? Left, StatLine? Right)> Pair(IReadOnlyList<StatLine> left, IReadOnlyList<StatLine> right)
    {
        var rightByKey = right.ToDictionary(l => l.Key);
        var pairs = left.Select(l => (Left: (StatLine?)l, Right: rightByKey.GetValueOrDefault(l.Key))).ToList();
        var leftKeys = left.Select(l => l.Key).ToHashSet();
        pairs.AddRange(right.Where(r => !leftKeys.Contains(r.Key)).Select(r => (Left: (StatLine?)null, Right: (StatLine?)r)));
        return pairs.Where(p => p.Left?.IsShown == true || p.Right?.IsShown == true).ToList();
    }

    /// <summary>
    /// A diff of two sets' passives and actives, by which set has them (a set's order is only the order its items were
    /// added): the left's in its order, unchanged when the right has it too, removed when not; then those only the right
    /// has, added.
    /// </summary>
    public static IReadOnlyList<AbilityDiff> Diff(IReadOnlyList<SetAbility> left, IReadOnlyList<SetAbility> right)
    {
        var rightByKey = right.GroupBy(r => r.Ability.Key).ToDictionary(g => g.Key, g => g.First());
        var leftKeys = left.Select(l => l.Ability.Key).ToHashSet();
        var diff = left.Select(l => rightByKey.TryGetValue(l.Ability.Key, out var r)
            ? new AbilityDiff(DiffKind.Same, new SetAbility(l.Ability, l.Items.Concat(r.Items).Distinct().ToList()))
            : new AbilityDiff(DiffKind.Removed, l)).ToList();
        diff.AddRange(right.Where(r => !leftKeys.Contains(r.Ability.Key)).Select(r => new AbilityDiff(DiffKind.Added, r)));
        return diff;
    }
}
