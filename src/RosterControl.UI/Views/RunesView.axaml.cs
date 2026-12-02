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
    }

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

    /// <summary>Narrow screens: the list, or the selected rune's details with a back button.</summary>
    private void ApplyLayout()
    {
        Responsive.ApplyListDetail(this, _vm?.HasSelection == true, DetailPane, ListPane, FilterCard);
    }
}
