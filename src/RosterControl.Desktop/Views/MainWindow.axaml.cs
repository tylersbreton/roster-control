using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RosterControl.Data;
using RosterControl.Desktop.Services;
using RosterControl.UI.Services;
using RosterControl.UI.ViewModels;
using RosterControl.UI.Views;

namespace RosterControl.Desktop.Views;

/// <summary>
/// The desktop window around the shared <see cref="MainView"/>: caption buttons and title bar dragging, full screen,
/// remembered placement, the quick look window and its global shortcut.
/// </summary>
public partial class MainWindow : Window, IMainViewHost
{
    private const string PlacementKey = "ui.window";
    private const double CaptionFallbackWidth = 196; // four 46 px caption buttons + a little breathing room
    private const double MacTrafficLightsWidth = 68; // close, minimise, zoom from the left edge, plus a gap
    private static readonly string[] CaptionButtonNames = ["PART_FullScreenButton", "PART_MinimizeButton", "PART_MaximizeButton", "PART_CloseButton"];

    private readonly PreferencesStore? _preferences;
    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private bool _captionLogged;

    public MainWindow()
    {
        InitializeComponent();
#if BETA
        Title += " Beta";
#endif
        View.CaptionReserve = CaptionFallbackWidth; // measured once the caption buttons are laid out
        View.ExitFullScreenRequested += (_, _) => SetFullScreen(false);
        LayoutUpdated += (_, _) => UpdateCaptionArea();
    }

    /// <summary>The shared app inside this window.</summary>
    public MainView AppView => View;

