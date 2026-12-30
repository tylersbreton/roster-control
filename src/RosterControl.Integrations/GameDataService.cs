using System.Collections.Concurrent;
using System.Text.Json;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RosterControl.Integrations;

/// <summary>
/// Loads the newest Data Dragon patch (falling back to the newest cached patch when offline) together with Community
/// Dragon stat shards and Meraki champion positions, and exposes it as one immutable snapshot.
/// <para>Caching: patch data is immutable and cached per patch (the newest <see cref="PatchesKept"/> patches are kept);
/// Community Dragon documents are refreshed whenever the patch changes; positions are refreshed when a champion is
/// missing from them (new champions); the patch list itself is checked online at every start and periodically.</para>
/// </summary>
public sealed class GameDataService : IGameDataService
{
    /// <summary>Patches whose data and images stay cached (current + previous ones, for builds saved on older patches).</summary>
    public const int PatchesKept = 3;

    private readonly GameDataClient _client;
    private readonly IAssetCache _assets;
    private readonly ILogger<GameDataService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, Task<ChampionAbilities?>> _abilities = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<AbilityNumbers?>> _abilityNumbers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<RuneNumbers?>> _runeNumbers = new();
    private readonly ConcurrentDictionary<string, Task<IReadOnlyDictionary<string, ItemInfo>?>> _itemsByVersion = new();

    public GameDataService(GameDataClient client, IAssetCache assets, ILogger<GameDataService> logger)
    {
        _client = client;
        _assets = assets;
        _logger = logger;
    }

    public GameDataSnapshot? Current { get; private set; }
    public GameDataStatus? Status { get; private set; }
    public DateTimeOffset? LastPatchCheck { get; private set; }

