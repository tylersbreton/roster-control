using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace RosterControl.UI.Controls;

/// <summary>
/// A page's outer scroller. In the small-screen layout (<see cref="ShellInfo.IsSmall"/>: phones, the Duo, short tablets
/// and windows), and on narrow pages when <see cref="WhenNarrow"/> is set, the whole page scrolls as one: title, filters,
/// panels and then the list, which grows to its full height instead of scrolling in what's left under the rest.
/// Elsewhere it doesn't scroll, and the page lays out as before (its lists scroll inside their panels).
/// <para>
/// <c>c:PageScroll.Sticky="True"</c> on an element (the search row, a table's column headers) keeps it at the top once
/// the page has scrolled past it, as iOS and Material do with search bars; several sticky elements stack.
/// <c>c:PageScroll.StickyBottom="True"</c> keeps an element that sits at the bottom of the page (a selection bar) at the
/// bottom of the screen. A held element gets the <c>stuck</c> class, which gives it a background.
/// </para>
/// </summary>
public sealed class PageScroll : ScrollViewer
{
    public static readonly AttachedProperty<bool> StickyProperty =
        AvaloniaProperty.RegisterAttached<PageScroll, Control, bool>("Sticky");

    public static readonly AttachedProperty<bool> StickyBottomProperty =
        AvaloniaProperty.RegisterAttached<PageScroll, Control, bool>("StickyBottom");

    /// <summary>Also scroll while the page is narrow (its <c>narrow</c> class, from <see cref="Responsive"/>).</summary>
    public static readonly StyledProperty<bool> WhenNarrowProperty = AvaloniaProperty.Register<PageScroll, bool>(nameof(WhenNarrow));

    public static bool GetSticky(Control c) => c.GetValue(StickyProperty);
    public static void SetSticky(Control c, bool v) => c.SetValue(StickyProperty, v);
    public static bool GetStickyBottom(Control c) => c.GetValue(StickyBottomProperty);
    public static void SetStickyBottom(Control c, bool v) => c.SetValue(StickyBottomProperty, v);

    public bool WhenNarrow { get => GetValue(WhenNarrowProperty); set => SetValue(WhenNarrowProperty, value); }

    private readonly List<Control> _sticky = [];
    private Control? _narrowOwner;
    private bool _scrolls;

    /// <summary>Whether the whole page scrolls now.</summary>
    public bool Scrolls => _scrolls;

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    static PageScroll()
    {
        StickyProperty.Changed.AddClassHandler<Control>(Register);
        StickyBottomProperty.Changed.AddClassHandler<Control>(Register);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> Hooked = new();

    private static void Register(Control c, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true || Hooked.TryGetValue(c, out _)) return;
        Hooked.Add(c, c);
        c.AttachedToVisualTree += (_, _) => c.FindAncestorOfType<PageScroll>()?.Add(c);
        c.DetachedFromVisualTree += (_, _) => Unstick(c);
        c.FindAncestorOfType<PageScroll>()?.Add(c);
    }

    public PageScroll()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        ScrollChanged += (_, _) => Pin();
        LayoutUpdated += (_, _) => Pin();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (ShellInfo.IsSmallChange(change) || change.Property == WhenNarrowProperty) Apply();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // The page that gets the narrow class (Responsive.NarrowBelow), to follow it.
        _narrowOwner = this.GetVisualAncestors().OfType<Control>().FirstOrDefault(c => !double.IsNaN(Responsive.GetNarrowBelow(c)));
        if (_narrowOwner is not null) _narrowOwner.Classes.CollectionChanged += OnOwnerClassesChanged;
        Apply();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_narrowOwner is not null) _narrowOwner.Classes.CollectionChanged -= OnOwnerClassesChanged;
        _narrowOwner = null;
    }

    private void OnOwnerClassesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Apply();

    private void Apply()
    {
        var scrolls = ShellInfo.IsSmall(this) || (WhenNarrow && _narrowOwner is not null && Responsive.IsNarrow(_narrowOwner));
        var visibility = scrolls ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (scrolls == _scrolls && VerticalScrollBarVisibility == visibility) return;
        _scrolls = scrolls;
        VerticalScrollBarVisibility = visibility;
        if (!scrolls) Offset = default;
        Pin();
    }

    private void Add(Control c)
    {
        _sticky.Remove(c);
        _sticky.Add(c);
        Pin();
    }

    private static void Unstick(Control c)
    {
        c.RenderTransform = null;
        c.Classes.Set("stuck", false);
    }

    /// <summary>Moves each sticky element by however far the page has scrolled past it.</summary>
    private void Pin()
    {
        _sticky.RemoveAll(c => !c.IsAttachedToVisualTree());
        if (_sticky.Count == 0) return;
        var offset = _scrolls ? Offset.Y : 0;
        var stack = 0.0;
        var tops = _sticky.Where(GetSticky).Select(c => (c, Top(c))).OrderBy(x => x.Item2).ToList();
        // Drawn above what scrolls under them, the top one above the ones held under it (a card holding a lower one must
        // not cover the search row): the element and each panel it's in, up to the page, the top one set last.
        foreach (var c in _sticky.Where(GetStickyBottom)) Raise(c, 100);
        for (var i = tops.Count - 1; i >= 0; i--) Raise(tops[i].c, 100 - i);
        foreach (var (c, top) in tops)
        {
            var shift = _scrolls && c.IsEffectivelyVisible && top is { } t ? Math.Max(0, offset + stack - t) : 0;
            Shift(c, shift, mark: true);
            if (shift > 0) stack += c.Bounds.Height;
        }
        var bottom = offset + Viewport.Height;
        foreach (var c in _sticky.Where(c => GetStickyBottom(c) && !GetSticky(c)))
            Shift(c, _scrolls && c.IsEffectivelyVisible && Top(c) is { } t ? Math.Min(0, bottom - (t + c.Bounds.Height)) : 0, mark: false);
    }

    private void Raise(Control c, int z)
    {
        for (Visual? v = c; v is not null && !ReferenceEquals(v, Content) && !ReferenceEquals(v, this); v = v.GetVisualParent())
            if (v is Control control && control.ZIndex != z) control.ZIndex = z;
    }

    /// <summary>Draws the element <paramref name="shift"/> lower; <paramref name="mark"/>: the stuck class (its background) while held.</summary>
    private static void Shift(Control c, double shift, bool mark)
    {
        if (shift != 0)
        {
            if (c.RenderTransform is not TranslateTransform { } tt || tt.Y != shift) c.RenderTransform = new TranslateTransform(0, shift);
        }
        else if (c.RenderTransform is not null) c.RenderTransform = null;
        if (mark) c.Classes.Set("stuck", shift != 0);
    }

    /// <summary>The element's top in the page (its layout position, not where it's drawn while held).</summary>
    private double? Top(Control c)
    {
        var top = 0.0;
        for (Visual? v = c; v is not null; v = v.GetVisualParent())
        {
            if (ReferenceEquals(v, Content)) return top;
            if (ReferenceEquals(v, this)) return null;
            top += v.Bounds.Y;
        }
        return null;
    }
}
