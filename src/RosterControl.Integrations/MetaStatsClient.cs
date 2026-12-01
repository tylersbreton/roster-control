using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;
using RosterControl.Core.Model;

namespace RosterControl.Integrations;

/// <summary>
/// Reads the nightly OP.GG stats from the project's read-only Cloudflare Worker (see cloud/ in the repository) and keeps
/// every day on disk (<c>cache/meta/2/&lt;tier&gt;/&lt;day&gt;.json</c>):
/// <list type="bullet">
/// <item>The list of days is checked at most once an hour (also across restarts).</item>
/// <item>A day is downloaded only when it isn't on disk yet (backfilling up to the last 30 days) or was collected again
/// since (a manual re-run updates that day, and its <c>updatedAt</c> changes).</item>
/// <item>Offline, the days on disk are used.</item>
/// </list>
/// The Worker needs no key: nothing secret is in the app.
/// </summary>
public sealed class MetaStatsClient : IMetaStatsService
{
    /// <summary>Overrides the stats address (testing a local <c>wrangler dev</c>, or a fork's own Worker).</summary>
    public const string EnvironmentVariable = "ROSTERCONTROL_META_URL";

    /// <summary>The project's Worker (read-only, public; cloud/src/worker.js).</summary>
    public const string DefaultBaseUrl = "https://roster-control-meta.tyler-breton.workers.dev/";

    public const string Tier = "emerald_plus";

    /// <summary>
    /// Bumped when saved days need downloading again: 2 = 1.9.1, which adds the estimated roles (days saved by 1.9.0
    /// in <c>cache/meta/emerald_plus</c> lack them and are deleted).
    /// </summary>
    internal const string CacheFormat = "2";
    internal static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private const int KeepDays = 45;
    private const string IndexFile = "days.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly ILogger<MetaStatsClient> _logger;
    private readonly TimeProvider _time;
    private readonly Uri? _base;
    private readonly string _root;
    private readonly string _dir;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _legacyRemoved;
    private MetaHistory? _last;
    private DateTimeOffset _lastCheck;

    public MetaStatsClient(HttpClient http, IAppPaths paths, ILogger<MetaStatsClient> logger, TimeProvider? time = null, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(EnvironmentVariable) ?? DefaultBaseUrl;
        if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") _base = uri;
        _root = Path.Combine(paths.CacheDirectory, "meta");
        _dir = Path.Combine(_root, CacheFormat, Tier);
    }

    public bool IsConfigured => _base is not null;

    public string CacheFolder => _root;

    public async Task ClearCacheAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _last = null;
            _lastCheck = DateTimeOffset.MinValue;
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Meta stats: couldn't delete the saved days");
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<MetaHistory> GetHistoryAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (_base is null) return MetaHistory.Empty;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (!forceRefresh && _last is not null && now - _lastCheck < CheckInterval) return _last;
            RemoveOldFormats();
            Directory.CreateDirectory(_dir);

            string? error = null;
            var saved = ReadIndex();
            var index = !forceRefresh && saved is not null && now - saved.CheckedAt < CheckInterval && now >= saved.CheckedAt ? saved.Index : null;
            if (index is null)
            {
                try
                {
                    index = await GetAsync<DaysDto>(new Uri(_base, $"v1/days?tier={Tier}"), cancellationToken).ConfigureAwait(false);
                    WriteAtomic(Path.Combine(_dir, IndexFile), JsonSerializer.Serialize(new SavedIndex(now, index), Json));
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Meta stats: couldn't check for new days");
                    error = NetworkErrors.Describe(ex, "The stats server");
                    index = saved?.Index;
                }
            }

            var today = NewYorkDate(now);
            var from = today.AddDays(-(MetaHistory.MaxDays - 1));
            var toFetch = (index?.Days ?? [])
                .Where(d => DateOnly.TryParseExact(d.Day, "yyyy-MM-dd", out var day) && day >= from && day <= today.AddDays(1))
                .Where(d => ReadDayFile(d.Day)?.UpdatedAt != d.UpdatedAt)
                .ToList();
            var failed = 0;
            await Parallel.ForEachAsync(toFetch, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (d, ct) =>
            {
                try
                {
                    var url = new Uri(_base, $"v1/day/{d.Day}?tier={Tier}&v={Uri.EscapeDataString(d.UpdatedAt ?? "")}");
                    var day = await GetAsync<DayDto>(url, ct).ConfigureAwait(false);
                    if (day.Day != d.Day) throw new JsonException($"Asked for {d.Day}, got {day.Day}.");
                    WriteAtomic(DayPath(d.Day), JsonSerializer.Serialize(day, Json));
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Meta stats: couldn't download {Day}", d.Day);
                    Interlocked.Increment(ref failed);
                    error ??= NetworkErrors.Describe(ex, "The stats server");
                }
            }).ConfigureAwait(false);
            if (failed > 0 && error is null) error = "Some days couldn't be downloaded.";

