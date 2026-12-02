namespace RosterControl.UI.Services;

/// <summary>What kind of device the app runs on (for wording and touch behaviour that can't be inferred from width).</summary>
public static class DeviceInfo
{
    /// <summary>
    /// Phones and tablets: taps instead of clicks, no hover, no right-click or keyboard shortcuts. Settable so tests can
    /// show the touch wording.
    /// </summary>
    public static bool IsTouch { get; set; } = OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();

    public static bool IsMouse => !IsTouch;
}
