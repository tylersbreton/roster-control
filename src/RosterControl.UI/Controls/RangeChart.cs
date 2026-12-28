using Avalonia;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>
/// One champion on a <see cref="RangeChart"/>: its games (across), its figure (up) and the range the figure is likely in,
/// a short name for its label, and its hover text. <see cref="Labelled"/>: named beside its dot.
/// </summary>
public sealed record RangePoint(double Games, double Value, double Low, double High, string Label, string Detail, bool Labelled = false);

/// <summary>
/// Figures and their ranges against games played: a dot for each champion at its games and figure, a line through it
/// from the low to the high end of its range (long with few games, short with many), and a dashed reference (50%, your
/// average, no lead). The most played are named beside their dots; hovering or tapping a dot gives its text.
/// </summary>
public sealed class RangeChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<RangePoint>?> PointsProperty =
        AvaloniaProperty.Register<RangeChart, IReadOnlyList<RangePoint>?>(nameof(Points));

    public static readonly StyledProperty<double> ReferenceProperty = AvaloniaProperty.Register<RangeChart, double>(nameof(Reference), double.NaN);

    public static readonly StyledProperty<Func<double, string>?> YFormatProperty =
        AvaloniaProperty.Register<RangeChart, Func<double, string>?>(nameof(YFormat));

    /// <summary>The figure's own floor and ceiling (0 and 1 for a win rate); NaN: from the ranges.</summary>
    public static readonly StyledProperty<double> FloorProperty = AvaloniaProperty.Register<RangeChart, double>(nameof(Floor), double.NaN);
    public static readonly StyledProperty<double> CeilingProperty = AvaloniaProperty.Register<RangeChart, double>(nameof(Ceiling), double.NaN);

    private const double Left = 44, Right = 12, Top = 8, Bottom = 22, Dot = 4.5;
    private int _hover = -1;

    static RangeChart()
    {
        AffectsRender<RangeChart>(PointsProperty, ReferenceProperty, YFormatProperty, FloorProperty, CeilingProperty);
    }

    public RangeChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<RangePoint>? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public double Reference { get => GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }
    public Func<double, string>? YFormat { get => GetValue(YFormatProperty); set => SetValue(YFormatProperty, value); }
    public double Floor { get => GetValue(FloorProperty); set => SetValue(FloorProperty, value); }
    public double Ceiling { get => GetValue(CeilingProperty); set => SetValue(CeilingProperty, value); }

    /// <summary>The dot under the pointer (-1: none), for tests.</summary>
    public int HoverIndex => _hover;

    private (double Min, double Max, double MaxGames) Extent()
    {
        var points = Points ?? [];
        var games = Math.Max(2, points.Select(p => p.Games).DefaultIfEmpty(2).Max()) * 1.08;
        // A figure with both ends (a win rate) shows all of it, so 50% sits in the middle.
        if (double.IsFinite(Floor) && double.IsFinite(Ceiling) && Ceiling > Floor) return (Floor, Ceiling, games);
        var low = points.Select(p => p.Low).Append(Reference).Where(double.IsFinite).DefaultIfEmpty(0).Min();
        var high = points.Select(p => p.High).Append(Reference).Where(double.IsFinite).DefaultIfEmpty(1).Max();
        if (double.IsFinite(Floor)) low = Math.Max(Floor, low);
        if (double.IsFinite(Ceiling)) high = Math.Min(Ceiling, high);
        if (high - low < 1e-9) { low -= 1; high += 1; }
        var pad = (high - low) * 0.06;
        var min = double.IsFinite(Floor) ? Math.Max(Floor, low - pad) : low - pad;
        var max = double.IsFinite(Ceiling) ? Math.Min(Ceiling, high + pad) : high + pad;
        return (min, max, games);
    }

    private Point Place(RangePoint p, (double Min, double Max, double MaxGames) e, double value) => new(
        Left + p.Games / e.MaxGames * (Bounds.Width - Left - Right),
        Top + (1 - (value - e.Min) / (e.Max - e.Min)) * (Bounds.Height - Top - Bottom));

    protected override void HoverAt(Point at)
    {
        var points = Points ?? [];
        var e = Extent();
        var hover = -1;
        var best = double.MaxValue;
        for (var i = 0; i < points.Count; i++)
        {
            var c = Place(points[i], e, points[i].Value);
            var d = (c.X - at.X) * (c.X - at.X) + (c.Y - at.Y) * (c.Y - at.Y);
            if (d < best && d <= 16 * 16) { best = d; hover = i; }
        }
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
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= Left + Right || h <= Top + Bottom) return;
        var points = Points ?? [];
        var e = Extent();
        var grid = new Pen(ChartInk.Brush(this, "Brush.Border", "#3C3C41"), 1);
        var muted = ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70");
        var ink = ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2");
        var format = YFormat ?? (v => v.ToString("0.#", L.Culture));
        double Y(double v) => Top + (1 - (v - e.Min) / (e.Max - e.Min)) * (h - Top - Bottom);
        double X(double games) => Left + games / e.MaxGames * (w - Left - Right);

        // Three gridlines with their values, and the games along the bottom.
        for (var i = 0; i <= 2; i++)
        {
            var v = e.Min + (e.Max - e.Min) * i / 2;
            var y = Y(v);
            context.DrawLine(grid, new Point(Left, y), new Point(w - Right, y));
            var label = ChartInk.Text(format(v), 10.5, muted);
            context.DrawText(label, new Point(Left - 6 - label.Width, y - label.Height / 2));
        }
        var step = Math.Max(1, (int)Math.Ceiling(e.MaxGames / 5 / 5) * 5);
        for (var g = 0; g <= e.MaxGames; g += step)
        {
            var label = ChartInk.Text(g.ToString(L.Culture), 10.5, muted);
            context.DrawText(label, new Point(X(g) - label.Width / 2, h - Bottom + 5));
        }
        if (double.IsFinite(Reference) && Reference >= e.Min && Reference <= e.Max)
            context.DrawLine(new Pen(muted, 1, new DashStyle([4, 3], 0)), new Point(Left, Y(Reference)), new Point(w - Right, Y(Reference)));

        // Ranges, then dots (each ringed in the surface colour so overlapping ones stay apart), then names.
        var series = ChartInk.Series(this, 0);
        var surface = new Pen(ChartInk.Brush(this, "Brush.Surface", "#0E1622"), 2);
        var whisker = new Pen(series, 2) { LineCap = PenLineCap.Round };
        foreach (var p in points)
            context.DrawLine(whisker, Place(p, e, Math.Max(e.Min, p.Low)), Place(p, e, Math.Min(e.Max, p.High)));
        for (var i = 0; i < points.Count; i++)
            context.DrawEllipse(series, surface, Place(points[i], e, points[i].Value), Dot + (i == _hover ? 1.5 : 0), Dot + (i == _hover ? 1.5 : 0));
        foreach (var p in points.Where(p => p.Labelled))
        {
            var c = Place(p, e, p.Value);
            var label = ChartInk.Text(p.Label, 11, ink);
            var x = c.X + Dot + 4 + label.Width > w ? c.X - Dot - 4 - label.Width : c.X + Dot + 4;
            context.DrawText(label, new Point(x, c.Y - label.Height / 2));
        }
        if (_hover < 0 || _hover >= points.Count) return;
        var at = Place(points[_hover], e, points[_hover].Value);
        var text = ChartInk.Text(points[_hover].Detail, 11.5, ink);
        var box = new Rect(0, 0, text.Width + 12, text.Height + 8);
        var bx = at.X + 12 + box.Width > w ? at.X - 12 - box.Width : at.X + 12;
        box = box.WithX(Math.Max(0, bx)).WithY(Math.Clamp(at.Y - box.Height / 2, 0, Math.Max(0, h - box.Height)));
        ChartInk.Box(this, context, box);
        context.DrawText(text, new Point(box.X + 6, box.Y + 4));
    }
}

