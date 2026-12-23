using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Controls;

/// <summary>One bar: its label under it, its value, the text above it, and the hover line.</summary>
/// <param name="Weak">Too few games to read much into: drawn faded.</param>
public sealed record BarItem(string Label, double Value, string ValueText, string Detail, string ColorHex, bool Weak = false);

/// <summary>
/// Vertical bars (win rate by weekday, time of day, game of a sitting, role): <see cref="Max"/> is the top of the scale
/// (1 for win rates), <see cref="Reference"/> a dashed line (50%). Negative values (LP lost on a day) hang below a zero
/// line, with their value under them. Bars share the width between them: no fixed sizes.
/// </summary>
public sealed class BarChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<BarItem>?> BarsProperty = AvaloniaProperty.Register<BarChart, IReadOnlyList<BarItem>?>(nameof(Bars));
    public static readonly StyledProperty<double> MaxProperty = AvaloniaProperty.Register<BarChart, double>(nameof(Max), double.NaN);
    public static readonly StyledProperty<double> ReferenceProperty = AvaloniaProperty.Register<BarChart, double>(nameof(Reference), double.NaN);

    private const double Top = 18, Bottom = 22;
    private int _hover = -1;

    static BarChart() => AffectsRender<BarChart>(BarsProperty, MaxProperty, ReferenceProperty);

    public BarChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<BarItem>? Bars { get => GetValue(BarsProperty); set => SetValue(BarsProperty, value); }
    public double Max { get => GetValue(MaxProperty); set => SetValue(MaxProperty, value); }
    public double Reference { get => GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }

    public int HoverIndex => _hover;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 150 : Math.Min(availableSize.Height, 150));

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    private static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private (double Slot, double Width) Geometry(int count)
    {
        var slot = Bounds.Width / Math.Max(1, count);
        return (slot, Math.Max(4, Math.Min(slot * 0.62, 56)));
    }

    protected override void HoverAt(Point position)
    {
        var count = Bars?.Count ?? 0;
        var hover = count == 0 ? -1 : Math.Clamp((int)(position.X / Geometry(count).Slot), 0, count - 1);
        if (hover == _hover) return;
        _hover = hover;
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var bars = Bars ?? [];
        var muted = Brush("Brush.TextMuted", "#7D7A70");
        if (bars.Count == 0 || Bounds.Width < 40 || Bounds.Height < 50) return;
        var max = double.IsFinite(Max) ? Max : Math.Max(1e-9, bars.Max(b => b.Value));
        var min = Math.Min(0, bars.Min(b => b.Value));
        // Room under the bars for a negative bar's value.
        var below = min < 0 ? 14 : 0;
        var plot = Bounds.Height - Top - Bottom - below;
        double Y(double v) => Top + plot - Math.Clamp((v - min) / (max - min), 0, 1) * plot;
        var zero = Y(0);
        var (slot, width) = Geometry(bars.Count);

        context.DrawLine(new Pen(Brush("Brush.Border", "#3C3C41"), 1), new Point(0, zero), new Point(Bounds.Width, zero));
        if (double.IsFinite(Reference))
            context.DrawLine(new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1, new DashStyle([4, 4], 0)), new Point(0, Y(Reference)), new Point(Bounds.Width, Y(Reference)));

        // Labels shrink (and every other one goes) when bars are narrow, as on a phone.
        var labelSize = slot < 34 ? 9.5 : 10.5;
        var widest = bars.Max(b => Text(b.Label, labelSize, muted).Width);
        var every = widest + 4 > slot ? (int)Math.Ceiling((widest + 4) / slot) : 1;
        for (var i = 0; i < bars.Count; i++)
        {
            var b = bars[i];
            var x = slot * i + (slot - width) / 2;
            var color = Palette.Themed(b.ColorHex);
            var fill = new SolidColorBrush(Color.FromArgb((byte)(b.Weak ? 0x55 : i == _hover ? 0xFF : 0xD0), color.R, color.G, color.B));
            var end = Y(b.Value);
            var (top, bottom) = b.Value >= 0 ? (end, zero) : (zero, end);
            if (bottom - top > 0.5) context.DrawRectangle(fill, null, new Rect(x, top, width, bottom - top), 3, 3);
            var value = Text(b.ValueText, 10.5, b.Weak ? muted : Brush("Brush.TextSecondary", "#A09B8C"), FontWeight.SemiBold);
            if (value.Width < slot + 6)
                context.DrawText(value, new Point(slot * i + (slot - value.Width) / 2, b.Value >= 0 ? top - value.Height - 1 : bottom + 1));
            if (i % every == 0)
            {
                var label = Text(b.Label, labelSize, muted);
                context.DrawText(label, new Point(slot * i + (slot - label.Width) / 2, Top + plot + below + 4));
            }
        }

        if (_hover >= 0 && _hover < bars.Count)
        {
            var text = Text(bars[_hover].Detail, 11.5, Brush("Brush.TextPrimary", "#F0E6D2"));
            var x = Math.Max(0, Math.Min(slot * _hover + slot / 2 - text.Width / 2 - 6, Bounds.Width - text.Width - 12));
            var box = new Rect(x, 0, text.Width + 12, text.Height + 6);
            context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 6, 6);
            context.DrawText(text, new Point(box.X + 6, box.Y + 3));
        }
    }
}
