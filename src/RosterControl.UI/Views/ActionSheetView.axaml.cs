using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using RosterControl.UI.Controls;

namespace RosterControl.UI.Views;

/// <summary>Shows an <see cref="ActionSheetModel"/> over the app (see the XAML); hidden when there's none.</summary>
public partial class ActionSheetView : UserControl
{
    public ActionSheetView()
    {
        InitializeComponent();
        IsVisible = false;
        DataContext = null; // not the shell's view model, until a sheet is shown
    }

    /// <summary>The sheet shown now, or null.</summary>
    public ActionSheetModel? Model => DataContext as ActionSheetModel;

    /// <summary>The menu the sheet shows (a second open request for it while it's up is ignored).</summary>
    public ContextMenu? Menu { get; private set; }

    public void Show(ActionSheetModel model, ContextMenu? menu)
    {
        if (Model is { } old) old.Closed -= OnClosed;
        model.Closed += OnClosed;
        Menu = menu;
        DataContext = model;
        IsVisible = true;
    }

    public void Hide()
    {
        if (Model is { } old) old.Closed -= OnClosed;
        Menu = null;
        IsVisible = false;
        DataContext = null;
    }

    /// <summary>Room for the home indicator and the screen's rounded corners, and a gap above (the card scrolls when long).</summary>
    public void SetSafeArea(Thickness safe) =>
        Card.Margin = new Thickness(Math.Max(8, safe.Left), safe.Top + 48, Math.Max(8, safe.Right), Math.Max(8, safe.Bottom - 4));

    private void OnClosed(object? sender, EventArgs e) => Hide();

    private void OnBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        Model?.Close();
        e.Handled = true;
    }
}
