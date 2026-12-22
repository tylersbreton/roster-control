using RosterControl.Core.Abstractions;

namespace RosterControl.UITests;

/// <summary>The feedback service in memory: keeps what was sent, answers with an issue number and a follow token, and
/// gives back <see cref="Statuses"/> for issues asked about with their token.</summary>
public sealed class FakeFeedback : IFeedbackService
{
    public List<FeedbackReport> Sent { get; } = [];
    public string? FailWith { get; set; }
    public Dictionary<int, FeedbackStatus> Statuses { get; } = [];
    public List<IReadOnlyList<FeedbackFollow>> Asked { get; } = [];

    public static string TokenFor(int issue) => issue.ToString("x32");

    public Task<FeedbackReceipt> SendAsync(FeedbackReport report, CancellationToken cancellationToken = default)
    {
        if (FailWith is { } message) throw new FeedbackException(message);
        Sent.Add(report);
        var issue = 100 + Sent.Count;
        return Task.FromResult(new FeedbackReceipt(issue, $"https://github.com/tylersbreton/roster-control/issues/{issue}", TokenFor(issue)));
    }

    public Task<IReadOnlyList<FeedbackStatus>> GetStatusAsync(IReadOnlyList<FeedbackFollow> issues, CancellationToken cancellationToken = default)
    {
        if (FailWith is { } message) throw new FeedbackException(message);
        Asked.Add(issues);
        return Task.FromResult<IReadOnlyList<FeedbackStatus>>(issues
            .Where(i => i.Token == TokenFor(i.Issue) && Statuses.ContainsKey(i.Issue)).Select(i => Statuses[i.Issue]).ToList());
    }
}
