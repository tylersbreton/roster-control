using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>One value on a <see cref="DayChart"/>, with a line of detail for the hover box (e.g. games played).</summary>
public sealed record DayPoint(DateOnly Day, double Value, string Detail);

/// <summary>
/// Lines over calendar days (the Meta tab's win rate over 30 days, and optionally the head-to-head win rate against one
/// opponent as a second line). Days without a value leave a gap; a dashed line marks <see cref="Reference"/> (50%).
/// Hovering shows that day's values.
/// </summary>
public sealed class DayChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<DayPoint>?> PointsProperty =
        AvaloniaProperty.Register<DayChart, IReadOnlyList<DayPoint>?>(nameof(Points));

    /// <summary>A second line (teal), e.g. the head-to-head win rate against the selected opponent.</summary>
    public static readonly StyledProperty<IReadOnlyList<DayPoint>?> ComparePointsProperty =
        AvaloniaProperty.Register<DayChart, IReadOnlyList<DayPoint>?>(nameof(ComparePoints));

    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<DayChart, string?>(nameof(Label));
    public static readonly StyledProperty<string?> CompareLabelProperty = AvaloniaProperty.Register<DayChart, string?>(nameof(CompareLabel));

    public static readonly StyledProperty<double> ReferenceProperty =
        AvaloniaProperty.Register<DayChart, double>(nameof(Reference), double.NaN);

    /// <summary>Range shown on the value axis when the values barely move (see <see cref="ValueRange"/>).</summary>
    public static readonly StyledProperty<double> MinSpanProperty =
        AvaloniaProperty.Register<DayChart, double>(nameof(MinSpan), 0.04);

    private const double Left = 50, Right = 16, Top = 12, Bottom = 28;
    private DateOnly? _hover;

    static DayChart()
    {
        AffectsRender<DayChart>(PointsProperty, ComparePointsProperty, LabelProperty, CompareLabelProperty, ReferenceProperty, MinSpanProperty);
    }

    public DayChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<DayPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IReadOnlyList<DayPoint>? ComparePoints
    {
        get => GetValue(ComparePointsProperty);
        set => SetValue(ComparePointsProperty, value);
    }

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string? CompareLabel
    {
        get => GetValue(CompareLabelProperty);
        set => SetValue(CompareLabelProperty, value);
    }

    public double Reference
    {
        get => GetValue(ReferenceProperty);
        set => SetValue(ReferenceProperty, value);
    }

    public double MinSpan
    {
        get => GetValue(MinSpanProperty);
        set => SetValue(MinSpanProperty, value);
    }

    /// <summary>The day under the pointer, or null; exposed for tests.</summary>
    public DateOnly? HoverDay => _hover;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 200 : Math.Min(availableSize.Height, 200));

    private double PlotWidth => Math.Max(1, Bounds.Width - Left - Right);
    private double PlotHeight => Math.Max(1, Bounds.Height - Top - Bottom);

    private static List<DayPoint> Clean(IReadOnlyList<DayPoint>? points) =>
        (points ?? []).Where(p => double.IsFinite(p.Value)).OrderBy(p => p.Day).ToList();

    private (List<DayPoint> Main, List<DayPoint> Compare) Series() => (Clean(Points), Clean(ComparePoints));

    private static (DateOnly First, int Span) Range(IEnumerable<DayPoint> points)
    {
        var days = points.Select(p => p.Day).ToList();
        var first = days.Min();
        return (first, days.Max().DayNumber - first.DayNumber);
    }

    private double X(DateOnly day, DateOnly first, int span) =>
        span == 0 ? Left + PlotWidth / 2 : Left + (day.DayNumber - first.DayNumber) * PlotWidth / span;

    protected override void HoverAt(Point position)
    {
        var (main, compare) = Series();
        DateOnly? hover = null;
        if (main.Count + compare.Count > 0)
        {
            var (first, span) = Range(main.Concat(compare));
            var best = double.MaxValue;
            foreach (var day in main.Concat(compare).Select(p => p.Day).Distinct())
            {
                var d = Math.Abs(X(day, first, span) - position.X);
                if (d < best && d < 40) { best = d; hover = day; }
            }
        }
        if (hover == _hover) return;
        _hover = hover;
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_hover is null) return;
        _hover = null;
        InvalidateVisual();
    }

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    private static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private static string Percent(double v) => (v * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>Values that move less than this (0.05 points) are flat: shown on the wide <see cref="MinSpan"/> scale.</summary>
    public const double FlatBelow = 0.0005;

    /// <summary>The narrowest the value axis zooms in to (0.3 points), so rounding noise doesn't look like a cliff.</summary>
    public const double MinZoomSpan = 0.003;

    /// <summary>
    /// The value axis for values from <paramref name="low"/> to <paramref name="high"/>. Win rates move by tenths of a
    /// point, so values that move are zoomed in on: their range plus a quarter each side, at least
    /// <see cref="MinZoomSpan"/>, with the reference line only if it falls inside. Flat values get the wide scale:
    /// <paramref name="minSpan"/> centred on them, stretched to the reference line when it's near.
    /// </summary>
    public static (double Min, double Max, double Step) ValueRange(double low, double high, double reference, double minSpan)
    {
        if (high - low >= FlatBelow)
        {
            var pad = Math.Max((high - low) * 0.25, (MinZoomSpan - (high - low)) / 2);
            return LevelChart.NiceRange(low - pad, high + pad);
        }
        if (double.IsFinite(reference) && Math.Abs(reference - (low + high) / 2) < minSpan * 1.5)
        {
            low = Math.Min(low, reference);
            high = Math.Max(high, reference);
        }
        if (high - low < minSpan)
        {
            var mid = (low + high) / 2;
            low = mid - minSpan / 2;
            high = mid + minSpan / 2;
        }
        return LevelChart.NiceRange(low, high);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var (main, compare) = Series();
        var all = main.Concat(compare).ToList();
        var muted = Brush("Brush.TextMuted", "#7D7A70");
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (all.Count == 0)
        {
            var empty = Text(L.T("No numbers yet."), 12, muted);
            context.DrawText(empty, new Point((Bounds.Width - empty.Width) / 2, (Bounds.Height - empty.Height) / 2));
            return;
        }

        var (min, max, step) = ValueRange(all.Min(p => p.Value), all.Max(p => p.Value), Reference, MinSpan);
        double Y(double v) => Top + PlotHeight - (v - min) / (max - min) * PlotHeight;

        var grid = new Pen(Brush("Brush.BorderSubtle", "#2A2E35"), 1);
        for (var v = min; v <= max + step / 2; v += step)
        {
            var y = Y(v);
            context.DrawLine(grid, new Point(Left, y), new Point(Left + PlotWidth, y));
            var label = Text(Percent(v), 10.5, muted);
            context.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }
        if (double.IsFinite(Reference) && Reference >= min && Reference <= max)
            context.DrawLine(new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1, new DashStyle([4, 4], 0)), new Point(Left, Y(Reference)), new Point(Left + PlotWidth, Y(Reference)));

        // Day axis: a label for up to about seven days, always the first and last, as many as fit side by side (dates are
        // wider in some languages: "11月27日").
        var (first, span) = Range(all);
        context.DrawLine(new Pen(Brush("Brush.Border", "#3C3C41"), 1), new Point(Left, Top + PlotHeight), new Point(Left + PlotWidth, Top + PlotHeight));
        var widest = Enumerable.Range(0, span + 1).Max(n => Text(L.MonthDay(first.AddDays(n)), 10.5, muted).Width) + 10;
        var perDay = span > 0 ? PlotWidth / span : PlotWidth;
        var every = Math.Max(1, Math.Max((int)Math.Ceiling(span / 6.0), (int)Math.Ceiling(widest / perDay)));
        for (var n = 0; n <= span; n++)
        {
            if (n % every != 0 && n != span) continue;
            if (n != span && (span - n) * perDay < widest) continue;
            // The first label is moved right to stay clear of the value axis: the next one keeps clear of it.
            if (n != 0 && n * perDay < widest * 1.5) continue;
            var day = first.AddDays(n);
            var label = Text(L.MonthDay(day), 10.5, muted);
            var x = X(day, first, span);
            // Kept right of the value axis's labels (the first day's would sit under the bottom percentage).
            context.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, Left - 2, Bounds.Width - label.Width), Top + PlotHeight + 6));
        }

        if (_hover is { } hoverDay && hoverDay >= first && hoverDay <= first.AddDays(span))
        {
            var hx = X(hoverDay, first, span);
            context.DrawLine(new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1), new Point(hx, Top), new Point(hx, Top + PlotHeight));
        }

        // Lines (broken where a day is missing) and dots; the comparison under the main line.
        void Line(List<DayPoint> points, IBrush brush, double width)
        {
            var pen = new Pen(brush, width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            for (var i = 1; i < points.Count; i++)
                if (points[i].Day.DayNumber - points[i - 1].Day.DayNumber == 1)
                    context.DrawLine(pen, new Point(X(points[i - 1].Day, first, span), Y(points[i - 1].Value)), new Point(X(points[i].Day, first, span), Y(points[i].Value)));
            foreach (var p in points)
            {
                var r = p.Day == _hover || points.Count == 1 ? 4.5 : 2.6;
                context.DrawEllipse(brush, null, new Point(X(p.Day, first, span), Y(p.Value)), r, r);
            }
        }
        var gold = Brush("Brush.Gold", "#C8AA6E");
        var teal = Brush("Brush.Teal", "#0AC8B9");
        Line(compare, teal, 2);
        Line(main, gold, 2.2);

        if (compare.Count > 0) DrawLegend(context, gold, teal, muted);
        if (_hover is { } day2) DrawHover(context, day2, main, compare, X(day2, first, span), gold, teal, muted);
    }

    private void DrawLegend(DrawingContext context, IBrush gold, IBrush teal, IBrush muted)
    {
        var x = Left + PlotWidth;
        foreach (var (label, brush) in new[] { (CompareLabel, teal), (Label, gold) })
        {
            if (string.IsNullOrEmpty(label)) continue;
            var text = Text(label, 11, muted);
            x -= text.Width;
            context.DrawText(text, new Point(x, Top - 2));
            x -= 14;
            context.DrawEllipse(brush, null, new Point(x + 5, Top - 2 + text.Height / 2), 4, 4);
            x -= 12;
        }
    }

    private void DrawHover(DrawingContext context, DateOnly day, List<DayPoint> main, List<DayPoint> compare, double x, IBrush gold, IBrush teal, IBrush muted)
    {
        var lines = new List<FormattedText> { Text(L.Culture.TwoLetterISOLanguageName is "ja" or "zh" or "ko" ? $"{L.MonthDay(day)} ({day.ToString("ddd", L.Culture)})" : $"{day.ToString("ddd", L.Culture)}, {L.MonthDay(day)}", 11.5, Brush("Brush.TextPrimary", "#F0E6D2"), FontWeight.SemiBold) };
        void Add(List<DayPoint> points, string? label, IBrush brush)
        {
            if (points.FirstOrDefault(p => p.Day == day) is not { } p) return;
            lines.Add(Text((compare.Count > 0 && !string.IsNullOrEmpty(label) ? label + ": " : "") + Percent(p.Value), 11.5, brush));
            if (!string.IsNullOrEmpty(p.Detail)) lines.Add(Text(p.Detail, 11, muted));
        }
        Add(main, Label, gold);
        Add(compare, CompareLabel, teal);
        var width = lines.Max(t => t.Width) + 16;
        var height = lines.Sum(t => t.Height + 2) + 10;
        var left = x + 12 + width > Bounds.Width ? x - 12 - width : x + 12;
        var box = new Rect(Math.Max(0, left), Top + 4, width, height);
        context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 5, 5);
        var y = box.Top + 5;
        foreach (var t in lines)
        {
            context.DrawText(t, new Point(box.Left + 8, y));
            y += t.Height + 2;
        }
    }
}

