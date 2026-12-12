using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using RosterControl.UI.Controls;
using RosterControl.UI.Services;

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
        Classes.Set("android", DeviceInfo.IsAndroid);
        if (Model is { } old) old.Closed -= OnClosed;
        model.Closed += OnClosed;
        Menu = menu;
        SetSafeArea(_safe); // tests switch platforms between sheets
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

    /// <summary>
    /// Room for the home indicator and the screen's rounded corners, and a gap above (the card scrolls when long). On
    /// Android the sheet meets the bottom edge and keeps its rows above the navigation bar instead.
    /// </summary>
    public void SetSafeArea(Thickness safe)
    {
        _safe = safe;
        if (DeviceInfo.IsAndroid)
        {
            Card.Margin = new Thickness(safe.Left, safe.Top + 56, safe.Right, 0);
            Card.Padding = new Thickness(0, 0, 0, safe.Bottom + 8);
        }
        else
        {
            Card.Margin = new Thickness(Math.Max(8, safe.Left), safe.Top + 48, Math.Max(8, safe.Right), Math.Max(8, safe.Bottom - 4));
            Card.Padding = new Thickness(0, 0, 0, 14);
        }
    }

    private Thickness _safe;

    private void OnClosed(object? sender, EventArgs e) => Hide();

    private void OnBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        Model?.Close();
        e.Handled = true;
    }
}
