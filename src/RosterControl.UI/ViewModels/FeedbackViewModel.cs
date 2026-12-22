using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RosterControl.Core.Abstractions;

namespace RosterControl.UI.ViewModels;

/// <summary>
/// The feedback form (Settings → About → Send feedback): a bug, an idea or anything else, which the project's Worker
/// files as a GitHub issue. It adds the app version, OS, device and language (shown before sending), and the last lines
/// of the log if ticked (names and the home folder removed). An email is optional and never posted in the issue.
/// </summary>
public sealed partial class FeedbackViewModel : ObservableObject
{
    public const int LogLines = 100;
    public const int MaxTitle = 120;
    public const int MaxBody = 8000;

    private readonly MainWindowViewModel _shell;
    private readonly IFeedbackService _service;
    private readonly IAppPaths _paths;

    internal FeedbackViewModel(MainWindowViewModel shell, IFeedbackService service, IAppPaths paths)
    {
        _shell = shell;
        _service = service;
        _paths = paths;
        Diagnostics = CollectDiagnostics();
        DiagnosticsText = string.Join("\n", Diagnostics.Select(d => $"{d.Key}: {d.Value}"));
    }

    // ── The form ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>"bug", "idea" or "other".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBug), nameof(IsIdea), nameof(IsOther), nameof(BodyPlaceholder))]
    private string _kind = "bug";

    public bool IsBug => Kind == "bug";
    public bool IsIdea => Kind == "idea";
    public bool IsOther => Kind == "other";

    [RelayCommand]
    private void ChooseKind(string kind) => Kind = kind is "bug" or "idea" or "other" ? kind : "other";

    public string BodyPlaceholder => Kind switch
    {
        "bug" => L.T("What happened, and what did you expect? Steps to make it happen again help a lot."),
        "idea" => L.T("What would you like Roster Control to do, and how would you use it?"),
        _ => L.T("Tell us anything."),
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    private string _title = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    private string _body = "";

    [ObservableProperty]
    private string _email = "";

    [ObservableProperty]
    private bool _attachLog;

    partial void OnAttachLogChanged(bool value)
    {
        if (value && LogPreview.Length == 0) LogPreview = ReadLogTail() ?? L.T("(The log is empty.)");
    }

    /// <summary>What "attach the log" sends, shown before sending.</summary>
    [ObservableProperty]
    private string _logPreview = "";

    public IReadOnlyDictionary<string, string> Diagnostics { get; }
    public string DiagnosticsText { get; }

    public string PrivacyText => L.T("Feedback becomes a public issue on GitHub, where you can follow it. Your email, if you leave one, isn't posted: ") +
                                 L.T("only the developer sees it, to reply.");

    // ── Sending ───────────────────────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = "";

    public bool HasError => Error.Length > 0;

    public bool CanSend => !IsBusy && Title.Trim().Length > 0 && Body.Trim().Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSent), nameof(IsEditing), nameof(SentText))]
    private FeedbackReceipt? _receipt;

    public bool IsSent => Receipt is not null;
    public bool IsEditing => Receipt is null;
    public string SentText => Receipt switch
    {
        { Token: not null } r => L.F("Thanks! It's issue #{0} on GitHub. Replies and what happens with it show in Settings, under Your feedback.", r.Issue),
        { } r => L.F("Thanks! It's issue #{0} on GitHub, where you can follow what happens with it.", r.Issue),
        _ => "",
    };

    [RelayCommand]
    public async Task SendAsync()
    {
        if (!CanSend) return;
        var email = Email.Trim();
        if (email.Length > 0 && (!email.Contains('@') || email.Length > 200 || email.Any(char.IsWhiteSpace)))
        {
            Error = L.T("That email address doesn't look right. Leave it empty if you don't want a reply.");
            return;
        }
        Error = "";
        IsBusy = true;
        try
        {
            var title = Title.Trim();
            var body = Body.Trim();
            var report = new FeedbackReport(Kind, title.Length > MaxTitle ? title[..MaxTitle] : title,
                body.Length > MaxBody ? body[..MaxBody] : body, email.Length > 0 ? email : null, Diagnostics,
                AttachLog ? ReadLogTail() : null);
            var receipt = await _service.SendAsync(report);
            _shell.RememberFeedback(report, receipt);
            Receipt = receipt;
        }
        catch (FeedbackException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenIssue()
    {
        if (Receipt is { } r) _shell.Launcher.OpenUrl(r.Url);
    }

    [RelayCommand]
    public void Close()
    {
        if (ReferenceEquals(_shell.Feedback, this)) _shell.Feedback = null;
    }

    // ── What's attached ───────────────────────────────────────────────────────────────────────────

    /// <summary>The Android device's maker and model (e.g. "Google Pixel 9"), set by the Android app.</summary>
    public static string AndroidDevice { get; set; } = "Android";

    private IReadOnlyDictionary<string, string> CollectDiagnostics()
    {
        var device = OperatingSystem.IsIOS()
            ? (Services.DeviceInfo.IsPhone ? "iPhone" : "iPad")
            : OperatingSystem.IsAndroid() ? AndroidDevice
            : OperatingSystem.IsWindows() ? "Windows PC"
            : OperatingSystem.IsMacOS() ? "Mac" : RuntimeInformation.OSDescription;
        return new Dictionary<string, string>
        {
            ["App version"] = typeof(FeedbackViewModel).Assembly.GetName().Version?.ToString(3) ?? "?",
            ["Device"] = device + (Services.DeviceInfo.IsTouch ? " (touch)" : ""),
            ["OS"] = RuntimeInformation.OSDescription.Trim(),
            ["Language"] = CultureInfo.CurrentUICulture.Name.Length > 0 ? CultureInfo.CurrentUICulture.Name : "?",
            ["Patch data"] = _shell.PatchText,
            ["Layout"] = _shell.Layout.ToString(),
        };
    }

    /// <summary>The newest log's last <see cref="LogLines"/> lines, with the user's name and home folder taken out.</summary>
    internal string? ReadLogTail()
    {
        try
        {
            var newest = new DirectoryInfo(_paths.LogDirectory).EnumerateFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (newest is null) return null;
            // The logger has the file open: share it.
            using var stream = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = new Queue<string>();
            while (reader.ReadLine() is { } line)
            {
                lines.Enqueue(line);
                if (lines.Count > LogLines) lines.Dequeue();
            }
            return Scrub(string.Join("\n", lines));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Removes the home folder and the user name from text that's about to be posted.</summary>
    internal static string Scrub(string text)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3) text = text.Replace(home, "~", StringComparison.OrdinalIgnoreCase);
        var user = Environment.UserName;
        if (user.Length >= 3) text = text.Replace(user, "<user>", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
