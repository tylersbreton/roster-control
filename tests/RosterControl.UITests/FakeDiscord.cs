using RosterControl.Core.Abstractions;

namespace RosterControl.UITests;

/// <summary>Discord in the tests: keeps each post instead of sending it, and answers what <see cref="Next"/> says.</summary>
public sealed class FakeDiscord : IDiscordWebhook
{
    public List<(string Webhook, DiscordEmbed Embed)> Posts { get; } = [];
    public DiscordPostResult Next { get; set; } = DiscordPostResult.Sent;

    public Task<DiscordPostResult> PostAsync(string webhook, DiscordEmbed embed, CancellationToken cancellationToken = default)
    {
        lock (Posts) Posts.Add((webhook, embed));
        return Task.FromResult(Next);
    }
}
