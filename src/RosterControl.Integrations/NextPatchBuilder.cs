using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using RosterControl.Core.GameData;
using RosterControl.Core.Localization;
using RosterControl.Core.Rules;

namespace RosterControl.Integrations;

/// <summary>
/// Works out the next-patch preview: the test server's (PBE) game files against live ones, from Community Dragon, for
/// champions (base stats, ability numbers, cooldowns, costs), items, runes and summoner spells, in every app language.
/// Run by tools/next-patch.cs; the app only downloads the result.
/// </summary>
public sealed class NextPatchBuilder(ConditionalFiles files, Action<string>? log = null)
{
    public static readonly Uri CommunityDragon = new("https://raw.communitydragon.org/");
    public static readonly Uri DataDragon = new("https://ddragon.leagueoflegends.com/");
    public const string Test = "pbe";
    public const string Live = "latest";

    /// <summary>Community Dragon's language folders of the app's languages ("default" is English).</summary>
    public static IReadOnlyList<string> Locales { get; } = AppLanguages.All.Select(l => l.CommunityDragonLocale).Distinct().ToList();

    /// <summary>The test server's patch and game build, and live's.</summary>
    public sealed record Builds(string Patch, string Build, string Live, string LiveBuild);

    /// <summary>Both builds; null when the test server isn't ahead of live (or either can't be read).</summary>
    public async Task<Builds?> FindAsync(CancellationToken ct)
    {
        var test = await ContentVersionAsync(Test, ct).ConfigureAwait(false);
        var live = await ContentVersionAsync(Live, ct).ConfigureAwait(false);
        if (test is null || live is null || GameDataClient.PatchOf(test) is not { } patch || GameDataClient.PatchOf(live) is not { } livePatch) return null;
        if (Compare(patch, livePatch) <= 0)
        {
            log?.Invoke($"The test server has {patch}, live has {livePatch}: no next patch to preview.");
            return null;
        }
        return new Builds(patch, test, livePatch, live);
    }

    private async Task<string?> ContentVersionAsync(string branch, CancellationToken ct)
    {
        using var meta = await files.GetJsonAsync(new Uri(CommunityDragon, $"{branch}/content-metadata.json"), ct).ConfigureAwait(false);
        return meta?.RootElement.TryGetProperty("version", out var v) == true ? v.GetString() : null;
    }

    /// <summary>"17.1" against "16.24": by number, not by text.</summary>
    internal static int Compare(string a, string b)
    {
        static (int, int) Parts(string p)
        {
            var s = p.Split('.');
            return (int.TryParse(s[0], out var x) ? x : 0, s.Length > 1 && int.TryParse(s[1], out var y) ? y : 0);
        }
        return Parts(a).CompareTo(Parts(b));
    }

