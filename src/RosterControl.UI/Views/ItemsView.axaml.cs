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
    }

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

    /// <summary>Narrow screens: the list, or the selected item's details with a back button.</summary>
    private void ApplyLayout()
    {
        Responsive.ApplyListDetail(this, _vm?.HasSelection == true, DetailPane, ListPane, FilterCard);
        // Narrow: the stat filters only when "Stats" is on (or one of them is in use).
        StatChips.IsVisible = !Responsive.IsNarrow(this) || MoreFilters.IsChecked == true || _vm?.StatFilters.Any(f => f.IsOn) == true;
    }
}
