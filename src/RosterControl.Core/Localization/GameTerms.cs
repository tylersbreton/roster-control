namespace RosterControl.Core.Localization;

/// <summary>
/// Game terms the app shows translated that come from the game data in English: stat names in item descriptions
/// (item stats are always read from the English text, then shown in the app's language), champion classes and resource
/// types. Listed here (<see cref="L.N"/>) so they're collected for translation; shown with <see cref="L.T"/>.
/// </summary>
public static class GameTerms
{
    public static readonly IReadOnlyList<string> StatNames =
    [
        L.N("Ability Haste"), L.N("Ability Power"), L.N("Adaptive Force"), L.N("Armor"), L.N("Armor Penetration"), L.N("Attack Damage"),
        L.N("Attack Speed"), L.N("Base Health Regen"), L.N("Base Mana Regen"), L.N("Cooldown Reduction"), L.N("Critical Strike Chance"),
        L.N("Critical Strike Damage"), L.N("Gold Per 10 Seconds"), L.N("Heal and Shield Power"), L.N("Health"), L.N("Health Regen per 5 seconds"),
        L.N("Lethality"), L.N("Life Steal"), L.N("Magic Penetration"), L.N("Magic Resist"), L.N("Mana"), L.N("Mana Regen per 5 seconds"),
        L.N("Move Speed"), L.N("Omnivamp"), L.N("Tenacity"),
    ];

    public static readonly IReadOnlyList<string> Classes =
        [L.N("Assassin"), L.N("Fighter"), L.N("Mage"), L.N("Marksman"), L.N("Support"), L.N("Tank")];

    public static readonly IReadOnlyList<string> Resources =
    [
        L.N("Blood Well"), L.N("Courage"), L.N("Crimson Rush"), L.N("Energy"), L.N("Ferocity"), L.N("Flow"), L.N("Fury"), L.N("Grit"), L.N("Heat"),
        L.N("Mana"), L.N("None"), L.N("Rage"), L.N("Shield"),
    ];
}
