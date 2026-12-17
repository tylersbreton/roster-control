using Avalonia.Controls;
using Avalonia.Interactivity;

namespace RosterControl.UI.Views;

public partial class CounterPicksView : UserControl
{
    public CounterPicksView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        MainPane.SizeChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Narrow screens and phones (also in landscape): your ranked picks fill the page; the enemy picker opens in
    /// a sheet ("Add enemy").</summary>
    private void ApplyLayout()
    {
        var sheet = Controls.Responsive.IsNarrow(this) || Controls.ShellInfo.GetIsCompact(this);
        PickerSheet.Collapsed = sheet;
        Classes.Set("sheetpicker", sheet);
        // Five slots and "Recommend from" side by side need about 680 px; under that "Recommend from" goes below.
        Classes.Set("stackscope", Controls.Responsive.IsNarrow(this) || MainPane.Bounds.Width is > 0 and < 680);
    }

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == Controls.ShellInfo.IsCompactProperty) ApplyLayout();
    }

    private void OnAddEnemyClick(object? sender, RoutedEventArgs e) => PickerSheet.IsOpen = true;
}
