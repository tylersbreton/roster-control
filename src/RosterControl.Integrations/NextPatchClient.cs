using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;
using RosterControl.Core.GameData;

namespace RosterControl.Integrations;

/// <summary>
/// The next-patch preview from the project's Worker (GET /v1/next-patch?lang=ko_kr), in the game data's language, kept
/// on disk and checked again every few hours (the job works out each new test build). The check sends the saved copy's
/// ETag, so an unchanged preview costs an empty 304.
/// </summary>
public sealed class NextPatchClient : INextPatchService
{
    internal static readonly TimeSpan Fresh = TimeSpan.FromHours(3);

    private readonly HttpClient _http;
    private readonly ILogger<NextPatchClient> _logger;
    private readonly TimeProvider _time;
    private readonly Uri? _base;
    private readonly string _dir;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (NextPatch? Preview, DateTimeOffset At)> _known = new(StringComparer.Ordinal);

    public NextPatchClient(HttpClient http, IAppPaths paths, ILogger<NextPatchClient> logger, TimeProvider? time = null, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        if (Uri.TryCreate(url.TrimEnd('/') + "/", UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") _base = uri;
        _dir = Path.Combine(paths.CacheDirectory, "next-patch");
    }

    public bool IsConfigured => _base is not null;

    /// <summary>The language asked for (Community Dragon's folder name); the game data's by default.</summary>
    public Func<string> Locale { get; set; } = () => GameDataClient.CommunityDragonLocale;

    public Task<NextPatch?> GetAsync(bool forceRefresh, CancellationToken cancellationToken) =>
        Task.Run(() => LoadAsync(forceRefresh, cancellationToken), cancellationToken);

    private async Task<NextPatch?> LoadAsync(bool forceRefresh, CancellationToken ct)
    {
        if (_base is null) return null;
        var locale = Locale();
        if (locale.Length is 0 or > 12 || !locale.All(c => char.IsAsciiLetterLower(c) || c == '_')) locale = "default";
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (!forceRefresh && _known.TryGetValue(locale, out var known) && now - known.At < Fresh) return known.Preview;

            var file = Path.Combine(_dir, locale + ".json");
            var etagFile = file + ".etag";
            var saved = File.Exists(file) ? ReadFile(file) : null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_base, $"v1/next-patch?lang={locale}"));
                if (saved is not null && File.Exists(etagFile) && EntityTagHeaderValue.TryParse(await File.ReadAllTextAsync(etagFile, ct).ConfigureAwait(false), out var tag))
                    request.Headers.IfNoneMatch.Add(tag);
                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotModified && saved is not null)
                {
                    _known[locale] = (saved, now);
                    return saved;
                }
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    // No next patch right now (between a patch going live and the test server's next one).
                    Delete(file);
                    Delete(etagFile);
                    _known[locale] = (null, now);
                    return null;
                }
                response.EnsureSuccessStatusCode();
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                if (NextPatchJson.Read(bytes) is { } preview)
                {
                    Directory.CreateDirectory(_dir);
                    await File.WriteAllBytesAsync(file + ".tmp", bytes, ct).ConfigureAwait(false);
                    File.Move(file + ".tmp", file, overwrite: true);
                    if (response.Headers.ETag is { } etag) await File.WriteAllTextAsync(etagFile, etag.ToString(), ct).ConfigureAwait(false);
                    else Delete(etagFile);
                    saved = preview;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException && !ct.IsCancellationRequested)
            {
                _logger.LogInformation("Next patch preview unavailable: {Message}", ex.Message);
            }
            _known[locale] = (saved, now);
            return saved;
        }
        finally
        {
            _gate.Release();
        }
    }

    private NextPatch? ReadFile(string file)
    {
        try
        {
            return NextPatchJson.Read(File.ReadAllBytes(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Ignoring unreadable next patch preview {File}", Path.GetFileName(file));
            return null;
        }
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
        }
    }
}
