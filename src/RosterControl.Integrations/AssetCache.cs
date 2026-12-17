using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using RosterControl.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace RosterControl.Integrations;

/// <summary>
/// Downloads public images (Data Dragon / Community Dragon) once and serves them from disk afterwards.
/// <list type="bullet">
/// <item>Patch-versioned URLs (<c>/cdn/16.23.1/img/…</c>: portraits, items, spells) never change, so they are cached
/// forever; a new patch uses new URLs. Most images are the same from one patch to the next, so they're saved once by
/// content in <c>images/shared</c>, with an index from each patch's URL to its file (<see cref="SharedFolder"/>).
/// Old patches are pruned, and with them any shared file no kept patch uses.</item>
/// <item>Unversioned URLs (splash art, rune and shard icons, role icons) can change when Riot updates art, so they are
/// revalidated after <see cref="UnversionedMaxAge"/> with a conditional request (ETag / Last-Modified). The cached copy
/// is always served immediately; an updated file is picked up the next time the image is loaded.</item>
/// </list>
/// </summary>
public sealed partial class AssetCache : IAssetCache
{
    public static readonly TimeSpan UnversionedMaxAge = TimeSpan.FromDays(7);

    private readonly HttpClient _http;
    private readonly ILogger<AssetCache> _logger;
    private readonly string _root;
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inflight = new();
    private readonly ConcurrentDictionary<string, byte> _missing = new();
    private readonly ConcurrentDictionary<string, byte> _revalidating = new();
    private readonly SemaphoreSlim _concurrency = new(6, 6);

    /// <summary>Patch images saved once by content (<c>&lt;sha-256&gt;.png</c>), and <c>index.json</c>: each patch's
    /// image path (<c>ddragon.leagueoflegends.com/cdn/16.24.1/img/item/3031.png</c>) → its file name.</summary>
    public const string SharedFolder = "shared";

    private readonly string _shared;
    private readonly string _indexPath;
    private readonly ConcurrentDictionary<string, string> _index = new(StringComparer.Ordinal);
    private readonly Lock _gate = new(); // a shared file is written and indexed, or pruned, under this
    private readonly Timer _saveTimer;
    private int _saveScheduled;

    /// <summary>Moves images saved per patch by earlier versions into the shared folder (in the background).</summary>
    internal Task Migration { get; }

    public AssetCache(HttpClient http, IAppPaths paths, ILogger<AssetCache> logger)
    {
        _http = http;
        _logger = logger;
        _http.Timeout = TimeSpan.FromSeconds(30);
        _root = Path.Combine(paths.CacheDirectory, "images");
        _shared = Path.Combine(_root, SharedFolder);
        _indexPath = Path.Combine(_shared, "index.json");
        Directory.CreateDirectory(_shared);
        LoadIndex();
        _saveTimer = new Timer(_ => SaveIndex(), null, Timeout.Infinite, Timeout.Infinite);
        Migration = Task.Run(MigratePatchFolders);
    }

    [GeneratedRegex(@"/cdn/(\d+\.\d+\.\d+)/", RegexOptions.CultureInvariant)]
    private static partial Regex VersionedPath();

    /// <summary>True for URLs that include a Data Dragon patch version (their content never changes).</summary>
    public static bool IsVersioned(string url) => VersionedPath().IsMatch(url);

    public string? TryGetCachedPath(string url)
    {
        var path = LocalPath(url);
        if (path is null) return null;
        if (IsVersioned(url) && Shared(path) is { } shared) return shared;
        if (!File.Exists(path)) return null;
        if (!IsVersioned(url) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > UnversionedMaxAge)
            ScheduleRevalidation(url, path);
        return path;
    }

