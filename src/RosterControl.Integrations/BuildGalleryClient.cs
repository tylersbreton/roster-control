using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.Integrations;

/// <summary>
/// The build gallery through the project's Cloudflare Worker (cloud/src/gallery.js). Same address as the meta stats
/// (<see cref="MetaStatsClient"/>).
/// </summary>
public sealed class BuildGalleryClient : IBuildGallery
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http;
    private readonly ILogger<BuildGalleryClient> _logger;
    private readonly Uri _base;

    public BuildGalleryClient(HttpClient http, ILogger<BuildGalleryClient> logger, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        _base = new Uri(url.TrimEnd('/') + "/");
    }

    public async Task<GalleryPage> ListAsync(GalleryQuery query, CancellationToken cancellationToken = default)
    {
        var args = new List<string> { "sort=" + (query.Sort == GallerySort.Newest ? "new" : "copies") };
        if (query.Champion is { Length: > 0 } champion) args.Add("champion=" + Uri.EscapeDataString(champion));
        if (query.Role is { } role) args.Add("role=" + role);
        if (query.Patches is { Count: > 0 } patches) args.Add("patches=" + string.Join(',', patches));
        if (query.Offset > 0) args.Add("offset=" + query.Offset);
        var reply = await GetAsync<ListReply>("v1/gallery?" + string.Join('&', args), cancellationToken).ConfigureAwait(false);
        return new GalleryPage(reply.Builds.Select(ToBuild).ToList(), reply.More);
    }

    public async Task<IReadOnlyList<GalleryBuild>> GetAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0) return [];
        var all = new List<GalleryBuild>();
        foreach (var chunk in ids.Chunk(100))
        {
            var reply = await GetAsync<ListReply>("v1/gallery?ids=" + string.Join(',', chunk.Select(Uri.EscapeDataString)), cancellationToken).ConfigureAwait(false);
            all.AddRange(reply.Builds.Select(ToBuild));
        }
        return all;
    }

    public async Task<IReadOnlyList<GalleryBuild>> WeekAsync(CancellationToken cancellationToken = default)
    {
        var reply = await GetAsync<ListReply>("v1/gallery/week", cancellationToken).ConfigureAwait(false);
        return reply.Builds.Select(ToBuild).ToList();
    }

    public async Task<string> PublishAsync(GalleryUpload upload, string key, CancellationToken cancellationToken = default)
    {
        var reply = await PostAsync<IdReply>("v1/gallery/publish", Body(upload, null, key), cancellationToken).ConfigureAwait(false);
        return reply.Id;
    }

    public Task UpdateAsync(string id, string key, GalleryUpload upload, CancellationToken cancellationToken = default) =>
        PostAsync<IdReply>("v1/gallery/update", Body(upload, id, key), cancellationToken);

    public async Task UnpublishAsync(string id, string key, CancellationToken cancellationToken = default)
    {
        try
        {
            await PostAsync<JsonElement>("v1/gallery/unpublish", new { id, key }, cancellationToken).ConfigureAwait(false);
        }
        catch (GalleryException ex) when (ex.Failure == GalleryFailure.NotFound)
        {
            // Already gone (taken down from the dashboard): nothing left to do.
        }
    }

    public async Task<int> CopyAsync(string id, CancellationToken cancellationToken = default) =>
        (await PostAsync<CopyReply>("v1/gallery/copy", new { id }, cancellationToken).ConfigureAwait(false)).Copies;

    public Task ReportAsync(string id, GalleryReportReason reason, CancellationToken cancellationToken = default) =>
        PostAsync<JsonElement>("v1/gallery/report", new { id, reason = reason.ToString().ToLowerInvariant() }, cancellationToken);

    private static object Body(GalleryUpload u, string? id, string key) => new
    {
        id, key, champion = u.Champion, role = u.Role?.ToString(), patch = u.Patch, name = u.Name, description = u.Description, nickname = u.Nickname,
        build = new { runes = u.Build.Runes, items = u.Build.Items, summonerSpells = u.Build.SummonerSpells, skillOrder = u.Build.SkillOrder },
    };

    private static GalleryBuild ToBuild(BuildReply r) => new(
        r.Id, r.Champion, Enum.TryParse<Core.Model.Position>(r.Role, out var role) ? role : null, r.Patch, r.Name, r.Description ?? "", r.Nickname ?? "",
        new GalleryBuildContent(r.Build.Runes ?? new(), r.Build.Items ?? new(), r.Build.SummonerSpells ?? ["", ""], r.Build.SkillOrder ?? ""),
        r.Copies, DateTimeOffset.FromUnixTimeMilliseconds(r.CreatedAt), DateTimeOffset.FromUnixTimeMilliseconds(r.UpdatedAt), r.Hidden == 1);

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri(_base, path)), path, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, new Uri(_base, path)) { Content = JsonContent.Create(body, options: Json) }, path, cancellationToken).ConfigureAwait(false);
        return await ReadAsync<T>(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, string path, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        using var request = make();
        try
        {
            return await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Build gallery request to {Path} failed", path.Split('?')[0]);
            throw new GalleryException(GalleryFailure.Network, "Couldn't reach the build gallery.", ex);
        }
    }

    private async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            try
            {
                return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
                    ?? throw new GalleryException(GalleryFailure.Network, "The build gallery sent nothing back.");
            }
            catch (JsonException ex)
            {
                throw new GalleryException(GalleryFailure.Network, "The build gallery's answer couldn't be read.", ex);
            }
        }
        string? error = null;
        try
        {
            error = (await response.Content.ReadFromJsonAsync<ErrorReply>(Json, cancellationToken).ConfigureAwait(false))?.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Not our JSON (a proxy's page): the status says enough.
        }
        _logger.LogWarning("Build gallery: {Status} {Error}", (int)response.StatusCode, error);
        var failure = response.StatusCode switch
        {
            HttpStatusCode.NotFound => GalleryFailure.NotFound,
            HttpStatusCode.Forbidden => GalleryFailure.NotOwner,
            HttpStatusCode.TooManyRequests => GalleryFailure.TooMany,
            HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge => GalleryFailure.Rejected,
            _ => GalleryFailure.Network,
        };
        throw new GalleryException(failure, error ?? $"The build gallery answered {(int)response.StatusCode}.");
    }

    private sealed record ListReply(List<BuildReply> Builds, bool More = false);
    private sealed record BuildReply(string Id, string Champion, string? Role, string Patch, string Name, string? Description, string? Nickname, ContentReply Build, int Copies, long CreatedAt, long UpdatedAt, int Hidden);
    private sealed record ContentReply(Core.Model.RunePageData? Runes, Core.Model.ItemSetData? Items, List<string>? SummonerSpells, string? SkillOrder);
    private sealed record IdReply(string Id);
    private sealed record CopyReply(int Copies);
    private sealed record ErrorReply(string Error);
}
