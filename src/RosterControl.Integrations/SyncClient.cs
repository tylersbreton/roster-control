using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.Integrations;

/// <summary>
/// Sync between devices through the project's Cloudflare Worker (cloud/src/sync.js): <c>POST /v1/sync/get|put|delete</c>
/// with the space's id and token in the body. The copy is sealed on the device (<see cref="Core.Sync.SyncSpace"/>), so the
/// server can't read it. Same address as the meta stats (<see cref="MetaStatsClient"/>).
/// </summary>
public sealed class SyncClient : ISyncServer
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly ILogger<SyncClient> _logger;
    private readonly Uri _base;

    public SyncClient(HttpClient http, ILogger<SyncClient> logger, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        _base = new Uri(url.TrimEnd('/') + "/");
    }

    public async Task<SyncDownload?> GetAsync(string spaceId, string token, long knownVersion, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync("v1/sync/get", new { id = spaceId, token, version = knownVersion }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<Reply>(Json, cancellationToken).ConfigureAwait(false)
            ?? throw new SyncServerException(SyncFailure.Server, "The sync server sent nothing.");
        return new SyncDownload(body.Version, body.Data);
    }

    public async Task<long> PutAsync(string spaceId, string token, long expectedVersion, string data, CancellationToken cancellationToken = default, bool lockAfter = false)
    {
        using var response = await SendAsync("v1/sync/put", lockAfter
            ? new { id = spaceId, token, version = expectedVersion, data, @lock = true }
            : (object)new { id = spaceId, token, version = expectedVersion, data }, cancellationToken).ConfigureAwait(false);
        // 404: the copy this device merged with is gone (stopped on another device); 423: the devices moved (a device was
        // removed). Either way the next read finds out.
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound or (HttpStatusCode)423)
            throw new SyncServerException(SyncFailure.Conflict, "Another device synced first.");
        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<Reply>(Json, cancellationToken).ConfigureAwait(false);
        return body?.Version ?? throw new SyncServerException(SyncFailure.Server, "The sync server sent nothing.");
    }

    public async Task DeleteAsync(string spaceId, string token, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync("v1/sync/delete", new { id = spaceId, token }, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == (HttpStatusCode)423) return; // moved: this device's copy is only a note now
        await ThrowIfFailedAsync(response, cancellationToken).ConfigureAwait(false);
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
            _logger.LogInformation("Sync request to {Path} failed: {Message}", path, ex.Message);
            throw new SyncServerException(SyncFailure.Network, "Couldn't reach the sync server.", ex);
        }
    }

    private async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        string? error = null;
        try
        {
            error = (await response.Content.ReadFromJsonAsync<Reply>(Json, cancellationToken).ConfigureAwait(false))?.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Not our JSON (a proxy's page): the status says enough.
        }
        _logger.LogWarning("Sync: {Status} {Error}", (int)response.StatusCode, error);
        var failure = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => SyncFailure.Unauthorized,
            HttpStatusCode.RequestEntityTooLarge => SyncFailure.TooLarge,
            HttpStatusCode.TooManyRequests => SyncFailure.TooMany,
            _ => SyncFailure.Server,
        };
        throw new SyncServerException(failure, error ?? $"The sync server answered {(int)response.StatusCode}.");
    }

    private sealed record Reply(long Version, string? Data, string? Error);
}
