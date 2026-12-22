using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RosterControl.UI.ViewModels;

/// <summary>How the shell arranges navigation for the space it has (set by <see cref="Views.MainView"/> from its width).</summary>
public enum ShellLayout
{
    /// <summary>Phones (and the folded iPhone Duo): bottom tab bar (or capsules on the right), one column.</summary>
    Compact,

    /// <summary>Narrow desktop windows: an icon rail.</summary>
    Medium,

    /// <summary>The desktop layout, and iPads in landscape (regular width): the full sidebar (collapsible).</summary>
    Expanded,

    /// <summary>
    /// iPads in portrait: a tab bar at the top, as in iPadOS, which the sidebar button turns into the
    /// sidebar (and back).
    /// </summary>
    Tabs,

    /// <summary>
    /// iPhones at regular width and height (the unfolded iPhone Duo): pages get the room, but navigation stays
    /// an iPhone's, in floating capsules (see <see cref="NavCapsules"/>) rather than an iPad's sidebar or top tabs.
    /// </summary>
    Floating,
}

/// <summary>Where the floating navigation capsules go: the tabs, and back and search in a capsule of their own.</summary>
public enum NavCapsules
{
    /// <summary>A tab bar, top tabs or a sidebar instead.</summary>
    None,

    /// <summary>Stacked down the right side, back and search above the tabs (the folded Duo; the unfolded Duo in landscape).</summary>
    Right,

    /// <summary>In a row along the bottom, back and search after the tabs (the unfolded Duo in portrait).</summary>
    Bottom,
}

public sealed partial class MainWindowViewModel
{
    /// <summary>Narrower than this (in interface units, after zoom) is a phone layout.</summary>
    public const double CompactBelow = 600;

    /// <summary>Narrower than this gets the icon rail instead of the full sidebar.</summary>
    public const double ExpandedFrom = 1100;

    /// <summary>Android: at least this wide is Material's expanded window class (a permanent navigation drawer).</summary>
    public const double MaterialExpandedFrom = 840;

    /// <summary>Android: shorter than this is Material's compact height (a phone on its side), which keeps the rail.</summary>
    public const double MaterialCompactHeightBelow = 480;

    /// <summary>
    /// Touchscreens follow Apple's size classes: compact width (iPhone, the folded Duo, iPad Slide Over) gets a tab bar at
    /// the bottom; regular width gets a sidebar with labels in landscape and a tab bar at the top in portrait (iPad),
    /// unless the sidebar was chosen there. iPhones keep phone navigation: a tab bar while the height is compact (any
    /// iPhone on its side), floating capsules at regular width and height (the unfolded Duo). Desktop windows get an
    /// icon rail in between. Android follows Material's window size classes instead: a navigation bar below 600 (phones,
    /// a folded Fold's cover screen), a navigation rail to 840 and wherever the height is compact (phones on their side,
    /// unfolded foldables, tablets in portrait) and a navigation drawer from 840 (tablets and unfolded foldables in
    /// landscape).
    /// </summary>
    public static ShellLayout LayoutFor(double width, bool touch = false, double height = 0, bool portraitSidebar = false, bool phone = false,
        bool compactHeight = false, bool android = false) =>
        android ? (width < CompactBelow ? ShellLayout.Compact
            : width < MaterialExpandedFrom || (height > 0 && height < MaterialCompactHeightBelow) ? ShellLayout.Medium
            : ShellLayout.Expanded)
        : width < CompactBelow || (touch && phone && compactHeight) ? ShellLayout.Compact
        : touch && phone ? ShellLayout.Floating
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

    /// <summary>
    /// Without iOS's size class (<see cref="Services.DeviceInfo.IsCompactHeight"/>), screens shorter than this (in points)
    /// have a compact height: every iPhone on its side is under 450.
    /// </summary>
    public const double CompactHeightBelow = 450;

    /// <summary>Compact screens at least this wide for their height put the tabs on the right (the folded iPhone Duo).</summary>
    public const double CornerTabsAspect = 0.6;

    /// <summary>
    /// The iPhone Duo keeps its controls in a column on the right (the status bar at the top): folded, and unfolded in
    /// landscape, the tabs float in a capsule in the bottom-right corner, following the screen's rounded corner, with back
    /// and search in a second capsule above. Unfolded in portrait both capsules sit in a row along the bottom, as iOS's
    /// floating tab bar does with its search button. Phones of the usual shape, and iPhones on their side, keep the tab
    /// bar along the bottom.
    /// </summary>
    public static NavCapsules CapsulesFor(double width, double height, ShellLayout layout, bool touch, bool android = false) => android ? NavCapsules.None : layout switch
    {
        ShellLayout.Floating => width > height ? NavCapsules.Right : NavCapsules.Bottom,
        ShellLayout.Compact when touch && height > width && width / height >= CornerTabsAspect => NavCapsules.Right,
        _ => NavCapsules.None,
    };

    /// <summary>Where the navigation capsules are, if the shell uses them (see <see cref="CapsulesFor"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCapsules), nameof(ShowBottomBar), nameof(ShowSelectionTools))]
    private NavCapsules _capsules;

