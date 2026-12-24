using System.Globalization;
using System.Text.RegularExpressions;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>
/// Items built from the Tear of the Goddess (Archangel's Staff, Manamune, Winter's Approach, Whispering Circlet) stack
/// mana from the moment the Tear is bought and, at 360, transform into an item that can't be bought (Seraph's Embrace,
/// Muramana, Fimbulwinter, Diadem of Songs). How fast depends on how the game goes, so the calculators estimate it: the
/// Tear on the first back, stacked about six levels later, never before the item itself is finished. The player can
/// move it.
/// </summary>
public static partial class ItemUpgrades
{
    /// <summary>The mana stacked when the item transforms, when its description doesn't say.</summary>
    public const double DefaultStackMana = 360;

    /// <summary>The level the Tear is assumed bought at when the build doesn't list it: the first back.</summary>
    public const int FirstBackLevel = 5;

    /// <summary>Levels from buying the Tear to the stacks being full.</summary>
    public const int LevelsToStack = 6;

    [GeneratedRegex(@"at\s*(?:<[^>]+>\s*)*(\d+)\s*max\s+Mana", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TransformsAt();

    /// <summary>Tear of the Goddess, or a game mode's copy of it (6-digit ids ending in its id).</summary>
    public static bool IsTear(string id) => id == "3070" || (id.Length == 6 && id.EndsWith("3070", StringComparison.Ordinal) && id.All(char.IsAsciiDigit));

    /// <summary>The upgraded item a Tear item becomes; null for every other item.</summary>
    public static ItemInfo? UpgradeOf(GameDataSnapshot game, ItemInfo item) => item.UpgradeId is { } id ? game.Item(id) : null;

    /// <summary>The stacked mana the item transforms at, from its English description ("at 360 max Mana").</summary>
    public static double TransformMana(ItemInfo item) =>
        TransformsAt().Match(item.StatsDescription) is { Success: true } m && double.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0
            ? v
            : DefaultStackMana;

    /// <summary>The level the Tear is bought: the build's own Tear when it has a level, else the first back, and never after the item is finished.</summary>
    public static int TearLevel(int finishedLevel, int? tearLevel) => Math.Clamp(Math.Min(tearLevel ?? FirstBackLevel, finishedLevel), 1, ChampionMath.MaxLevel);

    /// <summary>The estimated level it transforms: <see cref="LevelsToStack"/> after the Tear, not before it's finished, 18 at the latest.</summary>
    public static int DefaultLevel(int finishedLevel, int? tearLevel) =>
        Math.Clamp(Math.Max(finishedLevel, TearLevel(finishedLevel, tearLevel) + LevelsToStack), 1, ChampionMath.MaxLevel);

    /// <summary>
    /// When each Tear item on a timeline transforms: the saved level (from when it's finished to 18) or the estimate.
    /// The Tear's level is the timeline's own Tear when there is one.
    /// </summary>
    public static IReadOnlyDictionary<string, UpgradePlan> Plans(IReadOnlyList<(ItemInfo Item, int Level)> timeline, GameDataSnapshot game,
        IReadOnlyDictionary<string, int>? saved)
    {
        var plans = new Dictionary<string, UpgradePlan>();
        var tear = timeline.Where(t => IsTear(t.Item.Id)).Select(t => (int?)t.Level).Min();
        foreach (var (item, finished) in timeline)
        {
            if (plans.ContainsKey(item.Id) || UpgradeOf(game, item) is not { } upgrade) continue;
            var level = saved is not null && saved.TryGetValue(item.Id, out var s)
                ? Math.Clamp(s, finished, ChampionMath.MaxLevel)
                : DefaultLevel(finished, tear);
            plans[item.Id] = new UpgradePlan(item, upgrade, TearLevel(finished, tear), finished, level, TransformMana(item));
        }
        return plans;
    }

    /// <summary>Plans for a set of items with no timeline (the build editor): the default spread of finish levels.</summary>
    public static IReadOnlyDictionary<string, UpgradePlan> DefaultPlans(IReadOnlyList<ItemInfo> items, GameDataSnapshot game)
    {
        var levels = ItemTimeline.DefaultLevels(items);
        return Plans(items.Select((item, i) => (item, levels[i])).ToList(), game, null);
    }
}

/// <summary>
/// When a Tear item transforms: the Tear bought at <paramref name="TearLevel"/>, the item finished at
/// <paramref name="FinishedLevel"/>, its mana stacking evenly until <paramref name="Level"/>, then it's <paramref name="Upgrade"/>.
/// </summary>
public sealed record UpgradePlan(ItemInfo Item, ItemInfo Upgrade, int TearLevel, int FinishedLevel, int Level, double Mana = ItemUpgrades.DefaultStackMana)
{
    public bool IsUpgradedAt(int level) => level >= Level;

    /// <summary>The mana stacked by <paramref name="level"/>: none before the Tear, all of it once transformed.</summary>
    public double StacksAt(int level) =>
        level >= Level ? Mana
        : level <= TearLevel ? 0
        : Math.Round(Mana * (level - TearLevel) / (Level - TearLevel));

    /// <summary>What the item adds at <paramref name="level"/>: the upgraded item's stats once transformed, before that its own plus the stacked mana.</summary>
    public IReadOnlyList<StatTotal> StatsAt(int level)
    {
        if (IsUpgradedAt(level)) return BuildCalculator.StatsOf(Upgrade);
        var stacks = StacksAt(level);
        var own = BuildCalculator.StatsOf(Item);
        return stacks <= 0 ? own : [.. own, new StatTotal("Mana", stacks, false)];
    }

    /// <summary>The item as it is at <paramref name="level"/>.</summary>
    public ItemInfo At(int level) => IsUpgradedAt(level) ? Upgrade : Item;
}
