namespace RosterControl.Integrations;

/// <summary>
/// How the app names itself to the project's Worker: <c>RosterControl/1.17.0 (Windows; 10.0.26100)</c>. The Worker
/// counts requests by version and platform (no IP or identifier); apps up to 1.16 sent <c>RosterControl/1.0</c>.
/// Requests to Riot's Data Dragon keep the plain name.
/// </summary>
public static class ClientIdentity
{
    /// <summary>The app's version (shared by every assembly through Directory.Build.props).</summary>
    public static string Version { get; } = typeof(ClientIdentity).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>
    /// "Windows", "iPhone", "iPad", "Android", "macOS" or "Linux"; the iOS app tells phones from iPads (AppHost), and the
    /// Android app says "Android Test Lab" on Google's test devices (MainApplication).
    /// </summary>
    public static string Platform { get; set; } =
        OperatingSystem.IsWindows() ? "Windows"
        : OperatingSystem.IsIOS() ? "iPhone"
        : OperatingSystem.IsAndroid() ? "Android"
        : OperatingSystem.IsMacOS() ? "macOS"
        : "Linux";

    /// <summary>The OS version, numbers only.</summary>
    public static string OsVersion { get; } = Environment.OSVersion.Version.ToString(3 - (Environment.OSVersion.Version.Build < 0 ? 1 : 0));

    public static string UserAgent => $"RosterControl/{Version} ({Platform}; {OsVersion})";

    /// <summary>For Data Dragon and other outside services: the name only.</summary>
    public const string PlainUserAgent = "RosterControl/1.0";
}
