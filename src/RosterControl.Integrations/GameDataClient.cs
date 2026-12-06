using System.Text.Json;
using RosterControl.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace RosterControl.Integrations;

/// <summary>
/// HTTP + disk cache client for the keyless public sources: Data Dragon, Community Dragon and Meraki Analytics.
/// <list type="bullet">
/// <item>The patch list is always checked online first (short timeout) so a new patch is never missed; the cached copy is
/// used when offline.</item>
/// <item>Versioned Data Dragon files never change once published, so they are cached forever (per patch) and old patches
/// are pruned.</item>
/// <item>"Latest" documents (Community Dragon, Meraki) are refreshed periodically, when the patch changes, or when they
/// are missing a champion.</item>
/// </list>
/// </summary>
public sealed class GameDataClient
{
    public static readonly Uri DataDragonBase = new("https://ddragon.leagueoflegends.com/");
    public static readonly Uri CommunityDragonBase = new("https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/");

    /// <summary>Community Dragon's game data folder for <see cref="CommunityDragonLocale"/> ("default" is English).</summary>
    public static Uri CommunityDragonFor(string locale) => new($"https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/{locale}/v1/");
    public static readonly Uri MerakiChampions = new("https://cdn.merakianalytics.com/riot/lol/resources/latest/en-US/champions.json");
    /// <summary>
    /// Data Dragon's language for champion, item, rune and spell text (the app's language; "en_US" by default). Files
    /// are cached per locale, so switching back and forth doesn't download again.
    /// </summary>
    public static string Locale { get; set; } = "en_US";

    /// <summary>Community Dragon's language folder for rune page text ("default" is English).</summary>
    public static string CommunityDragonLocale { get; set; } = "default";

    private static readonly TimeSpan VersionCheckTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan CommunityDragonMaxAge = TimeSpan.FromDays(1);
    private static readonly TimeSpan PositionsMaxAge = TimeSpan.FromDays(7);
    /// <summary>When champions are missing from the positions map (a new champion), retry at most this often.</summary>
    private static readonly TimeSpan PositionsMissingRetry = TimeSpan.FromHours(12);

    private readonly HttpClient _http;
    private readonly ILogger<GameDataClient> _logger;
    private readonly string _cacheRoot;

    public GameDataClient(HttpClient http, IAppPaths paths, ILogger<GameDataClient> logger)
    {
        _http = http;
        _logger = logger;
        _http.Timeout = TimeSpan.FromSeconds(60);
        _cacheRoot = Path.Combine(paths.CacheDirectory, "data");
        Directory.CreateDirectory(_cacheRoot);
    }

    public string CacheRoot => _cacheRoot;

