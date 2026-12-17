using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Metadata;
using Avalonia.VisualTree;

namespace RosterControl.UI.Controls;

/// <summary>Facts about the shell that pages and sheets read; set on <see cref="Views.MainView"/> and inherited.</summary>
public static class ShellInfo
{
    /// <summary>The phone layout (bottom tab bar or capsules): side panels and details open as bottom sheets.</summary>
    public static readonly AttachedProperty<bool> IsCompactProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsCompact", typeof(ShellInfo), false, inherits: true);

    /// <summary>The screen's safe area (notch, status bar, home indicator), for overlays drawn over the whole screen.</summary>
    public static readonly AttachedProperty<Thickness> SafeAreaProperty =
        AvaloniaProperty.RegisterAttached<Control, Thickness>("SafeArea", typeof(ShellInfo), default, inherits: true);

    /// <summary>Where sheets draw: above the pages and tab bars, below dialogs, toasts and search.</summary>
    public static readonly AttachedProperty<SheetLayer?> SheetLayerProperty =
        AvaloniaProperty.RegisterAttached<Control, SheetLayer?>("SheetLayer", typeof(ShellInfo), null, inherits: true);

    /// <summary>
    /// The pages get little height (under <see cref="ShortBelow"/>; set by <see cref="PageHost"/>): phones, the Duo,
    /// tablets in landscape and short windows. Whole pages scroll (<see cref="PageScroll"/>) and filters open in a sheet,
    /// as in the phone layout, so the lists aren't left a sliver under the title and filters.
    /// </summary>
    public static readonly AttachedProperty<bool> IsShortProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsShort", typeof(ShellInfo), false, inherits: true);

    /// <summary>Page height (interface units) below which <see cref="IsShortProperty"/> is set.</summary>
    public const double ShortBelow = 800;

    /// <summary>The interface zoom (the safe area is in screen units, sheets work in interface units).</summary>
    public static readonly AttachedProperty<double> ScaleProperty =
        AvaloniaProperty.RegisterAttached<Control, double>("Scale", typeof(ShellInfo), 1.0, inherits: true);

    public static bool GetIsCompact(Control c) => c.GetValue(IsCompactProperty);
    public static bool GetIsShort(Control c) => c.GetValue(IsShortProperty);
    public static void SetIsShort(Control c, bool v) => c.SetValue(IsShortProperty, v);

    /// <summary>The small-screen page layout: the phone layout or a short screen (search and a Filters button, whole page scrolls).</summary>
    public static bool IsSmall(Control c) => GetIsCompact(c) || GetIsShort(c);

    /// <summary>Whether a property change is one of those <see cref="IsSmall"/> depends on.</summary>
    public static bool IsSmallChange(AvaloniaPropertyChangedEventArgs change) =>
        change.Property == IsCompactProperty || change.Property == IsShortProperty;
    public static void SetIsCompact(Control c, bool v) => c.SetValue(IsCompactProperty, v);
    public static Thickness GetSafeArea(Control c) => c.GetValue(SafeAreaProperty);
    public static void SetSafeArea(Control c, Thickness v) => c.SetValue(SafeAreaProperty, v);
    public static double GetScale(Control c) => c.GetValue(ScaleProperty);
    public static SheetLayer? GetSheetLayer(Control c) => c.GetValue(SheetLayerProperty);
    public static void SetSheetLayer(Control c, SheetLayer? v) => c.SetValue(SheetLayerProperty, v);
    public static void SetScale(Control c, double v) => c.SetValue(ScaleProperty, v);
}

/// <summary>
/// The shell's layer for open sheets, spanning the whole screen (under the status bar and home indicator too). A sheet's
/// content is drawn here but stays the sheet's logical child, so the page's styles and data context still apply to it.
/// </summary>
public sealed class SheetLayer : Control
{
    public void Show(Control overlay)
    {
        if (!VisualChildren.Contains(overlay)) VisualChildren.Add(overlay);
        InvalidateMeasure();
    }

    public void Hide(Control overlay) => VisualChildren.Remove(overlay);

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in VisualChildren.OfType<Layoutable>()) child.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in VisualChildren.OfType<Layoutable>()) child.Arrange(new Rect(finalSize));
        return finalSize;
    }
}

public enum SheetMode
{
    /// <summary>Wide layouts: the content sits in the page where the sheet is (a side panel).</summary>
    Inline,

    /// <summary>Phones: slides up from the bottom over everything, at half height; drag up for full height, down to close.</summary>
    Bottom,

