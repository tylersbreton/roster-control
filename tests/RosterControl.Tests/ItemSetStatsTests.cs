using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Tests;

public class ItemSetStatsTests
{
    private static ItemInfo Item(string id) => Fixtures.Game.Item(id)!;

    [Test]
    public void Passives_and_actives_are_read_from_their_headings()
    {
        var ring = ItemSetStats.Abilities(Item("1056"));
        Assert.That(ring.Select(a => a.Name), Is.EqualTo(new[] { "Drain", "Helping Hand" }));
        Assert.That(ring[1].Text, Is.EqualTo("Attacks deal 5 bonus physical damage to minions."));
        Assert.That(ring.All(a => a.Kind == ItemAbilityKind.Passive));

        Assert.That(ItemSetStats.Abilities(Item("1082")).Select(a => a.Name), Is.EqualTo(new[] { "Glory" }), "Glory mentioned in a sentence isn't a heading");
        Assert.That(ItemSetStats.Abilities(Item("4646")).Select(a => a.Name), Is.EqualTo(new[] { "Stormraider", "Squall" }));
        Assert.That(ItemSetStats.Abilities(Item("3850")).Select(a => a.Name), Is.EqualTo(new[] { "Tribute", "Quest" }), "list items; the actives it will gain are mentions");
        Assert.That(ItemSetStats.Abilities(Item("3850"))[1].Text, Does.Not.Contain("reduced gold"), "rules text is left out");

        var atlas = ItemSetStats.Abilities(Item("3869"));
        Assert.That(atlas.Select(a => (a.Kind, a.Name)), Is.EqualTo(new[] { (ItemAbilityKind.Passive, "Blessing of the Mountain"), (ItemAbilityKind.Active, "Active") }));
        Assert.That(atlas[1].Text, Is.EqualTo("(4 charges) Places an Invisible Stealth Ward that grants vision."));
        Assert.That(ItemSetStats.Abilities(Item("3031")), Is.Empty);
    }

    [Test]
    public void Translated_passives_keep_the_English_key()
    {
        var english = Item("3089");
        var french = english with
        {
            Description = "<mainText><stats><attention>130</attention> Puissance</stats><br><br><passive>Opus magique</passive><br>Augmente votre puissance de 30%.</mainText>",
            EnglishDescription = english.Description,
        };
        var a = ItemSetStats.Abilities(french).Single();
        Assert.That(a.Name, Is.EqualTo("Opus magique"));
        Assert.That(a.Text, Is.EqualTo("Augmente votre puissance de 30%."));
        Assert.That(a.Key, Is.EqualTo(ItemSetStats.Abilities(english).Single().Key));

        var mismatched = french with { Description = "<mainText><stats></stats>Rien</mainText>" };
        Assert.That(ItemSetStats.Abilities(mismatched).Single().Name, Is.EqualTo("Magical Opus"), "English when the translation doesn't line up");
    }

