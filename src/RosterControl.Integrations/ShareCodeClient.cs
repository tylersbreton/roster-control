using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.Integrations;

/// <summary>
/// Share codes through the project's Cloudflare Worker (cloud/src/share.js): <c>POST /v1/share</c> uploads an encrypted
/// share, <c>POST /v1/share/claim</c> takes it (once). Same address as the meta stats (<see cref="MetaStatsClient"/>).
/// </summary>
public sealed class ShareCodeClient : IShareCodeService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly ILogger<ShareCodeClient> _logger;
    private readonly Uri _base;

    public ShareCodeClient(HttpClient http, ILogger<ShareCodeClient> logger, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        _base = new Uri(url.TrimEnd('/') + "/");
    }

    public async Task<DateTimeOffset> UploadAsync(string id, string data, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync("v1/share", new { id, data }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict) throw new ShareCodeException("That code is in use.", idTaken: true);
        await ThrowIfFailedAsync(response, "Couldn't make a share code", cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<UploadReply>(Json, cancellationToken).ConfigureAwait(false);
        return body?.ExpiresAt ?? DateTimeOffset.UtcNow.AddMinutes(30);
    }

    public async Task<string> ClaimAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync("v1/share/claim", new { id }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new ShareCodeException("That code has expired or was already used. Codes work once, for 30 minutes: ask for a new one.");
        await ThrowIfFailedAsync(response, "Couldn't get the share", cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<ClaimReply>(Json, cancellationToken).ConfigureAwait(false);
        return body?.Data ?? throw new ShareCodeException("The share was empty.");
    }

    private async Task<HttpResponseMessage> SendAsync(string path, object body, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            return await _http.PostAsJsonAsync(new Uri(_base, path), body, Json, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Share code request to {Path} failed", path);
            throw new ShareCodeException("Couldn't reach the share service. Check the internet connection, or share a file instead.", inner: ex);
        }
    }

    private async Task ThrowIfFailedAsync(HttpResponseMessage response, string what, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        string? error = null;
        try
        {
            error = (await response.Content.ReadFromJsonAsync<ErrorReply>(Json, cancellationToken).ConfigureAwait(false))?.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Not our JSON (a proxy's page): the status says enough.
        }
        _logger.LogWarning("{What}: {Status} {Error}", what, (int)response.StatusCode, error);
        throw new ShareCodeException(error ?? $"{what} ({(int)response.StatusCode}). Try again, or share a file instead.");
    }

    private sealed record UploadReply(DateTimeOffset ExpiresAt);
    private sealed record ClaimReply(string Data);
    private sealed record ErrorReply(string Error);
}