/// <summary>
/// A head-to-head win rate as a bar growing from 50% to the value: green when the champion wins the matchup, red when it
/// loses. The full width is ±<see cref="Spread"/> around 50%. Faded under <see cref="FewGames"/> games, when the rate
/// says little yet.
/// </summary>
public sealed class WinRateBar : Control
{
    /// <summary>Fewer games than this and the rate is drawn faded.</summary>
    public const int FewGames = 5;

    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<WinRateBar, double>(nameof(Value), 0.5);
    public static readonly StyledProperty<double> SpreadProperty = AvaloniaProperty.Register<WinRateBar, double>(nameof(Spread), 0.15);
    public static readonly StyledProperty<int> GamesProperty = AvaloniaProperty.Register<WinRateBar, int>(nameof(Games), int.MaxValue);

    static WinRateBar()
    {
        AffectsRender<WinRateBar>(ValueProperty, SpreadProperty, GamesProperty);
    }

    public WinRateBar()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Spread
    {
        get => GetValue(SpreadProperty);
        set => SetValue(SpreadProperty, value);
    }

    /// <summary>How many games the rate is from (unset: enough).</summary>
    public int Games
    {
        get => GetValue(GamesProperty);
        set => SetValue(GamesProperty, value);
    }

    /// <summary>Whether the rate is from too few games to say much.</summary>
    public bool IsFaded => Games < FewGames;

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, 8);

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Math.Min(Bounds.Height, 8);
        var top = (Bounds.Height - h) / 2;
        context.DrawRectangle(Brush("Brush.SurfaceSunken", "#10151B"), null, new Rect(0, top, w, h), h / 2, h / 2);
        var mid = w / 2;
        if (double.IsFinite(Value))
        {
            var offset = Math.Clamp((Value - 0.5) / Spread, -1, 1) * (w / 2);
            var rect = offset >= 0 ? new Rect(mid, top, Math.Max(2, offset), h) : new Rect(mid + offset, top, -offset, h);
            using var faded = context.PushOpacity(IsFaded ? 0.35 : 1);
            context.DrawRectangle(Brush(Value >= 0.5 ? "Brush.Good" : "Brush.Bad", Value >= 0.5 ? "#3FB68B" : "#E05555"), null, rect, 2, 2);
        }
        context.DrawLine(new Pen(Brush("Brush.TextMuted", "#7D7A70"), 1), new Point(mid, top - 2), new Point(mid, top + h + 2));
    }
}
