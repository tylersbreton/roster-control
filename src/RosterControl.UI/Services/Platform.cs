using Avalonia.Input;

namespace RosterControl.UI.Services;

/// <summary>The project's links (Settings → About, share images).</summary>
public static class AppLinks
{
    public const string RepositoryUrl = "https://github.com/tylersbreton/roster-control";
    /// <summary>The project's website (GitHub Pages), shown on share images.</summary>
    public const string WebsiteUrl = "https://tylersbreton.github.io/roster-control/";
}

public enum AppUpdateState
{
    /// <summary>Running from a development build (not a release): updates are unavailable.</summary>
    NotSupported,
    Idle,
    Checking,
    Downloading,
    /// <summary>An update has been downloaded and is applied by restarting.</summary>
    ReadyToRestart,
    UpToDate,
    Failed,
}

/// <summary>
/// Updates the app itself. Desktop: GitHub releases via Velopack. Platforms whose store updates the app use
/// <see cref="NoAppUpdater"/>.
/// </summary>
public interface IAppUpdater
{
    /// <summary>How often a running app checks for a new version.</summary>
    static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    event EventHandler? Changed;

    AppUpdateState State { get; }
    bool IsSupported { get; }
    string? AvailableVersion { get; }
    int DownloadProgress { get; }
    DateTimeOffset? LastChecked { get; }
    string? LastError { get; }

    /// <summary>The running version.</summary>
    string CurrentVersion { get; }

    /// <summary>Checks for a newer version and, if there is one, downloads it. Safe to call repeatedly.</summary>
    Task CheckAndDownloadAsync(CancellationToken ct = default);

    /// <summary>Exits, applies the downloaded update and starts the new version.</summary>
    void RestartToUpdate();
}

/// <summary>For platforms where the app isn't updated by the app itself.</summary>
public sealed class NoAppUpdater : IAppUpdater
{
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public AppUpdateState State => AppUpdateState.NotSupported;
    public bool IsSupported => false;
    public string? AvailableVersion => null;
    public int DownloadProgress => 0;
    public DateTimeOffset? LastChecked => null;
    public string? LastError => null;

    public string CurrentVersion =>
        typeof(NoAppUpdater).Assembly.GetName().Version?.ToString(3) ?? "dev";

    public Task CheckAndDownloadAsync(CancellationToken ct = default) => Task.CompletedTask;

    public void RestartToUpdate()
    {
    }
}

/// <summary>Opens links, files and folders with the system's apps.</summary>
public interface ISystemLauncher
{
    /// <summary>False where folders can't be shown (Settings hides "Open backups folder").</summary>
    bool CanOpenFolders => true;

    void OpenUrl(string url);

    /// <summary>Opens a file the app just saved (a CSV, an image) in its default app.</summary>
    void OpenFile(string path);

    void OpenFolder(string path);

    /// <summary>Shows a saved file in its folder, selected.</summary>
    void RevealFile(string path);
}

/// <summary>Used when the platform registers no launcher: logs and does nothing.</summary>
public sealed class NoSystemLauncher : ISystemLauncher
{
    public bool CanOpenFolders => false;
    public void OpenUrl(string url) => Serilog.Log.Warning("Can't open {Url} on this platform", url);
    public void OpenFile(string path) => Serilog.Log.Warning("Can't open {Path} on this platform", path);
    public void OpenFolder(string path) => Serilog.Log.Warning("Can't open {Path} on this platform", path);
    public void RevealFile(string path) => Serilog.Log.Warning("Can't show {Path} on this platform", path);
}

/// <summary>
/// Hands a file the app made to the user where there's no save dialog. iOS: the share sheet, which also offers Save to
/// Files, AirDrop and other apps. Desktop has save dialogs and uses <see cref="NoFileSharer"/>.
/// </summary>
public interface IFileSharer
{
    bool IsSupported { get; }

    /// <returns>True when the file was saved or sent somewhere; false when the user cancelled.</returns>
    Task<bool> ShareFileAsync(string path, string title);
}

/// <summary>Platforms with save dialogs.</summary>
public sealed class NoFileSharer : IFileSharer
{
    public bool IsSupported => false;
    public Task<bool> ShareFileAsync(string path, string title) => Task.FromResult(false);
}

/// <summary>A tip the store offers: its id, its name and its price in the person's currency, both from the store.</summary>
public sealed record TipProduct(string Id, string Name, string Price);