    /// <summary>
    /// Fast start: loads the newest fully cached patch without touching the network (the caller then checks for a new
    /// patch in the background). Returns null when nothing is cached yet.
    /// </summary>
    public async Task<GameDataSnapshot?> LoadCachedAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var version = NewestCachedVersion();
        if (version is null) return null;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var warnings = new List<string>();
            var snapshot = await LoadVersionAsync(version, _client.ReadCachedVersions(), false, warnings, progress, cancellationToken, preferCache: true).ConfigureAwait(false);
            Current = snapshot;
            Status = new GameDataStatus(snapshot.Version, GameDataSource.StartupCache, DateTimeOffset.Now, warnings);
            _abilities.Clear();
            _abilityNumbers.Clear();
            _logger.LogInformation("Game data {Version} loaded from cache for a fast start", snapshot.Version);
            return snapshot;
        }
        catch (Exception ex) when (ex is IOException or JsonException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Cached game data unusable ({Message}); loading normally", ex.Message);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<GameDataSnapshot> LoadAsync(bool forceRefresh, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Always re-checks the patch list; forceRefresh additionally re-downloads the "latest" documents
            // (Community Dragon, Meraki) that are otherwise refreshed on a schedule or when the patch changes.
            var warnings = new List<string>();
            var source = GameDataSource.Online;
            string? offlineReason = null;

            progress?.Report(L.T("Checking the latest patch…"));
            IReadOnlyList<string> versions;
            try
            {
                (versions, var fromCache) = await _client.GetVersionsAsync(cancellationToken).ConfigureAwait(false);
                if (!fromCache) LastPatchCheck = DateTimeOffset.Now;
                if (fromCache)
                {
                    source = GameDataSource.Cache;
                    warnings.Add(L.T("Offline: couldn't check for a new patch; using cached game data."));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
            {
                versions = [];
                offlineReason = NetworkErrors.Describe(ex, "Data Dragon");
                _logger.LogWarning("Patch list unavailable: {Message}", ex.Message);
            }

            var version = versions.FirstOrDefault() ?? NewestCachedVersion() ?? throw new GameDataUnavailableException(
                L.F("{0} Game data is downloaded once on first start, then cached.", offlineReason ?? "Data Dragon could not be reached."));
            if (versions.Count == 0)
            {
                source = GameDataSource.Cache;
                warnings.Add(L.F("Offline ({0}); using cached game data.", offlineReason ?? "Data Dragon unreachable"));
            }

            GameDataSnapshot snapshot;
            try
            {
                snapshot = await LoadVersionAsync(version, versions, forceRefresh, warnings, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // A new patch was announced but could not be downloaded: fall back to the newest complete cached patch.
                var cached = NewestCachedVersion();
                if (cached is null || cached == version)
                    throw new GameDataUnavailableException(L.F("Could not download game data. {0}", NetworkErrors.Describe(ex, "Data Dragon")), ex);
                _logger.LogWarning(ex, "Could not download {Version}; using cached {Cached}", version, cached);
                warnings.Add(L.F("Could not download patch {0}; using cached {1}.", version, cached));
                source = GameDataSource.Cache;
                snapshot = await LoadVersionAsync(cached, versions, false, warnings, progress, cancellationToken).ConfigureAwait(false);
            }

            Current = snapshot;
            Status = new GameDataStatus(snapshot.Version, source, DateTimeOffset.Now, warnings);
            _abilities.Clear();
            _abilityNumbers.Clear();
            _logger.LogInformation("Game data {Version} loaded ({Source}): {Champions} champions ({New} new), {Items} shop items, {Trees} rune paths, {Shards} shard rows",
                snapshot.Version, source, snapshot.Champions.Count, snapshot.NewChampionIds.Count, snapshot.ShopItems.Count, snapshot.RuneTrees.Count, snapshot.ShardRows.Count);
            if (source == GameDataSource.Online) Prune(versions, snapshot.Version);
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<GameDataSnapshot> LoadVersionAsync(string version, IReadOnlyList<string> versions, bool forceRefresh, List<string> warnings,
        IProgress<string>? progress, CancellationToken ct, bool preferCache = false)
    {
        progress?.Report(L.F("Loading champions (patch {0})…", version));
        using var champions = await _client.GetDataAsync(version, "champion.json", ct).ConfigureAwait(false);
        progress?.Report(L.T("Loading items…"));
        using var items = await _client.GetDataAsync(version, "item.json", ct).ConfigureAwait(false);
        progress?.Report(L.T("Loading runes…"));
        using var runes = await _client.GetDataAsync(version, "runesReforged.json", ct).ConfigureAwait(false);
        using var spells = await _client.GetDataAsync(version, "summoner.json", ct).ConfigureAwait(false);
        var championIds = ChampionIds(champions);

        // Stat shards / rune art change with patches: refresh them whenever the patch changes (otherwise daily).
        JsonDocument? perkStyles = null, perks = null;
        try
        {
            progress?.Report(L.T("Loading stat shards…"));
            // Per language: a language's rune text is refreshed when the patch changes since it was last loaded.
            var marker = GameDataClient.CommunityDragonLocale == "default" ? "cdragon-patch" : "cdragon-patch-" + GameDataClient.CommunityDragonLocale;
            var patchChanged = !preferCache && _client.ReadMarker(marker) != version;
            perkStyles = await _client.GetCommunityDragonAsync("perkstyles.json", forceRefresh || patchChanged, ct, preferCache).ConfigureAwait(false);
            perks = await _client.GetCommunityDragonAsync("perks.json", forceRefresh || patchChanged, ct, preferCache).ConfigureAwait(false);
            if (patchChanged) _client.WriteMarker(marker, version);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            _logger.LogWarning("Community Dragon unavailable: {Message}", ex.Message);
            warnings.Add(L.F("Stat shards unavailable: {0}", NetworkErrors.Describe(ex, "Community Dragon")));
        }

        progress?.Report(L.T("Loading champion positions…"));
        var positions = await _client.GetPositionsAsync(forceRefresh, championIds, ct, preferCache).ConfigureAwait(false);
        if (preferCache && positions.Count > 0 && !_client.HasAttackDamageGrowth)
        {
            // Opened from a 1.5 cache, which has no AD growth: fetch it in the background (used from the next start) rather
            // than delay startup with the 13 MB download.
            _ = Task.Run(() => _client.GetPositionsAsync(false, championIds, CancellationToken.None));
        }
        if (positions.Count == 0) warnings.Add(L.T("Champion positions unavailable; role filters are disabled."));

        var newChampions = await NewChampionsAsync(version, versions, championIds, ct, preferCache).ConfigureAwait(false);

        // In another language, the English names too: search finds champions and items by either name.
        var (englishChampions, englishItems) = await EnglishNamesAsync(version, ct, preferCache).ConfigureAwait(false);

        try
        {
            var (itemList, shopIds) = GameDataParser.ParseItems(items.RootElement);
            var championList = GameDataParser.ParseChampions(champions.RootElement, positions, _client.ReadAttackDamageGrowth());
            if (englishChampions.Count > 0)
                championList = championList.Select(c => englishChampions.TryGetValue(c.Id, out var en) && en != c.Name ? c with { EnglishName = en } : c).ToList();
            if (englishItems.Count > 0)
                itemList = itemList.Select(i => englishItems.TryGetValue(i.Id, out var en)
                    ? i with { EnglishName = en.Name != i.Name ? en.Name : null, EnglishDescription = en.Description } : i).ToList();
            return new GameDataSnapshot(
                version,
                championList,
                itemList,
                shopIds,
                GameDataParser.ParseRuneTrees(runes.RootElement, perkStyles?.RootElement),
                perkStyles is not null && perks is not null ? GameDataParser.ParseShardRows(perkStyles.RootElement, perks.RootElement) : [],
                GameDataParser.ParseSummonerSpells(spells.RootElement),
                positions.Count > 0,
                newChampions,
                PreviousPatch(version, versions))
            {
                RuneStatTexts = perks is not null ? GameDataParser.ParseRuneStatTexts(perks.RootElement) : new Dictionary<int, IReadOnlyList<string>>(),
            };
        }
        finally
        {
            perkStyles?.Dispose();
            perks?.Dispose();
        }
    }

    /// <summary>Champion and item names in English by id, when the game data is in another language (else empty).</summary>
    private async Task<(Dictionary<string, string> Champions, Dictionary<string, (string Name, string Description)> Items)> EnglishNamesAsync(string version, CancellationToken ct, bool cachedOnly)
    {
        const string english = "en_US";
        if (GameDataClient.Locale == english) return ([], []);
        if (cachedOnly && !(_client.IsDataCached(version, "champion.json", english) && _client.IsDataCached(version, "item.json", english))) return ([], []);
        try
        {
            using var champions = await _client.GetDataAsync(version, "champion.json", ct, english).ConfigureAwait(false);
            using var items = await _client.GetDataAsync(version, "item.json", ct, english).ConfigureAwait(false);
            static Dictionary<string, (string Name, string Description)> Read(JsonDocument doc) =>
                doc.RootElement.TryGetProperty("data", out var data)
                    ? data.EnumerateObject().Where(p => p.Value.TryGetProperty("name", out _)).ToDictionary(p => p.Name,
                        p => (p.Value.GetProperty("name").GetString() ?? "", p.Value.TryGetProperty("description", out var d) ? d.GetString() ?? "" : ""),
                        StringComparer.OrdinalIgnoreCase)
                    : [];
            return (Read(champions).ToDictionary(p => p.Key, p => p.Value.Name, StringComparer.OrdinalIgnoreCase), Read(items));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException && !ct.IsCancellationRequested)
        {
            _logger.LogInformation("English names unavailable: {Message}", ex.Message);
            return ([], []);
        }
    }

    private static IReadOnlyCollection<string> ChampionIds(JsonDocument champions) =>
        champions.RootElement.TryGetProperty("data", out var data) ? data.EnumerateObject().Select(p => p.Name).ToList() : [];

    /// <summary>
    /// The version of the game patch before <paramref name="version"/> in Data Dragon's list (newest first), skipping
    /// versions of the same patch (16.24.2 → 16.23.1, not 16.24.1).
    /// </summary>
    internal static string? PreviousPatch(string version, IReadOnlyList<string> versions)
    {
        static string Patch(string v) => string.Join('.', v.Split('.').Take(2));
        var index = versions.ToList().IndexOf(version);
        return index < 0 ? null : versions.Skip(index + 1).FirstOrDefault(v => Patch(v) != Patch(version));
    }

    /// <summary>Champions in this patch that weren't in the previous patch (for "NEW" badges).</summary>
    private async Task<IReadOnlyCollection<string>> NewChampionsAsync(string version, IReadOnlyList<string> versions, IReadOnlyCollection<string> current, CancellationToken ct, bool cachedOnly = false)
    {
        var index = versions.ToList().IndexOf(version);
        var previous = index >= 0 && index + 1 < versions.Count ? versions[index + 1] : null;
        if (previous is null || (cachedOnly && !_client.IsDataCached(previous, "champion.json"))) return [];
        try
        {
            using var doc = await _client.GetDataAsync(previous, "champion.json", ct).ConfigureAwait(false);
            var before = ChampionIds(doc).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return current.Where(id => !before.Contains(id)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException && !ct.IsCancellationRequested)
        {
            _logger.LogDebug("Previous patch {Version} unavailable for comparison: {Message}", previous, ex.Message);
            return [];
        }
    }

    /// <summary>Keeps the newest patches' cached data and images; older patches are deleted.</summary>
    private void Prune(IReadOnlyList<string> versions, string current)
    {
        try
        {
            var keep = versions.Take(PatchesKept).Append(current).ToHashSet();
            var data = _client.PruneVersions(keep);
            var images = _assets.PruneVersions(keep);
            if (data.Count > 0 || images > 0)
                _logger.LogInformation("Pruned cached patches: data {Data}; {Images} image folders", string.Join(", ", data), images);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache pruning failed");
        }
    }

    public async Task<string?> CheckForNewPatchAsync(CancellationToken cancellationToken)
    {
        if (Current is null) return null;
        try
        {
            var (versions, fromCache) = await _client.GetVersionsAsync(cancellationToken).ConfigureAwait(false);
            if (!fromCache) LastPatchCheck = DateTimeOffset.Now;
            var newest = versions.FirstOrDefault();
            if (fromCache || newest is null || newest == Current.Version) return null;
            return IsNewer(newest, Current.Version) ? newest : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static bool IsNewer(string candidate, string current) =>
        Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) ? a > b : !string.Equals(candidate, current, StringComparison.Ordinal);

    public Task<IReadOnlyDictionary<string, ItemInfo>?> GetItemsForVersionAsync(string version, CancellationToken cancellationToken)
    {
        if (Current is { } current && current.Version == version) return Task.FromResult<IReadOnlyDictionary<string, ItemInfo>?>(current.Items);
        return _itemsByVersion.GetOrAdd(version, v => Task.Run(async () =>
        {
            try
            {
                using var doc = await _client.GetDataAsync(v, "item.json", CancellationToken.None).ConfigureAwait(false);
                return (IReadOnlyDictionary<string, ItemInfo>?)GameDataParser.ParseItems(doc.RootElement).Items.ToDictionary(i => i.Id);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
            {
                _logger.LogDebug("Items for patch {Version} unavailable: {Message}", v, ex.Message);
                _itemsByVersion.TryRemove(v, out _);
                return null;
            }
        })).WaitAsync(cancellationToken);
    }

    public Task<ChampionAbilities?> GetAbilitiesAsync(string championId, CancellationToken cancellationToken)
    {
        var version = Current?.Version;
        if (version is null) return Task.FromResult<ChampionAbilities?>(null);
        return _abilities.GetOrAdd(championId, id => Task.Run(async () =>
        {
            try
            {
                using var doc = await _client.GetDataAsync(version, $"champion/{id}.json", CancellationToken.None).ConfigureAwait(false);
                return GameDataParser.ParseAbilities(doc.RootElement, id, version);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
            {
                _logger.LogWarning("Abilities for {Champion} unavailable: {Message}", id, ex.Message);
                _abilities.TryRemove(id, out _);
                return null;
            }
        })).WaitAsync(cancellationToken);
    }

    public Task<AbilityNumbers?> GetAbilityNumbersAsync(string championId, CancellationToken cancellationToken)
    {
        var version = Current?.Version;
        if (version is null) return Task.FromResult<AbilityNumbers?>(null);
        return _abilityNumbers.GetOrAdd(championId, id => Task.Run(async () =>
        {
            try
            {
                var abilities = await GetAbilitiesAsync(id, CancellationToken.None).ConfigureAwait(false);
                var ranks = abilities?.Abilities.Where(a => a.MaxRank > 0).ToDictionary(a => a.Slot, a => a.MaxRank);
                var (doc, patch) = await _client.GetCharacterDataAsync(id, version, CancellationToken.None).ConfigureAwait(false);
                using (doc)
                {
                    return (AbilityNumbers?)new AbilityNumbers(id, patch, AbilityCalculations.Parse(doc.RootElement, ranks), AbilityCalculations.AttackDamagePerLevel(doc.RootElement));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidOperationException)
            {
                _logger.LogWarning("Ability numbers for {Champion} unavailable: {Message}", id, ex.Message);
                _abilityNumbers.TryRemove(id, out _);
                return null;
            }
        })).WaitAsync(cancellationToken);
    }

    public Task<RuneNumbers?> GetRuneNumbersAsync(CancellationToken cancellationToken)
    {
        var version = Current?.Version;
        if (version is null) return Task.FromResult<RuneNumbers?>(null);
        return _runeNumbers.GetOrAdd(version, v => Task.Run(async () =>
        {
            try
            {
                var (doc, patch) = await _client.GetPerkDataAsync(v, CancellationToken.None).ConfigureAwait(false);
                using (doc)
                {
                    return (RuneNumbers?)new RuneNumbers(patch, AbilityCalculations.ParsePerks(doc.RootElement));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidOperationException)
            {
                _logger.LogWarning("Rune numbers unavailable: {Message}", ex.Message);
                _runeNumbers.TryRemove(v, out _);
                return null;
            }
        })).WaitAsync(cancellationToken);
    }

    private string? NewestCachedVersion() =>
        _client.CachedVersions().OrderByDescending(v => Version.TryParse(v, out var parsed) ? parsed : new Version(0, 0)).FirstOrDefault();
}

public sealed class GameDataUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public static class IntegrationsServiceCollectionExtensions
{
    public static IServiceCollection AddRosterIntegrations(this IServiceCollection services)
    {
        // Singletons (not typed clients, which are transient): the caches keep in-flight and missing-file state.
        services.AddHttpClient("data", c => c.DefaultRequestHeaders.UserAgent.ParseAdd(ClientIdentity.PlainUserAgent));
        services.AddHttpClient("images", c => c.DefaultRequestHeaders.UserAgent.ParseAdd(ClientIdentity.PlainUserAgent));
        services.AddSingleton(sp => new GameDataClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("data"),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ILogger<GameDataClient>>()));
        services.AddSingleton<IAssetCache>(sp => new AssetCache(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("images"),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ILogger<AssetCache>>()));
        services.AddSingleton<IGameDataService, GameDataService>();
        // The project's Worker: the version and platform, counted without any identifier (ClientIdentity).
        services.AddHttpClient("meta", c => c.DefaultRequestHeaders.UserAgent.ParseAdd(ClientIdentity.UserAgent))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
        services.AddSingleton<IMetaStatsService>(sp => new MetaStatsClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("meta"),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ILogger<MetaStatsClient>>()));
        services.AddSingleton<IPatchChangesService>(sp => new PatchChangesClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("meta"),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ILogger<PatchChangesClient>>()));
        services.AddSingleton<INextPatchService>(sp => new NextPatchClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("meta"),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ILogger<NextPatchClient>>()));
        services.AddHttpClient("share", c => c.DefaultRequestHeaders.UserAgent.ParseAdd(ClientIdentity.UserAgent));
        services.AddSingleton<IShareCodeService>(sp => new ShareCodeClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("share"),
            sp.GetRequiredService<ILogger<ShareCodeClient>>()));
        services.AddHttpClient("riot", c => c.DefaultRequestHeaders.UserAgent.ParseAdd(ClientIdentity.UserAgent))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
        services.AddSingleton<IRiotService>(sp => new RiotClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("riot"),
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ILogger<RiotClient>>()));
        services.AddSingleton<IBuildGallery>(sp => new BuildGalleryClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("share"),
            sp.GetRequiredService<ILogger<BuildGalleryClient>>()));
        services.AddSingleton<ISyncServer>(sp => new SyncClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("share"),
            sp.GetRequiredService<ILogger<SyncClient>>()));
        services.AddSingleton<IFeedbackService>(sp => new FeedbackClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("share"),
            sp.GetRequiredService<ILogger<FeedbackClient>>()));
        services.AddHttpClient("discord", c => c.DefaultRequestHeaders.UserAgent.ParseAdd(ClientIdentity.PlainUserAgent));
        services.AddSingleton<IDiscordWebhook>(sp => new DiscordWebhookClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("discord"),
            sp.GetRequiredService<ILogger<DiscordWebhookClient>>()));
        services.AddSingleton<IErrorReportService>(sp => new ErrorReportClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("share"),
            sp.GetRequiredService<ILogger<ErrorReportClient>>()));
        return services;
    }
}