/// <summary>
/// One figure's range on a short line: the line from <see cref="Floor"/> to <see cref="Ceiling"/>, the range on it in the
/// series colour, the figure as a dot, and a tick at <see cref="Reference"/> (50% for a win rate).
/// </summary>
public sealed class RangeBar : Avalonia.Controls.Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(Value), double.NaN);
    public static readonly StyledProperty<double> LowProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(Low), double.NaN);
    public static readonly StyledProperty<double> HighProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(High), double.NaN);
    public static readonly StyledProperty<double> FloorProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(Floor));
    public static readonly StyledProperty<double> CeilingProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(Ceiling), 1);
    public static readonly StyledProperty<double> ReferenceProperty = AvaloniaProperty.Register<RangeBar, double>(nameof(Reference), 0.5);

    static RangeBar()
    {
        AffectsRender<RangeBar>(ValueProperty, LowProperty, HighProperty, FloorProperty, CeilingProperty, ReferenceProperty);
    }

    public RangeBar()
    {
        Height = 14;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Low { get => GetValue(LowProperty); set => SetValue(LowProperty, value); }
    public double High { get => GetValue(HighProperty); set => SetValue(HighProperty, value); }
    public double Floor { get => GetValue(FloorProperty); set => SetValue(FloorProperty, value); }
    public double Ceiling { get => GetValue(CeilingProperty); set => SetValue(CeilingProperty, value); }
    public double Reference { get => GetValue(ReferenceProperty); set => SetValue(ReferenceProperty, value); }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 8 || Ceiling <= Floor) return;
        double X(double v) => 4 + Math.Clamp((v - Floor) / (Ceiling - Floor), 0, 1) * (w - 8);
        var mid = h / 2;
        context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.Border", "#3C3C41"), 2) { LineCap = PenLineCap.Round }, new Point(4, mid), new Point(w - 4, mid));
        if (double.IsFinite(Reference))
            context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70"), 1), new Point(X(Reference), 1), new Point(X(Reference), h - 1));
        var series = ChartInk.Series(this, 0);
        if (double.IsFinite(Low) && double.IsFinite(High))
            context.DrawLine(new Pen(series, 4) { LineCap = PenLineCap.Round }, new Point(X(Low), mid), new Point(X(High), mid));
        if (double.IsFinite(Value))
            context.DrawEllipse(series, new Pen(ChartInk.Brush(this, "Brush.Surface", "#0E1622"), 2), new Point(X(Value), mid), 4.5, 4.5);
    }
}
