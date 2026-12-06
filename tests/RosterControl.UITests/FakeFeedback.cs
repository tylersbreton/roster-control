using RosterControl.Core.Abstractions;

namespace RosterControl.UITests;

/// <summary>The feedback service in memory: keeps what was sent and answers with an issue number.</summary>
public sealed class FakeFeedback : IFeedbackService
{
    public List<FeedbackReport> Sent { get; } = [];
    public string? FailWith { get; set; }

    public Task<FeedbackReceipt> SendAsync(FeedbackReport report, CancellationToken cancellationToken = default)
    {
        if (FailWith is { } message) throw new FeedbackException(message);
        Sent.Add(report);
        return Task.FromResult(new FeedbackReceipt(100 + Sent.Count, $"https://github.com/tylersbreton/roster-control/issues/{100 + Sent.Count}"));
    }
}