    public MainWindow(PreferencesStore preferences) : this()
    {
        _preferences = preferences;
        RestorePlacement();
        // Remember the last normal (not maximised / full screen) bounds, so closing while maximised keeps them.
        PositionChanged += (_, _) => TrackNormalBounds();
        SizeChanged += (_, _) => TrackNormalBounds();
        View.TitleBarPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is Button) return;
            if (WindowState == WindowState.FullScreen) return;
            if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else BeginMoveDrag(e);
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // Let go of the previous view model, so a replaced or closed window stops following it.
        if (_quickLookVm is { } old)
        {
            old.QuickLookRequested -= OnQuickLookRequested;
            old.PropertyChanged -= OnViewModelPropertyChanged;
        }
        _quickLookVm = DataContext as MainWindowViewModel;
        if (_quickLookVm is not { } vm) return;
        vm.QuickLookRequested += OnQuickLookRequested;
        vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.UiScale)) UpdateCaptionArea();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            // Full screen can also be entered from the window's own caption button: always offer a visible way out.
            View.ShowExitFullScreen = WindowState == WindowState.FullScreen;
            UpdateCaptionArea();
        }
    }

    // ── Quick look window and its global shortcut ──────────────────────────────────────────────────

    private QuickLookWindow? _quickLook;
    private IGlobalHotkey? _hotkey;

    public QuickLookWindow? QuickLookWindow => _quickLook;

    /// <summary>The view model whose quick-look requests this window handles (unsubscribed when it closes).</summary>
    private MainWindowViewModel? _quickLookVm;

    private void OnQuickLookRequested(object? sender, MainWindowViewModel.QuickLookRequest request)
    {
        if (_quickLookVm is { } vm) ShowQuickLook(vm, request);
    }

    private void ShowQuickLook(MainWindowViewModel vm, MainWindowViewModel.QuickLookRequest request)
    {
        _quickLook ??= new QuickLookWindow(_preferences ?? vm.Preferences) { DataContext = vm.QuickLook };
        if (request.Toggle && _quickLook.IsVisible && _quickLook.IsActive)
        {
            _quickLook.Hide();
            return;
        }
        if (!_quickLook.IsVisible) _quickLook.Show();
        if (_quickLook.WindowState == WindowState.Minimized) _quickLook.WindowState = WindowState.Normal;
        _quickLook.Activate();
        if (request.FocusSearch) _quickLook.FocusSearch();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is not MainWindowViewModel vm) return;
        if (OperatingSystem.IsMacOS())
        {
            MacMenu.Attach(this, vm);
            _hotkey = new MacGlobalHotkey(vm.ToggleQuickLook);
        }
        else if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { HandleDescriptor: "HWND" })
        {
            _hotkey = new GlobalHotkey(this, vm.ToggleQuickLook);
        }
        else
        {
            return;
        }
        var hotkey = _hotkey;
        vm.AttachHotkey(text =>
        {
            if (text is null)
            {
                hotkey.Unregister();
                return true;
            }
            return HotkeyText.TryParse(text, out var gesture) && hotkey.Register(gesture);
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _hotkey?.Dispose();
        if (_quickLookVm is not null)
        {
            _quickLookVm.QuickLookRequested -= OnQuickLookRequested;
            _quickLookVm.PropertyChanged -= OnViewModelPropertyChanged;
        }
        _quickLookVm = null;
        _quickLook?.CloseForGood();
        base.OnClosed(e);
    }

    // ── Full screen ────────────────────────────────────────────────────────────────────────────────

    private void SetFullScreen(bool on)
    {
        if (on == (WindowState == WindowState.FullScreen)) return;
        if (on)
        {
            _stateBeforeFullScreen = WindowState;
            WindowState = WindowState.FullScreen;
        }
        else
        {
            WindowState = _stateBeforeFullScreen == WindowState.FullScreen ? WindowState.Normal : _stateBeforeFullScreen;
        }
    }

    /// <summary>
    /// Keeps the title bar's right edge clear of the caption buttons. Avalonia draws them itself (full screen, minimise,
    /// maximise, close), so measure where they start instead of assuming a fixed width.
    /// </summary>
    private void UpdateCaptionArea()
    {
        if (OperatingSystem.IsMacOS())
        {
            // A Mac's close, minimise and zoom buttons are on the left (native, not Avalonia's); none on the right.
            var scale = DataContext is MainWindowViewModel { UiScale: > 0 } zoomed ? zoomed.UiScale : 1;
            View.CaptionReserve = 12;
            View.LeadingReserve = WindowState == WindowState.FullScreen ? 0 : MacTrafficLightsWidth / scale;
            return;
        }
        double reserved;
        if (WindowState == WindowState.FullScreen)
        {
            reserved = 12; // caption buttons are hidden in full screen (they appear in a popover at the top edge)
        }
        else
        {
            Visual root = this;
            while (root.GetVisualParent() is { } parent) root = parent;
            var left = double.MaxValue;
            foreach (var button in root.GetVisualDescendants().OfType<Control>())
            {
                if (button.Name is not { } name || !CaptionButtonNames.Contains(name) || !button.IsEffectivelyVisible || button.Bounds.Width <= 0) continue;
                if (button.TranslatePoint(new Point(0, 0), this) is { } p) left = Math.Min(left, p.X);
            }
            reserved = left == double.MaxValue ? CaptionFallbackWidth : Math.Max(0, Bounds.Width - left) + 10;
            // The title bar sits inside the UI zoom; convert window pixels to title bar units.
            if (DataContext is MainWindowViewModel { UiScale: > 0 } scaled) reserved /= scaled.UiScale;
            if (!_captionLogged && left != double.MaxValue)
            {
                _captionLogged = true;
                Serilog.Log.Information("Caption buttons start at {Left:0} (window {Width:0}); reserving {Reserved:0}px", left, Bounds.Width, reserved);
            }
        }
        View.CaptionReserve = reserved;
    }

    // ── Keys (called by MainView, after dialogs and the page had their turn) ─────────────────────

    public bool IsFullScreen => WindowState == WindowState.FullScreen;

    public bool HandleWindowKey(Key key, KeyModifiers modifiers)
    {
        // Full screen: F11, or ⌃⌘F on a Mac.
        if (key == Key.F11 || (OperatingSystem.IsMacOS() && key == Key.F && modifiers == (KeyModifiers.Control | KeyModifiers.Meta)))
        {
            SetFullScreen(!IsFullScreen);
            return true;
        }
        if (key == Key.Escape && IsFullScreen)
        {
            SetFullScreen(false);
            return true;
        }
        return false;
    }

    // ── Placement ──────────────────────────────────────────────────────────────────────────────────

    private sealed record Placement(int X, int Y, double Width, double Height, bool Maximized);

    private Placement? _normal;

    private void TrackNormalBounds()
    {
        if (WindowState == WindowState.Normal && IsVisible && Width > 0 && Height > 0)
            _normal = new Placement(Position.X, Position.Y, Width, Height, false);
    }

    private void RestorePlacement()
    {
        var p = _preferences?.Get<Placement?>(PlacementKey, null);
        if (p is null || p.Width < 200 || p.Height < 150) return;
        // Only restore where the title bar is reachable (a monitor may have been unplugged or rearranged).
        var titleBar = new PixelRect(p.X, p.Y, Math.Max(1, (int)p.Width), 40);
        var reachable = Screens.All.Any(s =>
        {
            var visible = s.WorkingArea.Intersect(titleBar);
            return visible.Width >= 120 && visible.Height >= 20;
        });
        if (!reachable)
        {
            // Keep the size and maximised state, centred on the main screen.
            Width = Math.Max(MinWidth, p.Width);
            Height = Math.Max(MinHeight, p.Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (p.Maximized) WindowState = WindowState.Maximized;
            return;
        }
        _normal = p with { Maximized = false };
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(p.X, p.Y);
        Width = Math.Max(MinWidth, p.Width);
        Height = Math.Max(MinHeight, p.Height);
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_preferences is not null)
        {
            // Never reopen in full screen; when maximised keep the last normal size so un-maximising restores it.
            var state = WindowState == WindowState.FullScreen ? _stateBeforeFullScreen : WindowState;
            var maximized = state == WindowState.Maximized;
            var placement = WindowState == WindowState.Normal
                ? new Placement(Position.X, Position.Y, Width, Height, false)
                : (_normal ?? _preferences.Get<Placement?>(PlacementKey, null) ?? new Placement(Position.X, Position.Y, Width, Height, false)) with { Maximized = maximized };
            _preferences.Set(PlacementKey, placement);
        }
        base.OnClosing(e);
    }
}
