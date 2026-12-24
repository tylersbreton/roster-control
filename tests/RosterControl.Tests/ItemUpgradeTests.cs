using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>
/// Tear items transform into an item that can't be bought (Archangel's Staff → Seraph's Embrace): the link from the game
/// data, and the calculators' estimate of when (stacked mana growing from the Tear, then the upgraded item's stats).
/// </summary>
public class ItemUpgradeTests
{
    private static readonly Lazy<GameDataSnapshot> LazyGame = new(() =>
    {
        // Real 16.24.1 entries: the Tear, its items and their upgrades, a few components, and the support quest chain.
        using var doc = Fixtures.Load("item-upgrades.json");
        var (items, shop) = GameDataParser.ParseItems(doc.RootElement);
        return new GameDataSnapshot("16.24.1", Fixtures.Game.Champions, items, shop, [], [], [], positionsAvailable: true);
    });

    private static GameDataSnapshot Game => LazyGame.Value;
    private static ItemInfo Archangels => Game.Item("3003")!;
    private static ItemInfo Seraphs => Game.Item("3040")!;
    private static ChampionStats Ahri => Fixtures.Game.Champion("Ahri")!.Stats!;

    [Test]
    public void Tear_items_know_what_they_become()
    {
        Assert.That(Archangels.UpgradeId, Is.EqualTo("3040"));
        Assert.That(Seraphs.UpgradedFromId, Is.EqualTo("3003"));
        Assert.That(ItemUpgrades.UpgradeOf(Game, Archangels), Is.SameAs(Seraphs));
        Assert.That(Game.Item("3004")!.UpgradeId, Is.EqualTo("3042"), "Manamune → Muramana");
        Assert.That(Game.Item("2526")!.UpgradeId, Is.EqualTo("2530"), "Whispering Circlet → Diadem of Songs");
        Assert.That(Game.ShopItemIds, Does.Not.Contain("3040"), "the upgrade can't be bought");
        Assert.That(ItemUpgrades.TransformMana(Archangels), Is.EqualTo(360));

        // Only the Tear's items: the support quest chain was left out.
        Assert.That(Game.Item("3866")!.UpgradeId, Is.Null);
        Assert.That(Game.Item("3865")!.UpgradeId, Is.Null);
        Assert.That(ItemUpgrades.IsTear("3070") && ItemUpgrades.IsTear("323070") && !ItemUpgrades.IsTear("3003"), Is.True);

        // Whispering Circlet lists Diadem of Songs as something it builds into: that's its transform, so it's a
        // finished item (it used to count as a component and was never offered as a next item).
        var circlet = Game.Item("2526")!;
        Assert.That(circlet.Into, Does.Not.Contain("2530"));
        Assert.That(circlet.Tier, Is.EqualTo(ItemTier.Legendary));
    }

    [Test]
    public void It_transforms_six_levels_after_the_Tear_and_never_before_its_finished()
    {
        Assert.That(ItemUpgrades.DefaultLevel(finishedLevel: 9, tearLevel: null), Is.EqualTo(11), "Tear at the first back (5) + 6");
        Assert.That(ItemUpgrades.DefaultLevel(13, null), Is.EqualTo(13), "already stacked when it's finished");
        Assert.That(ItemUpgrades.DefaultLevel(9, tearLevel: 2), Is.EqualTo(9));
        Assert.That(ItemUpgrades.DefaultLevel(4, null), Is.EqualTo(10), "the Tear can't come after the item");
        Assert.That(ItemUpgrades.DefaultLevel(17, null), Is.EqualTo(17));

        var plan = ItemUpgrades.Plans([(Archangels, 9)], Game, null)["3003"];
        Assert.That((plan.TearLevel, plan.FinishedLevel, plan.Level, plan.Upgrade.Id), Is.EqualTo((5, 9, 11, "3040")));

        // The timeline's own Tear sets when stacking starts.
        var withTear = ItemUpgrades.Plans([(Game.Item("3070")!, 3), (Archangels, 8)], Game, null)["3003"];
        Assert.That((withTear.TearLevel, withTear.Level), Is.EqualTo((3, 9)));

        // A level the player chose, kept between the finish level and 18.
        Assert.That(ItemUpgrades.Plans([(Archangels, 9)], Game, new Dictionary<string, int> { ["3003"] = 14 })["3003"].Level, Is.EqualTo(14));
        Assert.That(ItemUpgrades.Plans([(Archangels, 9)], Game, new Dictionary<string, int> { ["3003"] = 6 })["3003"].Level, Is.EqualTo(9));
        Assert.That(ItemUpgrades.Plans([(Archangels, 9)], Game, new Dictionary<string, int> { ["3003"] = 30 })["3003"].Level, Is.EqualTo(18));
        Assert.That(ItemUpgrades.Plans([(Game.Item("3108")!, 9)], Game, null), Is.Empty, "other items don't transform");
    }

