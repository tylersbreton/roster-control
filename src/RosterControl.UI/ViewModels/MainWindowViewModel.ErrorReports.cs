using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RosterControl.Core.Abstractions;
using RosterControl.UI.Services;

namespace RosterControl.UI.ViewModels;

/// <summary>Settings → Error reports: what happens when the app hits an error. Saved as numbers: don't reorder.</summary>
public enum ErrorReportMode
{
    /// <summary>A toast offers to send it (the default).</summary>
    Ask,
    /// <summary>Sent without asking.</summary>
    Always,
    /// <summary>Never sent, never asked.</summary>
    Never,
}

/// <summary>
/// Opt-in error reports: when something goes wrong the app offers to send a report (type, message and method names, no
/// folders, emails or Riot IDs) to the project's Worker, for the admin dashboard. Nothing is sent without a yes, or
/// "Always send". A crash is offered on the next launch.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const string ErrorReportsKey = "errorReports.mode";
    private const int MaxErrorPromptsPerSession = 3;
    private readonly IErrorReportService _errorReports;
    private readonly HashSet<string> _seenErrors = [];
    private int _errorPrompts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorReportsAsk), nameof(ErrorReportsAlways), nameof(ErrorReportsNever))]
    private ErrorReportMode _errorReportMode;

    // Radio buttons in Settings.
    public bool ErrorReportsAsk
    {
        get => ErrorReportMode == ErrorReportMode.Ask;
        set { if (value) ErrorReportMode = ErrorReportMode.Ask; }
    }

    public bool ErrorReportsAlways
    {
        get => ErrorReportMode == ErrorReportMode.Always;
        set { if (value) ErrorReportMode = ErrorReportMode.Always; }
    }

    public bool ErrorReportsNever
    {
        get => ErrorReportMode == ErrorReportMode.Never;
        set { if (value) ErrorReportMode = ErrorReportMode.Never; }
    }

    private void InitErrorReports()
    {
#pragma warning disable MVVMTK0034
        _errorReportMode = _preferences.Get(ErrorReportsKey, ErrorReportMode.Ask);
#pragma warning restore MVVMTK0034
        ErrorReportSink.Instance.Captured += (_, report) => Dispatcher.UIThread.Post(() => _ = OnErrorAsync(report, crashed: false));
    }

    partial void OnErrorReportModeChanged(ErrorReportMode value) => _preferences.Set(ErrorReportsKey, value);

    /// <summary>After startup: the report a crash left last time, if any.</summary>
    private void OfferCrashReport()
    {
        if (ErrorReportSink.TakePending(_paths.Root) is { } report) _ = OnErrorAsync(report, crashed: true);
    }

    internal async Task OnErrorAsync(ErrorReport report, bool crashed)
    {
        if (ErrorReportMode == ErrorReportMode.Never) return;
        // The same error once a session; a run of different ones asks only a few times.
        if (!_seenErrors.Add(report.Type + "\n" + report.Stack)) return;
        if (ErrorReportMode == ErrorReportMode.Always)
        {
            await _errorReports.SendAsync(report);
            return;
        }
        if (_errorPrompts >= MaxErrorPromptsPerSession) return;
        _errorPrompts++;
        var message = crashed
            ? L.T("Roster Control closed because of an error last time. Send an error report? It has the error and the app version, nothing about you.")
            : L.T("Something went wrong. Send an error report? It has the error and the app version, nothing about you.");
        ShowToast(message, ToastKind.Info, L.T("Send report"), async () =>
        {
            var sent = await _errorReports.SendAsync(report);
            if (!sent)
            {
                ShowToast(L.T("The error report couldn't be sent. Check the internet connection."), ToastKind.Warning);
                return;
            }
            ShowToast(L.T("Thanks, the report was sent. Send future ones without asking?"), ToastKind.Success, L.T("Always send"), () =>
            {
                ErrorReportMode = ErrorReportMode.Always;
                return Task.CompletedTask;
            });
        });
    }
}
