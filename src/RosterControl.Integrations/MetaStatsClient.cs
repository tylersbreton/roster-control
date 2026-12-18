using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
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

    /// <summary>The last check of the days (index and downloads), or null before the first or after an error.</summary>
    private volatile Synced? _synced;

    /// <summary>The last results built since <see cref="_synced"/> (one reference each, so they can be read without the lock).</summary>
    private volatile Built<MetaHistory>? _history;
    private volatile Built<MetaDay?>? _newest;

    /// <summary>Saved days' <c>updatedAt</c>, read from the start of the file only (deciding what to download).</summary>
    private readonly Dictionary<string, (DateTime WrittenAt, long Length, string? UpdatedAt)> _versions = new(StringComparer.Ordinal);

    /// <summary>
    /// Days already read from disk, by day: parsing a day (about 700 KB, 13,000 matchups) is the slow part, so each file is
    /// read once and again only when it changes on disk (length or time written).
    /// </summary>
    private readonly Dictionary<string, ParsedDay> _parsed = new(StringComparer.Ordinal);

    private sealed record Synced(DateTimeOffset At, string? Error, DateOnly From, DateOnly To);
    private sealed record Built<T>(Synced Sync, T Value);
    private sealed record ParsedDay(DateTime WrittenAt, long Length, string? UpdatedAt, MetaDay Day);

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
            _synced = null;
            _history = null;
            _newest = null;
            _parsed.Clear();
            _versions.Clear();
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

    public Task<MetaHistory> GetHistoryAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (_base is null) return Task.FromResult(MetaHistory.Empty);
        // Checked within the hour: no thread switch, no lock.
        if (!forceRefresh && Fresh(_history) is { } history) return Task.FromResult(history);
        // Reading and parsing the saved days takes a while: never on the caller's (UI) thread.
        return Task.Run(async () =>
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!forceRefresh && Fresh(_history) is { } again) return again;
                var sync = await SyncAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
                var days = SavedDays(sync).Order(StringComparer.Ordinal).Select(ReadDay).OfType<ParsedDay>().Select(p => p.Day).ToList();
                var result = new MetaHistory(days, sync.Error);
                _history = new Built<MetaHistory>(sync, result);
                return result;
            }
            finally
            {
                _gate.Release();
            }
        }, cancellationToken);
    }

    /// <summary>
    /// The newest saved day (the last of <see cref="GetHistoryAsync"/>'s days) without reading the older ones: the pages
    /// that only show today's numbers don't wait for 30 days to be parsed.
    /// </summary>
    public Task<MetaDay?> GetNewestDayAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        if (_base is null) return Task.FromResult<MetaDay?>(null);
        if (!forceRefresh && Fresh(_history) is { } history) return Task.FromResult(history.Days.Count > 0 ? history.Days[^1] : null);
        if (!forceRefresh && FreshNewest() is { } newest) return Task.FromResult(newest.Value);
        return Task.Run(async () =>
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!forceRefresh && FreshNewest() is { } again) return again.Value;
                var sync = await SyncAsync(forceRefresh, cancellationToken).ConfigureAwait(false);
                // The newest readable day, as the history's last one would be.
                var day = SavedDays(sync).OrderDescending(StringComparer.Ordinal).Select(ReadDay).OfType<ParsedDay>().FirstOrDefault()?.Day;
                _newest = new Built<MetaDay?>(sync, day);
                return day;
            }
            finally
            {
                _gate.Release();
            }
        }, cancellationToken);
    }

    /// <summary>A result built since the last check, while that check is under an hour old.</summary>
    private T? Fresh<T>(Built<T>? built) where T : class =>
        built is not null && ReferenceEquals(built.Sync, _synced) && _time.GetUtcNow() - built.Sync.At < CheckInterval ? built.Value : null;

    private Built<MetaDay?>? FreshNewest() =>
        _newest is { } built && ReferenceEquals(built.Sync, _synced) && _time.GetUtcNow() - built.Sync.At < CheckInterval ? built : null;

    /// <summary>The saved days in the window of <paramref name="sync"/>, by name (yyyy-MM-dd).</summary>
    private IEnumerable<string> SavedDays(Synced sync) =>
        Directory.EnumerateFiles(_dir, "????-??-??.json")
            .Select(p => Path.GetFileNameWithoutExtension(p))
            .Where(name => DateOnly.TryParseExact(name, "yyyy-MM-dd", out var day) && day >= sync.From && day <= sync.To);

    /// <summary>
    /// Checks the list of days (at most hourly, also across restarts) and downloads the ones missing or collected again.
    /// Under <see cref="_gate"/>. Reuses the last check while it is under an hour old and had no error.
    /// </summary>
    private async Task<Synced> SyncAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        if (!forceRefresh && _synced is { } last && now - last.At < CheckInterval) return last;
        RemoveOldFormats();
        Directory.CreateDirectory(_dir);

        string? error = null;
        var saved = ReadIndex();
        var index = !forceRefresh && saved is not null && now - saved.CheckedAt < CheckInterval && now >= saved.CheckedAt ? saved.Index : null;
        if (index is null)
        {
            try
            {
                index = await GetAsync<DaysDto>(new Uri(_base!, $"v1/days?tier={Tier}"), cancellationToken).ConfigureAwait(false);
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
            .Where(d => SavedVersion(d.Day) is not (true, var updatedAt) || updatedAt != d.UpdatedAt)
            .ToList();
        var failed = 0;
        var downloaded = new ConcurrentBag<(string Day, DayDto Dto)>();
        await Parallel.ForEachAsync(toFetch, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (d, ct) =>
        {
            try
            {
                var url = new Uri(_base!, $"v1/day/{d.Day}?tier={Tier}&v={Uri.EscapeDataString(d.UpdatedAt ?? "")}");
                // Saved as sent (parsed once, not written back out from the parsed copy).
                var bytes = await GetBytesAsync(url, ct).ConfigureAwait(false);
                var day = JsonSerializer.Deserialize<DayDto>(bytes, Json) ?? throw new JsonException("Empty response.");
                if (day.Day != d.Day) throw new JsonException($"Asked for {d.Day}, got {day.Day}.");
                WriteAtomic(DayPath(d.Day), bytes);
                downloaded.Add((d.Day, day));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Meta stats: couldn't download {Day}", d.Day);
                Interlocked.Increment(ref failed);
                error ??= NetworkErrors.Describe(ex, "The stats server");
            }
        }).ConfigureAwait(false);
        if (failed > 0 && error is null) error = "Some days couldn't be downloaded.";
        foreach (var (day, dto) in downloaded) Remember(day, dto);

        Prune(today);
        // After an error, try again on the next request instead of waiting an hour.
        var sync = new Synced(error is null ? now : DateTimeOffset.MinValue, error, from, today.AddDays(1));
        _synced = sync;
        return sync;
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
    internal static DateOnly NewYorkDate(DateTimeOffset utc) => MetaClock.NewYorkDate(utc);

    private async Task<byte[]> GetBytesAsync(Uri url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        using var response = await _http.GetAsync(url, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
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

    /// <summary>A saved day, parsed (from memory while its file is unchanged); null when missing or unreadable.</summary>
    private ParsedDay? ReadDay(string day)
    {
        try
        {
            var file = new FileInfo(DayPath(day));
            if (!file.Exists)
            {
                _parsed.Remove(day);
                return null;
            }
            if (_parsed.TryGetValue(day, out var known) && known.WrittenAt == file.LastWriteTimeUtc && known.Length == file.Length) return known;
            _parsed.Remove(day);
            var dto = JsonSerializer.Deserialize<DayDto>(File.ReadAllBytes(file.FullName), Json);
            return dto is null ? null : Remember(day, dto, file);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            _logger.LogWarning(ex, "Meta stats: ignoring unreadable {Day}", day);
            return null;
        }
    }

    /// <summary>
    /// A saved day's <c>updatedAt</c> from the start of its file, without parsing the rest (Found is false when the file is
    /// missing or unreadable, which downloads it again).
    /// </summary>
    private (bool Found, string? UpdatedAt) SavedVersion(string day)
    {
        try
        {
            var file = new FileInfo(DayPath(day));
            if (!file.Exists) return (false, null);
            if (_parsed.TryGetValue(day, out var parsed) && parsed.WrittenAt == file.LastWriteTimeUtc && parsed.Length == file.Length) return (true, parsed.UpdatedAt);
            if (_versions.TryGetValue(day, out var known) && known.WrittenAt == file.LastWriteTimeUtc && known.Length == file.Length) return (true, known.UpdatedAt);
            if (ReadUpdatedAt(File.ReadAllBytes(file.FullName)) is not (true, var updatedAt))
            {
                // Not found at the top level (or not a day at all): parse it fully, as before.
                return ReadDay(day) is { } full ? (true, full.UpdatedAt) : (false, null);
            }
            _versions[day] = (file.LastWriteTimeUtc, file.Length, updatedAt);
            return (true, updatedAt);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Meta stats: ignoring unreadable {Day}", day);
            return (false, null);
        }
    }

    /// <summary>The top-level <c>updatedAt</c> (any case, like the parser) of a day's JSON; Found is false when it has none.</summary>
    internal static (bool Found, string? UpdatedAt) ReadUpdatedAt(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return (false, null);
        (bool, string?) result = (false, null);
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isUpdatedAt = string.Equals(reader.GetString(), "updatedAt", StringComparison.OrdinalIgnoreCase);
            if (!reader.Read()) return (false, null);
            if (isUpdatedAt)
            {
                // The parser keeps the last of repeated names: so does this.
                if (reader.TokenType == JsonTokenType.String) result = (true, reader.GetString());
                else if (reader.TokenType == JsonTokenType.Null) result = (true, null);
                else return (false, null);
            }
            else reader.Skip();
        }
        return result;
    }

    /// <summary>Keeps a day just parsed (read from <paramref name="file"/>, or downloaded and saved to it).</summary>
    private ParsedDay? Remember(string day, DayDto dto, FileInfo? file = null)
    {
        try
        {
            file ??= new FileInfo(DayPath(day));
            file.Refresh();
            if (!file.Exists) return null;
            var parsed = new ParsedDay(file.LastWriteTimeUtc, file.Length, dto.UpdatedAt, ToModel(dto));
            _parsed[day] = parsed;
            return parsed;
        }
        catch (Exception ex) when (ex is IOException or FormatException or ArgumentException)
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

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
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
        // Positions repeat on every row: parsed once per distinct text.
        var positions = new Dictionary<string, Position?>(StringComparer.Ordinal);
        Position? Pos(string? s)
        {
            if (s is null) return null;
            if (!positions.TryGetValue(s, out var p)) positions[s] = p = pos(s);
            return p;
        }
        foreach (var row in d.Matchups ?? [])
        {
            if (row is not { } cells) continue;
            string? Text(int i) => i < cells.Length ? cells[i].Text : null;
            int Number(int i) => i < cells.Length ? cells[i].Number ?? 0 : 0;
            var (c, p, o, g) = (Text(champion), Pos(Text(position)), Text(opponent), Number(games));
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
        List<string>? MatchupColumns, [property: JsonConverter(typeof(MatchupRowsConverter))] List<Cell[]?>? Matchups);

    /// <summary>One value of a matchup row: its text (a JSON string) or whole number (a JSON number that fits an int).</summary>
    internal readonly record struct Cell(string? Text, int? Number);

    /// <summary>
    /// Reads the matchup rows (arrays of strings and numbers) straight into cells. Reading them as <see cref="JsonElement"/>
    /// made a document per row, about 13,000 a day. A row that isn't an array is null; other values (true, null, objects)
    /// are empty cells, as before.
    /// </summary>
    internal sealed class MatchupRowsConverter : JsonConverter<List<Cell[]?>?>
    {
        public override List<Cell[]?>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null) return null;
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Matchups should be a list.");
            var rows = new List<Cell[]?>();
            var cells = new List<Cell>(8);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartArray)
                {
                    reader.Skip();
                    rows.Add(null);
                    continue;
                }
                cells.Clear();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    switch (reader.TokenType)
                    {
                        case JsonTokenType.String:
                            cells.Add(new Cell(reader.GetString(), null));
                            break;
                        case JsonTokenType.Number:
                            cells.Add(new Cell(null, reader.TryGetInt32(out var n) ? n : null));
                            break;
                        default:
                            reader.Skip();
                            cells.Add(default);
                            break;
                    }
                }
                rows.Add([.. cells]);
            }
            return rows;
        }

        public override void Write(Utf8JsonWriter writer, List<Cell[]?>? value, JsonSerializerOptions options) =>
            throw new NotSupportedException("Days are saved as downloaded.");
    }
    internal sealed record StatDto(string? Champion, string? Position, int Games, double WinRate, double? PickRate, double? BanRate, double? RoleRate);
}
