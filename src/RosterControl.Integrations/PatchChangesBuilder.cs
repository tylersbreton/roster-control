using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using RosterControl.Core.GameData;
using RosterControl.Core.Rules;

namespace RosterControl.Integrations;

/// <summary>
/// Works out a patch's champion changes from the game files: every champion's base stats (Data Dragon) and ability
/// numbers, cooldowns and costs (Community Dragon) on the patch and the one before, compared with <see cref="PatchDiff"/>.
/// Run by the patch-changes GitHub Action (tools/patch-changes.cs), which stores the result for the Worker to serve, so
/// apps download one small file instead of every champion's files twice.
/// </summary>
public sealed class PatchChangesBuilder(HttpClient http, Action<string>? log = null)
{
    public static readonly Uri DataDragon = new("https://ddragon.leagueoflegends.com/");
    public static readonly Uri CommunityDragon = new("https://raw.communitydragon.org/");

    /// <summary>The newest patch and the one before it, with their Data Dragon versions.</summary>
    public sealed record Patches(string Patch, string Version, string Previous, string PreviousVersion);

    /// <summary>
    /// The patch Community Dragon's "latest" holds, when Data Dragon has it too, and the patch before it; null while one
    /// of them hasn't caught up with a new patch.
    /// </summary>
    public async Task<Patches?> FindPatchesAsync(CancellationToken ct)
    {
        using var meta = await GetJsonAsync(new Uri(CommunityDragon, "latest/content-metadata.json"), ct).ConfigureAwait(false);
        var patch = GameDataClient.PatchOf(meta?.RootElement.TryGetProperty("version", out var v) == true ? v.GetString() : null);
        using var versions = await GetJsonAsync(new Uri(DataDragon, "api/versions.json"), ct).ConfigureAwait(false);
        if (patch is null || versions is null) return null;
        var all = versions.RootElement.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList();
        var version = all.FirstOrDefault(x => PatchOfVersion(x) == patch);
        if (version is null)
        {
            log?.Invoke($"Data Dragon doesn't have {patch} yet.");
            return null;
        }
        // Newest first: the first version after this patch's that belongs to another patch.
        var previousVersion = all.Skip(all.IndexOf(version) + 1).FirstOrDefault(x => PatchOfVersion(x) != patch);
        if (previousVersion is null) return null;
        return new Patches(patch, version, PatchOfVersion(previousVersion), previousVersion);
    }

    /// <summary>"16.24.1" → "16.24".</summary>
    public static string PatchOfVersion(string version)
    {
        var parts = version.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : version;
    }

    /// <summary>Every champion on both patches whose numbers changed, by name.</summary>
    public async Task<PatchChanges> BuildAsync(Patches patches, DateTimeOffset now, CancellationToken ct)
    {
        using var current = await GetJsonAsync(new Uri(DataDragon, $"cdn/{patches.Version}/data/en_US/championFull.json"), ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No champion data for {patches.Version}.");
        using var previous = await GetJsonAsync(new Uri(DataDragon, $"cdn/{patches.PreviousVersion}/data/en_US/champion.json"), ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No champion data for {patches.PreviousVersion}.");
        var after = current.RootElement.GetProperty("data");
        var before = previous.RootElement.GetProperty("data");

        var changes = new ConcurrentBag<ChampionPatchChange>();
        var champions = after.EnumerateObject().Select(p => p.Name).ToList();
        await Parallel.ForEachAsync(champions, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (id, token) =>
        {
            if (!before.TryGetProperty(id, out var oldEntry)) return; // new this patch: nothing to compare with
            var entry = after.GetProperty(id);
            var ranks = Ranks(entry);
            var file = id.ToLowerInvariant();
            using var oldBin = await GetJsonAsync(new Uri(CommunityDragon, $"{patches.Previous}/game/data/characters/{file}/{file}.bin.json"), token).ConfigureAwait(false);
            using var newBin = await GetJsonAsync(new Uri(CommunityDragon, $"{patches.Patch}/game/data/characters/{file}/{file}.bin.json"), token).ConfigureAwait(false);
            if (oldBin is null || newBin is null)
            {
                log?.Invoke($"{id}: no game file for {(oldBin is null ? patches.Previous : patches.Patch)}; left out.");
                return;
            }
            var change = PatchDiff.Compare(id, Snapshot(oldEntry, oldBin.RootElement, ranks), Snapshot(entry, newBin.RootElement, ranks));
            if (change is not null) changes.Add(change);
        }).ConfigureAwait(false);

        return new PatchChanges(patches.Patch, patches.Previous, now, changes.OrderBy(c => c.Champion, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>Ranks per ability from Data Dragon (Udyr's and Jayce's differ from 5/5/5/3).</summary>
    private static Dictionary<char, int>? Ranks(JsonElement entry)
    {
        if (!entry.TryGetProperty("spells", out var spells) || spells.ValueKind != JsonValueKind.Array) return null;
        var result = new Dictionary<char, int>();
        var i = 0;
        foreach (var spell in spells.EnumerateArray())
        {
            if (i >= 4) break;
            if (spell.TryGetProperty("maxrank", out var r) && r.TryGetInt32(out var rank) && rank > 0) result["QWER"[i]] = rank;
            i++;
        }
        return result;
    }

    /// <summary>One patch's numbers of a champion: its Data Dragon entry (stats) and its game file (abilities).</summary>
    public static ChampionSnapshot Snapshot(JsonElement dataDragonEntry, JsonElement bin, IReadOnlyDictionary<char, int>? ranks)
    {
        var stats = new Dictionary<string, double>();
        if (dataDragonEntry.TryGetProperty("stats", out var s) && s.ValueKind == JsonValueKind.Object)
        {
            void Take(string key, string name)
            {
                if (s.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var d)) stats[key] = Math.Round(d, 3);
            }
            Take("health", "hp");
            Take("healthPerLevel", "hpperlevel");
            Take("healthRegen", "hpregen");
            Take("healthRegenPerLevel", "hpregenperlevel");
            Take("mana", "mp");
            Take("manaPerLevel", "mpperlevel");
            Take("manaRegen", "mpregen");
            Take("manaRegenPerLevel", "mpregenperlevel");
            Take("attackDamage", "attackdamage");
            Take("attackDamagePerLevel", "attackdamageperlevel");
            Take("attackSpeed", "attackspeed");
            Take("attackSpeedPerLevel", "attackspeedperlevel");
            Take("attackRange", "attackrange");
            Take("armor", "armor");
            Take("armorPerLevel", "armorperlevel");
            Take("magicResist", "spellblock");
            Take("magicResistPerLevel", "spellblockperlevel");
            Take("moveSpeed", "movespeed");
        }
        // Data Dragon reports no attack damage growth since 16.22: the game file has it.
        if (AbilityCalculations.AttackDamagePerLevel(bin) is { } growth) stats["attackDamagePerLevel"] = Math.Round(growth, 3);
        else stats.Remove("attackDamagePerLevel");
        return new ChampionSnapshot(stats, AbilityCalculations.Parse(bin, ranks, int.MaxValue), AbilityCalculations.Basics(bin, ranks));
    }

    /// <summary>The document at <paramref name="url"/>; null when it isn't there (404). Retries other failures twice.</summary>
    private async Task<JsonDocument?> GetJsonAsync(Uri url, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < 3 && ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                log?.Invoke($"{url}: {ex.Message}; trying again.");
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct).ConfigureAwait(false);
            }
        }
    }
}
