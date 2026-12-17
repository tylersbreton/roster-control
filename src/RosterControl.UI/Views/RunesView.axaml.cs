using System.ComponentModel;
using Avalonia.Controls;
using RosterControl.UI.Controls;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class RunesView : UserControl
{
    private RunesViewModel? _vm;

    public RunesView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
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
        _vm = DataContext as RunesViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmPropertyChanged;
        ApplyLayout();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunesViewModel.HasSelection)) ApplyLayout();
    }

    /// <summary>
    /// Narrow and small screens: the list, with the selected rune's details in a sheet. Small screens (phones, short
    /// screens): filters in a sheet too.
    /// </summary>
    private void ApplyLayout()
    {
        var small = ShellInfo.IsSmall(this);
        Classes.Set("small", small);
        FilterCard.IsVisible = !small;
        PhoneFilters.IsVisible = small;
        DetailSheet.Collapsed = Responsive.IsNarrow(this) || small;
        DetailSheet.IsOpen = _vm?.HasSelection == true;
    }
}
