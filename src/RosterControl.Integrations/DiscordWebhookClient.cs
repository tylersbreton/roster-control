using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RosterControl.Core.Abstractions;

namespace RosterControl.Integrations;

/// <summary>
/// Discord game results' sender: one embed a post, as "Roster Control", never pinging anyone. The webhook link is a
/// secret (anyone with it can post to the channel): it's never logged.
/// </summary>
public sealed class DiscordWebhookClient(HttpClient http, ILogger<DiscordWebhookClient> logger) : IDiscordWebhook
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Discord asking to wait up to this long is waited out once; longer, and the post waits for the next refresh.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(5);

    public async Task<DiscordPostResult> PostAsync(string webhook, DiscordEmbed embed, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            username = "Roster Control",
            allowed_mentions = new { parse = Array.Empty<string>() },
            embeds = new[]
            {
                new
                {
                    title = Cut(embed.Title, 256),
                    description = Cut(embed.Description, 4000),
                    color = embed.Color,
                    thumbnail = embed.Thumbnail is { } t ? new { url = t } : null,
                    author = embed.Author is { } a ? new { name = Cut(a, 256) } : null,
                    footer = embed.Footer is { } f ? new { text = Cut(f, 2048) } : null,
                    timestamp = embed.Timestamp?.ToUniversalTime().ToString("o"),
                },
            },
        };
        for (var attempt = 0; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            HttpResponseMessage response;
            try
            {
                response = await http.PostAsJsonAsync(webhook.Trim(), body, Json, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("Discord couldn't be reached: {Message}", ex.Message);
                return DiscordPostResult.Offline;
            }
            using (response)
            {
                if (response.IsSuccessStatusCode) return DiscordPostResult.Sent;
                switch (response.StatusCode)
                {
                    case HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                        logger.LogInformation("Discord says the webhook is gone ({Status})", (int)response.StatusCode);
                        return DiscordPostResult.Gone;
                    case HttpStatusCode.TooManyRequests:
                        var wait = await RetryAfter(response, cancellationToken).ConfigureAwait(false);
                        if (attempt > 0 || wait > MaxWait) return DiscordPostResult.RateLimited;
                        await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                        continue;
                    case >= HttpStatusCode.InternalServerError:
                        return DiscordPostResult.Offline;
                    default:
                        logger.LogWarning("Discord turned a post down ({Status})", (int)response.StatusCode);
                        return DiscordPostResult.Rejected;
                }
            }
        }
    }

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private static async Task<TimeSpan> RetryAfter(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta) return delta;
        try
        {
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (doc.RootElement.TryGetProperty("retry_after", out var s) && s.TryGetDouble(out var seconds)) return TimeSpan.FromSeconds(Math.Max(0, seconds));
        }
        catch (JsonException) { }
        return TimeSpan.FromSeconds(1);
    }
}