    /// <summary>iPads and desktop, for sheets that aren't side panels: a card in the middle of the screen.</summary>
    Card,
}

/// <summary>
/// A panel that adapts to the layout, following Apple's sheets. On wide layouts it shows its content in place (a page's
/// side panel), or as a centred card when <see cref="InlineWhenWide"/> is false. On phones it opens from the bottom
/// while <see cref="IsOpen"/> is true, over the whole screen; tapping outside, the close button or dragging it down closes
/// it (sets <see cref="IsOpen"/> to false). The content keeps its place in the logical tree, so the page's styles and
/// data context still apply.
/// </summary>
public sealed class Sheet : Control
{
    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<Sheet, bool>(nameof(IsOpen), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<Sheet, string?>(nameof(Title));

    public static readonly StyledProperty<bool> InlineWhenWideProperty =
        AvaloniaProperty.Register<Sheet, bool>(nameof(InlineWhenWide), true);

    /// <summary>
    /// The page is too narrow to show this beside its content (set by the page): on tablets it opens as a card instead,
    /// like <see cref="InlineWhenWide"/> false.
    /// </summary>
    public static readonly StyledProperty<bool> CollapsedProperty = AvaloniaProperty.Register<Sheet, bool>(nameof(Collapsed));

    /// <summary>Only a sheet on phones; wider layouts don't show it at all (they have their own version, e.g. a filter bar).</summary>
    public static readonly StyledProperty<bool> PhoneOnlyProperty = AvaloniaProperty.Register<Sheet, bool>(nameof(PhoneOnly));

    /// <summary>Opens at full height (editors and long lists) instead of half height.</summary>
    public static readonly StyledProperty<bool> StartLargeProperty = AvaloniaProperty.Register<Sheet, bool>(nameof(StartLarge));

    /// <summary>Wraps the content in a scroll viewer when it's a sheet (off when the content scrolls itself).</summary>
    public static readonly StyledProperty<bool> ScrollsProperty = AvaloniaProperty.Register<Sheet, bool>(nameof(Scrolls), true);

    /// <summary>Widest a card (<see cref="SheetMode.Card"/>) gets.</summary>
    public static readonly StyledProperty<double> CardWidthProperty = AvaloniaProperty.Register<Sheet, double>(nameof(CardWidth), 560);

    public static readonly StyledProperty<Control?> ChildProperty = AvaloniaProperty.Register<Sheet, Control?>(nameof(Child));

    /// <summary>Content shown at the right of the sheet's title (e.g. a Reset button), sheets only.</summary>
    public static readonly StyledProperty<Control?> HeaderContentProperty = AvaloniaProperty.Register<Sheet, Control?>(nameof(HeaderContent));

    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public bool InlineWhenWide { get => GetValue(InlineWhenWideProperty); set => SetValue(InlineWhenWideProperty, value); }
    public bool StartLarge { get => GetValue(StartLargeProperty); set => SetValue(StartLargeProperty, value); }
    public bool Collapsed { get => GetValue(CollapsedProperty); set => SetValue(CollapsedProperty, value); }
    public bool PhoneOnly { get => GetValue(PhoneOnlyProperty); set => SetValue(PhoneOnlyProperty, value); }
    public bool Scrolls { get => GetValue(ScrollsProperty); set => SetValue(ScrollsProperty, value); }
    public double CardWidth { get => GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }
    public Control? HeaderContent { get => GetValue(HeaderContentProperty); set => SetValue(HeaderContentProperty, value); }

    [Content]
    public Control? Child { get => GetValue(ChildProperty); set => SetValue(ChildProperty, value); }

    public SheetMode Mode { get; private set; } = SheetMode.Inline;

    /// <summary>The sheet was closed by the user (outside tap, close button, drag down or Escape).</summary>
    public event EventHandler? Dismissed;

    /// <summary>Sheets open now, newest last (Escape and the back gesture close the top one).</summary>
    private static readonly List<Sheet> Open = [];

    private const double DismissDrag = 90;
    private const double ExpandDrag = 50;

    private readonly Decorator _inline = new();
    private readonly Panel _overlay;
    private readonly Border _card;
    private readonly Decorator _body = new();
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock _title = new() { Classes = { "sheettitle" }, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _headerExtra = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _grabber = new() { Classes = { "sheetgrabber" } };
    private readonly Grid _header;
    private SheetLayer? _layer;
    private bool _shown;
    private bool _large;
    private Point? _dragStart;
    private double _drag;

    public Sheet()
    {
        var close = new Button { Classes = { "ghost", "icon", "sheetclose" }, Content = new LucideIcon { Kind = "x" }, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(close, L.T("Close"));
        close.Click += (_, _) => Dismiss();

        _header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            Background = Brushes.Transparent, // the whole header is a drag handle
            Classes = { "sheetheader" },
        };
        Grid.SetColumnSpan(_grabber, 3);
        _header.Children.Add(_grabber);
        Grid.SetRow(_title, 1);
        Grid.SetRow(_headerExtra, 1);
        Grid.SetColumn(_headerExtra, 1);
        Grid.SetRow(close, 1);
        Grid.SetColumn(close, 2);
        _header.Children.Add(_title);
        _header.Children.Add(_headerExtra);
        _header.Children.Add(close);
        _header.PointerPressed += OnHeaderPressed;
        _header.PointerMoved += OnHeaderMoved;
        _header.PointerReleased += OnHeaderReleased;
        _header.PointerCaptureLost += (_, _) => EndDrag(apply: false);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(_header);
        Grid.SetRow(_body, 1);
        layout.Children.Add(_body);
        _card = new Border { Classes = { "sheetcard" }, Child = layout, ClipToBounds = true };

        var backdrop = new Border { Classes = { "sheetbackdrop" } };
        backdrop.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            Dismiss();
        };
        _overlay = new Panel { Children = { backdrop, _card } };
        _overlay.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Dismiss();
        };
        _overlay.SizeChanged += (_, _) => UpdateSize();

        LogicalChildren.Add(_inline);
        VisualChildren.Add(_inline);

        // Shown in the shell's sheet layer (visual tree) while open; always the sheet's logical child.
        LogicalChildren.Add(_overlay);
    }

