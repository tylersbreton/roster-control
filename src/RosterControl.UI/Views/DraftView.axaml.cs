using Avalonia.Controls;
using Avalonia.Interactivity;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class DraftView : UserControl
{
    private DraftViewModel? _vm;

    public DraftView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.SlotChosen -= OnSlotChosen;
            _vm.Placed -= OnPlaced;
        }
        _vm = DataContext as DraftViewModel;
        if (_vm is not null)
        {
            _vm.SlotChosen += OnSlotChosen;
            _vm.Placed += OnPlaced;
        }
    }

    /// <summary>Narrow screens: the draft and your options fill the page; the champion picker opens in a sheet.</summary>
    private void ApplyLayout() => PickerSheet.Collapsed = Controls.Responsive.IsNarrow(this);

    private void OnOpenPickerClick(object? sender, RoutedEventArgs e) => PickerSheet.IsOpen = true;

    /// <summary>Tapping a slot opens the picker for it.</summary>
    private void OnSlotChosen(object? sender, EventArgs e) => PickerSheet.IsOpen = true;

    /// <summary>The picker stays open to enter bans and picks one after another, and closes when it's your pick (or the draft is done) so your options show.</summary>
    private void OnPlaced(object? sender, EventArgs e)
    {
        if (_vm is { IsYourTurn: true } or { IsComplete: true }) PickerSheet.IsOpen = false;
    }
}
