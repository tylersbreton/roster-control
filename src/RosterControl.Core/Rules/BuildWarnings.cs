using System.Text.RegularExpressions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Core.Rules;

/// <summary>A likely mistake in a build.</summary>
/// <param name="Code">Stable id for ignoring it per build, e.g. "same-passive:lifeline" (specific enough that a new problem shows again).</param>
/// <param name="Text">One line: what's wrong.</param>
/// <param name="Detail">Why it matters or what to check.</param>
public sealed record BuildWarning(string Code, string Text, string Detail);

/// <summary>
/// Checks a build for things that are probably mistakes: missing or doubled boots, items whose unique passives don't stack,
/// more than six core items, items from another map, Smite or role items in the wrong role, an unfinished rune page and gaps
/// in the skill order. Only things that are there and look wrong are flagged, so a new, empty build has no warnings.
/// </summary>
public static partial class BuildWarnings
{
    public const int MaxItems = 6;
    public const string SmiteId = "SummonerSmite";

    [GeneratedRegex("<passive>([^<]+)</passive>", RegexOptions.IgnoreCase)]
    private static partial Regex Passive();

    /// <summary>The named passives in an item's description ("Lifeline", "Spellblade").</summary>
    public static IReadOnlyList<string> Passives(ItemInfo item) =>
        Passive().Matches(item.Description).Select(m => m.Groups[1].Value.Trim().TrimEnd(':').Trim()).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static IReadOnlyList<BuildWarning> Check(Build build, GameDataSnapshot game)
    {
        var list = new List<BuildWarning>();
        var all = build.Items.Blocks.SelectMany(b => b.Items).Select(game.Item).OfType<ItemInfo>().ToList();
        var coreBlock = BuildSelection.CoreBlock(build);
        var core = (coreBlock?.Items ?? []).Select(game.Item).OfType<ItemInfo>().ToList();
        var coreName = string.IsNullOrWhiteSpace(coreBlock?.Name) ? L.T("core") : coreBlock!.Name;
        var role = build.Role;

        // ── Core block ─────────────────────────────────────────────────────────────────────────────
        var counted = core.Where(i => i.Tier is not (ItemTier.Consumable or ItemTier.Trinket)).ToList();
        // A component listed before what it builds into (Boots, then Sorcerer's Shoes) is a build path, not a second item.
        var finished = counted.Where(i => !counted.Any(o => o.Id != i.Id && o.From.Contains(i.Id))).ToList();

        var boots = finished.Where(i => i.Tier == ItemTier.Boots).Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (boots.Count > 1)
            list.Add(new BuildWarning("two-boots", L.F("Two pairs of boots in {0}: {1}", coreName, Join(boots)),
                L.T("You can only carry one pair. Put the alternative in a situational block.")));

        var legendaries = finished.Where(i => i.Tier == ItemTier.Legendary).ToList();
        foreach (var g in legendaries.GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            list.Add(new BuildWarning("duplicate:" + Key(g.Key), L.F("{0} is in {1} twice", g.Key, coreName),
                L.T("Legendary items can only be bought once.")));

        var byPassive = legendaries.Concat(finished.Where(i => i.Tier == ItemTier.Boots))
            .DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .SelectMany(i => Passives(i).Select(p => (Passive: p, Item: i)))
            .GroupBy(x => x.Passive, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1);
        foreach (var g in byPassive)
            list.Add(new BuildWarning("same-passive:" + Key(g.Key), L.F("{0} share the {1} passive", Join(g.Select(x => x.Item.Name)), g.Key),
                L.F("Items with the same unique passive don't stack: only one {0} works.", g.Key)));

        if (finished.Count > MaxItems)
            list.Add(new BuildWarning("too-many", L.F("{0} has {1} items", coreName, finished.Count),
                L.F("You can carry {0} items (plus a trinket). Move the extras to a situational block.", MaxItems)));

        if (legendaries.Count >= 3 && !all.Any(i => i.Tier == ItemTier.Boots))
            list.Add(new BuildWarning("no-boots", L.T("No boots in this build"),
                L.T("Most champions buy boots. Ignore this if the build skips them on purpose.")));

        // ── Map ────────────────────────────────────────────────────────────────────────────────────
        var distinct = all.DistinctBy(i => i.Id).ToList();
        if (role is not null)
        {
            var notOnRift = distinct.Where(i => !i.OnSummonersRift).Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (notOnRift.Count > 0)
                list.Add(new BuildWarning("map:" + Key(string.Join(",", notOnRift)), L.F("Not on Summoner's Rift: {0}", Join(notOnRift)),
                    L.F("This is a {0} build, but these items are only in other modes (e.g. ARAM).", role.Value.DisplayName())));
        }
        else
        {
            var aramOnly = distinct.Where(i => i.OnAram && !i.OnSummonersRift).Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var riftOnly = distinct.Where(i => i.OnSummonersRift && !i.OnAram).Select(i => i.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (aramOnly.Count > 0 && riftOnly.Count > 0)
                list.Add(new BuildWarning("mixed-maps", L.F("Mixes ARAM-only ({0}) and Rift-only items ({1})", Join(aramOnly), Join(riftOnly)),
                    L.T("No single map has all of these items.")));
        }

        // ── Role: Smite, jungle pets, support item ─────────────────────────────────────────────────
        var spells = build.SummonerSpells.Where(s => !string.IsNullOrEmpty(s)).ToList();
        var hasSmite = spells.Contains(SmiteId, StringComparer.OrdinalIgnoreCase);
        var pets = distinct.Where(IsJunglePet).ToList();
        var supportItems = distinct.Where(IsSupportItem).ToList();
        if (role == Position.Jungle)
        {
            if (spells.Count > 0 && !hasSmite)
                list.Add(new BuildWarning("jungle-no-smite", L.T("Jungle build without Smite"), L.T("Junglers need Smite for camps, objectives and their jungle companion.")));
            if (all.Count > 0 && pets.Count == 0)
                list.Add(new BuildWarning("jungle-no-pet", L.T("No jungle companion item"), L.T("Jungle builds start with a companion: Scorchclaw Pup, Gustwalker Hatchling or Mosstomper Seedling.")));
        }
        else if (role is not null)
        {
            if (hasSmite)
                list.Add(new BuildWarning("smite-off-role", L.F("Smite in a {0} build", role.Value.DisplayName()), L.T("Smite is for the jungle. Change the role if this is a jungle build.")));
            if (pets.Count > 0)
                list.Add(new BuildWarning("pet-off-role", L.F("{0} in a {1} build", pets[0].Name, role.Value.DisplayName()), L.T("Jungle companions are for the jungle.")));
        }
        if (role == Position.Support && all.Count > 0 && supportItems.Count == 0)
            list.Add(new BuildWarning("support-no-quest", L.T("No support item"), L.T("Supports start with World Atlas, which upgrades as you earn gold.")));
        else if (role is not null and not Position.Support && supportItems.Count > 0)
            list.Add(new BuildWarning("support-item-off-role", L.F("{0} in a {1} build", supportItems[0].Name, role.Value.DisplayName()), L.T("The support item is meant for the support; it shares gold poorly in other roles.")));

        if (spells.Count == 2 && string.Equals(spells[0], spells[1], StringComparison.OrdinalIgnoreCase))
            list.Add(new BuildWarning("same-spell", L.T("The same summoner spell twice"), L.T("Pick two different summoner spells.")));

        // ── Runes and skill order ──────────────────────────────────────────────────────────────────
        var runes = build.Runes;
        if (runes.PrimaryStyleId is not null && !RunePageRules.IsComplete(runes))
        {
            var missingPrimary = Math.Max(0, 4 - runes.PrimaryPerks.Count(id => id != 0));
            var missingSecondary = Math.Max(0, 2 - runes.SubPerks.Count(id => id != 0));
            var missingShards = Math.Max(0, 3 - runes.Shards.Count(id => id != 0));
            var parts = new List<string>();
            if (missingPrimary > 0) parts.Add(L.P("{0} primary rune", "{0} primary runes", missingPrimary));
            if (runes.SubStyleId is null) parts.Add(L.T("the secondary path"));
            else if (missingSecondary > 0) parts.Add(L.P("{0} secondary rune", "{0} secondary runes", missingSecondary));
            if (missingShards > 0) parts.Add(L.P("{0} stat shard", "{0} stat shards", missingShards));
            list.Add(new BuildWarning("runes-incomplete", L.T("The rune page isn't finished") + (parts.Count > 0 ? L.F(": {0} missing", Join(parts)) : ""),
                L.T("The client won't accept an unfinished page.")));
        }

        if (SkillGap(build.SkillOrder) is { } gap)
            list.Add(new BuildWarning("skill-gap", L.F("Level {0} has no ability in the skill order", gap), L.T("Every level from 1 up to the last one you filled needs an ability.")));

        return list;
    }

    /// <summary>The first empty level before the last filled one; null when there's no gap.</summary>
    public static int? SkillGap(string? order)
    {
        if (string.IsNullOrEmpty(order)) return null;
        var last = order.LastIndexOfAny(['Q', 'W', 'E', 'R']);
        for (var i = 0; i < last; i++)
            if (order[i] is not ('Q' or 'W' or 'E' or 'R')) return i + 1;
        return null;
    }

    public static bool IsJunglePet(ItemInfo item) => item.Tags.Contains("Jungle", StringComparer.OrdinalIgnoreCase) && item.Tier == ItemTier.Starter;

    public static bool IsSupportItem(ItemInfo item) =>
        item.Tags.Contains("GoldPer", StringComparer.OrdinalIgnoreCase) && item.Tags.Contains("Vision", StringComparer.OrdinalIgnoreCase);

    private static string Join(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            2 => L.F("{0} and {1}", list[0], list[1]),
            _ => L.F("{0} and {1}", string.Join(L.T(", "), list.Take(list.Count - 1)), list[^1]),
        };
    }

    private static string Key(string text) => new(text.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == ',').ToArray());
}