    /// <summary>A sheet opened or closed (the shell hides the navigation capsules under an open sheet).</summary>
    public static event EventHandler? OpenChanged;

    /// <summary>Closes the newest open sheet (Escape, the back button); false when none is open.</summary>
    public static bool DismissTop()
    {
        if (Open.Count == 0) return false;
        var top = Open[^1];
        Open.RemoveAt(Open.Count - 1);
        top.Dismiss();
        return true;
    }

    public static bool AnyOpen => Open.Count > 0;

    public void Dismiss()
    {
        if (Mode == SheetMode.Inline) return;
        SetCurrentValue(IsOpenProperty, false); // keeps a binding (e.g. to a view model) in place
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ChildProperty)
        {
            if (change.OldValue is Control old) Detach(old);
            Place();
        }
        else if (change.Property == IsOpenProperty)
        {
            if (IsOpen) _large = StartLarge;
            Place();
        }
        else if (ShellInfo.IsSmallChange(change) || change.Property == InlineWhenWideProperty || change.Property == ScrollsProperty
                 || change.Property == CollapsedProperty || change.Property == PhoneOnlyProperty)
        {
            Place();
        }
        else if (change.Property == TitleProperty)
        {
            _title.Text = Title;
        }
        else if (change.Property == HeaderContentProperty)
        {
            _headerExtra.Content = HeaderContent;
        }
        else if (change.Property == ShellInfo.SafeAreaProperty || change.Property == ShellInfo.ScaleProperty)
        {
            UpdateSize();
        }
        else if (change.Property == ShellInfo.SheetLayerProperty)
        {
            SetShown(false);
            _layer = change.GetNewValue<SheetLayer?>();
            Place();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        _layer = ShellInfo.GetSheetLayer(this);
        // A page kept for Back is hidden, not removed: its open sheet hides with it and comes back with it.
        foreach (var ancestor in this.GetVisualAncestors().OfType<Visual>())
        {
            ancestor.PropertyChanged += OnAncestorPropertyChanged;
            _watched.Add(ancestor);
        }
        Place();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        foreach (var ancestor in _watched) ancestor.PropertyChanged -= OnAncestorPropertyChanged;
        _watched.Clear();
        SetShown(false);
        base.OnDetachedFromVisualTree(e);
    }

    private bool _attached;
    private readonly List<Visual> _watched = [];

