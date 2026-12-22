using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace RosterControl.UI.Controls;

/// <summary>Something that can be dragged (a champion, an item…).</summary>
public interface IDragPayload
{
    string? ImageUrl { get; }
    string Label { get; }
}

/// <summary>A drop zone (a roster group, an item block, the champion pool…).</summary>
public interface IDropTarget
{
    bool CanAccept(IDragPayload payload);
    /// <summary>Short description shown on the drag ghost, e.g. "Add to Top" or "Remove from roster".</summary>
    string? Describe(IDragPayload payload, bool copy);
    /// <param name="relativeTo">Item the pointer is over (the value of <see cref="Dnd.ItemProperty"/>), or null to append.</param>
    /// <param name="after">True to insert after <paramref name="relativeTo"/>, false for before.</param>
    /// <param name="copy">Ctrl was held.</param>
    void Drop(IDragPayload payload, object? relativeTo, bool after, bool copy);
}

/// <summary>
/// In-window drag and drop with a live ghost (portrait + action hint), drop-zone highlighting, insertion indicators,
/// edge auto-scrolling and Esc to cancel. Configured entirely with attached properties:
/// <list type="bullet">
/// <item><c>Dnd.Payload</c> on a draggable element (click without dragging runs <c>Dnd.ClickCommand</c>)</item>
/// <item><c>Dnd.Target</c> on a drop zone, with <c>Dnd.Orientation</c> for the insertion axis</item>
/// <item><c>Dnd.Item</c> on items inside a zone (for insert-before/after)</item>
/// <item><c>Dnd.IsLayer</c> on a top-level, non-hit-testable Canvas that hosts the ghost</item>
/// </list>
/// Touch (as on iOS): press and hold lifts an element; moving then drags it, letting go opens its context menu. A swipe
/// scrolls instead; a tap runs the click command, or opens the context menu when <c>Dnd.TapOpensMenu</c> is set.
/// </summary>
public static class Dnd
{
    public static readonly AttachedProperty<IDragPayload?> PayloadProperty = AvaloniaProperty.RegisterAttached<Control, IDragPayload?>("Payload", typeof(Dnd));
    public static readonly AttachedProperty<IDropTarget?> TargetProperty = AvaloniaProperty.RegisterAttached<Control, IDropTarget?>("Target", typeof(Dnd));
    public static readonly AttachedProperty<object?> ItemProperty = AvaloniaProperty.RegisterAttached<Control, object?>("Item", typeof(Dnd));
    public static readonly AttachedProperty<Orientation> OrientationProperty = AvaloniaProperty.RegisterAttached<Control, Orientation>("Orientation", typeof(Dnd), Orientation.Vertical);
    public static readonly AttachedProperty<ICommand?> ClickCommandProperty = AvaloniaProperty.RegisterAttached<Control, ICommand?>("ClickCommand", typeof(Dnd));
    public static readonly AttachedProperty<bool> IsLayerProperty = AvaloniaProperty.RegisterAttached<Canvas, bool>("IsLayer", typeof(Dnd));
    public static readonly AttachedProperty<bool> TapOpensMenuProperty = AvaloniaProperty.RegisterAttached<Control, bool>("TapOpensMenu", typeof(Dnd));

    public static IDragPayload? GetPayload(Control c) => c.GetValue(PayloadProperty);
    public static void SetPayload(Control c, IDragPayload? v) => c.SetValue(PayloadProperty, v);
    public static IDropTarget? GetTarget(Control c) => c.GetValue(TargetProperty);
    public static void SetTarget(Control c, IDropTarget? v) => c.SetValue(TargetProperty, v);
    public static object? GetItem(Control c) => c.GetValue(ItemProperty);
    public static void SetItem(Control c, object? v) => c.SetValue(ItemProperty, v);
    public static Orientation GetOrientation(Control c) => c.GetValue(OrientationProperty);
    public static void SetOrientation(Control c, Orientation v) => c.SetValue(OrientationProperty, v);
    public static ICommand? GetClickCommand(Control c) => c.GetValue(ClickCommandProperty);
    public static void SetClickCommand(Control c, ICommand? v) => c.SetValue(ClickCommandProperty, v);
    public static bool GetIsLayer(Canvas c) => c.GetValue(IsLayerProperty);
    public static void SetIsLayer(Canvas c, bool v) => c.SetValue(IsLayerProperty, v);
    public static bool GetTapOpensMenu(Control c) => c.GetValue(TapOpensMenuProperty);
    public static void SetTapOpensMenu(Control c, bool v) => c.SetValue(TapOpensMenuProperty, v);

