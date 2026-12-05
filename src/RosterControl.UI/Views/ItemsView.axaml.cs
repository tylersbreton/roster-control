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
        if (change.Property == ShellInfo.IsCompactProperty) ApplyLayout();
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
        if (e.PropertyName == nameof(ItemsViewModel.HasSelection)) ApplyLayout();
    }

    /// <summary>Narrow screens: the list, with the selected item's details in a sheet. Phones: filters in a sheet too.</summary>
    private void ApplyLayout()
    {
        var compact = ShellInfo.GetIsCompact(this);
        FilterCard.IsVisible = !compact;
        PhoneFilters.IsVisible = compact;
        DetailSheet.Collapsed = Responsive.IsNarrow(this);
        DetailSheet.IsOpen = _vm?.HasSelection == true;
        // Narrow: the stat filters only when "Stats" is on (or one of them is in use).
        StatChips.IsVisible = !Responsive.IsNarrow(this) || MoreFilters.IsChecked == true || _vm?.StatFilters.Any(f => f.IsOn) == true;
    }
}
