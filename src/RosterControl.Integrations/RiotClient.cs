using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;

namespace RosterControl.Integrations;

/// <summary>
/// The player's own Riot match history through the project's Worker (cloud/src/riot.js; same address as
/// <see cref="MetaStatsClient"/>). The Worker holds the Riot key and keeps every game it fetches, so a game is fetched
/// from Riot once for everyone; this keeps them on the device too (<c>cache/riot/1/</c>), so it's never asked for again:
/// <list type="bullet">
/// <item><c>matches/&lt;match id&gt;.json</c>: each game, shared by any account on this device that played it.</item>
/// <item><c>players/&lt;hash of the PUUID&gt;.json</c>: the account's game ids, rank and mastery, and when they were checked.</item>
/// <item><c>timelines/&lt;match id&gt;.json</c>: a game's timeline, fetched in the background for the lane report and when the game is opened.</item>
/// </list>
/// The first refresh lists the newest <see cref="NewestGames"/> games of each mode; later ones list every game since the
/// newest one saved (100 a page, up to <see cref="MaxPages"/> pages a queue), so a week away doesn't leave a gap. The games
/// not on the device yet are fetched (10 a request, waiting when Riot's rate limit says so), then rank and mastery. Games
/// fetched before stay, so the history grows from there.
/// </summary>
public sealed class RiotClient : IRiotService
{
    /// <summary>Games listed per queue, and the newest this many of each mode are fetched (Summoner's Rift, ARAM).</summary>
    internal const int NewestGames = 50;
    internal const int PageSize = 100;
    internal const int MaxPages = 5;
    /// <summary>Later refreshes list from this long before the newest saved game (games overlapping it aren't missed).</summary>
    private static readonly TimeSpan Overlap = TimeSpan.FromHours(1);
    /// <summary>The device's cache folder: 2 since games carry format 2 (the format-1 folder is left behind, then cleared).</summary>
    internal const string CacheFormat = "2";
    internal static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private const int ChunkSize = 10;
    private const int MaxRounds = 12;
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(2);
    /// <summary>Games saved in an older format fetched again per refresh, at most (the server has them: no Riot calls).</summary>
    internal const int UpgradesPerRefresh = 50;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);
    /// <summary>Whole numbers read leniently: Riot gives some counts with decimals (effective healing and shielding).</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new LenientInt() } };

    private readonly HttpClient _http;
    private readonly ILogger<RiotClient> _logger;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Uri? _base;
    private readonly string _root;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (string Puuid, RiotHistory History)? _last;

    /// <summary>
    /// Saved games already read, by id (under <see cref="_gate"/>): a refresh reads the account's games several times
    /// (before, during and after fetching), so each file is parsed once and again only when it changes on disk.
    /// </summary>
    private readonly Dictionary<string, (DateTime WrittenAt, long Length, RiotMatch Match)> _read = new(StringComparer.Ordinal);

    public RiotClient(HttpClient http, IAppPaths paths, ILogger<RiotClient> logger, TimeProvider? time = null, string? baseUrl = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _delay = delay ?? ((wait, ct) => Task.Delay(wait, _time, ct));
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") _base = uri;
        _root = Path.Combine(paths.CacheDirectory, "riot");
    }

    public bool IsConfigured => _base is not null;

    public string CacheFolder => _root;

    private string Dir => Path.Combine(_root, CacheFormat);

    public async Task<RiotAccount> FindAccountAsync(string name, string tag, string platform, CancellationToken cancellationToken = default)
    {
        using var response = await PostAsync("v1/riot/account", new { platform, name, tag }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new RiotException(L.F("No Riot account is called {0} on {1}. Check the name, the tag after # and the region.", $"{name}#{tag}",
                L.T(RiotRegion.Find(platform)?.Name ?? platform)), notFound: true);
        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<AccountReply>(Json, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(body?.Puuid)) throw new RiotException(L.T("Riot sent an answer that couldn't be read; try again later."));
        return new RiotAccount(platform, body.Puuid, body.GameName ?? name, body.TagLine ?? tag);
    }

    /// <remarks>Off the caller's thread: reading the saved games takes a while, and the caller is usually the UI.</remarks>
    public Task<RiotHistory> GetHistoryAsync(RiotAccount account, bool forceRefresh, IProgress<RiotHistory>? progress, CancellationToken cancellationToken) =>
        Task.Run(() => LoadHistoryAsync(account, forceRefresh, progress, cancellationToken), cancellationToken);

    private async Task<RiotHistory> LoadHistoryAsync(RiotAccount account, bool forceRefresh, IProgress<RiotHistory>? progress, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DropOldFormat();
            var now = _time.GetUtcNow();
            var saved = ReadPlayer(account.Puuid) ?? new PlayerFile(null, [], [], []);
            var fresh = saved.CheckedAt is { } checkedAt && now - checkedAt < CheckInterval && now >= checkedAt;
            if (!forceRefresh && fresh && _last is { } last && last.Puuid == account.Puuid) return last.History;
            if (_base is null || (!forceRefresh && fresh)) return Remember(account, Build(account, saved, 0, null));

            string? error = null;
            var games = new List<string>(saved.Games);
            var ranks = saved.Ranks;
            var mastery = saved.Mastery;
            var pending = 0;
            try
            {
                // 1. The games to have: the newest 50 of each mode the first time, then everything since the newest saved one.
                var known = Build(account, saved, 0, null).Matches;
                long? since = known.Count == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(known.Max(m => m.Start)).Subtract(Overlap).ToUnixTimeSeconds();
                var listed = await ListAsync(account, since, cancellationToken).ConfigureAwait(false);
                foreach (var mode in new[] { RiotGameMode.Rift, RiotGameMode.Aram })
                {
                    var ids = listed.Where(p => RiotQueues.ModeOf(p.Key) == mode).SelectMany(p => p.Value).Distinct().OrderByDescending(Number);
                    foreach (var id in since is null ? ids.Take(NewestGames) : ids)
                        if (!games.Contains(id)) games.Add(id);
                }
                var missing = games.Where(id => !File.Exists(MatchPath(id))).OrderByDescending(Number).ToList();
                pending = missing.Count;
                if (missing.Count > 0) progress?.Report(Build(account, saved with { Games = games }, pending, null));

                // 2. Those games, 10 a request; when Riot's limit is reached, wait as long as it says and go on.
                for (var round = 0; missing.Count > 0 && round < MaxRounds; round++)
                {
                    var retryAfter = TimeSpan.Zero;
                    var stillMissing = new List<string>();
                    var asked = 0;
                    foreach (var chunk in missing.Chunk(ChunkSize))
                    {
                        asked += chunk.Length;
                        if (retryAfter > TimeSpan.Zero) { stillMissing.AddRange(chunk); continue; }
                        // "self": if this player had their Riot ID removed from the server's games, their own entry still comes back as theirs.
                        using var response = await PostAsync("v1/riot/matches", new { platform = account.Platform, ids = chunk, self = account.Puuid }, cancellationToken).ConfigureAwait(false);
                        if (response.StatusCode == HttpStatusCode.TooManyRequests && await ErrorAsync(response, cancellationToken).ConfigureAwait(false) is { Code: "rate_limited" } busy)
                        {
                            retryAfter = TimeSpan.FromSeconds(Math.Clamp(busy.RetryAfter ?? 10, 1, MaxWait.TotalSeconds));
                            stillMissing.AddRange(chunk);
                            continue;
                        }
                        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
                        var reply = await response.Content.ReadFromJsonAsync<MatchesReply>(Json, cancellationToken).ConfigureAwait(false);
                        foreach (var match in reply?.Matches ?? [])
                            if (match.V >= RiotMatch.Format && chunk.Contains(match.Id)) WriteAtomic(MatchPath(match.Id), JsonSerializer.Serialize(match, Json));
                        stillMissing.AddRange(reply?.Pending ?? []);
                        if (reply?.RetryAfter is { } seconds) retryAfter = TimeSpan.FromSeconds(Math.Clamp(seconds, 1, MaxWait.TotalSeconds));
                        // Games Riot no longer has are dropped from the account's list.
                        foreach (var gone in chunk.Except(reply?.Matches?.Select(m => m.Id) ?? []).Except(reply?.Pending ?? [])) games.Remove(gone);
                        pending = stillMissing.Count + missing.Count - asked;
                        progress?.Report(Build(account, saved with { Games = games }, pending, null));
                    }
                    missing = stillMissing;
                    pending = missing.Count;
                    if (missing.Count > 0 && retryAfter > TimeSpan.Zero) await _delay(retryAfter, cancellationToken).ConfigureAwait(false);
                }

                // 3. Games saved in an older format, again in the current one (the server trims them again from what it
                //    kept), a few chunks a refresh; the old copy stays until the new one is in.
                await UpgradeAsync(account, games, cancellationToken).ConfigureAwait(false);

                // 4. Rank and mastery.
                using (var response = await PostAsync("v1/riot/profile", new { platform = account.Platform, puuid = account.Puuid }, cancellationToken).ConfigureAwait(false))
                {
                    await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
                    var profile = await response.Content.ReadFromJsonAsync<ProfileReply>(Json, cancellationToken).ConfigureAwait(false);
                    ranks = profile?.Ranks ?? [];
                    mastery = profile?.Mastery ?? [];
                }
            }
            catch (RiotException ex)
            {
                error = ex.Message;
            }
            catch (JsonException ex)
            {
                // A reply the app can't read (a newer server, a bad response): what came in so far is kept.
                _logger.LogWarning(ex, "Riot: couldn't read the server's reply");
                error = L.T("Riot sent an answer that couldn't be read; try again later.");
            }
            var updated = new PlayerFile(error is null && pending == 0 ? now : saved.CheckedAt, games, ranks, mastery);
            WriteAtomic(PlayerPath(account.Puuid), JsonSerializer.Serialize(updated, Json));
            if (error is null && pending > 0) error = L.T("Riot is busy: some games will be fetched at the next refresh.");
            return Remember(account, Build(account, updated, pending, error));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Asks again for games saved in an older format; stops quietly at the first problem (the next refresh goes on).</summary>
    private async Task UpgradeAsync(RiotAccount account, List<string> games, CancellationToken cancellationToken)
    {
        var outdated = new List<string>();
        foreach (var id in games.OrderByDescending(Number))
        {
            var path = MatchPath(id);
            try
            {
                // The copy already read says its version; other files (unreadable as a game) are checked as before.
                var file = new FileInfo(path);
                if (file.Exists && _read.TryGetValue(id, out var known) && known.WrittenAt == file.LastWriteTimeUtc && known.Length == file.Length)
                {
                    if (known.Match.V < RiotMatch.Format) outdated.Add(id);
                }
                else if (file.Exists && JsonSerializer.Deserialize<VersionOnly>(File.ReadAllText(path), Json) is { V: < RiotMatch.Format }) outdated.Add(id);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Riot: couldn't read game {Id}", id);
            }
            if (outdated.Count >= UpgradesPerRefresh) break;
        }
        try
        {
            foreach (var chunk in outdated.Chunk(ChunkSize))
            {
                using var response = await PostAsync("v1/riot/matches", new { platform = account.Platform, ids = chunk, self = account.Puuid }, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return;
                var reply = await response.Content.ReadFromJsonAsync<MatchesReply>(Json, cancellationToken).ConfigureAwait(false);
                foreach (var match in reply?.Matches ?? [])
                    if (match.V >= RiotMatch.Format && chunk.Contains(match.Id)) WriteAtomic(MatchPath(match.Id), JsonSerializer.Serialize(match, Json));
                if (reply?.Pending is { Count: > 0 }) return;
            }
        }
        catch (Exception ex) when (ex is RiotException or JsonException)
        {
            _logger.LogInformation("Riot: older saved games will be updated at the next refresh ({Error})", ex.Message);
        }
    }

    /// <summary>
    /// Game ids by queue: one page of the newest when <paramref name="since"/> is null, otherwise every game since then
    /// (epoch seconds), a page at a time for each queue that filled its last page.
    /// </summary>
    private async Task<Dictionary<int, List<string>>> ListAsync(RiotAccount account, long? since, CancellationToken cancellationToken)
    {
        var result = RiotQueues.All.ToDictionary(q => q, _ => new List<string>());
        var queues = RiotQueues.All.ToList();
        for (var page = 0; queues.Count > 0 && page < MaxPages; page++)
        {
            var count = since is null ? NewestGames : PageSize;
            using var response = await PostAsync("v1/riot/match-ids",
                new { platform = account.Platform, puuid = account.Puuid, queues, count, startTime = since, start = page * PageSize }, cancellationToken).ConfigureAwait(false);
            await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
            var reply = await response.Content.ReadFromJsonAsync<IdsReply>(Json, cancellationToken).ConfigureAwait(false);
            var full = new List<int>();
            foreach (var queue in queues)
            {
                var ids = reply?.Ids?.GetValueOrDefault(queue.ToString()) ?? [];
                result[queue].AddRange(ids);
                if (ids.Count >= count) full.Add(queue);
            }
            if (since is null) break;
            queues = full;
        }
        return result;
    }

    /// <summary>
    /// The timeline version the app knows: 2 added level-ups, 3 positions, wards and the support quest, 4 jungle CS and
    /// epic monsters' places. Newer ones are read too (versions only add), so a server ahead of the app breaks nothing.
    /// </summary>
    internal const int TimelineVersion = 4;

    private static bool Readable(RiotTimeline? timeline) => timeline is { V: >= 1 };

    private string TimelinePath(string matchId) => Path.Combine(Dir, "timelines", SafeName(matchId) + ".json");

    public RiotTimeline? GetSavedTimeline(string matchId)
    {
        var path = TimelinePath(matchId);
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<RiotTimeline>(File.ReadAllText(path), Json) is { } saved && Readable(saved)) return saved;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Riot: ignoring the unreadable timeline of {Id}", matchId);
        }
        return null;
    }

    public async Task<RiotTimeline> GetTimelineAsync(string platform, string matchId, CancellationToken cancellationToken, int minVersion = 0)
    {
        // A timeline is about 100 KB: read off the caller's (UI) thread.
        var saved = await Task.Run(() => GetSavedTimeline(matchId), cancellationToken).ConfigureAwait(false);
        if (saved is not null && saved.V >= minVersion) return saved;
        try
        {
            var fetched = await FetchTimelineAsync(platform, matchId, cancellationToken).ConfigureAwait(false);
            // The server hadn't the newer version yet: the saved one is as good.
            return saved is not null && fetched.V <= saved.V ? saved : fetched;
        }
        catch (RiotException) when (saved is not null)
        {
            // Asked only for a newer version: the older one still shows the game.
            return saved;
        }
    }

    /// <summary>How long a player's rank is reused before it's asked for again.</summary>
    internal static readonly TimeSpan RanksFor = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, (DateTimeOffset At, IReadOnlyList<RiotRank> Ranks)> _ranks = [];
    private static readonly System.Text.RegularExpressions.Regex PuuidPattern = new("^[A-Za-z0-9_-]{60,100}$");

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<RiotRank>>> GetRanksAsync(string platform, IReadOnlyCollection<string> puuids, CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<string, IReadOnlyList<RiotRank>>();
        var ask = new List<string>();
        var now = _time.GetUtcNow();
        lock (_ranks)
        {
            foreach (var puuid in puuids.Distinct())
            {
                // Players taken out at their request have no PUUID left to ask with.
                if (!PuuidPattern.IsMatch(puuid)) continue;
                if (_ranks.TryGetValue(platform + "/" + puuid, out var kept) && now - kept.At < RanksFor && now >= kept.At) found[puuid] = kept.Ranks;
                else ask.Add(puuid);
            }
        }
        // Riot's rate limit: the players not asked yet are asked once more after a short wait.
        for (var attempt = 0; ask.Count > 0; attempt++)
        {
            using var response = await PostAsync("v1/riot/ranks", new { platform, puuids = ask }, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var error = await ErrorAsync(response, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.TooManyRequests && error is { Code: "rate_limited" } busy && attempt == 0 && (busy.RetryAfter ?? 10) <= 15)
                {
                    await _delay(TimeSpan.FromSeconds(Math.Max(1, busy.RetryAfter ?? 10)), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                // Still busy on the second try: the players found so far show, the rest don't.
                if (response.StatusCode == HttpStatusCode.TooManyRequests && found.Count > 0) break;
                throw Failure(response, error);
            }
            var reply = await response.Content.ReadFromJsonAsync<RanksReply>(Json, cancellationToken).ConfigureAwait(false);
            var at = _time.GetUtcNow();
            lock (_ranks)
            {
                foreach (var (puuid, ranks) in reply?.Players ?? [])
                {
                    if (!ask.Contains(puuid)) continue;
                    found[puuid] = ranks ?? [];
                    _ranks[platform + "/" + puuid] = (at, found[puuid]);
                }
            }
            ask = (reply?.Pending ?? []).Where(ask.Contains).ToList();
            if (ask.Count == 0 || attempt > 0 || (reply?.RetryAfter ?? 10) > 15) break;
            await _delay(TimeSpan.FromSeconds(Math.Max(1, reply?.RetryAfter ?? 10)), cancellationToken).ConfigureAwait(false);
        }
        return found;
    }

    private async Task<RiotTimeline> FetchTimelineAsync(string platform, string matchId, CancellationToken cancellationToken)
    {
        var path = TimelinePath(matchId);
        // Riot's rate limit: wait as it says (briefly) and ask once more.
        for (var attempt = 0; ; attempt++)
        {
            using var response = await PostAsync("v1/riot/timeline", new { platform, id = matchId }, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt == 0 &&
                await ErrorAsync(response, cancellationToken).ConfigureAwait(false) is { Code: "rate_limited" } busy && (busy.RetryAfter ?? 10) <= 15)
            {
                await _delay(TimeSpan.FromSeconds(Math.Max(1, busy.RetryAfter ?? 10)), cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (response.StatusCode == HttpStatusCode.NotFound) throw new RiotException(L.T("Riot has no timeline for this game."), notFound: true);
            await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
            var reply = await response.Content.ReadFromJsonAsync<TimelineReply>(Json, cancellationToken).ConfigureAwait(false);
            if (reply?.Timeline is not { } timeline || !Readable(timeline)) throw new RiotException(L.T("Riot sent an answer that couldn't be read; try again later."));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteAtomic(path, JsonSerializer.Serialize(timeline, Json));
            return timeline;
        }
    }

    /// <summary>Games saved in an older format are fetched again (the server has them): their folder goes.</summary>
    private void DropOldFormat()
    {
        try
        {
            if (!Directory.Exists(_root)) return;
            foreach (var dir in Directory.GetDirectories(_root).Where(d => Path.GetFileName(d) != CacheFormat))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Riot: couldn't delete the older saved games");
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _last = null;
            _read.Clear();
            _matchesDirectory = null;
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private RiotHistory Remember(RiotAccount account, RiotHistory history)
    {
        _last = (account.Puuid, history);
        return history;
    }

    /// <summary>The account's games from the device, newest first (games that couldn't be read are skipped).</summary>
    private RiotHistory Build(RiotAccount account, PlayerFile player, int pending, string? error)
    {
        var matches = new List<RiotMatch>(player.Games.Count);
        foreach (var id in player.Games)
        {
            var file = new FileInfo(MatchPath(id));
            if (!file.Exists)
            {
                _read.Remove(id);
                continue;
            }
            try
            {
                if (_read.TryGetValue(id, out var known) && known.WrittenAt == file.LastWriteTimeUtc && known.Length == file.Length)
                {
                    if (RiotMatch.Readable(known.Match.V)) matches.Add(known.Match);
                    continue;
                }
                _read.Remove(id);
                if (JsonSerializer.Deserialize<RiotMatch>(File.ReadAllBytes(file.FullName), Json) is { } match)
                {
                    _read[id] = (file.LastWriteTimeUtc, file.Length, match);
                    if (RiotMatch.Readable(match.V)) matches.Add(match);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Riot: ignoring unreadable game {Id}", id);
            }
        }
        matches.Sort((a, b) => b.Start.CompareTo(a.Start));
        return new RiotHistory(account, matches, player.Ranks, player.Mastery, player.CheckedAt, pending, error);
    }

    private static long Number(string id) => long.TryParse(id.AsSpan(id.IndexOf('_') + 1), out var n) ? n : 0;

    private static string SafeName(string id) => string.Concat(id.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_'));

    private string MatchPath(string id)
    {
        // Made once (it was made on every call, several hundred times a refresh), and again after ClearAsync.
        if (_matchesDirectory is not { } dir || !Directory.Exists(dir))
            _matchesDirectory = dir = Directory.CreateDirectory(Path.Combine(Dir, "matches")).FullName;
        return Path.Combine(dir, SafeName(id) + ".json");
    }

    private string? _matchesDirectory;

    /// <summary>PUUIDs are case-sensitive and Windows file names aren't, so the file is named by a hash.</summary>
    private string PlayerPath(string puuid)
    {
        Directory.CreateDirectory(Path.Combine(Dir, "players"));
        return Path.Combine(Dir, "players", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(puuid)))[..32] + ".json");
    }

    private PlayerFile? ReadPlayer(string puuid)
    {
        try
        {
            var path = PlayerPath(puuid);
            return File.Exists(path) ? JsonSerializer.Deserialize<PlayerFile>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Riot: ignoring the unreadable saved account");
            return null;
        }
    }

    private static void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    private async Task<HttpResponseMessage> PostAsync(string path, object body, CancellationToken cancellationToken)
    {
        if (_base is null) throw new RiotException(L.T("Riot lookups aren't available in this build."));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            // POST, so Riot IDs and PUUIDs never appear in an address (or a server's request log).
            return await _http.PostAsJsonAsync(new Uri(_base, path), body, Json, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Riot request to {Path} failed", path);
            throw new RiotException(NetworkErrors.Describe(ex, L.T("Roster Control's server")), inner: ex);
        }
    }

    private static async Task<ErrorReply?> ErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try { return await response.Content.ReadFromJsonAsync<ErrorReply>(Json, cancellationToken).ConfigureAwait(false); }
        catch (JsonException) { return null; }
    }

    private async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        throw Failure(response, await ErrorAsync(response, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>A failed request (its error already read) as a message for the user.</summary>
    private RiotException Failure(HttpResponseMessage response, ErrorReply? error)
    {
        _logger.LogWarning("Riot request failed: {Status} {Code}", (int)response.StatusCode, error?.Code);
        return new RiotException((response.StatusCode, error?.Code) switch
        {
            (HttpStatusCode.TooManyRequests, "limited") => L.T("Too many Riot lookups from this network. Try again in a few minutes."),
            (HttpStatusCode.TooManyRequests, _) => L.T("Riot is busy right now. Try again in a minute."),
            (HttpStatusCode.ServiceUnavailable, _) => L.T("Riot lookups aren't available right now. Try again later."),
            (HttpStatusCode.BadRequest, _) => L.T("Enter your Riot ID like Name#TAG and pick your region."),
            ((HttpStatusCode)502, _) => L.T("Riot's servers aren't answering right now. Try again later."),
            _ => L.F("Roster Control's server returned an error ({0}).", (int)response.StatusCode),
        });
    }

    private sealed record AccountReply(string? Puuid, string? GameName, string? TagLine);
    private sealed record IdsReply(Dictionary<string, List<string>>? Ids);
    private sealed record MatchesReply(List<RiotMatch>? Matches, List<string>? Pending, int? RetryAfter);
    private sealed record RanksReply(Dictionary<string, List<RiotRank>?>? Players, List<string>? Pending, int? RetryAfter);
    private sealed record ProfileReply(List<RiotRank>? Ranks, List<RiotMastery>? Mastery);
    private sealed record ErrorReply(string? Error, string? Code, int? RetryAfter);
    private sealed record TimelineReply(RiotTimeline? Timeline);

    /// <summary>An int that also reads a number with decimals (rounded) or out of range (clamped), never failing the whole game.</summary>
    private sealed class LenientInt : System.Text.Json.Serialization.JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.Number) throw new JsonException($"Expected a number, got {reader.TokenType}.");
            if (reader.TryGetInt32(out var value)) return value;
            var d = reader.GetDouble();
            return double.IsNaN(d) ? 0 : (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue);
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
    private sealed record VersionOnly(int V);

    /// <summary>What's saved per account. <see cref="CheckedAt"/> is the last refresh that got every game.</summary>
    internal sealed record PlayerFile(DateTimeOffset? CheckedAt, List<string> Games, IReadOnlyList<RiotRank> Ranks, IReadOnlyList<RiotMastery> Mastery);
}
