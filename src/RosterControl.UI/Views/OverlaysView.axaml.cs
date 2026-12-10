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

    /// <summary>A type picked in an Add menu: the menu closes (the button's command adds it).</summary>
    private void OnChoiceClick(object? sender, RoutedEventArgs e)
    {
        foreach (var button in this.GetVisualDescendants().OfType<Button>())
            if (button.Flyout is { IsOpen: true } flyout) flyout.Hide();
    }
}
