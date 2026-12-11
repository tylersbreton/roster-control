using RosterControl.Core.Abstractions;

namespace RosterControl.UITests;

/// <summary>Error reports in memory: keeps what was sent.</summary>
public sealed class FakeErrorReports : IErrorReportService
{
    public List<ErrorReport> Sent { get; } = [];
    public bool Fail { get; set; }

    public Task<bool> SendAsync(ErrorReport report, CancellationToken cancellationToken = default)
    {
        if (Fail) return Task.FromResult(false);
        Sent.Add(report);
        return Task.FromResult(true);
    }
}
