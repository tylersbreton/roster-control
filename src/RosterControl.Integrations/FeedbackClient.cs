using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.Integrations;

/// <summary>The feedback form's sender: <c>POST /v1/feedback</c> on the project's Worker, which files a GitHub issue.</summary>
public sealed class FeedbackClient : IFeedbackService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly ILogger<FeedbackClient> _logger;
    private readonly Uri _base;

    public FeedbackClient(HttpClient http, ILogger<FeedbackClient> logger, string? baseUrl = null)
    {
        _http = http;
        _logger = logger;
        var url = baseUrl ?? Environment.GetEnvironmentVariable(MetaStatsClient.EnvironmentVariable) ?? MetaStatsClient.DefaultBaseUrl;
        _base = new Uri(url.TrimEnd('/') + "/");
    }

    public async Task<FeedbackReceipt> SendAsync(FeedbackReport report, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync(new Uri(_base, "v1/feedback"), new
            {
                kind = report.Kind,
                title = report.Title,
                body = report.Body,
                email = string.IsNullOrWhiteSpace(report.Email) ? null : report.Email.Trim(),
                diagnostics = report.Diagnostics,
                log = report.Log,
            }, Json, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Sending feedback failed");
            throw new FeedbackException("Couldn't reach the feedback service. Check the internet connection and try again.", ex);
        }
        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                var receipt = await response.Content.ReadFromJsonAsync<Receipt>(Json, cancellationToken).ConfigureAwait(false);
                if (receipt is null) throw new FeedbackException("The feedback service gave an empty answer.");
                return new FeedbackReceipt(receipt.Issue, receipt.Url, receipt.Token);
            }
            string? error = null;
            try
            {
                error = (await response.Content.ReadFromJsonAsync<ErrorReply>(Json, cancellationToken).ConfigureAwait(false))?.Error;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                // Not our JSON: the status says enough.
            }
            _logger.LogWarning("Feedback failed: {Status} {Error}", (int)response.StatusCode, error);
            throw new FeedbackException(error ?? $"Couldn't send the feedback ({(int)response.StatusCode}). Try again later.");
        }
    }

    public async Task<IReadOnlyList<FeedbackStatus>> GetStatusAsync(IReadOnlyList<FeedbackFollow> issues, CancellationToken cancellationToken = default)
    {
        if (issues.Count == 0) return [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            using var response = await _http.PostAsJsonAsync(new Uri(_base, "v1/feedback/status"),
                new { items = issues.Take(20).Select(i => new { issue = i.Issue, token = i.Token }) }, Json, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Feedback status: {Status}", (int)response.StatusCode);
                throw new FeedbackException($"Couldn't check your feedback ({(int)response.StatusCode}).");
            }
            var reply = await response.Content.ReadFromJsonAsync<StatusReply>(Json, timeout.Token).ConfigureAwait(false);
            return (reply?.Items ?? []).Select(i => new FeedbackStatus(i.Issue, i.Url, i.State == "closed", i.Reason, i.FixedIn,
                (i.Comments ?? []).Select(c => new FeedbackComment(c.Id, c.Body, c.At)).ToList())).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new FeedbackException("Couldn't reach the feedback service.", ex);
        }
    }

    private sealed record Receipt(int Issue, string Url, string? Token);
    private sealed record StatusReply(List<StatusItem>? Items);
    private sealed record StatusItem(int Issue, string Url, string State, string? Reason, string? FixedIn, List<StatusComment>? Comments);
    private sealed record StatusComment(long Id, string Body, DateTimeOffset At);
    private sealed record ErrorReply(string Error);
}
