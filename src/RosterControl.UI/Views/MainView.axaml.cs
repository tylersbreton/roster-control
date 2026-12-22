using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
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
    private IInsetsManager? _insets;
    private MainWindowViewModel? _vm;

    public MainView()
    {
        InitializeComponent();
        Classes.Set("touch", DeviceInfo.IsTouch);
        Classes.Set("android", DeviceInfo.IsAndroid);
        Controls.ShellInfo.SetSheetLayer(this, SheetLayer);
        Controls.Sheet.OpenChanged += (_, _) => Classes.Set("sheetopen", Controls.Sheet.AnyOpen);
        // The safe area is handled here (ApplySafeArea): backgrounds reach the screen edges, content stays inside it.
        TopLevel.SetAutoSafeAreaPadding(this, false);
        ExitFullScreenButton.Click += (_, _) => ExitFullScreenRequested?.Invoke(this, EventArgs.Empty);
        TitleBar.PointerPressed += (_, e) => TitleBarPressed?.Invoke(this, e);
        // Remembered for popovers that point at what was tapped (the share sheet on iPad).
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (_topLevel is not null) DeviceInfo.LastPressPosition = e.GetPosition(_topLevel);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Touch: a long press's context menu opens as an action sheet (as iOS shows one), not a desktop popup menu.
        AddHandler(ContextRequestedEvent, OnContextRequestedForSheet, RoutingStrategies.Tunnel, handledEventsToo: true);
        // Once the sheet has it, the request is done: nothing else may open the popup instead (a cancelled opening leaves
        // the request unhandled, and the drag code would then open the menu directly).
        AddHandler(ContextRequestedEvent, (_, e) =>
        {
            if (DeviceInfo.IsTouch && ActionSheetHost.IsVisible) e.Handled = true;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    // ── Context menus as action sheets on touch ─────────────────────────────────────────────────────

    private readonly HashSet<ContextMenu> _sheetMenus = [];

    /// <summary>The control whose menu was asked for last (the sheet's header comes from it).</summary>
    private (ContextMenu Menu, Control Owner)? _sheetOwner;

    /// <summary>
    /// Before a context menu opens (the request tunnels down to the control that has it), watch its Opening: the page's
    /// own Opening handlers fill in its items first, then <see cref="OnMenuOpeningForSheet"/> shows them as a sheet and
    /// cancels the popup.
    /// </summary>
    private void OnContextRequestedForSheet(object? sender, ContextRequestedEventArgs e)
    {
        if (!DeviceInfo.IsTouch) return;
        for (var v = e.Source as Avalonia.Visual; v is not null; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
        {
            if (v is not Control { ContextMenu: { } menu } owner) continue;
            if (_sheetMenus.Add(menu))
            {
                menu.Opening += OnMenuOpeningForSheet;
                // A menu gets what it's for (its data context) only as its popup opens, which a sheet never does; the
                // page's Opening handlers and the items' bindings need it before. (Pages in a sheet aren't on the
                // request's route, so they can't note it themselves.)
                menu.Bind(DataContextProperty, owner.GetObservable(DataContextProperty));
            }
            _sheetOwner = (menu, owner);
            return;
        }
    }

    private void OnMenuOpeningForSheet(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!DeviceInfo.IsTouch || sender is not ContextMenu menu) return;
        e.Cancel = true;
        if (ActionSheetHost.IsVisible && ReferenceEquals(ActionSheetHost.Menu, menu)) return; // asked twice for one press
        var owner = _sheetOwner is { } o && ReferenceEquals(o.Menu, menu) ? o.Owner : menu.Parent as Control;
        ActionSheetHost.Show(Controls.ActionSheet.FromMenu(menu, owner), menu);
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

    /// <summary>
    /// Width kept clear at the title bar's left edge: a Mac window's close, minimise and zoom buttons sit there (0
    /// elsewhere).
    /// </summary>
    public double LeadingReserve
    {
        get => TitleGrid.Margin.Left - 10;
        set
        {
            if (Math.Abs(TitleGrid.Margin.Left - 10 - value) > 0.5) TitleGrid.Margin = new Thickness(10 + value, 0, 0, 0);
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
        // Android's system back (button or gesture): what Escape would close, else the previous page, else leave the app.
        _topLevel.BackRequested += OnBackRequested;
        // Phones and tablets: draw under the status bar and home indicator, and keep content inside the safe area.
        _insets = _topLevel.InsetsManager;
        if (_insets is not null)
        {
            _insets.DisplayEdgeToEdgePreference = true;
            _insets.SafeAreaChanged += OnSafeAreaChanged;
        }
        ApplySafeArea();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_topLevel is not null)
        {
            _topLevel.RemoveHandler(KeyDownEvent, OnShortcutKeyDown);
            _topLevel.RemoveHandler(KeyDownEvent, OnKeyDownBubble);
            _topLevel.BackRequested -= OnBackRequested;
        }
        if (_insets is not null) _insets.SafeAreaChanged -= OnSafeAreaChanged;
        _insets = null;
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private Func<Avalonia.Controls.Control, Task<Avalonia.Media.Imaging.RenderTargetBitmap>>? _renderImage;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // Let go of the previous view model, so a replaced or closed view stops following it.
        if (_vm is { } old)
        {
            old.PropertyChanged -= OnViewModelPropertyChanged;
            old.PagesReset -= OnPagesReset;
            old.Palette.PropertyChanged -= OnPalettePropertyChanged;
            if (old.RenderImage == _renderImage) old.RenderImage = null;
        }
        _vm = DataContext as MainWindowViewModel;
        if (_vm is not { } vm) return;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        UpdateLayoutMode();
        vm.AttachTopLevel(() => TopLevel.GetTopLevel(this));
        vm.PagesReset += OnPagesReset;
        vm.Palette.PropertyChanged += OnPalettePropertyChanged;
        _renderImage ??= control => Controls.RosterImage.RenderAsync(control, ExportHost, TimeSpan.FromSeconds(8));
        vm.RenderImage = _renderImage;
        Pages.KeepAlways = vm.IsSectionPage;
    }

    private void OnPagesReset(object? sender, EventArgs e) => Pages.Clear();

    private void OnPalettePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CommandPaletteViewModel.IsOpen) && _vm?.Palette.IsOpen == true)
            Dispatcher.UIThread.Post(() => PaletteBox.Focus(), DispatcherPriority.Input);
    }

    // ── Layout and safe area ───────────────────────────────────────────────────────────────────────

    /// <summary>The screen's safe area (notch, status bar, home indicator); none on desktop.</summary>
    public Thickness SafeArea { get; private set; }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) => ApplySafeArea();

    /// <summary>
    /// A device's safe area where there's none to read (the App Store screenshots, drawn headless at an iPhone's size):
    /// used instead of the window's.
    /// </summary>
    public Thickness? SafeAreaOverride
    {
        get;
        set
        {
            field = value;
            ApplySafeArea();
        }
    }

    private void ApplySafeArea()
    {
        SafeArea = SafeAreaOverride ?? _insets?.SafeAreaPadding ?? default;
        UpdateLayoutMode();
    }

    /// <summary>Width of the capsules down the right side: 46 pt targets plus padding.</summary>
    private const double RightCapsuleWidth = 56;

    /// <summary>Height of the capsules along the bottom: 50 pt targets with labels, plus padding.</summary>
    private const double BottomCapsuleHeight = 62;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateLayoutMode();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.UiScale) or nameof(MainWindowViewModel.PortraitSidebar)) UpdateLayoutMode();
        // The picture is rendered in the view showing the preview (another view on the same model may have closed).
        if (e.PropertyName is nameof(MainWindowViewModel.GameCard) && _vm is { GameCard: not null } vm && _renderImage is not null && TopLevel.GetTopLevel(this) is not null)
            vm.RenderImage = _renderImage;
    }

    /// <summary>Phone, tablet or desktop layout from the width the app has (after the safe area and zoom).</summary>
    private void UpdateLayoutMode()
    {
        var safe = SafeArea;
        Scaled.Margin = safe;
        SyncSheetLayer();
        BottomInsetFill.Height = safe.Bottom;
        Controls.ShellInfo.SetSafeArea(this, safe);
        ActionSheetHost.SetSafeArea(safe);
        // Android: Material's top app bar is taller than the desktop's title bar (tests can switch platforms between views).
        Classes.Set("android", DeviceInfo.IsAndroid);
        var titleHeight = DeviceInfo.IsAndroid ? 56 : 44;
        if (ShellGrid.RowDefinitions[0].Height.Value != titleHeight) ShellGrid.RowDefinitions[0].Height = new GridLength(titleHeight);
        if (_vm is null || Bounds.Width <= 0) return;
        Controls.ShellInfo.SetScale(this, _vm.UiScale);
        var scale = Math.Max(_vm.UiScale, 0.1);
        var width = (Bounds.Width - safe.Left - safe.Right) / scale;
        var height = (Bounds.Height - safe.Top - safe.Bottom) / scale;
        _vm.IsPortraitTablet = DeviceInfo.IsTouch && !DeviceInfo.IsPhone && !DeviceInfo.IsAndroid && width >= MainWindowViewModel.CompactBelow && height > width;
        var compactHeight = DeviceInfo.IsCompactHeight?.Invoke() ?? Bounds.Height < MainWindowViewModel.CompactHeightBelow;
        _vm.Layout = MainWindowViewModel.LayoutFor(width, DeviceInfo.IsTouch, height, _vm.PortraitSidebar, DeviceInfo.IsPhone, compactHeight,
            DeviceInfo.IsAndroid);
        Controls.ShellInfo.SetIsCompact(this, _vm.Layout == ShellLayout.Compact);
        Classes.Set("toptabs", _vm.Layout == ShellLayout.Tabs);
        Classes.Set("floating", _vm.Layout == ShellLayout.Floating);

        var capsules = MainWindowViewModel.CapsulesFor(Bounds.Width, Bounds.Height, _vm.Layout, DeviceInfo.IsTouch, DeviceInfo.IsAndroid);
        _vm.Capsules = capsules;
        _vm.SyncSelectionInNavigation(); // touch can be set after the view model is made (tests)
        CapsuleSelectionTools.Mode = capsules == NavCapsules.Right ? SelectionToolbarMode.Right : SelectionToolbarMode.Bottom;
        Classes.Set("rightcapsules", capsules == NavCapsules.Right);
        Classes.Set("bottomcapsules", capsules == NavCapsules.Bottom);
        if (capsules == NavCapsules.Right)
        {
            // Centred in the right-hand column iOS keeps for its controls, and as far from the bottom edge as from the
            // right one, so the tabs follow the screen's rounded corner (clear of the home indicator).
            var inset = Math.Max(8, (safe.Right - RightCapsuleWidth) / 2);
            CapsuleNav.Margin = new Thickness(0, 0, inset, Math.Max(inset, safe.Bottom - 8));
            var column = RightCapsuleWidth + 2 * inset;
            if (safe.Right < column) Scaled.Margin = new Thickness(safe.Left, safe.Top, column, safe.Bottom);
        }
        else if (capsules == NavCapsules.Bottom)
        {
            // Floating just above the home indicator, as iOS's tab bar does; the pages end above the capsules.
            var bottom = Math.Max(8, safe.Bottom - 8);
            CapsuleNav.Margin = new Thickness(0, 0, 0, bottom);
            var row = BottomCapsuleHeight + bottom + 8;
            if (safe.Bottom < row) Scaled.Margin = new Thickness(safe.Left, safe.Top, safe.Right, row);
        }
        SyncSheetLayer();
    }

    /// <summary>Sheets cover the whole screen (under the status bar, home indicator and capsules), inside the zoom.</summary>
    private void SyncSheetLayer()
    {
        var m = Scaled.Margin;
        var zoom = Math.Max(_vm?.UiScale ?? 1, 0.1);
        SheetLayer.Margin = new Thickness(-m.Left / zoom, -m.Top / zoom, -m.Right / zoom, -m.Bottom / zoom);
    }

    private void OnMoreBackdropPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is not null) _vm.IsMoreOpen = false;
    }

    private void OnNotificationsBackdropPressed(object? sender, PointerPressedEventArgs e) => _vm?.CloseNotificationsCommand.Execute(null);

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

    /// <summary>
    /// Closes what's on top, as Escape does: an action sheet, a sheet, a dialog, the More sheet, notifications, then the page's own
    /// (e.g. the roster selection). False when nothing was open.
    /// </summary>
    private bool DismissTop(KeyModifiers modifiers, bool includePage)
    {
        var vm = DataContext as MainWindowViewModel;
        if (ActionSheetHost.Model is { } sheet) sheet.Close();
        else if (Controls.Sheet.DismissTop()) { }
        else if (vm?.Dialog is { } dialog) dialog.CancelCommand.Execute(null);
        else if (vm is { IsMoreOpen: true }) vm.IsMoreOpen = false;
        else if (vm is { IsNotificationsOpen: true }) vm.CloseNotificationsCommand.Execute(null);
        else if (vm?.TipJar is { } tipJar) tipJar.Close();
        else if (vm?.Feedback is { } feedback) feedback.Close();
        else if (vm?.PublishBuild is { } publish) publish.CloseCommand.Execute(null);
        else if (vm?.ShareCode is { } shareCode) shareCode.Close();
        else if (vm?.WhatsNew is { } whatsNew) whatsNew.CloseCommand.Execute(null);
        else if (!(includePage && vm?.CurrentPage is IKeyboardPage page && page.HandleKey(Key.Escape, modifiers, IsTyping))) return false;
        return true;
    }

    /// <summary>
    /// Android's system back: the search palette, then whatever Escape would close, then the previous page. Left unhandled
    /// on the first page, so Android leaves the app (its predictive back animation shows going home).
    /// </summary>
    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (e.Handled || DataContext is not MainWindowViewModel vm) return;
        if (vm.Palette.IsOpen) vm.Palette.Close();
        else if (DismissTop(KeyModifiers.None, includePage: true)) { }
        else if (vm.CanGoBack) vm.GoBackCommand.Execute(null);
        else return;
        e.Handled = true;
    }

    /// <summary>Keys nothing else handled: Escape closes dialogs or reaches the page, then the window's keys, then back.</summary>
    private void OnKeyDownBubble(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        var vm = DataContext as MainWindowViewModel;
        var fullScreen = Host?.IsFullScreen == true;
        if (e.Key == Key.Escape && DismissTop(e.KeyModifiers, includePage: !fullScreen))
        {
            e.Handled = true;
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
