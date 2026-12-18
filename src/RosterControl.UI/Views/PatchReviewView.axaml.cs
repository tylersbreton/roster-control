using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

public partial class PatchReviewView : UserControl
{
    private PatchReviewViewModel? _vm;

    public PatchReviewView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.FocusRequested -= OnFocusRequested;
        _vm = DataContext as PatchReviewViewModel;
        if (_vm is not null) _vm.FocusRequested += OnFocusRequested;
    }

    /// <summary>Opened from a champion's patch pill: scrolls to its card once the cards are laid out.</summary>
    private void OnFocusRequested(object? sender, EventArgs e)
    {
        if (_vm?.Focus is not { } champion) return;
        Dispatcher.UIThread.Post(() =>
        {
            var card = this.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(b => b.Tag is string id && string.Equals(id, champion, StringComparison.OrdinalIgnoreCase));
            card?.BringIntoView();
        }, DispatcherPriority.Background);
    }
}