    private const double DragThreshold = 6;

    /// <summary>Touch: how long a finger rests before it picks the element up (moving sooner scrolls instead).</summary>
    internal static readonly TimeSpan DefaultHoldToDrag = TimeSpan.FromMilliseconds(320);

    /// <summary>The hold delay a press starts with. The UI tests change it: on a busy machine a stall inside a tap's press
    /// (a garbage collection) outlasted 320 ms and turned the tap into a long press.</summary>
    internal static TimeSpan HoldToDrag { get; set; } = DefaultHoldToDrag;

    /// <summary>Touch: a finger rests this far from the start before it counts as a swipe.</summary>
    private const double TouchSlop = 10;
    private static readonly List<WeakReference<Control>> Targets = [];
    private static readonly ConditionalWeakTable<TopLevel, Canvas> Layers = new();
    private static Session? _session;

    public static bool IsDragging => _session?.Active == true;

    /// <summary>Keys held during the click that ran the current <c>ClickCommand</c> (Ctrl/Shift-click to select).</summary>
    public static KeyModifiers LastClickModifiers { get; private set; }

    /// <summary>Touch, pen or mouse for the click that ran the current <c>ClickCommand</c> (a tap selects instead of opening).</summary>
    public static PointerType LastClickPointerType { get; private set; } = PointerType.Mouse;

    /// <summary>Recent drag events (diagnostics for tests).</summary>
    internal static readonly List<string> Diagnostics = [];

    private static void Note(string message)
    {
        lock (Diagnostics)
        {
            Diagnostics.Add(message);
            if (Diagnostics.Count > 50) Diagnostics.RemoveAt(0);
        }
    }