public enum TipOutcome
{
    /// <summary>Paid: say thank you.</summary>
    Thanked,
    /// <summary>The person closed the payment sheet.</summary>
    Cancelled,
    /// <summary>Waiting for a parent's approval (Ask to Buy); it goes through later, or not.</summary>
    Pending,
    Failed,
}

/// <summary>
/// Tips through the platform's store, where payments for an app must go through it (iOS: App Store in-app purchases;
/// Apple's rules don't allow links to other ways of paying there). Tips unlock nothing. Desktop links to GitHub Sponsors
/// instead and uses <see cref="NoTipJar"/>.
/// </summary>
public interface ITipJar
{
    /// <summary>The store's product ids, cheapest first (created in App Store Connect by tools/AppStoreListing.cs).</summary>
    static readonly string[] ProductIds =
    [
        "com.tylersbreton.rostercontrol.tip.small",
        "com.tylersbreton.rostercontrol.tip.medium",
        "com.tylersbreton.rostercontrol.tip.large",
    ];

    /// <summary>True where support goes through the store (then the app shows no other way to pay).</summary>
    bool IsSupported { get; }

    /// <summary>False when purchases are turned off on the device (Screen Time restrictions).</summary>
    bool CanPay { get; }

    /// <summary>The tips the store has, cheapest first.</summary>
    Task<IReadOnlyList<TipProduct>> GetTipsAsync(CancellationToken ct = default);

    /// <summary>Shows the store's payment sheet for one tip and waits for the result.</summary>
    Task<TipOutcome> TipAsync(string productId);
}

/// <summary>Platforms without a store tip jar (Windows: Settings links to GitHub Sponsors).</summary>
public sealed class NoTipJar : ITipJar
{
    public bool IsSupported => false;
    public bool CanPay => false;
    public Task<IReadOnlyList<TipProduct>> GetTipsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<TipProduct>>([]);
    public Task<TipOutcome> TipAsync(string productId) => Task.FromResult(TipOutcome.Failed);
}

/// <summary>
/// The home-screen widgets (iOS WidgetKit, Android app widgets): the app hands them a snapshot of today's games, LP and
/// goals (<see cref="RosterControl.Core.Rules.HomeWidgetSnapshot"/>) and asks the system to redraw them. It stays on the
/// device.
/// </summary>
public interface IHomeWidgets
{
    /// <summary>True where the app has widgets (iOS, Android).</summary>
    bool IsSupported { get; }

    /// <summary>Saves the snapshot where the widgets read it and asks the system to redraw them.</summary>
    void Publish(string json);
}

/// <summary>Platforms without home-screen widgets (Windows).</summary>
public sealed class NoHomeWidgets : IHomeWidgets
{
    public bool IsSupported => false;
    public void Publish(string json) { }
}