    [Test]
    public void Totals_with_base_stats_cover_every_level()
    {
        var ahri = Fixtures.Game.Champion("Ahri")!.Stats!;
        var set = ItemSetStats.Of(["3089", "1056"], Fixtures.Game, ahri, includeBase: true);
        Assert.That(set.Levels, Is.EqualTo(18));
        Assert.That(set.Gold, Is.EqualTo(3500 + 400));

        var health = set.Lines.Single(l => l.Key == "stat:health");
        Assert.That(health.Values, Has.Count.EqualTo(18));
        Assert.That(health.At(1), Is.EqualTo(ahri.Health + 90).Within(1e-9));
        Assert.That(health.At(18), Is.EqualTo(ahri.Health + ahri.HealthPerLevel * 17 + 90).Within(1e-6));
        Assert.That(set.Lines.Single(l => l.Key == "stat:as").Format(ahri.AttackSpeed), Is.EqualTo(ahri.AttackSpeed.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(set.Lines.Select(l => l.Name), Is.EqualTo(new[] { "Health", "Mana", "Attack Damage", "Armor", "Magic Resist", "Attack Speed", "Move Speed" }),
            "only base stats by level");

        Assert.That(set.Benefits.Select(l => (l.Name, l.Format(l.At(1)), l.FromPassive, string.Join(", ", l.ItemNames))), Is.EqualTo(new[]
        {
            ("Ability Power", "148", false, "Rabadon's Deathcap, Doran's Ring"),
            ("Ability Power", "30%", true, "Rabadon's Deathcap"),
        }), "everything else added up in a list, passives' apart: never in the base stats");
        Assert.That(set.Abilities.Select(a => a.Ability.Name), Is.EqualTo(new[] { "Magical Opus", "Drain", "Helping Hand" }));
    }

    [Test]
    public void Totals_without_base_stats_are_the_items_alone()
    {
        var ahri = Fixtures.Game.Champion("Ahri")!.Stats!;
        var set = ItemSetStats.Of(["3089", "1056", "999999"], Fixtures.Game, ahri, includeBase: false);
        Assert.That(set.Levels, Is.EqualTo(1));
        Assert.That(set.MissingItems, Is.EqualTo(1));
        Assert.That(set.Lines.Select(l => $"{l.Format(l.At(5))} {l.Name}"), Is.EqualTo(new[] { "90 Health" }));
        Assert.That(set.Benefits.Select(l => $"{l.Format(l.At(1))} {l.Name}"), Is.EqualTo(new[] { "148 Ability Power", "30% Ability Power" }));
    }

    [Test]
    public void Same_passive_on_two_items_is_listed_once_with_both()
    {
        var set = ItemSetStats.Of(["3004", "323004", "3004"], Fixtures.Game, null, includeBase: true);
        Assert.That(set.Levels, Is.EqualTo(1), "no champion: the items alone");
        Assert.That(set.Abilities.Select(a => a.Ability.Name), Is.EqualTo(new[] { "Awe", "Manaflow", "Manaflow" }), "the ARAM Manaflow gives more mana: a passive of its own");
        Assert.That(set.Abilities[0].Items, Is.EqualTo(new[] { "Manamune" }), "the same item name once");
    }

    [Test]
    public void Two_sets_pair_their_stats_and_diff_their_passives()
    {
        var vayne = Fixtures.Game.Champion("Vayne")!.Stats!;
        var left = ItemSetStats.Of(["3153", "1056"], Fixtures.Game, vayne, includeBase: true);
        var right = ItemSetStats.Of(["3153", "3031", "6672"], Fixtures.Game, vayne, includeBase: true);

        var pairs = ItemSetStats.Pair(left.Lines, right.Lines);
        var attackSpeed = pairs.Single(p => p.Left!.Key == "stat:as");
        Assert.That(attackSpeed.Right!.At(1), Is.GreaterThan(attackSpeed.Left!.At(1)), "Kraken Slayer's attack speed");
        Assert.That(attackSpeed.Left.FormatDelta(0.0001), Is.EqualTo("0"), "not 0.000");

        var benefits = ItemSetStats.Pair(left.Benefits, right.Benefits);
        var crit = benefits.Single(p => p.Right?.Key == "item:critical strike chance|%");
        Assert.That(crit.Left, Is.Null, "only the right set has crit: 0 on the left");
        Assert.That(crit.Right!.At(1), Is.EqualTo(25));
        Assert.That(crit.Right.ItemNames, Is.EqualTo(new[] { "Infinity Edge" }));
        var ap = benefits.Single(p => p.Left?.Key == "item:ability power|");
        Assert.That(ap.Right, Is.Null);
        Assert.That(ap.Left!.FormatDelta(0 - ap.Left.At(1)), Is.EqualTo("−18"));
        Assert.That(ap.Left.FormatDelta(0.0001), Is.EqualTo("0"));
        Assert.That(benefits.Single(p => p.Left?.Key == "item:life steal|%").Right!.At(1), Is.EqualTo(10), "both have Blade of The Ruined King");

        var diff = ItemSetStats.Diff(left.Abilities, right.Abilities);
        Assert.That(diff.Select(d => (d.Kind, d.Entry.Ability.Name)), Is.EqualTo(new[]
        {
            (DiffKind.Same, "Mist's Edge"), (DiffKind.Same, "Clawing Shadows"),
            (DiffKind.Removed, "Drain"), (DiffKind.Removed, "Helping Hand"),
            (DiffKind.Added, "Bring It Down"),
        }));

        var reordered = ItemSetStats.Of(["1056", "3153"], Fixtures.Game, vayne, includeBase: true);
        Assert.That(ItemSetStats.Diff(left.Abilities, reordered.Abilities).Select(d => d.Kind), Is.All.EqualTo(DiffKind.Same), "the same items in another order");
    }

    [Test]
    public void Item_only_stats_pair_by_name_and_unit()
    {
        var left = ItemSetStats.Of(["1056"], Fixtures.Game, null, includeBase: false);
        var right = ItemSetStats.Of(["6672"], Fixtures.Game, null, includeBase: false);
        var pairs = ItemSetStats.Pair(left.Lines, right.Lines);
        Assert.That(pairs.Select(p => (p.Left?.Name, p.Right?.Name)), Is.EqualTo(new (string?, string?)[]
        {
            ("Health", null), (null, "Attack Damage"), (null, "Attack Speed"), (null, "Move Speed"),
        }), "only base stats: Doran's Ring's AP is a benefit");
    }
}
