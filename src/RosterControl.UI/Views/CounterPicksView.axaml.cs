using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RosterControl.UI.Views;

public partial class CounterPicksView : UserControl
{
    public CounterPicksView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Narrow screens: your ranked picks fill the page; the enemy picker opens in a sheet ("Add enemy").</summary>
    private void ApplyLayout() => PickerSheet.Collapsed = Controls.Responsive.IsNarrow(this);

    private void OnAddEnemyClick(object? sender, RoutedEventArgs e) => PickerSheet.IsOpen = true;
}
