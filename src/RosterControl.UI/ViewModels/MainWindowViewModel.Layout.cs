using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RosterControl.UI.ViewModels;

/// <summary>How the shell arranges navigation for the space it has (set by <see cref="Views.MainView"/> from its width).</summary>
public enum ShellLayout
{
    /// <summary>Phones (and the folded iPhone Duo): bottom tab bar, one column.</summary>
    Compact,

    /// <summary>Narrow desktop windows: an icon rail.</summary>
    Medium,

    /// <summary>The desktop layout, and iPads in landscape (regular width): the full sidebar (collapsible).</summary>
    Expanded,

    /// <summary>
    /// iPads in portrait and the unfolded Duo: a tab bar at the top, as in iPadOS, which the sidebar button turns into the
    /// sidebar (and back).
    /// </summary>
    Tabs,
}

public sealed partial class MainWindowViewModel
{
    /// <summary>Narrower than this (in interface units, after zoom) is a phone layout.</summary>
    public const double CompactBelow = 600;

    /// <summary>Narrower than this gets the icon rail instead of the full sidebar.</summary>
    public const double ExpandedFrom = 1100;

    /// <summary>
    /// Touchscreens follow Apple's size classes: compact width (iPhone, the folded Duo, iPad Slide Over) gets a tab bar at
    /// the bottom; regular width gets a sidebar with labels in landscape and a tab bar at the top in portrait (iPad, the
    /// unfolded Duo), unless the sidebar was chosen there. Desktop windows get an icon rail in between.
    /// </summary>
    public static ShellLayout LayoutFor(double width, bool touch = false, double height = 0, bool portraitSidebar = false) =>
        width < CompactBelow ? ShellLayout.Compact
        : touch && height > width && !portraitSidebar ? ShellLayout.Tabs
        : touch || width >= ExpandedFrom ? ShellLayout.Expanded
        : ShellLayout.Medium;

    /// <summary>A touchscreen in portrait at regular width, where the sidebar button switches between tabs and sidebar.</summary>
    [ObservableProperty]
    private bool _isPortraitTablet;

    /// <summary>Show the sidebar instead of the top tab bar on a portrait tablet (the sidebar button; remembered).</summary>
    [ObservableProperty]
    private bool _portraitSidebar;

    partial void OnPortraitSidebarChanged(bool value) => _preferences.Set("ui.portraitSidebar", value);

    public bool IsTabs => Layout == ShellLayout.Tabs;

    /// <summary>The app's name and the wide title bar (search box, patch, "Saved"): the sidebar layouts.</summary>
    public bool ShowTitleDetails => Layout is ShellLayout.Medium or ShellLayout.Expanded;

    /// <summary>The sidebar button: collapses the sidebar, or on a portrait tablet switches between tabs and sidebar.</summary>
    public bool ShowSidebarButton => Layout == ShellLayout.Tabs || (Layout == ShellLayout.Expanded);

    /// <summary>Compact screens at least this wide for their height put the tabs in the corner (the folded iPhone Duo).</summary>
    public const double CornerTabsAspect = 0.6;

    /// <summary>
    /// The folded iPhone Duo is wider than other phones, and iOS puts its controls in a column on the right: the status
    /// bar at the top, and tabs in a capsule in the bottom-right corner that follows the screen's rounded corner. Phones of
    /// the usual shape keep the tab bar along the bottom.
    /// </summary>
    public static bool UsesCornerTabs(double width, double height, ShellLayout layout, bool touch) =>
        touch && layout == ShellLayout.Compact && height > 0 && width / height >= CornerTabsAspect;

    /// <summary>The tabs are a capsule in the bottom-right corner instead of a bar (see <see cref="UsesCornerTabs"/>).</summary>
    [ObservableProperty]
    private bool _cornerTabs;

    /// <summary>Keyboard shortcut hints (Ctrl K): only with a mouse and room for them.</summary>
    public bool ShowShortcutHints => IsExpanded && Services.DeviceInfo.IsMouse;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompact), nameof(IsExpanded), nameof(IsTabs), nameof(ShowSidebar), nameof(ShowSidebarLabels),
        nameof(SidebarWidth), nameof(ShowShortcutHints), nameof(ShowTitleDetails), nameof(ShowSidebarButton))]
    private ShellLayout _layout = ShellLayout.Expanded;

    /// <summary>The phone "More" sheet (pages that aren't on the bottom tab bar).</summary>
    [ObservableProperty]
    private bool _isMoreOpen;

    public bool IsCompact => Layout == ShellLayout.Compact;
    public bool IsExpanded => Layout == ShellLayout.Expanded;
    public bool ShowSidebar => Layout is ShellLayout.Medium or ShellLayout.Expanded;

    /// <summary>Labels next to the sidebar icons: only the full sidebar, when it isn't collapsed.</summary>
    public bool ShowSidebarLabels => Layout == ShellLayout.Expanded && !SidebarCollapsed;

    /// <summary>The bottom tab bar's "More" is highlighted while one of its pages is open.</summary>
    public bool IsMoreSection => CurrentSection is Section.Draft or Section.Counters or Section.Stats or Section.Random or Section.Settings;

    partial void OnLayoutChanged(ShellLayout value)
    {
        if (value is not (ShellLayout.Compact or ShellLayout.Tabs)) IsMoreOpen = false;
    }

    /// <summary>The top tab bar's last tab: the More page that's open, else "More".</summary>
    public string MoreTabText => CurrentSection switch
    {
        Section.Draft => "Draft",
        Section.Counters => "Counter Picks",
        Section.Stats => "Stats",
        Section.Random => "Random",
        Section.Settings => "Settings",
        _ => "More",
    };

    partial void OnCurrentSectionChanged(Section value)
    {
        OnPropertyChanged(nameof(IsMoreSection));
        OnPropertyChanged(nameof(MoreTabText));
        IsMoreOpen = false;
    }

    [RelayCommand]
    private void ToggleMore() => IsMoreOpen = !IsMoreOpen && !IsLoading;
}