    /// <summary>Navigation, back and search are in floating capsules (not the title bar or a tab bar).</summary>
    public bool HasCapsules => Capsules != NavCapsules.None;

    /// <summary>The phone tab bar along the bottom (phones of the usual shape).</summary>
    public bool ShowBottomBar => Layout == ShellLayout.Compact && Capsules == NavCapsules.None;

    /// <summary>
    /// Touch shells with navigation along the bottom or in capsules: selecting roster cards swaps the navigation for the
    /// selection's actions (iOS's selection toolbar), in the same place and size, so nothing on the page is covered or
    /// moves (a second tap on a card must land on the same card to unselect it).
    /// </summary>
    public bool SelectionInNavigation => Services.DeviceInfo.IsTouch && (ShowBottomBar || HasCapsules);

    /// <summary>The navigation shows the roster selection's actions now (see <see cref="SelectionInNavigation"/>).</summary>
    public bool ShowSelectionTools => SelectionInNavigation && CurrentPage is RostersViewModel { HasSelection: true };

    partial void OnCapsulesChanged(NavCapsules value) => SyncSelectionInNavigation();

    /// <summary>Tells the roster page whether to show its own selection bar, and updates the navigation.</summary>
    internal void SyncSelectionInNavigation()
    {
        if (Rosters is { } rosters) rosters.SelectionInNavigation = SelectionInNavigation;
        OnPropertyChanged(nameof(ShowSelectionTools));
    }

    /// <summary>Keyboard shortcut hints (Ctrl K): only with a mouse and room for them.</summary>
    public bool ShowShortcutHints => IsExpanded && Services.DeviceInfo.IsMouse;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompact), nameof(IsExpanded), nameof(IsTabs), nameof(ShowSidebar), nameof(ShowSidebarLabels),
        nameof(ShowSidebarHeadings), nameof(IsRail), nameof(SidebarWidth), nameof(ShowShortcutHints), nameof(ShowTitleDetails), nameof(ShowSidebarButton), nameof(ShowBottomBar), nameof(ShowSelectionTools))]
    private ShellLayout _layout = ShellLayout.Expanded;

    /// <summary>The phone "More" sheet (pages that aren't on the bottom tab bar).</summary>
    [ObservableProperty]
    private bool _isMoreOpen;

    public bool IsCompact => Layout == ShellLayout.Compact;
    public bool IsExpanded => Layout == ShellLayout.Expanded;
    public bool ShowSidebar => Layout is ShellLayout.Medium or ShellLayout.Expanded;

    /// <summary>The full sidebar (the drawer on Android), not collapsed: labels beside the icons, and group headings.</summary>
    public bool ShowSidebarHeadings => Layout == ShellLayout.Expanded && !SidebarCollapsed;

    /// <summary>
    /// Android's navigation rail (Material): icons with their labels underneath, at medium width or with the drawer
    /// collapsed.
    /// </summary>
    public bool IsRail => Services.DeviceInfo.IsAndroid && (Layout == ShellLayout.Medium || (Layout == ShellLayout.Expanded && SidebarCollapsed));

    /// <summary>Labels with the sidebar icons: beside them in the full sidebar, underneath in Android's rail.</summary>
    public bool ShowSidebarLabels => ShowSidebarHeadings || IsRail;

    /// <summary>The bottom tab bar's "More" is highlighted while one of its pages is open.</summary>
    public bool IsMoreSection => CurrentSection is Section.Draft or Section.Games or Section.Rank or Section.Insights or Section.RoleInsights or Section.MatchupInsights or Section.Overlays or Section.Counters or Section.Matchup or Section.Stats or Section.Random or Section.TierLists or Section.Gallery or Section.NextPatch or Section.Settings;

    partial void OnLayoutChanged(ShellLayout value)
    {
        if (value is not (ShellLayout.Compact or ShellLayout.Tabs or ShellLayout.Floating)) IsMoreOpen = false;
        SyncSelectionInNavigation();
    }

    partial void OnCurrentPageChanged(object? value) => OnPropertyChanged(nameof(ShowSelectionTools));

    /// <summary>The top tab bar's last tab: the More page that's open, else "More".</summary>
    public string MoreTabText => CurrentSection switch
    {
        Section.Draft => L.T("Draft"),
        Section.Games => L.T("Match history"),
        Section.Rank => L.T("Rank"),
        Section.Insights => L.T("Insights"),
        Section.RoleInsights => L.T("Roles"),
        Section.MatchupInsights => L.T("Matchups"),
        Section.Overlays => L.T("Stream overlays"),
        Section.Counters => L.T("Counter Picks"),
        Section.Stats => L.T("Stats"),
        Section.Random => L.T("Random"),
        Section.TierLists => L.T("Tier lists"),
        Section.Gallery => L.T("Build gallery"),
        Section.Matchup => L.T("Lane matchup"),
        Section.NextPatch => L.T("Next patch"),
        Section.Settings => L.T("Settings"),
        _ => L.T("More"),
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