    static Dnd()
    {
        PayloadProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            var wasSource = e.OldValue is not null || GetClickCommand(c) is not null;
            if (!wasSource && e.NewValue is not null) Hook(c);
        });
        ClickCommandProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            var wasSource = e.OldValue is not null || GetPayload(c) is not null;
            if (!wasSource && e.NewValue is not null) Hook(c);
        });
        TargetProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            lock (Targets)
            {
                Targets.RemoveAll(w => !w.TryGetTarget(out var t) || ReferenceEquals(t, c));
                if (e.NewValue is not null) Targets.Add(new WeakReference<Control>(c));
            }
        });
        IsLayerProperty.Changed.AddClassHandler<Canvas>((canvas, e) =>
        {
            if (e.NewValue is not true) return;
            canvas.IsHitTestVisible = false;
            canvas.AttachedToVisualTree += (_, _) =>
            {
                if (TopLevel.GetTopLevel(canvas) is { } top) Layers.AddOrUpdate(top, canvas);
            };
            if (TopLevel.GetTopLevel(canvas) is { } existing) Layers.AddOrUpdate(existing, canvas);
        });
    }

    private static void Hook(Control c)
    {
        // Holding is ours (pick up to drag): no long-press context menu on draggable elements.
        c.SetValue(InputElement.IsHoldingEnabledProperty, false);
        c.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        c.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        c.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        c.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static bool IsInteractive(object? source, Control owner)
    {
        for (var v = source as Visual; v is not null && !ReferenceEquals(v, owner); v = v.GetVisualParent())
            if (v is Button or ToggleButton or TextBox or StarRating or ComboBox or Slider or NotesEditor) return true;
        return false;
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        // A pending (not yet dragging) session whose release never arrived is simply replaced.
        if (sender is not Control source || _session is { Active: true }) return;
        if (_session is not null && ReferenceEquals(_session.PressEvent, e)) return; // an inner (nested) source already took this press
        var point = e.GetCurrentPoint(source);
        var left = point.Properties.IsLeftButtonPressed || point.Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed;
        Note($"pressed on {source.GetType().Name} (source {e.Source?.GetType().Name}) left={left}");
        if (!left || IsInteractive(e.Source, source)) return;
        if (TopLevel.GetTopLevel(source) is not { } root) return;
        var session = new Session(source, GetPayload(source), e.GetPosition(root), e.Pointer, root) { PressEvent = e };
        _session = session;
        if (session.IsTouch && session.Payload is not null)
        {
            session.HoldTimer = new DispatcherTimer(HoldToDrag, DispatcherPriority.Input, (_, _) =>
            {
                session.HoldTimer?.Stop();
                if (!ReferenceEquals(_session, session) || session.Active) return;
                session.Lifted = true;
                session.Source.Classes.Add("dnd-lifted");
            });
            session.HoldTimer.Start();
        }
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        var s = _session;
        if (s is null || !ReferenceEquals(sender, s.Source)) return;
        var pos = e.GetPosition(s.Root);
        if (!s.Active) Note($"moved to {pos} (start {s.Start})");
        if (!s.Active)
        {
            if (s.IsTouch)
            {
                var moved = Math.Abs(pos.X - s.Start.X) >= TouchSlop || Math.Abs(pos.Y - s.Start.Y) >= TouchSlop;
                if (!s.Lifted)
                {
                    // A finger that moves before the hold completes is scrolling: let the scroll area have it.
                    if (moved)
                    {
                        s.HoldTimer?.Stop();
                        _session = null;
                    }
                    return;
                }
                e.PreventGestureRecognition();
                if (!moved) return;
                Start(s); // lifted, then moved: drag
            }
            else
            {
                if (s.Payload is null) return;
                if (Math.Abs(pos.X - s.Start.X) < DragThreshold && Math.Abs(pos.Y - s.Start.Y) < DragThreshold) return;
                Start(s);
            }
        }
        if (s.IsTouch) e.PreventGestureRecognition(); // dragging, not scrolling
        s.LastPosition = pos;
        s.Copy = e.KeyModifiers.HasFlag(Services.DeviceInfo.CopyDropKey);
        Update(s);
        e.Handled = true;
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        var s = _session;
        if (s is null || !ReferenceEquals(sender, s.Source)) return;
        if (s.Active)
        {
            s.Copy = e.KeyModifiers.HasFlag(Services.DeviceInfo.CopyDropKey);
            var target = s.Target;
            var payload = s.Payload!;
            var relative = s.RelativeItem;
            var after = s.After;
            var copy = s.Copy;
            End(s);
            e.Handled = true;
            if (target is not null)
            {
                try
                {
                    target.Drop(payload, relative, after, copy);
                }
                catch (Exception ex)
                {
                    Serilog.Log.Error(ex, "Drop failed");
                }
            }
        }
        else
        {
            End(s);
            if (s.IsTouch && (s.Lifted || GetTapOpensMenu(s.Source)) && s.Source.ContextMenu is { } menu)
            {
                // A context request rather than menu.Open: only a request raises the menu's Opening event, where menus
                // built on demand fill in their items (e.g. "Add to <group>"); opened directly, they'd be empty.
                var request = new ContextRequestedEventArgs(e) { RoutedEvent = Control.ContextRequestedEvent, Source = s.Source };
                s.Source.RaiseEvent(request);
                if (!request.Handled && !menu.IsOpen) menu.Open(s.Source);
                e.Handled = true;
            }
            else if ((e.InitialPressMouseButton == MouseButton.Left || s.IsTouch) && GetClickCommand(s.Source) is { } command)
            {
                var parameter = s.Source.DataContext;
                LastClickModifiers = e.KeyModifiers;
                LastClickPointerType = e.Pointer.Type;
                try
                {
                    if (command.CanExecute(parameter)) command.Execute(parameter);
                }
                finally
                {
                    LastClickModifiers = KeyModifiers.None;
                    LastClickPointerType = PointerType.Mouse;
                }
            }
        }
    }

    private static void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        var s = _session;
        if (s is null || !s.Active || !ReferenceEquals(sender, s.Source) || !ReferenceEquals(e.Source, s.Source)) return;
        Note("capture lost");
        End(s); // window lost focus, etc. — cancel
    }

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var s = _session;
        if (s is null || !s.Active) return;
        if (e.Key == Key.Escape)
        {
            End(s);
            e.Handled = true;
        }
        else if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            s.Copy = true;
            Update(s);
        }
    }

    private static void OnKeyUp(object? sender, KeyEventArgs e)
    {
        var s = _session;
        if (s is null || !s.Active) return;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            s.Copy = false;
            Update(s);
        }
    }

    private static void Start(Session s)
    {
        s.Active = true;
        s.HoldTimer?.Stop();
        s.Pointer.Capture(s.Source);
        HideCursor(s);
        Layers.TryGetValue(s.Root, out var layer);
        s.Layer = layer;
        s.Root.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        s.Root.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);

        if (layer is not null)
        {
            s.HintText = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#0AC8B9")), FontWeight = FontWeight.SemiBold };
            var label = new TextBlock { Text = s.Payload!.Label, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#F0E6D2")) };
            var image = new AssetImage { Source = s.Payload.ImageUrl, Width = 36, Height = 36, CornerRadius = new CornerRadius(6), Zoom = 1.08, Ring = new SolidColorBrush(Color.Parse("#C8AA6E")) };
            s.Ghost = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#E6152031")),
                BorderBrush = new SolidColorBrush(Color.Parse("#785A28")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(6, 6, 12, 6),
                BoxShadow = BoxShadows.Parse("0 10 28 -6 #C0000000"),
                IsHitTestVisible = false,
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 9,
                    Children =
                    {
                        image,
                        new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1, Children = { label, s.HintText } },
                    },
                },
            };
            s.Indicator = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#0AC8B9")),
                CornerRadius = new CornerRadius(2),
                IsHitTestVisible = false,
                IsVisible = false,
                BoxShadow = BoxShadows.Parse("0 0 8 0 #800AC8B9"),
            };
            layer.Children.Add(s.Indicator);
            layer.Children.Add(s.Ghost);
        }

        // Highlight every zone that accepts this payload.
        lock (Targets)
        {
            foreach (var weak in Targets.ToList())
            {
                if (!weak.TryGetTarget(out var c)) continue;
                if (!ReferenceEquals(TopLevel.GetTopLevel(c), s.Root) || !c.IsEffectivelyVisible) continue;
                if (GetTarget(c) is { } t && t.CanAccept(s.Payload!))
                {
                    c.Classes.Add("dnd-can-drop");
                    s.Highlighted.Add(c);
                }
            }
        }

        s.ScrollTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) => AutoScroll(s));
        s.ScrollTimer.Start();
    }

    private static void Update(Session s)
    {
        var pos = s.LastPosition;
        var hit = s.Root.InputHitTest(pos);
        Control? itemElement = null;
        Control? targetElement = null;
        IDropTarget? target = null;
        for (var v = hit as Visual; v is not null; v = v.GetVisualParent())
        {
            if (v is not Control c) continue;
            if (itemElement is null && c.IsSet(ItemProperty)) itemElement = c;
            if (GetTarget(c) is { } t && t.CanAccept(s.Payload!))
            {
                target = t;
                targetElement = c;
                break;
            }
        }

        if (!ReferenceEquals(targetElement, s.TargetElement))
        {
            s.TargetElement?.Classes.Remove("dnd-over");
            targetElement?.Classes.Add("dnd-over");
            s.TargetElement = targetElement;
        }
        s.Target = target;
        s.RelativeItem = null;
        s.After = false;

        var layerPos = s.Layer is not null ? s.Root.TranslatePoint(pos, s.Layer) ?? pos : pos;
        if (s.Indicator is not null) s.Indicator.IsVisible = false;
        if (target is not null && itemElement is not null && targetElement is not null && s.Layer is not null
            && itemElement.TranslatePoint(new Point(0, 0), s.Layer) is { } topLeft)
        {
            var size = itemElement.Bounds.Size;
            var horizontal = GetOrientation(targetElement) == Orientation.Horizontal;
            s.RelativeItem = GetItem(itemElement);
            s.After = horizontal ? layerPos.X > topLeft.X + size.Width / 2 : layerPos.Y > topLeft.Y + size.Height / 2;
            if (s.Indicator is not null && s.RelativeItem is not null)
            {
                if (horizontal)
                {
                    s.Indicator.Width = 3;
                    s.Indicator.Height = size.Height;
                    Canvas.SetLeft(s.Indicator, (s.After ? topLeft.X + size.Width : topLeft.X) - 2.5);
                    Canvas.SetTop(s.Indicator, topLeft.Y);
                }
                else
                {
                    s.Indicator.Width = size.Width;
                    s.Indicator.Height = 3;
                    Canvas.SetLeft(s.Indicator, topLeft.X);
                    Canvas.SetTop(s.Indicator, (s.After ? topLeft.Y + size.Height : topLeft.Y) - 2.5);
                }
                s.Indicator.IsVisible = true;
            }
        }

        if (s.Ghost is not null)
        {
            // The cursor is hidden while dragging: the champion icon itself sits under the pointer.
            // A finger would hide the ghost: on touch it floats above the finger instead.
            var anchor = s.IsTouch ? TouchGhostAnchor : GhostAnchor;
            Canvas.SetLeft(s.Ghost, layerPos.X - anchor.X);
            Canvas.SetTop(s.Ghost, layerPos.Y - anchor.Y);
            s.Ghost.Opacity = target is null ? 0.7 : 1;
        }
        if (s.HintText is not null)
        {
            var hint = target?.Describe(s.Payload!, s.Copy);
            s.HintText.Text = hint ?? L.T("Drop on a highlighted area");
            s.HintText.Foreground = target is null ? new SolidColorBrush(Color.Parse("#7D7A70")) : new SolidColorBrush(Color.Parse("#0AC8B9"));
        }
    }

    // Edge scrolling: within EdgeZone of a scroll area's edge it scrolls, faster the closer to (and further past) the edge.
    private const double EdgeZone = 48, MinStep = 4, StepPerPixel = 0.45, MaxStep = 38;

    /// <summary>Runs every 40 ms while dragging: scrolls the scroll area under (or just left by) the pointer.</summary>
    private static void AutoScroll(Session s)
    {
        if (!s.Active) return;
        var pos = s.LastPosition;
        // The pointer may be outside the window (the drag keeps the capture): look at the nearest point inside it.
        var size = s.Root.Bounds.Size;
        var probe = new Point(Math.Clamp(pos.X, 2, Math.Max(2, size.Width - 2)), Math.Clamp(pos.Y, 2, Math.Max(2, size.Height - 2)));
        var hit = s.Root.InputHitTest(probe) as Visual;
        var remembered = false;
        for (var scroller = hit?.FindAncestorOfType<ScrollViewer>(includeSelf: true); scroller is not null;
             scroller = scroller.GetVisualParent()?.FindAncestorOfType<ScrollViewer>(includeSelf: true))
        {
            var scrollable = scroller.Extent.Height > scroller.Viewport.Height || scroller.Extent.Width > scroller.Viewport.Width;
            if (!remembered && scrollable && s.Root.TranslatePoint(pos, scroller) is { } inside
                && inside.X >= 0 && inside.Y >= 0 && inside.X <= scroller.Bounds.Width && inside.Y <= scroller.Bounds.Height)
            {
                s.ScrollTarget = scroller; // the innermost scroll area the pointer is in
                remembered = true;
            }
            if (TryScroll(s, scroller, pos, requireInside: false))
            {
                s.ScrollTarget = scroller;
                return;
            }
        }
        // Dragged just past a column (e.g. over its header): keep scrolling the area it came from.
        if (s.ScrollTarget is { } last && last.IsEffectivelyVisible) TryScroll(s, last, pos, requireInside: true);
    }

    /// <param name="requireInside">Only scroll along an axis when the pointer is within the area's span on the other axis.</param>
    private static bool TryScroll(Session s, ScrollViewer scroller, Point pos, bool requireInside)
    {
        if (s.Root.TranslatePoint(pos, scroller) is not { } local) return false;
        var bounds = scroller.Bounds.Size;
        var dy = Speed(local.Y, bounds.Height);
        var dx = Speed(local.X, bounds.Width);
        if (requireInside)
        {
            if (local.X < 0 || local.X > bounds.Width) dy = 0;
            if (local.Y < 0 || local.Y > bounds.Height) dx = 0;
        }
        var maxX = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
        var maxY = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
        var canV = dy != 0 && maxY > 0 && (dy < 0 ? scroller.Offset.Y > 0 : scroller.Offset.Y < maxY);
        var canH = dx != 0 && maxX > 0 && (dx < 0 ? scroller.Offset.X > 0 : scroller.Offset.X < maxX);
        if (!canV && !canH) return false;
        scroller.Offset = new Vector(
            Math.Clamp(scroller.Offset.X + (canH ? dx : 0), 0, maxX),
            Math.Clamp(scroller.Offset.Y + (canV ? dy : 0), 0, maxY));
        Update(s);
        return true;
    }

    /// <summary>Scroll step for one axis: negative near/before the start, positive near/after the end, 0 in between.</summary>
    public static double Speed(double position, double length)
    {
        if (length <= EdgeZone * 2) return 0;
        if (position < EdgeZone) return -Math.Min(MaxStep, MinStep + (EdgeZone - position) * StepPerPixel);
        if (position > length - EdgeZone) return Math.Min(MaxStep, MinStep + (position - (length - EdgeZone)) * StepPerPixel);
        return 0;
    }

    private static void End(Session s)
    {
        Note($"end (active={s.Active})");
        _session = null;
        s.HoldTimer?.Stop();
        s.Source.Classes.Remove("dnd-lifted");
        if (!s.Active) return;
        s.Active = false;
        s.ScrollTimer?.Stop();
        s.Root.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
        s.Root.RemoveHandler(InputElement.KeyUpEvent, OnKeyUp);
        if (s.Layer is not null)
        {
            if (s.Ghost is not null) s.Layer.Children.Remove(s.Ghost);
            if (s.Indicator is not null) s.Layer.Children.Remove(s.Indicator);
        }
        s.TargetElement?.Classes.Remove("dnd-over");
        foreach (var c in s.Highlighted) c.Classes.Remove("dnd-can-drop");
        if (ReferenceEquals(s.Pointer.Captured, s.Source)) s.Pointer.Capture(null);
        RestoreCursor(s);
    }

    /// <summary>Centre of the ghost's champion icon (padding 6 + half of the 36 px image).</summary>
    private static readonly Point GhostAnchor = new(6 + 18, 6 + 18);

    private static readonly Point TouchGhostAnchor = new(6 + 18, 6 + 18 + 56);

    private static readonly Cursor NoCursor = new(StandardCursorType.None);

    /// <summary>
    /// The visible cursor comes from the element under the pointer, which during a drag is the captured source; the
    /// window is set too in case capture is lost. Original values are restored afterwards.
    /// </summary>
    private static void HideCursor(Session s)
    {
        foreach (var element in new InputElement[] { s.Source, s.Root })
        {
            s.SavedCursors.Add((element, element.IsSet(InputElement.CursorProperty), element.Cursor));
            element.Cursor = NoCursor;
        }
    }

    private static void RestoreCursor(Session s)
    {
        foreach (var (element, wasSet, cursor) in s.SavedCursors)
        {
            if (wasSet) element.Cursor = cursor;
            else element.ClearValue(InputElement.CursorProperty);
        }
        s.SavedCursors.Clear();
    }

    private sealed class Session(Control source, IDragPayload? payload, Point start, IPointer pointer, TopLevel root)
    {
        public Control Source { get; } = source;
        public IDragPayload? Payload { get; } = payload;
        public Point Start { get; } = start;
        public IPointer Pointer { get; } = pointer;
        public TopLevel Root { get; } = root;
        public bool Active { get; set; }
        public bool IsTouch { get; } = pointer.Type is PointerType.Touch or PointerType.Pen;
        public DispatcherTimer? HoldTimer { get; set; }
        /// <summary>Touch: held long enough to drag (or, let go without moving, to open the context menu).</summary>
        public bool Lifted { get; set; }
        public PointerPressedEventArgs? PressEvent { get; init; }
        public Point LastPosition { get; set; }
        public bool Copy { get; set; }
        public Canvas? Layer { get; set; }
        public Border? Ghost { get; set; }
        public TextBlock? HintText { get; set; }
        public Border? Indicator { get; set; }
        public Control? TargetElement { get; set; }
        public IDropTarget? Target { get; set; }
        public object? RelativeItem { get; set; }
        public bool After { get; set; }
        public List<Control> Highlighted { get; } = [];
        public List<(InputElement Element, bool WasSet, Cursor? Cursor)> SavedCursors { get; } = [];
        public DispatcherTimer? ScrollTimer { get; set; }
        /// <summary>The scroll area last scrolled by this drag (keeps scrolling when the pointer slips just past it).</summary>
        public ScrollViewer? ScrollTarget { get; set; }
    }
}
