using RosterControl.Core.GameData;
using RosterControl.Core.Rules;
using RosterControl.Integrations;

namespace RosterControl.Tests;

/// <summary>Effects and passive stats read from item descriptions (Riot's text from patch 16.24).</summary>
public class ItemTraitsTests
{
    private static ItemInfo Item(string description, params string[] tags) =>
        new("1", "Test", description, "", 3000, tags, [], [], "1.png", true, true, ItemTier.Legendary);

    private static string[] Passive(string description) =>
        ItemTraits.PassiveStats(description).Select(s => s.Text).ToArray();

    [Test]
    public void Passive_stats_are_the_ones_riot_marks_that_the_item_grants_you()
    {
        // Trinity Force: its own stats aren't repeated; Quicken's Move Speed is.
        Assert.That(Passive("<mainText><stats><attention>36</attention> Attack Damage<br><attention>30%</attention> Attack Speed</stats><br><br><passive>Spellblade</passive><br>After using an Ability, your next Attack deals <physicalDamage>bonus physical damage</physicalDamage> <OnHit>On-Hit</OnHit>.<br> <br><passive>Quicken</passive><br>Attacking grants <speed>20 Move Speed</speed> for 2 seconds.</mainText>"),
            Is.EqualTo(new[] { "20 Move Speed" }));
        Assert.That(Passive("<mainText><stats><attention>30</attention> Attack Damage</stats><br><br><passive>Seething Strike</passive><br>Attacks grant <attackSpeed>8% Attack Speed</attackSpeed> for 4 seconds. (stacks 4 times). <br></mainText>"),
            Is.EqualTo(new[] { "8% Attack Speed" }));
        Assert.That(Passive("<mainText><stats><attention>400</attention> Health</stats><br><br><passive>Steadfast</passive><br>Gain <scaleMR>70 Magic Resist</scaleMR> and <speed>6% bonus Move Speed</speed> after taking magic damage from Champions.</mainText>"),
            Is.EquivalentTo(new[] { "70 Magic Resist", "6% Move Speed" }));
        Assert.That(Passive("<mainText><stats><attention>130</attention> Ability Power</stats><br><br><passive>Magical Opus</passive><br>Increases your total <scaleAP>Ability Power by 30%</scaleAP>.</mainText>"),
            Is.EqualTo(new[] { "30% Ability Power" }), "Rabadon's Deathcap");
        Assert.That(Passive("<mainText><stats></stats><passive>Shipwrecker</passive><br>While moving, build up to <speed>20 bonus Move Speed</speed>. Your next Attack discharges built up Move Speed.</mainText>"),
            Is.EqualTo(new[] { "20 Move Speed" }));
        Assert.That(Passive("<mainText><stats></stats><passive>Boon</passive><br>Healing or shielding an ally grants you both 40 Ability Power and <attention>15 Ability Haste</attention> for 6 seconds.</mainText>"),
            Is.EqualTo(new[] { "15 Ability Haste" }));
        Assert.That(Passive("<mainText><stats></stats><passive>Cheer</passive><br>Takedowns restore Health and grant <speed>20% decaying Move Speed</speed> for 2.5 seconds.</mainText>"),
            Is.EqualTo(new[] { "20% Move Speed" }), "restores, then grants");
    }

    [Test]
    public void Passive_numbers_that_arent_the_items_own_stats_are_left_out()
    {
        string[] none =
        [
            // Enemies' stats it lowers, and per-stack or per-something amounts.
            "<stats></stats><passive>Carve</passive><br>Dealing damage to champions reduces the target's <scaleArmor>Armor by 6%</scaleArmor> for 6 seconds.",
            "<stats></stats>Damaging enemies remove <scaleMR>4 Magic Resist</scaleMR> from the target for 8 seconds.",
            "<stats></stats><passive>Glory</passive><br>Gain <scaleAP>4 Ability Power</scaleAP> per Glory.",
            "<stats></stats><passive>Timeless</passive><br>This item gains <scaleHealth>10 Health</scaleHealth>, <scaleMana>30 Mana</scaleMana> and <scaleAP>3 Ability Power</scaleAP> every 60 seconds up to 10 times.",
            "<stats></stats>Gain + <attackSpeed>1.2% Attack Speed</attackSpeed> for every 1% Heal and Shield Power.",
            // Tear stacks and thresholds ("max Mana"), and other targets: allies, minions.
            "<stats></stats>Landing Abilities grants <scaleMana>3 max Mana</scaleMana> (doubled vs. champions).<br>Transforms into Muramana at <scaleMana>360 max Mana</scaleMana>.",
            "<stats></stats><passive>Goliath</passive><br>For each <scaleHealth>1000 max Health</scaleHealth>, gain 3% increased size.",
            "<stats></stats><active>Inspiring Speech</active><br>Grant nearby allies <speed>30% Move Speed</speed> for 4 seconds.",
            "<stats></stats>Empowers a nearby siege minion with an additional Health, <scaleArmor>40 Armor</scaleArmor>.",
            "<stats></stats><passive>Awe</passive><br>Gain Ability Power equal to <scaleMana>1% bonus Mana.</scaleMana>",
            // Refills, not stats.
            "<stats></stats><passive>Drain</passive><br>Restore <scaleMana>1 Mana</scaleMana> every second.",
            "<stats></stats>Upon leveling up, restores 150 Health and <scaleMana>200 Mana</scaleMana> over 8 seconds.",
            // Damage, and numbers without a stat.
            "<stats></stats>Reduce the <attackSpeed>Attack Speed</attackSpeed> of nearby champions by <attackSpeed>20%</attackSpeed>.",
            "<stats></stats>Damaging Abilities burn enemies for <magicDamage>2% max Health magic damage</magicDamage> per second.",
        ];
        foreach (var description in none) Assert.That(Passive(description), Is.Empty, description);
        Assert.That(ItemTraits.PassiveStats(null), Is.Empty);
    }

