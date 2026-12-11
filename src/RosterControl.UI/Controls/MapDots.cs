using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>A dot on a map: where (0-1 across from the left, 0-1 down from the top), its colour, and its hover text.</summary>
public sealed record MapDot(double U, double V, string ColorHex, string Detail);

/// <summary>
/// Dots over a map picture (an <see cref="AssetImage"/> under it in the same panel): square, as wide as it may be (up to
/// its MaxWidth), the map dimmed a little so the dots stand out, each dot ringed in the surface colour, and the hovered
/// one's text in a box.
/// </summary>
public sealed class MapDots : Control
{
    public static readonly StyledProperty<IReadOnlyList<MapDot>?> DotsProperty =
        AvaloniaProperty.Register<MapDots, IReadOnlyList<MapDot>?>(nameof(Dots));

    private int _hover = -1;

    static MapDots()
    {
        AffectsRender<MapDots>(DotsProperty);
        AffectsMeasure<MapDots>(DotsProperty);
    }

    public IReadOnlyList<MapDot>? Dots
    {
        get => GetValue(DotsProperty);
        set => SetValue(DotsProperty, value);
    }

    /// <summary>The dot under the pointer (-1: none), for tests.</summary>
    public int HoverIndex => _hover;

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(double.IsInfinity(availableSize.Width) ? 360 : availableSize.Width, double.IsInfinity(availableSize.Height) ? double.MaxValue : availableSize.Height);
        return new Size(side, side);
    }

    private double Radius => Math.Clamp(Bounds.Width / 70, 3.5, 7);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var hover = -1;
        var best = double.MaxValue;
        var dots = Dots ?? [];
        for (var i = 0; i < dots.Count; i++)
        {
            var dx = dots[i].U * Bounds.Width - p.X;
            var dy = dots[i].V * Bounds.Height - p.Y;
            var d = dx * dx + dy * dy;
            var reach = Radius + 6;
            if (d < best && d <= reach * reach) { best = d; hover = i; }
        }
        if (hover == _hover) return;
        _hover = hover;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush b ? b : new SolidColorBrush(Color.Parse(fallback));

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), null, new Rect(0, 0, w, h), 6, 6);
        var ring = new Pen(Brush("Brush.Surface", "#0E1622"), 1.5);
        var dots = Dots ?? [];
        var r = Radius;
        for (var i = 0; i < dots.Count; i++)
        {
            var d = dots[i];
            context.DrawEllipse(new SolidColorBrush(Color.Parse(d.ColorHex), 0.9), ring, new Point(d.U * w, d.V * h), r, r);
        }
        if (_hover >= 0 && _hover < dots.Count)
        {
            var d = dots[_hover];
            var at = new Point(d.U * w, d.V * h);
            context.DrawEllipse(null, new Pen(Brush("Brush.TextPrimary", "#F0E6D2"), 2), at, r + 2.5, r + 2.5);
            var text = new FormattedText(d.Detail, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(FontFamily.Default), 11.5, Brush("Brush.TextPrimary", "#F0E6D2"));
            var box = new Rect(0, 0, text.Width + 12, text.Height + 8);
            var x = at.X + 12 + box.Width > w ? at.X - 12 - box.Width : at.X + 12;
            var y = Math.Clamp(at.Y - box.Height / 2, 0, Math.Max(0, h - box.Height));
            box = box.WithX(Math.Max(0, x)).WithY(y);
            context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 6, 6);
            context.DrawText(text, new Point(box.X + 6, box.Y + 4));
        }
    }
}
