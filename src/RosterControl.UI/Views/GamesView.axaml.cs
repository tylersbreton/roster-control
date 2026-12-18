using Avalonia.Controls;
using Avalonia.Threading;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class GamesView : UserControl
{
    private GamesViewModel? _vm;

    public GamesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.ShowRequested -= OnShowRequested;
            _vm = DataContext as GamesViewModel;
            if (_vm is not null) _vm.ShowRequested += OnShowRequested;
        };
    }

    private void OnDayClicked(object? sender, Controls.DayClickedEventArgs e) => _vm?.PickDay(e.Day);

    /// <summary>A key moment's line pointed at (or tapped): its mark on the gold chart lights up.</summary>
    private void OnMomentEntered(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (sender is Control { DataContext: KeyMomentViewModel moment }) moment.Point();
    }

    private void OnMomentPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e) => OnMomentEntered(sender, e);

    private void OnMomentExited(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        // A finger's tap leaves the line lit until another is tapped (touch has no hover).
        if (e.Pointer.Type == Avalonia.Input.PointerType.Mouse && sender is Control { DataContext: KeyMomentViewModel moment }) moment.Leave();
    }

    /// <summary>
    /// Within a screen of the end, the list takes its next page of games. Adding them grows the extent, which comes back
    /// here, so a tall window keeps taking pages until it's filled.
    /// </summary>
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer scroll || _vm is not { HasMore: true } vm) return;
        if (scroll.Offset.Y + scroll.Viewport.Height * 2 < scroll.Extent.Height) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (vm.HasMore && scroll.Offset.Y + scroll.Viewport.Height * 2 >= scroll.Extent.Height) vm.ShowMore();
        }, DispatcherPriority.Background);
    }

    /// <summary>A post-game notification opened a game: scroll it into view once its scoreboard is laid out.</summary>
    private void OnShowRequested(object? sender, GameRowViewModel row) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (this.FindControl<ItemsControl>("GamesList") is { } list && list.ContainerFromItem(row) is { } container) container.BringIntoView();
        }, DispatcherPriority.Background);
}
