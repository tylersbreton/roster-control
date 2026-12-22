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

    /// <summary>
    /// Android: the shell follows Material Design (navigation bar, rail and drawer by window size class; system back)
    /// instead of Apple's patterns. Settable so tests can draw Android's layouts.
    /// </summary>
    public static bool IsAndroid { get; set; } = OperatingSystem.IsAndroid();

    public static bool IsNotAndroid => !IsAndroid;

    /// <summary>
    /// The Mac app: ⌘ instead of Ctrl for shortcuts, ⌥ to copy while dragging, the window buttons on the left. Settable
    /// so tests can check the Mac's keys and wording.
    /// </summary>
    public static bool IsMac { get; set; } = OperatingSystem.IsMacOS();

    /// <summary>The key app shortcuts use (⌘K, ⌘1…): Command on a Mac, Ctrl elsewhere.</summary>
    public static Avalonia.Input.KeyModifiers CommandKey => IsMac ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;

    /// <summary>The key held to copy instead of move when dropping: Option on a Mac (as in Finder), Ctrl elsewhere.</summary>
    public static Avalonia.Input.KeyModifiers CopyDropKey => IsMac ? Avalonia.Input.KeyModifiers.Alt : Avalonia.Input.KeyModifiers.Control;

    /// <summary>iOS's back button is a chevron; Android's and the desktop's an arrow.</summary>
    public static bool BackChevron => IsTouch && !IsAndroid;

    public static bool BackArrow => !BackChevron;

    /// <summary>
    /// An iPhone, including the iPhone Duo unfolded (set by the iOS app; settable for tests). Wide iPhone screens keep
    /// phone navigation (floating capsules) instead of an iPad's sidebar or top tab bar.
    /// </summary>
    public static bool IsPhone { get; set; }

    /// <summary>
    /// Whether iOS reports a compact vertical size class (an iPhone turned sideways): set by the iOS app, null where
    /// unknown (the shell then goes by height, <see cref="ViewModels.MainWindowViewModel.CompactHeightBelow"/>).
    /// </summary>
    public static Func<bool?>? IsCompactHeight { get; set; }

    /// <summary>"click" with a mouse, "tap" on a touchscreen, for instructions in the interface.</summary>
    public static string Click => IsTouch ? L.T("tap") : L.T("click");

    /// <summary>"Click" or "Tap", to start a sentence.</summary>
    public static string ClickCap => IsTouch ? L.T("Tap") : L.T("Click");

    /// <summary>
    /// Where the Files app shows the app's documents ("On My iPhone", "On My iPad"); set by the iOS app. Null where
    /// the backups folder isn't in Files.
    /// </summary>
    public static string? FilesLocation { get; set; }

    /// <summary>
    /// Where iOS puts copies of files other apps hand over (Documents/Inbox, which Files shows): the app deletes them
    /// once it has read them.
    /// </summary>
    public static string? InboxDirectory { get; set; }

    /// <summary>
    /// Where the last press was, in the top level's coordinates: the share sheet's popover points there on iPad (it's
    /// opened by the button just tapped).
    /// </summary>
    public static Avalonia.Point? LastPressPosition { get; set; }
}