    /// <summary>
    /// The preview in every language of <see cref="Locales"/>, each with its history carried over from
    /// <paramref name="previous"/> (the Worker's current preview in that language, if any).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, NextPatch>> BuildAsync(Builds builds, IReadOnlyDictionary<string, NextPatch?> previous, DateTimeOffset now,
        CancellationToken ct)
    {
        var champions = await ChampionsAsync(ct).ConfigureAwait(false);
        var spellIds = await SpellIdsAsync(ct).ConfigureAwait(false);

        // English first: stat names are only known in English, so the numbers come from it.
        var english = await ListsAsync(Live, Test, "default", spellIds, ct).ConfigureAwait(false);
        var entries = new List<NextEntry>(champions);
        entries.AddRange(Compare(english));
        log?.Invoke($"{builds.Patch} ({builds.Build}) against {builds.Live}: {entries.Count(e => e.Kind == NextKind.Champion)} champions, "
            + $"{entries.Count(e => e.Kind == NextKind.Item)} items, {entries.Count(e => e.Kind == NextKind.Rune)} runes, {entries.Count(e => e.Kind == NextKind.Spell)} summoner spells.");

        var result = new Dictionary<string, NextPatch>();
        foreach (var locale in Locales)
        {
            var localized = entries;
            if (locale != "default")
            {
                var lists = await ListsAsync(Live, Test, locale, spellIds, ct).ConfigureAwait(false);
                var newNames = await NewChampionNamesAsync(locale, ct).ConfigureAwait(false);
                localized = Localized(entries, lists, newNames);
            }
            var preview = new NextPatch(builds.Patch, builds.Live, builds.Build, builds.LiveBuild, now, now, NextPatchDiff.Sorted(localized));
            result[locale] = NextPatchDiff.Merge(preview, previous.GetValueOrDefault(locale), now);
        }
        return result;
    }

    /// <summary>
    /// The items, runes and summoner spells that changed from one live patch to the next (Community Dragon's patch folders,
    /// "16.23" → "16.24"), in every language of <see cref="Locales"/>: Patch review's list beside its champion changes.
    /// Same comparison as the preview; <see cref="NextPatch.Live"/> is <paramref name="from"/>.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, NextPatch>> ComparePatchesAsync(string from, string to, DateTimeOffset now, CancellationToken ct)
    {
        var spellIds = await SpellIdsAsync(ct).ConfigureAwait(false);
        var entries = Compare(await ListsAsync(from, to, "default", spellIds, ct).ConfigureAwait(false));
        log?.Invoke($"{to} against {from}: {entries.Count(e => e.Kind == NextKind.Item)} items, {entries.Count(e => e.Kind == NextKind.Rune)} runes, "
            + $"{entries.Count(e => e.Kind == NextKind.Spell)} summoner spells.");
        var result = new Dictionary<string, NextPatch>();
        foreach (var locale in Locales)
        {
            var localized = locale == "default" ? entries : Localized(entries, await ListsAsync(from, to, locale, spellIds, ct).ConfigureAwait(false), null);
            result[locale] = new NextPatch(to, from, to, from, now, now, NextPatchDiff.Sorted(localized));
        }
        return result;
    }

    /// <summary>Changed, new and removed items, runes and spells, worked out from the English lists (stat names are English).</summary>
    private static List<NextEntry> Compare(Lists lists)
    {
        var entries = new List<NextEntry>();
        entries.AddRange(Join(lists.LiveItems, lists.TestItems).Select(p => NextPatchDiff.Item(p.Live, p.Test)).OfType<NextEntry>());
        entries.AddRange(Join(lists.LiveRunes, lists.TestRunes).Select(p => NextPatchDiff.Text(NextKind.Rune, p.Live, p.Test)).OfType<NextEntry>());
        entries.AddRange(Join(lists.LiveSpells, lists.TestSpells).Select(p => NextPatchDiff.Text(NextKind.Spell, p.Live, p.Test)).OfType<NextEntry>());
        return entries;
    }

    /// <summary>The English entries with another language's names and texts.</summary>
    private static List<NextEntry> Localized(List<NextEntry> entries, Lists lists, IReadOnlyDictionary<string, string>? newNames) => entries.Select(e => e.Kind switch
    {
        NextKind.Item => NextPatchDiff.Localize(e, lists.LiveItems.GetValueOrDefault(e.Id)?.Name, lists.LiveItems.GetValueOrDefault(e.Id)?.Description,
            lists.TestItems.GetValueOrDefault(e.Id)?.Name, lists.TestItems.GetValueOrDefault(e.Id)?.Description, dropStats: true),
        NextKind.Rune => Localize(e, lists.LiveRunes, lists.TestRunes),
        NextKind.Spell => Localize(e, lists.LiveSpells, lists.TestSpells),
        _ when e.Status == NextStatus.New && newNames?.TryGetValue(e.Id, out var name) == true => e with { Name = name },
        _ => e,
    }).ToList();

    private static NextEntry Localize(NextEntry e, IReadOnlyDictionary<string, TextFacts> live, IReadOnlyDictionary<string, TextFacts> test) =>
        NextPatchDiff.Localize(e, live.GetValueOrDefault(e.Id)?.Name, live.GetValueOrDefault(e.Id)?.Text, test.GetValueOrDefault(e.Id)?.Name,
            test.GetValueOrDefault(e.Id)?.Text, dropStats: false);

    private static IEnumerable<(T? Live, T? Test)> Join<T>(IReadOnlyDictionary<string, T> live, IReadOnlyDictionary<string, T> test) where T : class =>
        live.Keys.Union(test.Keys).Select(id => (live.GetValueOrDefault(id), test.GetValueOrDefault(id)));

    // ---- Champions ----

    private async Task<List<NextEntry>> ChampionsAsync(CancellationToken ct)
    {
        var live = await SummaryAsync(Live, "default", ct).ConfigureAwait(false);
        var test = await SummaryAsync(Test, "default", ct).ConfigureAwait(false);
        var ranks = await RanksAsync(ct).ConfigureAwait(false);
        var entries = new ConcurrentBag<NextEntry>();
        foreach (var (alias, champion) in test.Where(t => !live.ContainsKey(t.Key)))
            entries.Add(new NextEntry(NextKind.Champion, alias, champion.Name, Asset(Test, champion.Portrait), NextStatus.New, ChangeDirection.Adjusted, []));

        await Parallel.ForEachAsync(test.Keys.Where(live.ContainsKey), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (alias, token) =>
        {
            var file = alias.ToLowerInvariant();
            using var before = await files.GetJsonAsync(new Uri(CommunityDragon, $"{Live}/game/data/characters/{file}/{file}.bin.json"), token).ConfigureAwait(false);
            using var after = await files.GetJsonAsync(new Uri(CommunityDragon, $"{Test}/game/data/characters/{file}/{file}.bin.json"), token).ConfigureAwait(false);
            if (before is null || after is null)
            {
                log?.Invoke($"{alias}: no game file on {(before is null ? Live : Test)}; left out.");
                return;
            }
            var championRanks = ranks.GetValueOrDefault(alias);
            if (PatchDiff.Compare(alias, Snapshot(before.RootElement, championRanks), Snapshot(after.RootElement, championRanks)) is { } change)
                entries.Add(new NextEntry(NextKind.Champion, alias, test[alias].Name, null, NextStatus.Changed, change.Overall,
                    change.Lines.Select(l => new NextLine(l)).ToList()));
        }).ConfigureAwait(false);
        return entries.ToList();
    }

    private sealed record Summary(string Name, string? Portrait);

    private async Task<Dictionary<string, Summary>> SummaryAsync(string branch, string locale, CancellationToken ct)
    {
        using var doc = await files.GetJsonAsync(new Uri(CommunityDragon, $"{branch}/plugins/rcp-be-lol-game-data/global/{locale}/v1/champion-summary.json"), ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No champion list on {branch} ({locale}).");
        var result = new Dictionary<string, Summary>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in doc.RootElement.EnumerateArray())
        {
            // Ids from 10000 up are special modes' copies ("Jade_Talon"), with the same names as the real champions.
            if (!c.TryGetProperty("id", out var id) || !id.TryGetInt32(out var n) || n is <= 0 or >= 10000) continue;
            if (Str(c, "alias") is not { Length: > 0 } alias) continue;
            result[alias] = new Summary(Str(c, "name") ?? alias, Str(c, "squarePortraitPath"));
        }
        return result;
    }

    private async Task<Dictionary<string, string>> NewChampionNamesAsync(string locale, CancellationToken ct)
    {
        var live = await SummaryAsync(Live, "default", ct).ConfigureAwait(false);
        var test = await SummaryAsync(Test, locale, ct).ConfigureAwait(false);
        return test.Where(t => !live.ContainsKey(t.Key)).ToDictionary(t => t.Key, t => t.Value.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Ranks per ability from live Data Dragon (Udyr's and Jayce's differ from 5/5/5/3); new champions use those.</summary>
    private async Task<Dictionary<string, Dictionary<char, int>>> RanksAsync(CancellationToken ct)
    {
        var result = new Dictionary<string, Dictionary<char, int>>(StringComparer.OrdinalIgnoreCase);
        if (await LiveDataDragonAsync(ct).ConfigureAwait(false) is not { } version) return result;
        using var full = await files.GetJsonAsync(new Uri(DataDragon, $"cdn/{version}/data/en_US/championFull.json"), ct).ConfigureAwait(false);
        if (full is null) return result;
        foreach (var champion in full.RootElement.GetProperty("data").EnumerateObject())
        {
            if (!champion.Value.TryGetProperty("spells", out var spells) || spells.ValueKind != JsonValueKind.Array) continue;
            var ranks = new Dictionary<char, int>();
            var i = 0;
            foreach (var spell in spells.EnumerateArray())
            {
                if (i >= 4) break;
                if (spell.TryGetProperty("maxrank", out var r) && r.TryGetInt32(out var rank) && rank > 0) ranks["QWER"[i]] = rank;
                i++;
            }
            result[champion.Name] = ranks;
        }
        return result;
    }

    private string? _liveDataDragon;

    private async Task<string?> LiveDataDragonAsync(CancellationToken ct)
    {
        if (_liveDataDragon is not null) return _liveDataDragon;
        using var versions = await files.GetJsonAsync(new Uri(DataDragon, "api/versions.json"), ct).ConfigureAwait(false);
        return _liveDataDragon = versions?.RootElement.EnumerateArray().Select(v => v.GetString()).FirstOrDefault(v => !string.IsNullOrEmpty(v));
    }

    /// <summary>
    /// A champion's numbers from its game file alone (Data Dragon has no test-server data, so live is read the same way):
    /// base stats from its character record, ability numbers, cooldowns and costs from its spells.
    /// </summary>
    public static ChampionSnapshot Snapshot(JsonElement bin, IReadOnlyDictionary<char, int>? ranks)
    {
        var stats = new Dictionary<string, double>();
        if (Record(bin) is { } record)
        {
            void Take(string key, double scale, params string[] names)
            {
                // The game files leave out zeros.
                var value = names.Select(n => Number(record, n)).FirstOrDefault(v => v is not null) ?? 0;
                stats[key] = Math.Round(value * scale, 3);
            }
            Take("health", 1, "baseHPModifiable", "baseHP");
            Take("healthPerLevel", 1, "hpPerLevelModifiable", "hpPerLevel");
            // Regeneration is per second in the game files, per 5 seconds everywhere players see it.
            Take("healthRegen", 5, "baseStaticHPRegenModifiable", "baseStaticHPRegen");
            Take("healthRegenPerLevel", 5, "hpRegenPerLevelModifiable", "hpRegenPerLevel");
            Take("attackDamage", 1, "baseDamageModifiable", "baseDamage");
            Take("attackDamagePerLevel", 1, "damagePerLevelModifiable", "damagePerLevel");
            Take("attackSpeed", 1, "attackSpeedModifiable", "attackSpeed");
            Take("attackSpeedPerLevel", 1, "attackSpeedPerLevelModifiable", "attackSpeedPerLevel");
            Take("attackRange", 1, "attackRangeModifiable", "attackRange");
            Take("armor", 1, "baseArmorModifiable", "baseArmor");
            Take("armorPerLevel", 1, "armorPerLevelModifiable", "armorPerLevel");
            Take("magicResist", 1, "baseMRModifiable", "baseMR", "baseSpellBlock");
            Take("magicResistPerLevel", 1, "mrPerLevelModifiable", "mrPerLevel", "spellBlockPerLevel");
            Take("moveSpeed", 1, "baseMoveSpeedModifiable", "baseMoveSpeed");

            // Mana or energy (other resources, such as fury or heat, have no base numbers players compare).
            if (record.TryGetProperty("primaryAbilityResource", out var resource) && resource.ValueKind == JsonValueKind.Object
                && (resource.TryGetProperty("arType", out var type) ? type.TryGetInt32(out var t) ? t : -1 : 0) is 0 or 1)
            {
                double Resource(string name, string hash) => Number(resource, name) ?? Number(resource, hash) ?? 0;
                stats["mana"] = Math.Round(Resource("arBase", "{726ee5cd}"), 3);
                stats["manaPerLevel"] = Math.Round(Resource("arPerLevel", "{6216bf7b}"), 3);
                stats["manaRegen"] = Math.Round(Resource("arBaseStaticRegen", "{c4ab3550}") * 5, 3);
                stats["manaRegenPerLevel"] = Math.Round(Resource("arRegenPerLevel", "{3a509002}") * 5, 3);
            }
        }
        return new ChampionSnapshot(stats, AbilityCalculations.Parse(bin, ranks, int.MaxValue), AbilityCalculations.Basics(bin, ranks));
    }

    private static JsonElement? Record(JsonElement bin)
    {
        if (bin.ValueKind != JsonValueKind.Object) return null;
        foreach (var prop in bin.EnumerateObject())
            if (prop.Name.EndsWith("/CharacterRecords/Root", StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.Object) return prop.Value;
        return null;
    }

    /// <summary>A number, or a modifiable number's base value; null when absent or not a number.</summary>
    private static double? Number(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("baseValue", out var inner)) value = inner;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d) ? d : null;
    }

    // ---- Items, runes, summoner spells ----

    private sealed record Lists(
        IReadOnlyDictionary<string, ItemFacts> LiveItems, IReadOnlyDictionary<string, ItemFacts> TestItems,
        IReadOnlyDictionary<string, TextFacts> LiveRunes, IReadOnlyDictionary<string, TextFacts> TestRunes,
        IReadOnlyDictionary<string, TextFacts> LiveSpells, IReadOnlyDictionary<string, TextFacts> TestSpells);

    /// <summary>The lists of two Community Dragon branches: <paramref name="live"/> before, <paramref name="test"/> after.</summary>
    private async Task<Lists> ListsAsync(string live, string test, string locale, IReadOnlyDictionary<string, string> spellIds, CancellationToken ct)
    {
        var (liveItems, testItems) = Shown(await ItemsAsync(live, locale, ct).ConfigureAwait(false), await ItemsAsync(test, locale, ct).ConfigureAwait(false));
        return new Lists(liveItems, testItems,
            await RunesAsync(live, locale, ct).ConfigureAwait(false), await RunesAsync(test, locale, ct).ConfigureAwait(false),
            await SpellsAsync(live, locale, spellIds, ct).ConfigureAwait(false), await SpellsAsync(test, locale, spellIds, ct).ConfigureAwait(false));
    }

    private async Task<JsonDocument> ListAsync(string branch, string locale, string name, CancellationToken ct) =>
        await files.GetJsonAsync(new Uri(CommunityDragon, $"{branch}/plugins/rcp-be-lol-game-data/global/{locale}/v1/{name}.json"), ct).ConfigureAwait(false)
        ?? throw new InvalidOperationException($"No {name} on {branch} ({locale}).");

    private sealed record ItemRow(ItemFacts Facts, bool Listed);

    private async Task<Dictionary<string, ItemRow>> ItemsAsync(string branch, string locale, CancellationToken ct)
    {
        using var doc = await ListAsync(branch, locale, "items", ct).ConfigureAwait(false);
        var result = new Dictionary<string, ItemRow>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id)) continue;
            // Six-digit ids are Arena's and other modes' copies (hidden in the app unless asked for); the rest only
            // when they're sold or cost something (quest rewards and internal items aren't).
            if (id <= 0 || id >= 100000) continue;
            var gold = item.TryGetProperty("priceTotal", out var p) && p.TryGetInt32(out var g) ? g : 0;
            var listed = item.TryGetProperty("inStore", out var s) && s.ValueKind == JsonValueKind.True || gold > 0;
            var key = id.ToString(CultureInfo.InvariantCulture);
            result[key] = new ItemRow(new ItemFacts(key, Str(item, "name") ?? key, Str(item, "description") ?? "", gold, Asset(branch, Str(item, "iconPath"))), listed);
        }
        return result;
    }

    /// <summary>Items listed on either side (an item that stops being sold is still compared, not "new" or "removed").</summary>
    private static (Dictionary<string, ItemFacts> Live, Dictionary<string, ItemFacts> Test) Shown(Dictionary<string, ItemRow> live, Dictionary<string, ItemRow> test)
    {
        var ids = live.Where(r => r.Value.Listed).Select(r => r.Key).Union(test.Where(r => r.Value.Listed).Select(r => r.Key)).ToHashSet();
        return (live.Where(r => ids.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value.Facts),
            test.Where(r => ids.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value.Facts));
    }

    private async Task<Dictionary<string, TextFacts>> RunesAsync(string branch, string locale, CancellationToken ct)
    {
        using var doc = await ListAsync(branch, locale, "perks", ct).ConfigureAwait(false);
        var result = new Dictionary<string, TextFacts>();
        foreach (var perk in doc.RootElement.EnumerateArray())
        {
            // Runes are 8000s, stat shards 5000s; other numbers are other modes' perks.
            if (!perk.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id) || id is < 5000 or >= 10000) continue;
            var key = id.ToString(CultureInfo.InvariantCulture);
            result[key] = new TextFacts(key, Str(perk, "name") ?? key, Str(perk, "longDesc") ?? "", null, Asset(branch, Str(perk, "iconPath")));
        }
        return result;
    }

    private async Task<Dictionary<string, TextFacts>> SpellsAsync(string branch, string locale, IReadOnlyDictionary<string, string> ids, CancellationToken ct)
    {
        using var doc = await ListAsync(branch, locale, "summoner-spells", ct).ConfigureAwait(false);
        var result = new Dictionary<string, TextFacts>();
        foreach (var spell in doc.RootElement.EnumerateArray())
        {
            if (!spell.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id)) continue;
            // Summoner's Rift and ARAM spells only (others belong to event modes).
            if (!spell.TryGetProperty("gameModes", out var modes) || modes.ValueKind != JsonValueKind.Array
                || !modes.EnumerateArray().Any(m => m.GetString() is "CLASSIC" or "ARAM")) continue;
            var number = id.ToString(CultureInfo.InvariantCulture);
            var key = ids.GetValueOrDefault(number, number);
            var cooldown = spell.TryGetProperty("cooldown", out var c) && c.TryGetDouble(out var d) ? d : (double?)null;
            result[key] = new TextFacts(key, Str(spell, "name") ?? key, Str(spell, "description") ?? "", cooldown, Asset(branch, Str(spell, "iconPath")));
        }
        return result;
    }

    /// <summary>Data Dragon's spell ids ("SummonerFlash") by number ("4"): builds save those.</summary>
    private async Task<Dictionary<string, string>> SpellIdsAsync(CancellationToken ct)
    {
        var result = new Dictionary<string, string>();
        if (await LiveDataDragonAsync(ct).ConfigureAwait(false) is not { } version) return result;
        using var doc = await files.GetJsonAsync(new Uri(DataDragon, $"cdn/{version}/data/en_US/summoner.json"), ct).ConfigureAwait(false);
        if (doc is null) return result;
        foreach (var spell in doc.RootElement.GetProperty("data").EnumerateObject())
            if (Str(spell.Value, "key") is { } key) result[key] = spell.Name;
        return result;
    }

    /// <summary>"/lol-game-data/assets/ASSETS/Items/Icons2D/1054.png" → its Community Dragon URL (lower case).</summary>
    internal static string? Asset(string branch, string? path)
    {
        const string prefix = "/lol-game-data/assets/";
        if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return $"{CommunityDragon}{branch}/plugins/rcp-be-lol-game-data/global/default/{path[prefix.Length..].ToLowerInvariant()}";
    }

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