/// <summary>
/// The quick look shortcut as text ("Ctrl+Shift+Space"): parsing, validation and display. Registering it with the
/// system is platform code (Windows: GlobalHotkey in the desktop app).
/// </summary>
public static class HotkeyText
{
    /// <summary>Needs Ctrl, Alt or Win plus a letter, digit, F-key, Space or another supported key.</summary>
    public static bool IsValid(KeyGesture gesture) =>
        VirtualKey(gesture.Key) != 0 && (gesture.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;

    public static bool TryParse(string? text, out KeyGesture gesture)
    {
        gesture = null!;
        if (string.IsNullOrWhiteSpace(text)) return false;
        try
        {
            gesture = KeyGesture.Parse(text);
            return IsValid(gesture);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// "Ctrl+Shift+Space", as stored: key names that <see cref="TryParse"/> reads back ("D9" for the 9 key). A Mac stores
    /// ⌘ as "Cmd". Shown with <see cref="Display(string)"/>.
    /// </summary>
    public static string Format(KeyGesture gesture) => Format(gesture, DeviceInfo.IsMac);

    internal static string Format(KeyGesture gesture, bool mac) => Join(gesture.KeyModifiers, gesture.Key.ToString(), mac);

    private static string Join(KeyModifiers modifiers, string key, bool mac)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(KeyModifiers.Meta)) parts.Add(mac ? "Cmd" : "Win");
        parts.Add(key);
        return string.Join("+", parts);
    }

    /// <summary>
    /// A stored shortcut as shown: "Ctrl+Shift+9" on Windows; on a Mac in Apple's order and symbols ("Cmd+Shift+Space"
    /// → "⇧⌘Space").
    /// </summary>
    public static string Display(string stored) => Display(stored, DeviceInfo.IsMac);

    internal static string Display(string stored, bool mac)
    {
        if (!TryParseAny(stored, out var gesture)) return stored;
        var m = gesture.KeyModifiers;
        if (!mac) return Join(m, KeyName(gesture.Key), mac: false);
        return (m.HasFlag(KeyModifiers.Control) ? "⌃" : "") + (m.HasFlag(KeyModifiers.Alt) ? "⌥" : "")
            + (m.HasFlag(KeyModifiers.Shift) ? "⇧" : "") + (m.HasFlag(KeyModifiers.Meta) ? "⌘" : "") + KeyName(gesture.Key);
    }

    /// <summary>The quick look shortcut until the user picks another: Ctrl+Shift+Space, or ⇧⌘Space on a Mac.</summary>
    public static string DefaultQuickLook => DeviceInfo.IsMac ? "Cmd+Shift+Space" : "Ctrl+Shift+Space";

    private static bool TryParseAny(string text, out KeyGesture gesture)
    {
        gesture = null!;
        try
        {
            gesture = KeyGesture.Parse(text);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num " + ((int)(key - Key.NumPad0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        Key.OemTilde => "`",
        _ => key.ToString(),
    };

    /// <summary>Windows virtual-key code, which also defines the supported keys; 0 when the key isn't supported.</summary>
    public static uint VirtualKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 0x41u + (uint)(key - Key.A),
        >= Key.D0 and <= Key.D9 => 0x30u + (uint)(key - Key.D0),
        >= Key.F1 and <= Key.F24 => 0x70u + (uint)(key - Key.F1),
        >= Key.NumPad0 and <= Key.NumPad9 => 0x60u + (uint)(key - Key.NumPad0),
        Key.Space => 0x20,
        Key.OemTilde => 0xC0,
        Key.Insert => 0x2D,
        Key.Home => 0x24,
        Key.End => 0x23,
        Key.PageUp => 0x21,
        Key.PageDown => 0x22,
        _ => 0,
    };
}

/// <summary>
/// Implemented by a desktop window that hosts <see cref="Views.MainView"/>: the window's own keys (full screen) are
/// handled in the same order as before the view was split from the window.
/// </summary>
public interface IMainViewHost
{
    bool IsFullScreen { get; }

    /// <summary>F11, or Escape in full screen. True when handled.</summary>
    bool HandleWindowKey(Key key, KeyModifiers modifiers);
}

/// <summary>
/// The League client: champ select for the Draft page's sync, game ends and your champion for the overlays. Windows:
/// read from the client running on the PC (RosterControl.LeagueClient), only the items turned on in Settings → League
/// client integration, and nothing at all with none on. Other platforms use
/// <see cref="NoLeagueClient"/>, and the setting isn't shown.
/// </summary>
public interface ILeagueClient
{
    /// <summary>False where there's no League client to read (phones and tablets).</summary>
    bool IsSupported { get; }

    /// <summary>The champ select now; null when there's none, the client isn't running, or watching is off.</summary>
    Core.Rules.ChampSelectState? Current { get; }

    /// <summary>Raised on the UI thread when <see cref="Current"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Raised on the UI thread when a game ends (its end-of-game screen), so new games can be fetched.</summary>
    event EventHandler? GameEnded;

    /// <summary>Raised on the UI thread with the result the end-of-game screen shows (the stream overlay's counter), when it says.</summary>
    event EventHandler<Core.Rules.ClientGameResult>? GameFinished;

    /// <summary>The champion you're playing in the game under way (the stream overlays); null outside a game or when watching is off.</summary>
    Core.Rules.InGameChampion? InGame { get; }

    /// <summary>Raised on the UI thread when <see cref="InGame"/> changes.</summary>
    event EventHandler? InGameChanged;

    /// <summary>What to read from the client from now on; <see cref="Core.Rules.LeagueClientFeatures.None"/> stops watching it.</summary>
    void SetFeatures(Core.Rules.LeagueClientFeatures features);
}

/// <summary>Platforms without the League client (iOS, Android).</summary>
public sealed class NoLeagueClient : ILeagueClient
{
    public bool IsSupported => false;
    public Core.Rules.ChampSelectState? Current => null;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public event EventHandler? GameEnded
    {
        add { }
        remove { }
    }

    public event EventHandler<Core.Rules.ClientGameResult>? GameFinished
    {
        add { }
        remove { }
    }

    public Core.Rules.InGameChampion? InGame => null;

    public event EventHandler? InGameChanged
    {
        add { }
        remove { }
    }

    public void SetFeatures(Core.Rules.LeagueClientFeatures features)
    {
    }
}
