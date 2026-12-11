using System.Text.RegularExpressions;

namespace RosterControl.Core.Rules;

/// <summary>
/// What goes into an error report, and what doesn't: the exception's type, its message and the stack's method names,
/// with folders (user names live in them), email addresses and Riot IDs taken out. The Worker does the same again.
/// </summary>
public static partial class ErrorReports
{
    public const int MaxMessage = 600;
    public const int MaxStack = 6000;

    [GeneratedRegex(@"[A-Za-z]:\\(?:[^\\\s:""'<>|]+\\)+")]
    private static partial Regex WindowsFolders();

    [GeneratedRegex(@"(?:/(?:Users|home|var|private|data|mnt|Volumes|tmp|opt)/)(?:[^/\s:""'<>]+/)+")]
    private static partial Regex UnixFolders();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")]
    private static partial Regex Emails();

    [GeneratedRegex(@"[^\s#""'(){}\[\],;:]{3,16}#[A-Za-z0-9]{3,5}\b")]
    private static partial Regex RiotIds();

    /// <summary>"C:\Users\ana\x\Foo.cs" → "…\Foo.cs"; "ana@x.com" → "&lt;email&gt;"; "Ana#EUW" → "&lt;riot id&gt;".</summary>
    public static string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = WindowsFolders().Replace(text, "…\\");
        s = UnixFolders().Replace(s, "…/");
        s = Emails().Replace(s, "<email>");
        return RiotIds().Replace(s, "<riot id>");
    }

    /// <summary>The app's own exceptions that carry a message for the user (a share code that expired, no game data offline).</summary>
    private static readonly HashSet<string> Expected = ["ShareCodeException", "FeedbackException", "GameDataUnavailableException"];

    /// <summary>
    /// Errors worth a report: not a lost connection, a timeout, a cancel, a file another program holds, or one of the
    /// app's messages for the user, which say nothing about a bug.
    /// </summary>
    public static bool IsReportable(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            // Several at once: worth a report if any of them is.
            if (e is AggregateException { InnerExceptions.Count: > 0 } aggregate) return aggregate.InnerExceptions.Any(IsReportable);
            var name = e.GetType().FullName ?? "";
            if (e is OperationCanceledException or TimeoutException or IOException or UnauthorizedAccessException
                || name.StartsWith("System.Net.", StringComparison.Ordinal) || Expected.Contains(e.GetType().Name)) return false;
        }
        return true;
    }

    /// <summary>The report for <paramref name="exception"/>: its type, message and stack (inner exceptions' too), scrubbed.</summary>
    public static ErrorReportParts Describe(Exception exception)
    {
        var stack = new System.Text.StringBuilder();
        var depth = 0;
        for (var e = exception; e is not null && depth < 4; e = e.InnerException, depth++)
        {
            if (depth > 0) stack.Append("--- ").Append(e.GetType().FullName).Append(": ").AppendLine(Clip(e.Message, 200));
            if (e.StackTrace is { } trace) stack.AppendLine(trace);
        }
        return new ErrorReportParts(exception.GetType().FullName ?? exception.GetType().Name,
            Clip(Scrub(exception.Message), MaxMessage), Clip(Scrub(stack.ToString()), MaxStack));
    }

    /// <summary>The source context's class name ("RosterControl.UI.ViewModels.DraftViewModel" → "DraftViewModel").</summary>
    public static string WhereOf(string? sourceContext)
    {
        if (string.IsNullOrWhiteSpace(sourceContext)) return "";
        var name = sourceContext.Trim('"');
        var dot = name.LastIndexOf('.');
        name = dot >= 0 ? name[(dot + 1)..] : name;
        return Clip(new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '.' or '-' or '_').ToArray()), 60);
    }

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max];
}

public sealed record ErrorReportParts(string Type, string Message, string Stack);