    /// <summary>
    /// versions.json (newest first), checked online first; falls back to the cached copy when offline
    /// (<c>FromCache</c> is then true).
    /// </summary>
    public async Task<(IReadOnlyList<string> Versions, bool FromCache)> GetVersionsAsync(CancellationToken ct)
    {
        var (doc, fromCache) = await GetCachedCoreAsync(new Uri(DataDragonBase, "api/versions.json"), Path.Combine(_cacheRoot, "versions.json"),
            TimeSpan.Zero, ct, VersionCheckTimeout).ConfigureAwait(false);
        using (doc)
        {
            var versions = doc.RootElement.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrEmpty(s) && char.IsDigit(s[0])).Cast<string>().ToList();
            return (versions, fromCache);
        }
    }

    /// <summary>A versioned Data Dragon data file (immutable once published), e.g. "champion.json" or "champion/Ahri.json".</summary>
    /// <param name="locale">Another language than <see cref="Locale"/> (the English names next to a translation).</param>
    public Task<JsonDocument> GetDataAsync(string version, string file, CancellationToken ct, string? locale = null)
    {
        var l = locale ?? Locale;
        return GetCachedAsync(new Uri(DataDragonBase, $"cdn/{version}/data/{l}/{file}"), Path.Combine(_cacheRoot, version, l, file), maxAge: null, ct);
    }

    /// <summary>Community Dragon game data (perks.json, perkstyles.json): stat shards and rune page art not in Data Dragon.</summary>
    /// <param name="preferCache">Use the cached copy whatever its age (fast start-up); only download when missing.</param>
    public Task<JsonDocument> GetCommunityDragonAsync(string file, bool forceRefresh, CancellationToken ct, bool preferCache = false)
    {
        // English stays where 1.13 and earlier cached it; other languages get a folder each.
        var locale = CommunityDragonLocale;
        var path = locale == "default" ? Path.Combine(_cacheRoot, "cdragon", file) : Path.Combine(_cacheRoot, "cdragon", locale, file);
        var maxAge = forceRefresh ? TimeSpan.Zero : preferCache && File.Exists(path) ? (TimeSpan?)null : CommunityDragonMaxAge;
        return GetCachedAsync(new Uri(CommunityDragonFor(locale), file), path, maxAge, ct);
    }

    public static readonly Uri CommunityDragonLatest = new("https://raw.communitydragon.org/latest/");
    private static readonly TimeSpan CommunityDragonPatchMaxAge = TimeSpan.FromHours(6);

    /// <summary>
    /// A champion's game data (<c>{id}.bin.json</c>, ability formulas) from Community Dragon, with the game patch it
    /// is from (e.g. "16.23"). Cached per Data Dragon version and Community Dragon patch, so it's re-downloaded once
    /// Community Dragon catches up with a new patch.
    /// </summary>
    public async Task<(JsonDocument Doc, string Patch)> GetCharacterDataAsync(string championId, string version, CancellationToken ct)
    {
        var patch = await CommunityDragonPatchAsync(ct).ConfigureAwait(false);
        var id = championId.ToLowerInvariant();
        var doc = await GetCachedAsync(new Uri(CommunityDragonLatest, $"game/data/characters/{id}/{id}.bin.json"),
            Path.Combine(_cacheRoot, version, "cdragon-game", patch, id + ".bin.json"), maxAge: null, ct).ConfigureAwait(false);
        return (doc, patch);
    }

    /// <summary>Rune game data (formulas of Electrocute, Grasp…), cached per Data Dragon version and game patch.</summary>
    public async Task<(JsonDocument Doc, string Patch)> GetPerkDataAsync(string version, CancellationToken ct)
    {
        var patch = await CommunityDragonPatchAsync(ct).ConfigureAwait(false);
        var doc = await GetCachedAsync(new Uri(CommunityDragonLatest, "game/perks.cdtb.bin.json"),
            Path.Combine(_cacheRoot, version, "cdragon-game", patch, "perks.cdtb.bin.json"), maxAge: null, ct).ConfigureAwait(false);
        return (doc, patch);
    }

    /// <summary>The game patch Community Dragon's "latest" currently holds (re-checked every few hours).</summary>
    private async Task<string> CommunityDragonPatchAsync(CancellationToken ct)
    {
        using var meta = await GetCachedAsync(new Uri(CommunityDragonLatest, "content-metadata.json"), Path.Combine(_cacheRoot, "cdragon", "content-metadata.json"),
            CommunityDragonPatchMaxAge, ct).ConfigureAwait(false);
        return PatchOf(meta.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null) ?? "latest";
    }

    /// <summary>"16.23.8418428+branch.releases-16-23.content.release" → "16.23".</summary>
    internal static string? PatchOf(string? contentVersion)
    {
        if (string.IsNullOrEmpty(contentVersion)) return null;
        var parts = contentVersion.Split('.', '+');
        return parts.Length >= 2 && int.TryParse(parts[0], out _) && int.TryParse(parts[1], out _) ? $"{parts[0]}.{parts[1]}" : null;
    }

    /// <summary>The patch list as last downloaded (newest first), without any network access.</summary>
    public IReadOnlyList<string> ReadCachedVersions()
    {
        try
        {
            var path = Path.Combine(_cacheRoot, "versions.json");
            if (!File.Exists(path)) return [];
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.EnumerateArray().Select(e => e.GetString()).Where(s => !string.IsNullOrEmpty(s) && char.IsDigit(s[0])).Cast<string>().ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }

    public bool IsDataCached(string version, string file, string? locale = null) => File.Exists(Path.Combine(_cacheRoot, version, locale ?? Locale, file));

    public bool IsVersionCached(string version) =>
        new[] { "champion.json", "item.json", "runesReforged.json", "summoner.json" }.All(f => File.Exists(Path.Combine(_cacheRoot, version, Locale, f)));

    public IEnumerable<string> CachedVersions() =>
        Directory.Exists(_cacheRoot)
            ? Directory.EnumerateDirectories(_cacheRoot).Select(Path.GetFileName).Where(n => n is not null && char.IsDigit(n[0])).Cast<string>().Where(IsVersionCached)
            : [];

    /// <summary>Deletes cached data of patches not in <paramref name="keep"/>. Returns the removed versions.</summary>
    public IReadOnlyList<string> PruneVersions(IReadOnlyCollection<string> keep)
    {
        var removed = new List<string>();
        if (!Directory.Exists(_cacheRoot)) return removed;
        foreach (var dir in Directory.EnumerateDirectories(_cacheRoot))
        {
            var name = Path.GetFileName(dir);
            if (name.Length == 0 || !char.IsDigit(name[0]) || keep.Contains(name)) continue;
            try
            {
                Directory.Delete(dir, recursive: true);
                removed.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug("Could not prune {Dir}: {Message}", dir, ex.Message);
            }
        }
        return removed;
    }

    /// <summary>Small persisted markers, e.g. which patch the Community Dragon documents were fetched for.</summary>
    public string? ReadMarker(string name)
    {
        var path = Path.Combine(_cacheRoot, name + ".marker");
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void WriteMarker(string name, string value)
    {
        try
        {
            File.WriteAllText(Path.Combine(_cacheRoot, name + ".marker"), value);
        }
        catch (IOException ex)
        {
            _logger.LogDebug("Could not write marker {Name}: {Message}", name, ex.Message);
        }
    }

    /// <summary>
    /// Champion → positions (TOP, JUNGLE, ...) from Meraki Analytics. The source document is large (~13 MB), so only the
    /// derived mapping is cached (7 days). It is refreshed sooner when <paramref name="championIds"/> contains a champion
    /// it doesn't know (a newly released champion). Returns an empty map if unavailable; positions are optional.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetPositionsAsync(bool forceRefresh, IReadOnlyCollection<string> championIds, CancellationToken ct, bool preferCache = false)
    {
        var cachePath = Path.Combine(_cacheRoot, "positions.json");
        var exists = File.Exists(cachePath);
        var cached = exists ? await TryReadPositionsAsync(cachePath, ct).ConfigureAwait(false) : null;
        if (cached is not null && preferCache && !forceRefresh) return cached;
        // Caches from before 1.6 have no growth file: download once to add it.
        if (cached is not null && !forceRefresh && File.Exists(GrowthPath))
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath);
            var missing = championIds.Where(id => !cached.ContainsKey(id)).ToList();
            if (age < PositionsMaxAge && (missing.Count == 0 || age < PositionsMissingRetry)) return cached;
            if (missing.Count > 0) _logger.LogInformation("Refreshing champion positions; missing {Champions}", string.Join(", ", missing));
        }
        try
        {
            using var response = await _http.GetAsync(MerakiChampions, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
            var growth = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var champ in doc.RootElement.EnumerateObject())
            {
                if (champ.Value.ValueKind != JsonValueKind.Object) continue;
                if (champ.Value.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object
                    && stats.TryGetProperty("attackDamage", out var ad) && ad.ValueKind == JsonValueKind.Object
                    && ad.TryGetProperty("perLevel", out var perLevel) && perLevel.TryGetDouble(out var value))
                    growth[champ.Name] = value;
                if (!champ.Value.TryGetProperty("positions", out var positions) || positions.ValueKind != JsonValueKind.Array) continue;
                map[champ.Name] = positions.EnumerateArray().Select(p => p.GetString() ?? "").Where(p => p.Length > 0).ToList();
            }
            var growthTmp = GrowthPath + ".tmp";
            await File.WriteAllTextAsync(growthTmp, JsonSerializer.Serialize(growth), ct).ConfigureAwait(false);
            File.Move(growthTmp, GrowthPath, overwrite: true);
            var tmp = cachePath + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(map), ct).ConfigureAwait(false);
            File.Move(tmp, cachePath, overwrite: true); // also restarts the retry clock when Meraki hasn't caught up yet
            return map;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException && !ct.IsCancellationRequested)
        {
            _logger.LogWarning("Champion positions unavailable ({Message}); using cached copy if present", ex.Message);
            return cached ?? new Dictionary<string, IReadOnlyList<string>>();
        }
    }

    private string GrowthPath => Path.Combine(_cacheRoot, "champion-growth.json");

    /// <summary>Whether AD growth per champion has been saved (caches from before 1.6 don't have it).</summary>
    public bool HasAttackDamageGrowth => File.Exists(GrowthPath);

    /// <summary>
    /// Attack damage gained per level by champion, from Meraki Analytics (saved with the positions). Data Dragon reports 0
    /// for every champion since patch 16.22, so this fills the gap; empty when unavailable.
    /// </summary>
    public IReadOnlyDictionary<string, double> ReadAttackDamageGrowth()
    {
        try
        {
            if (!File.Exists(GrowthPath)) return new Dictionary<string, double>();
            var map = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(GrowthPath));
            return map is null ? new Dictionary<string, double>() : new Dictionary<string, double>(map, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new Dictionary<string, double>();
        }
    }

    private static async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>?> TryReadPositionsAsync(string path, CancellationToken ct)
    {
        try
        {
            await using var fs = File.OpenRead(path);
            var map = await JsonSerializer.DeserializeAsync<Dictionary<string, List<string>>>(fs, cancellationToken: ct).ConfigureAwait(false);
            return map?.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    /// <param name="maxAge">null = immutable (cache forever); otherwise re-download when the cached copy is older.</param>
    /// <param name="networkTimeout">Optional shorter timeout for the network attempt before falling back to the cache.</param>
    private async Task<JsonDocument> GetCachedAsync(Uri uri, string cachePath, TimeSpan? maxAge, CancellationToken ct) =>
        (await GetCachedCoreAsync(uri, cachePath, maxAge, ct, null).ConfigureAwait(false)).Doc;

    private async Task<(JsonDocument Doc, bool FromCache)> GetCachedCoreAsync(Uri uri, string cachePath, TimeSpan? maxAge, CancellationToken ct, TimeSpan? networkTimeout)
    {
        var exists = File.Exists(cachePath);
        var fresh = exists && (maxAge is null || DateTime.UtcNow - File.GetLastWriteTimeUtc(cachePath) < maxAge);
        if (fresh)
        {
            try
            {
                return (await ReadAsync(cachePath, ct).ConfigureAwait(false), true);
            }
            catch (JsonException)
            {
                _logger.LogWarning("Corrupt cache file {Path}; re-downloading", cachePath);
            }
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (networkTimeout is { } t && exists) timeout.CancelAfter(t); // only shorten when there is a fallback
            using var response = await _http.GetAsync(uri, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            var doc = JsonDocument.Parse(bytes); // validate before caching
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            var tmp = cachePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
            File.Move(tmp, cachePath, overwrite: true);
            return (doc, false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            if (!exists) throw;
            _logger.LogWarning("Could not refresh {Uri} ({Message}); using cached copy", uri, ex.Message);
            return (await ReadAsync(cachePath, ct).ConfigureAwait(false), true);
        }
    }

    private static async Task<JsonDocument> ReadAsync(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        return await JsonDocument.ParseAsync(fs, cancellationToken: ct).ConfigureAwait(false);
    }
}