    [Test]
    public void Stacked_mana_grows_until_it_becomes_the_upgraded_item()
    {
        var plan = new UpgradePlan(Archangels, Seraphs, TearLevel: 5, FinishedLevel: 9, Level: 11);
        Assert.That(plan.StacksAt(4), Is.EqualTo(0));
        Assert.That(plan.StacksAt(5), Is.EqualTo(0));
        Assert.That(plan.StacksAt(8), Is.EqualTo(180), "halfway from the Tear to the transform");
        Assert.That(plan.StacksAt(11), Is.EqualTo(360));
        Assert.That(plan.At(10), Is.SameAs(Archangels));
        Assert.That(plan.At(11), Is.SameAs(Seraphs));

        var plans = new Dictionary<string, UpgradePlan> { ["3003"] = plan };
        double BonusMana(int level) => BuildCalculator.StatsAt(Ahri, level, [Archangels], [], false, plans).BonusMana;
        Assert.That(BonusMana(8), Is.EqualTo(600 + 180), "Archangel's 600 plus the stacks");
        Assert.That(BonusMana(10), Is.EqualTo(600 + 300));
        Assert.That(BonusMana(11), Is.EqualTo(1000), "Seraph's Embrace");
        Assert.That(BuildCalculator.StatsAt(Ahri, 11, [Archangels], [], false).BonusMana, Is.EqualTo(600), "without a plan: the listed stats");

        // The power curve: nothing before the item is finished, the stacks it has when it is, then the upgrade.
        var mana = CalcMetric.StatMetrics.First(m => m.Key == "stat:mana");
        var curve = BuildCalculator.Curve(Ahri, [(Archangels, 9)], [], false, null, new Dictionary<char, int> { ['Q'] = 5, ['W'] = 5, ['E'] = 5, ['R'] = 3 }, mana, plans);
        var bare = BuildCalculator.Curve(Ahri, [], [], false, null, new Dictionary<char, int> { ['Q'] = 5, ['W'] = 5, ['E'] = 5, ['R'] = 3 }, mana);
        Assert.That(curve[7] - bare[7], Is.EqualTo(0).Within(1e-9), "level 8: not finished yet");
        Assert.That(curve[8] - bare[8], Is.EqualTo(600 + 240).Within(1e-9), "level 9: finished with 240 stacked");
        Assert.That(curve[10] - bare[10], Is.EqualTo(1000).Within(1e-9), "level 11: Seraph's Embrace");
    }

    [Test]
    public void Build_editor_stats_by_level_follow_the_estimate()
    {
        var summary = ItemSetStats.Of(["3003"], Game, Ahri, includeBase: true);
        var plan = summary.UpgradePlans.Single();
        Assert.That((plan.FinishedLevel, plan.Level), Is.EqualTo((6, 11)), "the first core item, Tear at 5");
        var mana = summary.Lines.Single(l => l.Key == "stat:mana");
        double Own(int level) => ChampionMath.Compute(Ahri, level, []).Mana;
        Assert.That(mana.At(1) - Own(1), Is.EqualTo(600).Within(1e-6), "no stacks before the Tear");
        Assert.That(mana.At(8) - Own(8), Is.EqualTo(600 + 180).Within(1e-6), "stacking");
        Assert.That(mana.At(18) - Own(18), Is.EqualTo(1000).Within(1e-6), "Seraph's Embrace");
        Assert.That(summary.Abilities.Any(a => a.Items.Contains("Seraph's Embrace")), Is.True, "the upgraded item's passives are listed");
    }
}
