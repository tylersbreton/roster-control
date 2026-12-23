using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Controls;

/// <summary>
/// One point on a <see cref="TrendChart"/>, with the text the hover box shows for it. <see cref="Estimated"/> points
/// (LP between two checks of the rank) are drawn hollow, and the line to and from them dashed.
/// </summary>
public sealed record TrendPoint(double X, double Y, string Detail, bool Estimated = false);

/// <summary>A labelled stretch of the value axis (a rank tier on the LP chart), drawn as a faint line at its start.</summary>
public sealed record TrendBand(double From, string Label);

/// <summary>
/// A moment on the x axis (a tower falling, a key moment): a faint line with a small mark at the top, in the good or bad
/// colour. With a <see cref="Detail"/>, pointing at the mark shows it (and <see cref="TrendChart.HighlightedMarker"/> says which).
/// </summary>
public sealed record TrendMarker(double X, bool Good, bool Strong = false, string? Detail = null);

/// <summary>
/// A line over a numeric axis: a game's gold lead minute by minute (<see cref="Baseline"/> 0, the area above it in the
/// good colour and below in the bad one), or LP over time (<see cref="Bands"/> for the tiers). Hovering shows the
/// nearest point's <see cref="TrendPoint.Detail"/>. Sized by its container: no fixed width.
/// </summary>
public sealed class TrendChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<TrendPoint>?> PointsProperty =
        AvaloniaProperty.Register<TrendChart, IReadOnlyList<TrendPoint>?>(nameof(Points));

    /// <summary>
    /// A second line to compare with (the losses beside the wins): with it, <see cref="Points"/> is drawn in the good
    /// colour and this one in the bad colour, without the fill; hovering still reads <see cref="Points"/>' details.
    /// </summary>
    public static readonly StyledProperty<IReadOnlyList<TrendPoint>?> ComparePointsProperty =
        AvaloniaProperty.Register<TrendChart, IReadOnlyList<TrendPoint>?>(nameof(ComparePoints));

    public static readonly StyledProperty<IReadOnlyList<TrendBand>?> BandsProperty =
        AvaloniaProperty.Register<TrendChart, IReadOnlyList<TrendBand>?>(nameof(Bands));

    public static readonly StyledProperty<IReadOnlyList<TrendMarker>?> MarkersProperty =
        AvaloniaProperty.Register<TrendChart, IReadOnlyList<TrendMarker>?>(nameof(Markers));

    /// <summary>A value to split the fill at (0 for a lead); NaN for a plain line.</summary>
    public static readonly StyledProperty<double> BaselineProperty =
        AvaloniaProperty.Register<TrendChart, double>(nameof(Baseline), double.NaN);

    /// <summary>Axis labels. Default: the number as is.</summary>
    public static readonly StyledProperty<Func<double, string>?> XFormatProperty =
        AvaloniaProperty.Register<TrendChart, Func<double, string>?>(nameof(XFormat));

    public static readonly StyledProperty<Func<double, string>?> YFormatProperty =
        AvaloniaProperty.Register<TrendChart, Func<double, string>?>(nameof(YFormat));

    /// <summary>
    /// The marker pointed at on the chart, or highlighted from outside it (a key moment's line in a list): -1 for none.
    /// Two-way, so a list beside the chart can follow it.
    /// </summary>
    public static readonly StyledProperty<int> HighlightedMarkerProperty =
        AvaloniaProperty.Register<TrendChart, int>(nameof(HighlightedMarker), -1, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    /// <summary>The smallest value range shown, so a flat line doesn't look like a cliff.</summary>
    public static readonly StyledProperty<double> MinSpanProperty =
        AvaloniaProperty.Register<TrendChart, double>(nameof(MinSpan), 1);

    private const double Right = 12, Top = 10, Bottom = 24;
    private int _hover = -1;

    static TrendChart()
    {
        AffectsRender<TrendChart>(PointsProperty, ComparePointsProperty, BandsProperty, MarkersProperty, HighlightedMarkerProperty, BaselineProperty, XFormatProperty, YFormatProperty, MinSpanProperty);
    }

    public TrendChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<TrendPoint>? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public IReadOnlyList<TrendBand>? Bands { get => GetValue(BandsProperty); set => SetValue(BandsProperty, value); }
    public IReadOnlyList<TrendPoint>? ComparePoints { get => GetValue(ComparePointsProperty); set => SetValue(ComparePointsProperty, value); }
    public IReadOnlyList<TrendMarker>? Markers { get => GetValue(MarkersProperty); set => SetValue(MarkersProperty, value); }
    public double Baseline { get => GetValue(BaselineProperty); set => SetValue(BaselineProperty, value); }
    public Func<double, string>? XFormat { get => GetValue(XFormatProperty); set => SetValue(XFormatProperty, value); }
    public Func<double, string>? YFormat { get => GetValue(YFormatProperty); set => SetValue(YFormatProperty, value); }
    public double MinSpan { get => GetValue(MinSpanProperty); set => SetValue(MinSpanProperty, value); }
    public int HighlightedMarker { get => GetValue(HighlightedMarkerProperty); set => SetValue(HighlightedMarkerProperty, value); }

    /// <summary>Whether the pointer is on a marker (so <see cref="HighlightedMarker"/> came from the chart, and leaving clears it).</summary>
    private bool _onMarker;

    /// <summary>The point under the pointer (-1 for none); exposed for tests.</summary>
    public int HoverIndex => _hover;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 160 : Math.Min(availableSize.Height, 160));

    private List<TrendPoint> Clean() => Clean(Points);
    private static List<TrendPoint> Clean(IReadOnlyList<TrendPoint>? points) =>
        (points ?? []).Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).OrderBy(p => p.X).ToList();

    private string FormatX(double v) => XFormat?.Invoke(v) ?? v.ToString("0", CultureInfo.CurrentCulture);
    private string FormatY(double v) => YFormat?.Invoke(v) ?? v.ToString("0", CultureInfo.CurrentCulture);

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    private static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private (double Left, double MinX, double MaxX, double MinY, double MaxY, double Step) Layout(List<TrendPoint> points)
    {
        var all = points.Concat(Clean(ComparePoints)).ToList();
        var minX = all.Min(p => p.X);
        var maxX = all.Max(p => p.X);
        var low = all.Min(p => p.Y);
        var high = all.Max(p => p.Y);
        if (double.IsFinite(Baseline)) { low = Math.Min(low, Baseline); high = Math.Max(high, Baseline); }
        if (high - low < MinSpan) { var mid = (low + high) / 2; low = mid - MinSpan / 2; high = mid + MinSpan / 2; }
        var (min, max, step) = LevelChart.NiceRange(low, high);
        var muted = Brush("Brush.TextMuted", "#7D7A70");
        var labels = Enumerable.Range(0, (int)Math.Round((max - min) / step) + 1).Select(i => FormatY(min + i * step));
        var bandLabels = (Bands ?? []).Select(b => b.Label);
        var left = labels.Concat(bandLabels).Select(t => Text(t, 10.5, muted).Width).DefaultIfEmpty(20).Max() + 12;
        return (Math.Min(left, Bounds.Width / 3), minX, maxX, min, max, step);
    }

    private double PlotWidth(double left) => Math.Max(1, Bounds.Width - left - Right);
    private double PlotHeight => Math.Max(1, Bounds.Height - Top - Bottom);

    private static double X(double x, double left, double width, double minX, double maxX) =>
        maxX > minX ? left + (x - minX) / (maxX - minX) * width : left + width / 2;

    protected override void HoverAt(Point position)
    {
        var points = Clean();
        var hover = -1;
        if (points.Count > 0)
        {
            var (left, minX, maxX, _, _, _) = Layout(points);
            var px = position.X;
            // A marker with text: its mark at the top, or close to its line.
            var markers = Markers ?? [];
            var marker = -1;
            var nearest = double.MaxValue;
            for (var i = 0; i < markers.Count; i++)
            {
                if (markers[i].Detail is null || markers[i].X < minX || markers[i].X > maxX) continue;
                var d = Math.Abs(X(markers[i].X, left, PlotWidth(left), minX, maxX) - px);
                if (d < nearest && (d <= 4 || (d <= 9 && position.Y <= Top + 14))) { nearest = d; marker = i; }
            }
            if (marker >= 0)
            {
                _onMarker = true;
                HighlightedMarker = marker;
                if (_hover >= 0) { _hover = -1; InvalidateVisual(); }
                return;
            }
            if (_onMarker) { _onMarker = false; HighlightedMarker = -1; }
            var best = double.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var d = Math.Abs(X(points[i].X, left, PlotWidth(left), minX, maxX) - px);
                if (d < best && d < 40) { best = d; hover = i; }
            }
        }
        if (hover == _hover) return;
        _hover = hover;
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_onMarker) { _onMarker = false; HighlightedMarker = -1; }
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var points = Clean();
        var muted = Brush("Brush.TextMuted", "#7D7A70");
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Bounds.Width < 60 || Bounds.Height < 40) return;
        if (points.Count == 0)
        {
            var empty = Text(L.T("No numbers yet."), 12, muted);
            context.DrawText(empty, new Point((Bounds.Width - empty.Width) / 2, (Bounds.Height - empty.Height) / 2));
            return;
        }
        var (left, minX, maxX, min, max, step) = Layout(points);
        var width = PlotWidth(left);
        double Y(double v) => Top + PlotHeight - (v - min) / (max - min) * PlotHeight;
        double Px(double x) => X(x, left, width, minX, maxX);

        // Value grid, or the bands (tiers) when there are any.
        var grid = new Pen(Brush("Brush.BorderSubtle", "#2A2E35"), 1);
        var bands = (Bands ?? []).Where(b => b.From >= min && b.From <= max).ToList();
        if (bands.Count > 0)
        {
            foreach (var b in bands)
            {
                var y = Y(b.From);
                context.DrawLine(grid, new Point(left, y), new Point(left + width, y));
                var label = Text(b.Label, 10.5, muted);
                context.DrawText(label, new Point(left - 8 - label.Width, y - label.Height));
            }
        }
        else
        {
            string? previousY = null;
            for (var v = min; v <= max + step / 2; v += step)
            {
                var y = Y(v);
                context.DrawLine(grid, new Point(left, y), new Point(left + width, y));
                // A label like the one below it (two lines in one rank division) is left off.
                var formatted = FormatY(v);
                if (formatted == previousY) continue;
                previousY = formatted;
                var label = Text(formatted, 10.5, muted);
                context.DrawText(label, new Point(left - 8 - label.Width, y - label.Height / 2));
            }
        }

        // X axis: first, last, and as many between as fit.
        context.DrawLine(new Pen(Brush("Brush.Border", "#3C3C41"), 1), new Point(left, Top + PlotHeight), new Point(left + width, Top + PlotHeight));
        var firstLabel = Text(FormatX(minX), 10.5, muted);
        var lastLabel = Text(FormatX(maxX), 10.5, muted);
        var slot = Math.Max(firstLabel.Width, lastLabel.Width) + 16;
        var count = Math.Clamp((int)(width / slot), 1, 6);
        string? previous = null;
        for (var i = 0; i <= count; i++)
        {
            var xv = count == 0 ? minX : minX + (maxX - minX) * i / count;
            if (i > 0 && i < count && maxX - minX <= 0) continue;
            // The same label twice (several points on one day) is shown once.
            var formatted = FormatX(xv);
            if (formatted == previous) continue;
            previous = formatted;
            var label = Text(formatted, 10.5, muted);
            context.DrawText(label, new Point(Math.Max(left - 2, Math.Min(Px(xv) - label.Width / 2, Bounds.Width - label.Width)), Top + PlotHeight + 5));
            if (maxX <= minX) break;
        }

        // Markers: a faint line and a small triangle at the top (a bigger one for a strong marker: an inhibitor, Baron),
        // the highlighted one solid and bigger.
        var allMarkers = Markers ?? [];
        var highlighted = HighlightedMarker;
        for (var mi = 0; mi < allMarkers.Count; mi++)
        {
            var m = allMarkers[mi];
            if (m.X < minX || m.X > maxX) continue;
            var lit = mi == highlighted;
            var c = Palette.Themed(m.Good ? Palette.Good : Palette.Bad);
            var x = Px(m.X);
            context.DrawLine(lit ? new Pen(new SolidColorBrush(c), 1.5) : new Pen(new SolidColorBrush(Color.FromArgb(0x70, c.R, c.G, c.B)), 1, new DashStyle([2, 3], 0)),
                new Point(x, Top), new Point(x, Top + PlotHeight));
            var size = (m.Strong ? 6 : 4.5) + (lit ? 2 : 0);
            var mark = new StreamGeometry();
            using (var g = mark.Open())
            {
                g.BeginFigure(new Point(x - size, Top - 2), true);
                g.LineTo(new Point(x + size, Top - 2));
                g.LineTo(new Point(x, Top - 2 + size * 1.4));
                g.EndFigure(true);
            }
            context.DrawGeometry(new SolidColorBrush(c), null, mark);
        }

        // Fill to the baseline (a lead in the good colour, a deficit in the bad one), then the line. Two lines to compare:
        // no fill, the first in the good colour and the second in the bad one.
        var compare = Clean(ComparePoints);
        var line = compare.Count > 0 ? (IBrush)new SolidColorBrush(Palette.Themed(Palette.Good)) : Brush("Brush.Gold", "#C8AA6E");
        if (compare.Count > 1)
        {
            var bad = new Pen(new SolidColorBrush(Palette.Themed(Palette.Bad)), 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            for (var i = 1; i < compare.Count; i++)
                context.DrawLine(bad, new Point(Px(compare[i - 1].X), Y(compare[i - 1].Y)), new Point(Px(compare[i].X), Y(compare[i].Y)));
        }
        if (compare.Count > 0 && double.IsFinite(Baseline))
            context.DrawLine(new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1, new DashStyle([4, 4], 0)), new Point(left, Y(Baseline)), new Point(left + width, Y(Baseline)));
        if (compare.Count == 0 && double.IsFinite(Baseline) && points.Count > 1)
        {
            var baseY = Y(Baseline);
            context.DrawLine(new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1, new DashStyle([4, 4], 0)), new Point(left, baseY), new Point(left + width, baseY));
            var good = Palette.Themed(Palette.Good);
            var bad = Palette.Themed(Palette.Bad);
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var segment = new List<(double X, double Y)> { (a.X, a.Y) };
                // Split where the line crosses the baseline, so each part is filled in its own colour.
                if ((a.Y - Baseline) * (b.Y - Baseline) < 0)
                    segment.Add((a.X + (b.X - a.X) * (Baseline - a.Y) / (b.Y - a.Y), Baseline));
                segment.Add((b.X, b.Y));
                for (var j = 1; j < segment.Count; j++)
                {
                    var (x1, y1) = segment[j - 1];
                    var (x2, y2) = segment[j];
                    var above = (y1 + y2) / 2 >= Baseline;
                    var c = above ? good : bad;
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        g.BeginFigure(new Point(Px(x1), baseY), true);
                        g.LineTo(new Point(Px(x1), Y(y1)));
                        g.LineTo(new Point(Px(x2), Y(y2)));
                        g.LineTo(new Point(Px(x2), baseY));
                        g.EndFigure(true);
                    }
                    context.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x40, c.R, c.G, c.B)), null, geometry);
                }
            }
        }
        var pen = new Pen(line, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var dashed = new Pen(line, 1.6, new DashStyle([3, 3], 0), lineCap: PenLineCap.Round);
        for (var i = 1; i < points.Count; i++)
            context.DrawLine(points[i - 1].Estimated || points[i].Estimated ? dashed : pen,
                new Point(Px(points[i - 1].X), Y(points[i - 1].Y)), new Point(Px(points[i].X), Y(points[i].Y)));
        if (points.Count == 1) context.DrawEllipse(line, null, new Point(Px(points[0].X), Y(points[0].Y)), 4, 4);
        // Estimated points: hollow, so they read as filled in, not measured.
        var background = Brush("Brush.Surface", "#0E1622");
        foreach (var p in points.Where(p => p.Estimated))
            context.DrawEllipse(background, new Pen(line, 1.4), new Point(Px(p.X), Y(p.Y)), 3, 3);

        // The highlighted marker's text, at the top beside its line.
        if (highlighted >= 0 && highlighted < allMarkers.Count && allMarkers[highlighted] is { Detail: { } detail } shown && shown.X >= minX && shown.X <= maxX)
        {
            var mx = Px(shown.X);
            var text = Text(detail, 11.5, Brush("Brush.TextPrimary", "#F0E6D2"));
            // Long text wraps on a narrow chart (a phone) rather than running off it.
            text.MaxTextWidth = Math.Max(80, Math.Min(320, Bounds.Width - left - 24));
            var box = new Rect(Math.Clamp(mx + 10, left, Math.Max(left, Bounds.Width - text.Width - 16)), Top + 8, text.Width + 12, text.Height + 8);
            if (mx + 10 + box.Width > Bounds.Width) box = box.WithX(Math.Max(left, mx - 10 - box.Width));
            context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 6, 6);
            context.DrawText(text, new Point(box.X + 6, box.Y + 4));
        }
        else if (_hover >= 0 && _hover < points.Count)
        {
            var p = points[_hover];
            var hx = Px(p.X);
            context.DrawLine(new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1), new Point(hx, Top), new Point(hx, Top + PlotHeight));
            context.DrawEllipse(line, null, new Point(hx, Y(p.Y)), 4.5, 4.5);
            var text = Text(p.Detail, 11.5, Brush("Brush.TextPrimary", "#F0E6D2"));
            var box = new Rect(Math.Clamp(hx + 10, left, Math.Max(left, Bounds.Width - text.Width - 16)), Top, text.Width + 12, text.Height + 8);
            if (hx + 10 + box.Width > Bounds.Width) box = box.WithX(Math.Max(left, hx - 10 - box.Width));
            context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 6, 6);
            context.DrawText(text, new Point(box.X + 6, box.Y + 4));
        }
    }
}