    [Test]
    public void The_largest_amount_of_each_passive_stat_is_kept()
    {
        Assert.That(Passive("<stats></stats>Enhanced Movement: <speed>45 Move Speed</speed>. Increases to <speed>105 Move Speed</speed> when out of combat for 5 seconds."),
            Is.EqualTo(new[] { "105 Move Speed" }));
    }

    [Test]
    public void Effects_come_from_the_passive_text_and_riots_tags()
    {
        static ItemEffect[] Effects(string description, params string[] tags) => ItemTraits.Effects(Item(description, tags)).Order().ToArray();

        Assert.That(Effects("<stats><attention>15</attention> Ability Haste</stats><passive>Spellblade</passive><br>After using an Ability, your next Attack deals bonus damage <OnHit>On-Hit</OnHit>.", "OnHit"),
            Is.EqualTo(new[] { ItemEffect.OnHit, ItemEffect.Spellblade }));
        Assert.That(Effects("<stats><attention>400</attention> Health<br><attention>20%</attention> Tenacity</stats><passive>Lifeline</passive><br>Taking damage that would reduce your Health below 30% grants a <shield>decaying Shield</shield>."),
            Is.EqualTo(new[] { ItemEffect.Shield, ItemEffect.Lifeline }));
        Assert.That(Effects("<stats><attention>105</attention> Ability Power</stats><active>Time Stop</active><br>Enter <keyword>Stasis</keyword> for 2.5 seconds.", "Active"),
            Is.EqualTo(new[] { ItemEffect.Active, ItemEffect.Stasis }));
        Assert.That(Effects("<stats></stats><passive>Rimefrost</passive><br>Damaging Abilities <keyword>Slow</keyword> enemies by 30% for 1 second."),
            Is.EqualTo(new[] { ItemEffect.Slow }));
        Assert.That(Effects("<stats></stats><passive>Grievous Wounds</passive><br>Dealing physical damage applies <keyword>40% Wounds</keyword> for 3 seconds."),
            Is.EqualTo(new[] { ItemEffect.GrievousWounds }));
        Assert.That(Effects("<stats></stats><passive>Carve</passive><br>Dealing physical damage to champions reduces the target's <scaleArmor>Armor by 6%</scaleArmor> for 6 seconds."),
            Is.EqualTo(new[] { ItemEffect.ResistShred }));
        Assert.That(Effects("<stats></stats>Your <keyword>Energized Attacks</keyword> fire chain lightning.", "Aura"),
            Is.EqualTo(new[] { ItemEffect.Aura, ItemEffect.Energized }));
        Assert.That(Effects("<stats></stats><passive>Bloodsurge</passive><br>Life Steal heals you above your max Health."),
            Is.EqualTo(new[] { ItemEffect.Heal }));
    }

    [Test]
    public void Words_that_only_look_like_effects_arent_counted()
    {
        // Heal and Shield Power is a stat; slow resist, a trigger on slowing and breaking enemy shields aren't slows or shields.
        Assert.That(ItemTraits.Effects(Item("<stats><attention>16%</attention> Heal and Shield Power</stats><passive>Boundless Vitality</passive><br>Heals and Shields on you are increased by 25%.")), Is.Empty);
        Assert.That(ItemTraits.Effects(Item("<stats></stats><passive>Fleetfooted</passive><br>Reduce the effectiveness of <keyword>Slows</keyword> by 25%.")), Is.Empty);
        Assert.That(ItemTraits.Effects(Item("<stats></stats><keyword>Slowing</keyword> or <keyword>Immobilizing</keyword> an enemy champion grants Fanfare.")), Is.Empty);
        Assert.That(ItemTraits.Effects(Item("<stats></stats><passive>Shield Reaver</passive><br>Damaging an enemy champion reduces Shields they gain by % for 3 seconds.")), Is.Empty);
    }

    [Test]
    public void Real_items_from_the_patch_files()
    {
        var game = Fixtures.Game;
        Assert.That(ItemTraits.PassiveStats(game.Item("3089")!.StatsDescription).Select(s => s.Text), Is.EqualTo(new[] { "30% Ability Power" }), "Rabadon's Deathcap");
        Assert.That(ItemTraits.PassiveStats(game.Item("1082")!.StatsDescription), Is.Empty, "Dark Seal: per Glory");
        Assert.That(ItemTraits.PassiveStats(game.Item("3004")!.StatsDescription), Is.Empty, "Manamune: max Mana stacks");
        Assert.That(ItemTraits.Effects(game.Item("3153")!), Does.Contain(ItemEffect.OnHit).And.Contain(ItemEffect.Slow), "Blade of the Ruined King");
        Assert.That(ItemTraits.Effects(game.Item("3031")!), Is.Empty, "Infinity Edge has no passive left");
        Assert.That(ItemEffect.GrievousWounds.Name(), Is.EqualTo("Grievous Wounds"));
    }

    [Test]
    public void The_previous_patch_skips_versions_of_the_same_patch()
    {
        string[] versions = ["16.24.2", "16.24.1", "16.23.1", "16.22.1"];
        Assert.That(GameDataService.PreviousPatch("16.24.2", versions), Is.EqualTo("16.23.1"));
        Assert.That(GameDataService.PreviousPatch("16.23.1", versions), Is.EqualTo("16.22.1"));
        Assert.That(GameDataService.PreviousPatch("16.22.1", versions), Is.Null, "the oldest");
        Assert.That(GameDataService.PreviousPatch("9.9.9", versions), Is.Null, "unknown");
    }
}
