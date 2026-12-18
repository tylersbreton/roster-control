using System.Net;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;

namespace RosterControl.Integrations;

/// <summary>
/// A patch's champion changes from the project's Worker (GET /v1/patch-changes?patch=16.24), kept on disk per patch and
/// checked again twice a day (a mid-patch fix can change the game files). Until the Worker has a new patch (its job
/// runs every few hours), the answer is null and asked again after half an hour.
/// </summary>
public sealed class PatchChangesClient : IPatchChangesService
{
    private static readonly TimeSpan Fresh = TimeSpan.FromHours(12);
    private static readonly TimeSpan MissingRetry = TimeSpan.FromMinutes(30);

    private readonly HttpClient _http;
    private readonly ILogger<PatchChangesClient> _logger;
    private readonly TimeProvider _time;
    private readonly Uri? _base;
    private readonly string _dir;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (PatchChanges? Changes, DateTimeOffset At)> _known = new(StringComparer.Ordinal);

    public PatchChangesClient(HttpClient http, IAppPaths paths, ILogger<PatchChangesClient> logger, TimeProvider? time = null, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") _base = uri;
        _dir = Path.Combine(paths.CacheDirectory, "patch-changes");
    }

    public bool IsConfigured => _base is not null;

    public Task<PatchChanges?> GetAsync(string patch, bool forceRefresh, CancellationToken cancellationToken) =>
        Task.Run(() => LoadAsync(patch, forceRefresh, cancellationToken), cancellationToken);

    private async Task<PatchChanges?> LoadAsync(string patch, bool forceRefresh, CancellationToken ct)
    {
        if (_base is null || !IsPatch(patch)) return null;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (!forceRefresh && _known.TryGetValue(patch, out var known) && now - known.At < (known.Changes is null ? MissingRetry : Fresh))
                return known.Changes;

            var file = new FileInfo(Path.Combine(_dir, patch + ".json"));
            var saved = file.Exists ? ReadFile(file) : null;
            if (saved is not null && !forceRefresh && now - file.LastWriteTimeUtc < Fresh)
            {
                _known[patch] = (saved, now);
                return saved;
            }

            try
            {
                using var response = await _http.GetAsync(new Uri(_base, $"v1/patch-changes?patch={patch}"), ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    _known[patch] = (saved, now);
                    return saved;
                }
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                var changes = PatchChangesJson.Read(bytes);
                if (changes is not null && changes.Patch == patch)
                {
                    Directory.CreateDirectory(_dir);
                    var tmp = file.FullName + ".tmp";
                    await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                    File.Move(tmp, file.FullName, overwrite: true);
                    saved = changes;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
            {
                _logger.LogInformation("Patch changes for {Patch} unavailable: {Message}", patch, ex.Message);
            }
            _known[patch] = (saved, now);
            return saved;
        }
        finally
        {
            _gate.Release();
        }
    }

    private PatchChanges? ReadFile(FileInfo file)
    {
        try
        {
            return PatchChangesJson.Read(File.ReadAllBytes(file.FullName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Ignoring unreadable patch changes {File}", file.Name);
            return null;
        }
    }

    /// <summary>"16.24": only digits and one dot, so it's safe in a file name and a URL.</summary>
    internal static bool IsPatch(string patch) =>
        patch.Length is > 2 and < 8 && patch.Count(c => c == '.') == 1 && patch.All(c => char.IsAsciiDigit(c) || c == '.');
}
