using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

/// <summary>Where the selection toolbar is: the phone tab bar's place, or the Duo's tab capsule down the right or along the bottom.</summary>
public enum SelectionToolbarMode
{
    Bar,
    Right,
    Bottom,
}

/// <summary>The roster selection's actions in the navigation's place (see the XAML).</summary>
public partial class SelectionToolbar : UserControl
{
    public static readonly StyledProperty<SelectionToolbarMode> ModeProperty =
        AvaloniaProperty.Register<SelectionToolbar, SelectionToolbarMode>(nameof(Mode));

    public SelectionToolbarMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public SelectionToolbar()
    {
        InitializeComponent();
        ApplyMode();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ModeProperty) ApplyMode();
    }

    private void ApplyMode()
    {
        Classes.Set("right", Mode == SelectionToolbarMode.Right);
        Classes.Set("bottom", Mode == SelectionToolbarMode.Bottom);
        // Menus open away from the screen's edge: up from a bar along the bottom, left of a column down the right.
        var placement = Mode == SelectionToolbarMode.Right ? PlacementMode.LeftEdgeAlignedBottom : PlacementMode.Top;
        foreach (var button in new[] { MoveTool, CopyTool, RateTool, PriorityTool })
            if (button.Flyout is PopupFlyoutBase flyout) flyout.Placement = placement;
    }

    private void OnMoveMenuOpening(object? sender, EventArgs e) => RostersView.FillGroupMenu(sender as MenuFlyout, DataContext as RostersViewModel, copy: false);

    private void OnCopyMenuOpening(object? sender, EventArgs e) => RostersView.FillGroupMenu(sender as MenuFlyout, DataContext as RostersViewModel, copy: true);
}
