using System.Globalization;
using System.Text.RegularExpressions;
using RosterControl.Core.GameData;

namespace RosterControl.Core.Rules;

/// <summary>Something an item's passive or active does (not a stat), read from its description and Riot's tags.</summary>
public enum ItemEffect
{
    Active,
    Aura,
    OnHit,
    Spellblade,
    Energized,
    Shield,
    Heal,
    Lifeline,
    Stasis,
    Slow,
    GrievousWounds,
    ResistShred,
}

/// <summary>
/// What an item's text says beyond its stat list: its effects (on-hit, shield, slow…) and the stats its passives grant
/// ("Attacking grants 20 Move Speed"). Read from the English description, so it works in every language.
/// </summary>
public static partial class ItemTraits
{
    /// <summary>The effects in display order, with their (English, translated when shown) names and tips.</summary>
    public static readonly IReadOnlyList<(ItemEffect Effect, string Name, string Tip)> EffectInfo =
    [
        (ItemEffect.Active, L.N("Active"), L.N("Has an active to press")),
        (ItemEffect.OnHit, L.N("On-hit"), L.N("Applies on-hit effects or deals on-hit damage")),
        (ItemEffect.Spellblade, L.N("Spellblade"), L.N("Empowers your next attack after an ability")),
        (ItemEffect.Energized, L.N("Energized"), L.N("Energized attacks: charged by moving and attacking")),
        (ItemEffect.Shield, L.N("Shield"), L.N("Grants a shield")),
        (ItemEffect.Heal, L.N("Heal"), L.N("Heals or restores health")),
        (ItemEffect.Lifeline, L.N("Lifeline"), L.N("Saves you when your health gets low")),
        (ItemEffect.Stasis, L.N("Stasis"), L.N("Puts you in stasis")),
        (ItemEffect.Slow, L.N("Slow"), L.N("Slows enemies")),
        (ItemEffect.GrievousWounds, L.N("Grievous Wounds"), L.N("Reduces enemies' healing")),
        (ItemEffect.ResistShred, L.N("Armor or MR shred"), L.N("Lowers enemies' armor or magic resist")),
        (ItemEffect.Aura, L.N("Aura"), L.N("Affects nearby allies or enemies around you")),
    ];

    public static string Name(this ItemEffect effect) => L.T(EffectInfo.First(e => e.Effect == effect).Name);
    public static string Tip(this ItemEffect effect) => L.T(EffectInfo.First(e => e.Effect == effect).Tip);

