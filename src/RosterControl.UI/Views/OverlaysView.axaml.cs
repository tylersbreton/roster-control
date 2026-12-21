using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RosterControl.UI.Controls;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class OverlaysView : UserControl
{
    public OverlaysView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        DataContextChanged += (_, _) => ApplyLayout();
    }

    /// <summary>
    /// Wide: the list of overlays beside the open one's settings. Narrow: the list, then (once one is picked) its
    /// settings with a way back, one under the other in a single column.
    /// </summary>
    private void ApplyLayout()
    {
        var narrow = Responsive.IsNarrow(this);
        if (DataContext is OverlaysViewModel vm) vm.IsNarrow = narrow;
        var columns = OverlayColumns.ColumnDefinitions;
        columns[0].Width = narrow ? GridLength.Star : new GridLength(3, GridUnitType.Star);
        columns[0].MaxWidth = narrow ? double.PositiveInfinity : 340;
        columns[1].Width = new GridLength(narrow ? 0 : 14);
        columns[2].Width = narrow ? new GridLength(0) : new GridLength(7, GridUnitType.Star);
        foreach (var pane in new Control[] { OverlayEditor, OverlayGallery })
        {
            Grid.SetColumn(pane, narrow ? 0 : 2);
            Grid.SetRow(pane, narrow ? 1 : 0);
        }
        OverlayEditor.Margin = OverlayGallery.Margin = new Avalonia.Thickness(0, narrow ? 12 : 0, 0, 0);
    }

    /// <summary>A type picked in "Add": the overlay is added, then the menu closes.</summary>
    /// <remarks>
    /// Done here rather than with a bound Command: closing the menu takes its buttons off the screen, and a binding
    /// that reaches out of the menu ($parent) then lets go of the command before the button gets to run it.
    /// </remarks>
    private void OnAddChoiceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OverlayTypeChoice choice } && DataContext is OverlaysViewModel vm)
            vm.AddCommand.Execute(choice.Type);
        CloseMenus(e);
    }

    /// <summary>A type picked in a carousel's "Add slide": the slide is added to the open carousel, then the menu closes.</summary>
    private void OnSlideChoiceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: OverlayTypeChoice choice } && DataContext is OverlaysViewModel { Selected: { } item })
            item.AddSlideCommand.Execute(choice.Type);
        CloseMenus(e);
    }

    private void OnDashboardPageChoiceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: DashboardPageKindChoice choice } && DataContext is OverlaysViewModel { Selected.Content: DashboardPartViewModel part })
            part.AddPageCommand.Execute(choice.Kind);
        CloseMenus(e);
    }

    private void CloseMenus(RoutedEventArgs e)
    {
        e.Handled = true;
        foreach (var button in this.GetVisualDescendants().OfType<Button>())
            if (button.Flyout is { IsOpen: true } flyout) flyout.Hide();
    }
}
