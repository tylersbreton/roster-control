using Avalonia;
using Avalonia.Controls;
using RosterControl.UI.Controls;
using RosterControl.UI.Services;

namespace RosterControl.UI.Views;

/// <summary>An item set's stats by level: a table on wide windows, one level at a time with a slider on phones.</summary>
public partial class ItemSetStatsView : UserControl
{
    public ItemSetStatsView()
    {
        InitializeComponent();
        // Touchscreens have no pointing: phones show both values under each difference instead.
        if (DeviceInfo.IsTouch) CompareHoverHint.IsVisible = false;
        ApplyLayout();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShellInfo.IsCompactProperty) ApplyLayout();
    }

    private void ApplyLayout()
    {
        var compact = ShellInfo.GetIsCompact(this);
        StatsTable.IsVisible = !compact;
        StatsPhone.IsVisible = compact;
    }
}
