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

    /// <summary>The desktop layout, and iPads and the unfolded Duo (regular width): the full sidebar (collapsible).</summary>
    Expanded,
}

public sealed partial class MainWindowViewModel
{
    /// <summary>Narrower than this (in interface units, after zoom) is a phone layout.</summary>
    public const double CompactBelow = 600;

    /// <summary>Narrower than this gets the icon rail instead of the full sidebar.</summary>
    public const double ExpandedFrom = 1100;

    /// <summary>
    /// Touchscreens follow Apple's size classes: compact width (iPhone, the folded Duo, iPad Slide Over) gets a tab bar,
    /// regular width (iPad, the unfolded Duo) a sidebar with labels. Desktop windows get an icon rail in between.
    /// </summary>
    public static ShellLayout LayoutFor(double width, bool touch = false) =>
        width < CompactBelow ? ShellLayout.Compact
        : touch || width >= ExpandedFrom ? ShellLayout.Expanded
        : ShellLayout.Medium;

    /// <summary>Keyboard shortcut hints (Ctrl K): only with a mouse and room for them.</summary>
    public bool ShowShortcutHints => IsExpanded && Services.DeviceInfo.IsMouse;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompact), nameof(IsExpanded), nameof(ShowSidebar), nameof(ShowSidebarLabels), nameof(SidebarWidth), nameof(ShowShortcutHints))]
    private ShellLayout _layout = ShellLayout.Expanded;

    /// <summary>The phone "More" sheet (pages that aren't on the bottom tab bar).</summary>
    [ObservableProperty]
    private bool _isMoreOpen;

    public bool IsCompact => Layout == ShellLayout.Compact;
    public bool IsExpanded => Layout == ShellLayout.Expanded;
    public bool ShowSidebar => Layout != ShellLayout.Compact;

    /// <summary>Labels next to the sidebar icons: only the full sidebar, when it isn't collapsed.</summary>
    public bool ShowSidebarLabels => Layout == ShellLayout.Expanded && !SidebarCollapsed;

    /// <summary>The bottom tab bar's "More" is highlighted while one of its pages is open.</summary>
    public bool IsMoreSection => CurrentSection is Section.Draft or Section.Counters or Section.Stats or Section.Random or Section.Settings;

    partial void OnLayoutChanged(ShellLayout value)
    {
        if (value != ShellLayout.Compact) IsMoreOpen = false;
    }

    partial void OnCurrentSectionChanged(Section value)
    {
        OnPropertyChanged(nameof(IsMoreSection));
        IsMoreOpen = false;
    }

    [RelayCommand]
    private void ToggleMore() => IsMoreOpen = !IsMoreOpen && !IsLoading;
}