    private void OnAncestorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty) Place();
    }

    private void SetShown(bool shown)
    {
        if (_shown == shown || _layer is null) return;
        _shown = shown;
        if (shown)
        {
            _layer.Show(_overlay);
            if (!Open.Contains(this)) Open.Add(this);
        }
        else
        {
            _layer.Hide(_overlay);
            Open.Remove(this);
        }
        OpenChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void Detach(Control child)
    {
        switch (child.Parent)
        {
            case Decorator d when d.Child == child:
                d.Child = null;
                break;
            case ScrollViewer s when s.Content == child:
                s.Content = null;
                break;
        }
    }

    /// <summary>Puts the content in place or in the sheet for the current layout, and opens or closes the sheet.</summary>
    private void Place()
    {
        var mode = _layer is null ? SheetMode.Inline
            : ShellInfo.GetIsCompact(this) ? SheetMode.Bottom
            // Short screens use the phone filters (search + Filters button): their sheet opens as a card.
            : PhoneOnly && ShellInfo.GetIsShort(this) ? SheetMode.Card
            : InlineWhenWide && !Collapsed ? SheetMode.Inline
            : SheetMode.Card;
        Mode = mode;
        var child = Child;
        if (child is not null)
        {
            if (mode == SheetMode.Inline)
            {
                if (_inline.Child != child)
                {
                    Detach(child);
                    _body.Child = null;
                    _inline.Child = child;
                }
            }
            else
            {
                Detach(child);
                _inline.Child = null;
                if (Scrolls)
                {
                    _scroll.Content = child;
                    if (_body.Child != _scroll) _body.Child = _scroll;
                }
                else
                {
                    _scroll.Content = null;
                    _body.Child = child;
                }
            }
        }
        // Content styled as a card on the page drops its own frame inside a sheet (global style ".insheet").
        child?.Classes.Set("insheet", mode != SheetMode.Inline);
        _inline.IsVisible = mode == SheetMode.Inline && !PhoneOnly;
        _card.Classes.Set("bottom", mode == SheetMode.Bottom);
        _card.Classes.Set("centred", mode == SheetMode.Card);
        _grabber.IsVisible = mode == SheetMode.Bottom;
        _title.Text = Title;

        var open = mode != SheetMode.Inline && IsOpen && _attached && IsVisible && _watched.All(a => a.IsVisible) && (!PhoneOnly || mode == SheetMode.Bottom || ShellInfo.GetIsShort(this));
        var opening = open && !_shown;
        SetShown(open);
        if (opening)
        {
            UpdateSize();
            _overlay.Focus();
        }
    }

    /// <summary>Covers the screen (in interface units, under the zoom) and sizes the card for the mode and detent.</summary>
    private void UpdateSize()
    {
        var width = _overlay.Bounds.Width;
        var height = _overlay.Bounds.Height;
        if (width <= 0 || height <= 0) return;
        var scale = Math.Max(ShellInfo.GetScale(this), 0.1);
        var safe = ShellInfo.GetSafeArea(this);
        if (Mode == SheetMode.Bottom)
        {
            var top = safe.Top / scale + 10;
            var large = height - top;
            var medium = Math.Min(large, Math.Max(380, height * 0.6));
            _card.MaxHeight = Math.Max(120, (_large ? large : medium) - Math.Min(_drag, 0));
            _card.Width = double.NaN;
            _card.MaxWidth = 720;
            _card.Padding = new Thickness(0, 0, 0, safe.Bottom / scale);
            _card.Margin = new Thickness(safe.Left / scale, 0, safe.Right / scale, 0);
        }
        else
        {
            _card.MaxHeight = (height - (safe.Top + safe.Bottom) / scale) * 0.88;
            _card.Width = Math.Min(CardWidth, width - 32);
            _card.MaxWidth = double.PositiveInfinity;
            _card.Padding = default;
            _card.Margin = default;
        }
        _card.RenderTransform = _drag > 0 ? new TranslateTransform(0, _drag) : null;
    }

    // ── Dragging the header (phones): up for full height, down for half height, then closed ──────────────

    private void OnHeaderPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Mode != SheetMode.Bottom || e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        _dragStart = e.GetPosition(_overlay);
        _drag = 0;
        e.Pointer.Capture(_header);
        e.Handled = true;
    }

    private void OnHeaderMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } start) return;
        _drag = e.GetPosition(_overlay).Y - start.Y;
        UpdateSize();
    }

    private void OnHeaderReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragStart is null) return;
        e.Pointer.Capture(null);
        EndDrag(apply: true);
    }

    private void EndDrag(bool apply)
    {
        if (_dragStart is null) return;
        var drag = _drag;
        _dragStart = null;
        _drag = 0;
        if (apply)
        {
            if (drag > DismissDrag)
            {
                if (_large && !StartLarge) _large = false;
                else
                {
                    UpdateSize();
                    Dismiss();
                    return;
                }
            }
            else if (drag < -ExpandDrag)
            {
                _large = true;
            }
        }
        UpdateSize();
    }
}
