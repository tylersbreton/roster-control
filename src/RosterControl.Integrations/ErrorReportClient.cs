using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.Integrations;

/// <summary>Sends an error report the user agreed to: <c>POST /v1/errors</c> on the project's Worker.</summary>
public sealed class ErrorReportClient : IErrorReportService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly HttpClient _http;
    private readonly ILogger<ErrorReportClient> _logger;
    private readonly Uri _base;

    public ErrorReportClient(HttpClient http, ILogger<ErrorReportClient> logger, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        _base = new Uri(url.TrimEnd('/') + "/");
    }

    public async Task<bool> SendAsync(ErrorReport report, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            using var response = await _http.PostAsJsonAsync(new Uri(_base, "v1/errors"), new
            {
                version = ClientIdentity.Version,
                platform = ClientIdentity.Platform,
                os = ClientIdentity.OsVersion,
                type = report.Type,
                message = report.Message,
                stack = report.Stack,
                where = report.Where,
            }, Json, timeout.Token).ConfigureAwait(false);
            // A warning, never an error: a failed report mustn't ask to report itself.
            if (!response.IsSuccessStatusCode) _logger.LogWarning("Error report not accepted: {Status}", (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            _logger.LogWarning("Error report not sent: {Message}", ex.Message);
            return false;
        }
    }
}