    public Task<string?> GetAsync(string url, CancellationToken cancellationToken)
    {
        var local = LocalPath(url);
        if (local is null) return Task.FromResult<string?>(null);
        if (TryGetCachedPath(url) is { } cached) return Task.FromResult<string?>(cached);
        if (_missing.ContainsKey(url)) return Task.FromResult<string?>(null);

        var lazy = _inflight.GetOrAdd(local, _ => new Lazy<Task<string?>>(() => DownloadAsync(url, local, revalidate: false)));
        return lazy.Value.WaitAsync(cancellationToken);
    }

    /// <summary>Deletes cached Data Dragon images of patches not in <paramref name="keep"/>, and shared files no kept
    /// patch uses. Returns how many patches were removed.</summary>
    public int PruneVersions(IReadOnlyCollection<string> keep)
    {
        var removed = new HashSet<string>(StringComparer.Ordinal);
        var cdn = Path.Combine(_root, "ddragon.leagueoflegends.com", "cdn");
        if (Directory.Exists(cdn))
        {
            foreach (var dir in Directory.EnumerateDirectories(cdn))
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
        }

        lock (_gate)
        {
            foreach (var key in _index.Keys)
            {
                if (VersionedPath().Match("/" + key) is not { Success: true } m || keep.Contains(m.Groups[1].Value)) continue;
                _index.TryRemove(key, out _);
                removed.Add(m.Groups[1].Value);
            }
            var used = _index.Values.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(_shared))
            {
                var name = Path.GetFileName(file);
                if (name == "index.json" || used.Contains(name)) continue;
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogDebug("Could not prune {File}: {Message}", file, ex.Message); }
            }
        }
        SaveIndex();
        return removed.Count;
    }

    // ── Shared patch images ─────────────────────────────────────────────────────────────────────────

    /// <summary>The index key of a patch image: its path under the cache folder, with forward slashes.</summary>
    private string Key(string local) => Path.GetRelativePath(_root, local).Replace('\\', '/');

    /// <summary>The shared file of a patch image, if it's saved.</summary>
    private string? Shared(string local)
    {
        var key = Key(local);
        if (!_index.TryGetValue(key, out var name)) return null;
        var file = Path.Combine(_shared, name);
        if (File.Exists(file)) return file;
        _index.TryRemove(new KeyValuePair<string, string>(key, name)); // the cache was cleared: download it again
        return null;
    }

    /// <summary>Saves a patch image's bytes as a shared file (once per content) and indexes it.</summary>
    private string Share(string local, ReadOnlySpan<byte> bytes)
    {
        var name = Convert.ToHexStringLower(SHA256.HashData(bytes)) + Path.GetExtension(local).ToLowerInvariant();
        var file = Path.Combine(_shared, name);
        lock (_gate)
        {
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(_shared);
                var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, file, overwrite: true);
            }
            _index[Key(local)] = name;
        }
        ScheduleSave();
        return file;
    }

    /// <summary>Earlier versions saved each patch's images in its own folder (<c>cdn/16.24.1/…</c>); this moves them
    /// into the shared folder without downloading anything, then deletes the patch folders.</summary>
    private void MigratePatchFolders()
    {
        var cdn = Path.Combine(_root, "ddragon.leagueoflegends.com", "cdn");
        try
        {
            if (!Directory.Exists(cdn)) return;
            var folders = Directory.EnumerateDirectories(cdn).Where(d => Path.GetFileName(d) is { Length: > 0 } n && char.IsDigit(n[0])).ToList();
            if (folders.Count == 0) return;
            var moved = 0;
            foreach (var file in folders.SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories)))
            {
                if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                if (Shared(file) is not null) continue;
                try
                {
                    Share(file, File.ReadAllBytes(file));
                    moved++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogDebug("Could not move {File} to shared images: {Message}", file, ex.Message);
                }
            }
            // Indexed first, so nothing is lost if the app closes before the folders are deleted.
            SaveIndex();
            foreach (var dir in folders)
            {
                var left = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                    .Where(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && Shared(f) is null).Take(1).Any();
                if (left) continue;
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogDebug("Could not delete {Dir}: {Message}", dir, ex.Message); }
            }
            _logger.LogInformation("Moved {Count} cached patch images to shared files ({Unique} unique)", moved, _index.Values.Distinct().Count());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug("Shared image migration stopped: {Message}", ex.Message);
        }
    }

    private void LoadIndex()
    {
        try
        {
            if (!File.Exists(_indexPath)) return;
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_indexPath));
            foreach (var (key, name) in entries ?? [])
                if (name.IndexOfAny(['/', '\\']) < 0 && !name.Contains("..", StringComparison.Ordinal)) _index[key] = name;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogDebug("Shared image index unreadable, starting a new one: {Message}", ex.Message);
        }
    }

    /// <summary>Saves the index a moment after the last change (downloads come in bursts).</summary>
    private void ScheduleSave()
    {
        if (Interlocked.Exchange(ref _saveScheduled, 1) == 0) _saveTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    internal void SaveIndex()
    {
        Interlocked.Exchange(ref _saveScheduled, 0);
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(_shared);
                var tmp = _indexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(new SortedDictionary<string, string>(_index, StringComparer.Ordinal)));
                File.Move(tmp, _indexPath, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug("Could not save the shared image index: {Message}", ex.Message);
        }
    }

    private void ScheduleRevalidation(string url, string local)
    {
        if (!_revalidating.TryAdd(url, 0)) return; // once per session per URL
        _ = Task.Run(() => DownloadAsync(url, local, revalidate: true));
    }

    private async Task<string?> DownloadAsync(string url, string local, bool revalidate)
    {
        await _concurrency.WaitAsync().ConfigureAwait(false);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            var meta = revalidate ? ReadMeta(local) : null;
            if (meta?.ETag is { Length: > 0 } etag && EntityTagHeaderValue.TryParse(etag, out var tag)) request.Headers.IfNoneMatch.Add(tag);
            if (meta?.LastModified is { } modified) request.Headers.IfModifiedSince = modified;

            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            if (revalidate && response.StatusCode == HttpStatusCode.NotModified)
            {
                File.SetLastWriteTimeUtc(local, DateTime.UtcNow);
                return local;
            }
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("Image {Url} returned {Status}", url, (int)response.StatusCode);
                if (!revalidate && (int)response.StatusCode is 403 or 404) _missing[url] = 0;
                if (revalidate) File.SetLastWriteTimeUtc(local, DateTime.UtcNow); // keep the cached copy; try again later
                return revalidate ? local : null;
            }
            var bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (IsVersioned(url)) return Share(local, bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            var tmp = local + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
            File.Move(tmp, local, overwrite: true);
            if (!IsVersioned(url)) WriteMeta(local, new ImageMeta(response.Headers.ETag?.ToString(), response.Content.Headers.LastModified));
            if (revalidate) _logger.LogInformation("Updated cached image {Url}", url);
            return local;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _logger.LogDebug("Image download failed for {Url}: {Message}", url, ex.Message);
            return revalidate ? local : null;
        }
        finally
        {
            _concurrency.Release();
            if (!revalidate) _inflight.TryRemove(local, out _);
        }
    }

    private sealed record ImageMeta(string? ETag, DateTimeOffset? LastModified);

    private static ImageMeta? ReadMeta(string local)
    {
        try
        {
            var path = local + ".meta";
            return File.Exists(path) ? JsonSerializer.Deserialize<ImageMeta>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private static void WriteMeta(string local, ImageMeta meta)
    {
        try
        {
            File.WriteAllText(local + ".meta", JsonSerializer.Serialize(meta));
        }
        catch (IOException)
        {
        }
    }

    internal string? LocalPath(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) return null;
        var invalid = Path.GetInvalidFileNameChars();
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => string.Concat(Uri.UnescapeDataString(s).Select(c => invalid.Contains(c) ? '_' : c)))
            .Where(s => s is not ("." or ".."))
            .ToList();
        if (segments.Count == 0) return null;
        return Path.Combine([_root, uri.Host, .. segments]);
    }
}
