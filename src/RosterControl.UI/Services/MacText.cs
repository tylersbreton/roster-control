namespace RosterControl.UI.Services;

/// <summary>
/// Texts written for Windows ("this PC", "Windows may ask") and what the Mac app says instead. The Mac's English is
/// translated like any other text (tools/i18n-extract.mjs collects the right-hand side from this file), and
/// <see cref="Localizer.Translate"/> looks it up in place of the Windows one on a Mac. Shortcut names aren't here:
/// <see cref="MacShortcutText"/> rewrites those in every text.
/// </summary>
public static class MacText
{
    private static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        // Stream overlays and the live dashboard: the computer running OBS (or showing the dashboard) can be anything.
        ["Allow OBS on another PC on my network (a streaming PC)"] = "Allow OBS on another computer on my network (a streaming PC)",
        ["Any font installed on the PC running OBS"] = "Any font installed on the computer running OBS",
        ["Link (works on this PC and from another PC on your network)"] = "Link (works on this Mac and from another computer on your network)",
        ["Link (works on this PC)"] = "Link (works on this Mac)",
        ["OBS on another PC (a streaming PC): turn on Allow OBS on another PC and press Save, keep both PCs on the same network, then copy the link again: it now has this PC's network address instead of 127.0.0.1, and works on both PCs."] =
            "OBS on another computer (a streaming PC): turn on Allow OBS on another computer and press Save, keep both computers on the same network, then copy the link again: it now has this Mac's network address instead of 127.0.0.1, and works on both computers.",
        ["This PC isn't on a network right now, so there's no link for another PC."] = "This Mac isn't on a network right now, so there's no link for another computer.",
        ["This PC's address on your network, or its name. The name keeps working when the router gives this PC a new address."] =
            "This Mac's address on your network, or its name. The name keeps working when the router gives this Mac a new address.",
        ["Windows may ask whether Roster Control can use the network: allow it on private networks. Only devices on your own network can reach the overlays, and only with the link."] =
            "If the Mac's firewall is on, macOS may ask whether Roster Control can accept incoming connections: allow it. Only devices on your own network can reach the overlays, and only with the link.",
        ["A second monitor: open it in a browser there and go full screen (F11). Another PC, a TV or a tablet: turn on access from other devices below, then open the link in its browser. Everything is set up here, and the screen follows each change."] =
            "A second monitor: open it in a browser there and go full screen (F11). Another computer, a TV or a tablet: turn on access from other devices below, then open the link in its browser. Everything is set up here, and the screen follows each change.",
        // Settings.
        ["Reporting a problem? Copy the diagnostic info (version, system, data counts and recent warnings; your Windows user name is hidden) and paste it into the issue."] =
            "Reporting a problem? Copy the diagnostic info (version, system, data counts and recent warnings; your user name is hidden) and paste it into the issue.",
        ["roster.db is a single SQLite file. Copy the whole data folder (with the app closed) to move your rosters to another PC, or use Export below."] =
            "roster.db is a single SQLite file. Copy the whole data folder (with the app closed) to move your rosters to another computer, or use Export below.",
    };

    /// <summary>The Mac's English for a Windows text, or the text itself.</summary>
    public static string For(string english) => Texts.GetValueOrDefault(english, english);

    /// <summary>Every pair, for the tests.</summary>
    internal static IReadOnlyDictionary<string, string> All => Texts;
}
