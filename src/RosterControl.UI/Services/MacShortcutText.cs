namespace RosterControl.UI.Services;

/// <summary>
/// Shortcut names in texts, the Mac's way: "Ctrl+K" → "⌘K", "Ctrl+click" → "⌘-click", "hold Ctrl to copy" → "hold ⌥ to
/// copy", "Alt+←" → "⌘[", "F11" → "⌃⌘F". Translations keep the Windows names as written (every language says "Ctrl"),
/// so the Mac app rewrites them after translating instead of having a second text for each.
/// </summary>
public static class MacShortcutText
{
    // In order: the specific ones before the general "Ctrl+" and "Ctrl".
    private static readonly (string From, string To)[] Rules =
    [
        ("Ctrl+Tab", "⌃Tab"), // tab switching keeps Control on a Mac
        ("Ctrl+click", "⌘-click"),
        ("Ctrl + ", "⌥ + "), // "Ctrl + drop copies": copying while dragging is Option
        ("Ctrl K", "⌘K"),
        ("Ctrl+", "⌘"),
        ("Alt+←", "⌘["),
        ("Esc or F11", "Esc or ⌃⌘F"),
        ("F11", "⌃⌘F"),
        ("Ctrl", "⌥"), // what's left: "hold Ctrl to copy"
    ];

    /// <summary>The Mac version of a (translated) text; texts without a shortcut come back as they are.</summary>
    public static string Apply(string english, string text)
    {
        if (english == HotkeyHelp) return text.Replace("Ctrl", "⌃").Replace("Alt", "⌥").Replace("Win", "⌘");
        if (!text.Contains("Ctrl", StringComparison.Ordinal) && !text.Contains("F11", StringComparison.Ordinal) && !text.Contains("Alt+←", StringComparison.Ordinal))
            return text;
        foreach (var (from, to) in Rules) text = text.Replace(from, to, StringComparison.Ordinal);
        return text;
    }

    /// <summary>Settings' hint for a quick look shortcut that isn't allowed (its key names are rewritten one by one).</summary>
    internal const string HotkeyHelp = "Use Ctrl, Alt or Win together with a letter, number, F-key or Space.";
}