    [GeneratedRegex("<stats>.*?</stats>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StatsBlock();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\bheal(s|ing|ed)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex HealWord();

    [GeneratedRegex(@"\bshield(s|ing|ed)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex ShieldWord();

    [GeneratedRegex(@"heals? and shields?( power)?|shield reaver|reduc\w* (the )?(enemy |enemies' )?shields?", RegexOptions.IgnoreCase)]
    private static partial Regex NotOwnHealOrShield();

    // "Slow enemies", "Slows the target", but not "Slowing or Immobilizing an enemy grants…" (a trigger) or
    // "Reduce the effectiveness of Slows" (slow resist).
    [GeneratedRegex(@"(?<!effectiveness of )\bSlows?\b(?! or\b)")]
    private static partial Regex SlowWord();

    [GeneratedRegex(@"reduc\w*[^.]{0,40}?\b(Armor|Magic Resist)\b|\b(Armor|Magic Resist) of nearby|remov\w* \d+(\.\d+)? (Armor|Magic Resist)", RegexOptions.IgnoreCase)]
    private static partial Regex ResistShredText();

    /// <summary>What the item does besides its stats.</summary>
    public static IReadOnlySet<ItemEffect> Effects(ItemInfo item)
    {
        var effects = new HashSet<ItemEffect>();
        bool HasTag(string t) => item.Tags.Contains(t, StringComparer.OrdinalIgnoreCase);
        var description = item.StatsDescription;
        // Only the passives and actives: "Heal and Shield Power" in the stat list isn't a heal.
        var text = StatsBlock().Replace(description, " ");
        var plain = Spaces().Replace(Tag().Replace(text, " "), " ");
        var own = NotOwnHealOrShield().Replace(plain, " ");

        if (HasTag("Active") || text.Contains("<active>", StringComparison.OrdinalIgnoreCase)) effects.Add(ItemEffect.Active);
        if (HasTag("Aura")) effects.Add(ItemEffect.Aura);
        if (HasTag("OnHit") || plain.Contains("On-Hit", StringComparison.OrdinalIgnoreCase)) effects.Add(ItemEffect.OnHit);
        if (plain.Contains("Spellblade", StringComparison.Ordinal)) effects.Add(ItemEffect.Spellblade);
        if (plain.Contains("Energized", StringComparison.Ordinal)) effects.Add(ItemEffect.Energized);
        if (text.Contains("<shield>", StringComparison.OrdinalIgnoreCase) || ShieldWord().IsMatch(own)) effects.Add(ItemEffect.Shield);
        // Not Riot's <healing> mark: it's also on "bonus Health" (Overlord's Bloodmail).
        if (HealWord().IsMatch(own)) effects.Add(ItemEffect.Heal);
        if (plain.Contains("Lifeline", StringComparison.Ordinal)) effects.Add(ItemEffect.Lifeline);
        if (plain.Contains("Stasis", StringComparison.Ordinal)) effects.Add(ItemEffect.Stasis);
        if (SlowWord().IsMatch(plain)) effects.Add(ItemEffect.Slow);
        if (plain.Contains("Wounds", StringComparison.Ordinal)) effects.Add(ItemEffect.GrievousWounds);
        if (ResistShredText().IsMatch(plain)) effects.Add(ItemEffect.ResistShred);
        return effects;
    }

    /// <summary>Stat names as Riot writes them in passives, to the names the stat list uses.</summary>
    private static readonly Dictionary<string, string> PassiveStatNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Attack Damage"] = "Attack Damage",
        ["Ability Power"] = "Ability Power",
        ["Attack Speed"] = "Attack Speed",
        ["Critical Strike Chance"] = "Critical Strike Chance",
        ["Lethality"] = "Lethality",
        ["Armor Penetration"] = "Armor Penetration",
        ["Magic Penetration"] = "Magic Penetration",
        ["Ability Haste"] = "Ability Haste",
        ["Health"] = "Health",
        ["Armor"] = "Armor",
        ["Magic Resist"] = "Magic Resist",
        ["Mana"] = "Mana",
        ["Move Speed"] = "Move Speed",
        ["Movement Speed"] = "Move Speed",
        ["Life Steal"] = "Life Steal",
        ["Omnivamp"] = "Omnivamp",
        ["Heal and Shield Power"] = "Heal and Shield Power",
        ["Tenacity"] = "Tenacity",
    };

    // Riot marks the stats a passive grants: <speed>20 Move Speed</speed>, <attackSpeed>8% Attack Speed</attackSpeed>…
    [GeneratedRegex(@"<(speed|attackSpeed|scaleAP|scaleAD|scaleHealth|scaleMana|scaleArmor|scaleMR|scaleLethality|lifeSteal|attention)>\s*\+?\s*(\d+(?:\.\d+)?)\s*(%?)\s*(?:bonus\s+|decaying\s+)?([A-Za-z][A-Za-z ]*?)\s*\.?\s*</\1>")]
    private static partial Regex PassiveStat();

    // "Increases your total <scaleAP>Ability Power by 30%</scaleAP>" (Rabadon's).
    [GeneratedRegex(@"Increases your total\s*<(\w+)>\s*([A-Za-z][A-Za-z ]*?) by (\d+(?:\.\d+)?)%\s*</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex TotalIncrease();

    // Not the item's own stat: enemies' stats it lowers, allies' it raises, per-stack or per-something amounts.
    [GeneratedRegex(@"\b(reduc\w*|remov\w*|allies|allied|minions?|each|equal|transforms?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotOwnClause();

    [GeneratedRegex(@"\b(per|every)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PerSomething();

    [GeneratedRegex(@"\b(restores?|grants?|gains?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RestoreOrGrant();

    /// <summary>
    /// Stats the item's passives grant ("Attacking grants 20 Move Speed for 2 seconds"): usually for a while or under a
    /// condition, so kept apart from the item's stats and never counted in its gold value. The largest of each.
    /// </summary>
    public static IReadOnlyList<StatTotal> PassiveStats(string? description)
    {
        if (string.IsNullOrEmpty(description)) return [];
        var text = StatsBlock().Replace(description, " ");
        var found = new Dictionary<(string Name, bool Percent), double>();
        foreach (Match m in PassiveStat().Matches(text))
        {
            if (!PassiveStatNames.TryGetValue(m.Groups[4].Value.Trim(), out var name)) continue; // "max Mana", damage…
            if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0) continue;
            var before = Clause(text[..m.Index], fromEnd: true);
            var after = Clause(text[(m.Index + m.Length)..], fromEnd: false);
            if (NotOwnClause().IsMatch(before) || PerSomething().IsMatch(after)) continue;
            // "Restores 100 Mana" and "restore 60 Health and 25 Mana" refill; "restores Health and grants 20% Move Speed" grants.
            if (RestoreOrGrant().Matches(before) is { Count: > 0 } verbs && verbs[^1].Value.StartsWith("restore", StringComparison.OrdinalIgnoreCase)) continue;
            Add(name, value, m.Groups[3].Value == "%");
        }
        foreach (Match m in TotalIncrease().Matches(text))
            if (PassiveStatNames.TryGetValue(m.Groups[2].Value.Trim(), out var name) && double.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                Add(name, value, true);
        return found.Select(kv => new StatTotal(kv.Key.Name, kv.Value, kv.Key.Percent)).ToList();

        void Add(string name, double value, bool percent) =>
            found[(name, percent)] = Math.Max(found.GetValueOrDefault((name, percent)), value);
    }

    /// <summary>The plain text of the sentence part next to a match, up to a full stop, line break or colon.</summary>
    private static string Clause(string text, bool fromEnd)
    {
        var plain = Tag().Replace(text.Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase), " ");
        char[] stops = ['.', '\n', ':', '(', ')'];
        if (fromEnd)
        {
            var i = plain.LastIndexOfAny(stops);
            return i < 0 ? plain : plain[(i + 1)..];
        }
        var j = plain.IndexOfAny(stops);
        return j < 0 ? plain : plain[..j];
    }
}