            Prune(today);
            var days = Directory.EnumerateFiles(_dir, "????-??-??.json")
                .Select(p => Path.GetFileNameWithoutExtension(p))
                .Where(name => DateOnly.TryParseExact(name, "yyyy-MM-dd", out var day) && day >= from && day <= today.AddDays(1))
                .Order(StringComparer.Ordinal)
                .Select(ReadDayFile)
                .OfType<DayDto>()
                .Select(ToModel)
                .ToList();
            _last = new MetaHistory(days, error);
            // After an error, try again on the next request instead of waiting an hour.
            _lastCheck = error is null ? now : DateTimeOffset.MinValue;
            return _last;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Deletes days saved in an older format (other folders under cache/meta), once per run.</summary>
    private void RemoveOldFormats()
    {
        if (_legacyRemoved || !Directory.Exists(_root)) return;
        _legacyRemoved = true;
        foreach (var dir in Directory.EnumerateDirectories(_root).Where(d => Path.GetFileName(d) != CacheFormat))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogDebug(ex, "Meta stats: couldn't delete {Dir}", dir); }
        }
    }

    /// <summary>Today's date in New York, where the nightly job's midnight is.</summary>
    internal static DateOnly NewYorkDate(DateTimeOffset utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, NewYork).DateTime);

    private static readonly TimeZoneInfo NewYork = FindNewYork();

    private static TimeZoneInfo FindNewYork()
    {
        foreach (var id in new[] { "America/New_York", "Eastern Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("Eastern", TimeSpan.FromHours(-5), "Eastern", "Eastern");
    }

    private async Task<T> GetAsync<T>(Uri url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        using var response = await _http.GetAsync(url, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(Json, timeout.Token).ConfigureAwait(false)
            ?? throw new JsonException("Empty response.");
    }

    private string DayPath(string day) => Path.Combine(_dir, day + ".json");

    private DayDto? ReadDayFile(string day)
    {
        try
        {
            var path = DayPath(day);
            return File.Exists(path) ? JsonSerializer.Deserialize<DayDto>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Meta stats: ignoring unreadable {Day}", day);
            return null;
        }
    }

    private SavedIndex? ReadIndex()
    {
        try
        {
            var path = Path.Combine(_dir, IndexFile);
            return File.Exists(path) ? JsonSerializer.Deserialize<SavedIndex>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Prune(DateOnly today)
    {
        foreach (var path in Directory.EnumerateFiles(_dir, "????-??-??.json"))
        {
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd", out var day) && day < today.AddDays(-KeepDays))
            {
                try { File.Delete(path); }
                catch (IOException) { }
            }
        }
    }

    private static void WriteAtomic(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }

    private static MetaDay ToModel(DayDto d)
    {
        static Position? Pos(string? s) => Enum.TryParse<Position>(s, ignoreCase: true, out var p) && Enum.IsDefined(p) ? p : null;
        var stats = (d.Stats ?? []).Select(s => (Stat: s, Estimated: false))
            .Concat((d.EstimatedStats ?? []).Select(s => (Stat: s, Estimated: true)))
            .Where(x => !string.IsNullOrEmpty(x.Stat.Champion) && Pos(x.Stat.Position) is not null && x.Stat.Games > 0)
            .Select(x => new MetaStat(x.Stat.Champion!, Pos(x.Stat.Position)!.Value, x.Stat.Games, x.Stat.WinRate,
                x.Stat.PickRate, x.Stat.BanRate, x.Estimated ? null : x.Stat.RoleRate, x.Estimated))
            .ToList();
        return new MetaDay(DateOnly.ParseExact(d.Day!, "yyyy-MM-dd"), d.Patch,
            DateTimeOffset.TryParse(d.UpdatedAt, out var updated) ? updated : default, stats, Matchups(d, Pos));
    }

    /// <summary>
    /// The day's matchups: rows of values in <c>matchupColumns</c> order (about 13,000 a day, so no per-row field
    /// names). Columns are looked up by name, so the Worker can add more later.
    /// </summary>
    private static List<MetaMatchup> Matchups(DayDto d, Func<string?, Position?> pos)
    {
        var columns = d.MatchupColumns ?? [];
        int Col(string name) => columns.IndexOf(name);
        int champion = Col("champion"), position = Col("position"), opponent = Col("opponent"), games = Col("games"), wins = Col("wins");
        var result = new List<MetaMatchup>(d.Matchups?.Count ?? 0);
        if (new[] { champion, position, opponent, games, wins }.Any(i => i < 0)) return result;
        foreach (var row in d.Matchups ?? [])
        {
            if (row.ValueKind != JsonValueKind.Array) continue;
            var cells = row.EnumerateArray().ToList();
            string? Text(int i) => i < cells.Count && cells[i].ValueKind == JsonValueKind.String ? cells[i].GetString() : null;
            int Number(int i) => i < cells.Count && cells[i].ValueKind == JsonValueKind.Number && cells[i].TryGetInt32(out var n) ? n : 0;
            var (c, p, o, g) = (Text(champion), pos(Text(position)), Text(opponent), Number(games));
            if (string.IsNullOrEmpty(c) || string.IsNullOrEmpty(o) || p is null || g <= 0) continue;
            result.Add(new MetaMatchup(c, p.Value, o, g, Number(wins)));
        }
        return result;
    }

    // ── Wire format (cloud/src/worker.js) ──────────────────────────────────────────────────────────

    internal sealed record DaysDto(List<DayInfoDto>? Days);
    internal sealed record DayInfoDto(string Day, string? UpdatedAt, string? Patch);
    internal sealed record SavedIndex(DateTimeOffset CheckedAt, DaysDto Index);
    internal sealed record DayDto(string? Day, string? Patch, string? UpdatedAt, List<StatDto>? Stats, List<StatDto>? EstimatedStats,
        List<string>? MatchupColumns, List<JsonElement>? Matchups);
    internal sealed record StatDto(string? Champion, string? Position, int Games, double WinRate, double? PickRate, double? BanRate, double? RoleRate);
}
