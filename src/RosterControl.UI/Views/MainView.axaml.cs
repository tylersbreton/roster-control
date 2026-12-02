using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Views;

/// <summary>
/// The whole app: title bar, navigation, pages, toasts, dialogs and the search palette. Hosted by a desktop window, or
/// shown directly by platforms without windows. Keyboard handling is attached to the top level so shortcuts work
/// wherever focus is (including nowhere).
/// </summary>
public partial class MainView : UserControl
{
    private TopLevel? _topLevel;

    public MainView()
    {
        InitializeComponent();
        ExitFullScreenButton.Click += (_, _) => ExitFullScreenRequested?.Invoke(this, EventArgs.Empty);
        TitleBar.PointerPressed += (_, e) => TitleBarPressed?.Invoke(this, e);
    }

    /// <summary>The "Exit full screen" button in the title bar was clicked.</summary>
    public event EventHandler? ExitFullScreenRequested;

    /// <summary>The title bar was pressed (a desktop window starts a move or maximises on double click).</summary>
    public event EventHandler<PointerPressedEventArgs>? TitleBarPressed;

    /// <summary>Width kept clear at the title bar's right edge for a window's caption buttons (0 when there are none).</summary>
    public double CaptionReserve
    {
        get => TitleGrid.ColumnDefinitions[5].Width.Value;
        set
        {
            var column = TitleGrid.ColumnDefinitions[5];
            if (Math.Abs(column.Width.Value - value) > 0.5) column.Width = new GridLength(value);
        }
    }

    public bool ShowExitFullScreen
    {
        get => ExitFullScreenButton.IsVisible;
        set => ExitFullScreenButton.IsVisible = value;
    }

    private IMainViewHost? Host => _topLevel as IMainViewHost;

    private bool IsTyping => _topLevel?.FocusManager?.GetFocusedElement() is TextBox;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is null) return;
        // Tunnel: global shortcuts are seen before text boxes or lists consume the keys.
        _topLevel.AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
        _topLevel.AddHandler(KeyDownEvent, OnKeyDownBubble, RoutingStrategies.Bubble);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null)
        {
            _topLevel.RemoveHandler(KeyDownEvent, OnShortcutKeyDown);
            _topLevel.RemoveHandler(KeyDownEvent, OnKeyDownBubble);
        }
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MainWindowViewModel vm) return;
        vm.AttachTopLevel(() => TopLevel.GetTopLevel(this));
        vm.PagesReset += (_, _) => Pages.Clear();
        vm.Palette.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CommandPaletteViewModel.IsOpen) && vm.Palette.IsOpen)
                Dispatcher.UIThread.Post(() => PaletteBox.Focus(), DispatcherPriority.Input);
        };
    }

    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.IsRecordingHotkey)
        {
            vm.RecordHotkeyKey(e.Key, e.KeyModifiers); // Settings → quick look shortcut: the next key combination
            e.Handled = true;
            return;
        }
        if (vm.Palette.IsOpen)
        {
            OnPaletteKeyDown(e);
            return;
        }
        if (e.Key is Key.F11 or Key.Escape) return; // handled in OnKeyDownBubble (full screen, dialogs)
        if (vm.HandleShortcut(e.Key, e.KeyModifiers, IsTyping)) e.Handled = true;
    }

    private void OnPaletteKeyDown(KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        switch (e.Key)
        {
            case Key.Down:
                vm.Palette.MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                vm.Palette.MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                vm.Palette.ExecuteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                vm.Palette.Close();
                e.Handled = true;
                break;
        }
    }

    private void OnPaletteBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm) vm.Palette.Close();
    }

    /// <summary>Keys nothing else handled: Escape closes dialogs or reaches the page, then the window's keys, then back.</summary>
    private void OnKeyDownBubble(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        var vm = DataContext as MainWindowViewModel;
        var fullScreen = Host?.IsFullScreen == true;
        if (vm?.Dialog is { } dialog && e.Key == Key.Escape)
        {
            dialog.CancelCommand.Execute(null);
            e.Handled = true;
        }
        else if (vm?.WhatsNew is { } whatsNew && e.Key == Key.Escape)
        {
            whatsNew.CloseCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && !fullScreen && vm?.CurrentPage is IKeyboardPage page && page.HandleKey(Key.Escape, e.KeyModifiers, IsTyping))
        {
            e.Handled = true; // e.g. clears the roster selection
        }
        else if (Host?.HandleWindowKey(e.Key, e.KeyModifiers) == true)
        {
            e.Handled = true; // F11, or Escape leaving full screen
        }
        else if (vm is not null && ((e.Key == Key.Back && e.KeyModifiers == KeyModifiers.Alt) || e.Key == Key.BrowserBack))
        {
            vm.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed && DataContext is MainWindowViewModel vm)
            vm.GoBackCommand.Execute(null);
    }
}
