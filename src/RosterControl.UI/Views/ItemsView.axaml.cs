using System.ComponentModel;
using Avalonia.Controls;
using RosterControl.UI.Controls;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class ItemsView : UserControl
{
    private ItemsViewModel? _vm;

    public ItemsView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        MoreFilters.IsCheckedChanged += (_, _) => ApplyLayout();
        DetailSheet.Dismissed += (_, _) => _vm?.ClearSelectionCommand.Execute(null);
    }

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (ShellInfo.IsSmallChange(change)) ApplyLayout();
    }

    private void OnFiltersRequested(object? sender, EventArgs e) => FiltersSheet.IsOpen = true;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm = DataContext as ItemsViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
        ApplyLayout();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ItemsViewModel.HasSelection) or nameof(ItemsViewModel.IsTableView)) ApplyLayout();
    }

    /// <summary>
    /// Narrow and small screens: the list, with the selected item's details in a sheet. Small screens (phones, short
    /// screens): filters in a sheet too. Phones: tiles only (sorted by a stat, each tile shows it), as the table needs the
    /// width.
    /// </summary>
    private void ApplyLayout()
    {
        var compact = ShellInfo.GetIsCompact(this);
        var small = ShellInfo.IsSmall(this);
        Classes.Set("small", small);
        var table = !compact && _vm?.IsTableView == true;
        FilterCard.IsVisible = !small;
        PhoneFilters.IsVisible = small;
        ViewSwitch.IsVisible = !compact;
        ColumnsButton.IsVisible = table;
        ListPane.IsVisible = !table;
        TablePane.IsVisible = table;
        DetailSheet.Collapsed = Responsive.IsNarrow(this) || small;
        DetailSheet.IsOpen = _vm?.HasSelection == true;
        // Narrow: the stat and effect filters only when "Stats and effects" is on (or one of them is in use).
        MoreFilterRows.IsVisible = !Responsive.IsNarrow(this) || MoreFilters.IsChecked == true
            || _vm?.StatFilters.Any(f => f.IsOn) == true || _vm?.EffectFilters.Any(f => f.IsOn) == true;
    }
}
