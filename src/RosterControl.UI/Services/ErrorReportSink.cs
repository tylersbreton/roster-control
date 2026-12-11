using System.Collections.Concurrent;
using System.Text.Json;
using RosterControl.Core.Abstractions;
using RosterControl.Core.Rules;
using Serilog.Core;
using Serilog.Events;

namespace RosterControl.UI.Services;

/// <summary>
/// Picks the errors out of the app's log that could become an error report (Settings → Error reports). Nothing is sent
/// from here: the shell asks first (or sends because the user chose "Always send"). A crash (a Fatal log) is saved to
/// a file and offered on the next launch, as the app may not live to ask.
/// </summary>
public sealed class ErrorReportSink : ILogEventSink
{
    public const string PendingFileName = "pending-error-report.json";

    public static ErrorReportSink Instance { get; } = new();

    private readonly ConcurrentQueue<ErrorReport> _early = new();
    private EventHandler<ErrorReport>? _captured;

    /// <summary>Where a crash's report waits for the next launch (the data folder); null: crashes aren't kept.</summary>
    public string? PendingFolder { get; set; }

    /// <summary>An error while the app runs. Reports from before anyone listened are delivered on subscribing.</summary>
    public event EventHandler<ErrorReport>? Captured
    {
        add
        {
            _captured += value;
            while (_early.TryDequeue(out var report)) value?.Invoke(this, report);
        }
        remove => _captured -= value;
    }

    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level < LogEventLevel.Error || logEvent.Exception is not { } exception) return;
        var where = logEvent.Properties.TryGetValue("SourceContext", out var context) ? context.ToString() : null;
        // A report that failed to send logs a warning, never an error; this keeps it from ever asking about itself.
        if (where?.Contains("ErrorReport", StringComparison.Ordinal) == true) return;
        var report = Build(exception, where);
        if (report is null) return;
        if (logEvent.Level == LogEventLevel.Fatal)
        {
            SavePending(report);
            return;
        }
        if (_captured is { } handler) handler(this, report);
        else if (_early.Count < 5) _early.Enqueue(report);
    }

    /// <summary>The report for an exception, or null when it isn't worth one (<see cref="ErrorReports.IsReportable"/>).</summary>
    public static ErrorReport? Build(Exception exception, string? sourceContext)
    {
        if (!ErrorReports.IsReportable(exception)) return null;
        var parts = ErrorReports.Describe(exception);
        return new ErrorReport(parts.Type, parts.Message, parts.Stack, ErrorReports.WhereOf(sourceContext));
    }

    private void SavePending(ErrorReport report)
    {
        if (PendingFolder is null) return;
        try
        {
            Directory.CreateDirectory(PendingFolder);
            File.WriteAllText(Path.Combine(PendingFolder, PendingFileName), JsonSerializer.Serialize(report));
        }
        catch (Exception)
        {
            // Crashing already; nothing more to do.
        }
    }

    /// <summary>The report a crash left, if any, removed so it's offered once.</summary>
    public static ErrorReport? TakePending(string folder)
    {
        var path = Path.Combine(folder, PendingFileName);
        try
        {
            if (!File.Exists(path)) return null;
            var report = JsonSerializer.Deserialize<ErrorReport>(File.ReadAllText(path));
            File.Delete(path);
            return report is { Type.Length: > 0 } ? report : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            try { File.Delete(path); } catch (Exception) { /* leave it */ }
            return null;
        }
    }
}
