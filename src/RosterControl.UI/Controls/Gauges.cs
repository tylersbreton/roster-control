using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>Colours and text shared by the small charts below.</summary>
internal static class ChartInk
{
    public static IBrush Brush(Control control, string key, string fallback) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    /// <summary>A chart series colour, in its fixed order (checked for colour blindness as neighbours).</summary>
    public static IBrush Series(Control control, int slot) => slot switch
    {
        1 => Brush(control, "Brush.Series2", "#E76624"),
        2 => Brush(control, "Brush.Series3", "#00A888"),
        3 => Brush(control, "Brush.Series4", "#D28E05"),
        4 => Brush(control, "Brush.Series5", "#E24D8B"),
        _ => Brush(control, "Brush.Series1", "#338CED"),
    };

    public static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    public static void Box(Control control, DrawingContext context, Rect box) =>
        context.DrawRectangle(Brush(control, "Brush.SurfaceElevated", "#1E2328"), new Pen(Brush(control, "Brush.Border", "#3C3C41"), 1), box, 5, 5);

    public static string Percent(double share) => (share * 100).ToString("0", L.Culture) + "%";
}

/// <summary>
/// You against them on one number, as the lead: from "level" in the middle the bar grows towards whoever is ahead (left
/// and green for you, right and red for them), as far as the lead is big: the whole half at <see cref="Spread"/> (a
/// share of the bigger number) or more. The row around it says the numbers.
/// </summary>
public sealed class LeadBar : Control
{
    public static readonly StyledProperty<double> MineProperty = AvaloniaProperty.Register<LeadBar, double>(nameof(Mine), double.NaN);
    public static readonly StyledProperty<double> TheirsProperty = AvaloniaProperty.Register<LeadBar, double>(nameof(Theirs), double.NaN);
    public static readonly StyledProperty<double> SpreadProperty = AvaloniaProperty.Register<LeadBar, double>(nameof(Spread), 0.25);

    /// <summary>When smaller wins (e.g. deaths): the lower number leads.</summary>
    public static readonly StyledProperty<bool> LowerIsBetterProperty = AvaloniaProperty.Register<LeadBar, bool>(nameof(LowerIsBetter));

    static LeadBar()
    {
        AffectsRender<LeadBar>(MineProperty, TheirsProperty, SpreadProperty, LowerIsBetterProperty);
    }

    public LeadBar()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Mine
    {
        get => GetValue(MineProperty);
        set => SetValue(MineProperty, value);
    }

    public double Theirs
    {
        get => GetValue(TheirsProperty);
        set => SetValue(TheirsProperty, value);
    }

    public double Spread
    {
        get => GetValue(SpreadProperty);
        set => SetValue(SpreadProperty, value);
    }

    public bool LowerIsBetter
    {
        get => GetValue(LowerIsBetterProperty);
        set => SetValue(LowerIsBetterProperty, value);
    }

    /// <summary>
    /// The lead from −1 (theirs, a whole half) to 1 (yours): the gap as a share of the bigger number, over
    /// <paramref name="spread"/>. 0 when level or a number is missing.
    /// </summary>
    public static double Lead(double mine, double theirs, double spread = 0.25, bool lowerIsBetter = false)
    {
        if (!double.IsFinite(mine) || !double.IsFinite(theirs)) return 0;
        var scale = Math.Max(Math.Abs(mine), Math.Abs(theirs));
        if (scale <= 0) return 0;
        var lead = (mine - theirs) / scale / Math.Max(1e-9, spread);
        if (Math.Abs(lead) < 1e-6) return 0;
        return Math.Clamp(lowerIsBetter ? -lead : lead, -1, 1);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        // Asks for little and stretches to what's around it (a tile, a row): it never widens a tile.
        new(Math.Min(60, availableSize.Width), double.IsNaN(Height) ? 6 : Height);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!double.IsFinite(Mine) || !double.IsFinite(Theirs)) return;
        var w = Bounds.Width;
        var h = Math.Min(Bounds.Height, 8);
        var top = (Bounds.Height - h) / 2;
        var mid = w / 2;
        context.DrawRectangle(ChartInk.Brush(this, "Brush.SurfaceSunken", "#10151B"), null, new Rect(0, top, w, h), h / 2, h / 2);
        var lead = Lead(Mine, Theirs, Spread, LowerIsBetter);
        if (lead != 0)
        {
            // Yours grows left (your side of the row), theirs right.
            var length = Math.Max(3, Math.Abs(lead) * mid);
            var rect = lead > 0 ? new Rect(mid - length, top, length, h) : new Rect(mid, top, length, h);
            context.DrawRectangle(lead > 0 ? ChartInk.Brush(this, "Brush.Good", "#3FB68B") : ChartInk.Brush(this, "Brush.Bad", "#E05555"), null, rect, h / 2, h / 2);
        }
        context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70"), 1), new Point(mid, top - 2), new Point(mid, top + h + 2));
    }
}

/// <summary>One part of a <see cref="SegmentedBar"/>.</summary>
/// <param name="Slot">Its colour, 0–4 in the series order; keep the same slot for the same thing everywhere.</param>
/// <param name="ValueText">The number in the hover box (the share is added); empty shows the share alone.</param>
/// <param name="Hex">The colour when the part has its own (a role's), else the series colour of <paramref name="Slot"/>.</param>
public sealed record BarSegment(string Label, double Value, int Slot, string ValueText = "", string? Hex = null);

/// <summary>
/// How a whole splits into parts (damage by type, CS by lane and jungle, games by role): one bar of coloured parts with
/// a small gap between them and a legend underneath giving each part's name and share, so colour is never the only
/// cue. Hovering or tapping a part shows its number. Grows to fit its legend.
/// </summary>
public sealed class SegmentedBar : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<BarSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<SegmentedBar, IReadOnlyList<BarSegment>?>(nameof(Segments));

    public static readonly StyledProperty<bool> ShowLegendProperty = AvaloniaProperty.Register<SegmentedBar, bool>(nameof(ShowLegend), true);

    private const double BarHeight = 10, LegendGap = 6, LegendRow = 18, Swatch = 8, ItemGap = 14;
    private int _hover = -1;

    static SegmentedBar()
    {
        AffectsRender<SegmentedBar>(SegmentsProperty, ShowLegendProperty);
        AffectsMeasure<SegmentedBar>(SegmentsProperty, ShowLegendProperty);
    }

    public SegmentedBar()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<BarSegment>? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public bool ShowLegend
    {
        get => GetValue(ShowLegendProperty);
        set => SetValue(ShowLegendProperty, value);
    }

    /// <summary>The part under the pointer or finger (−1 = none); exposed for tests.</summary>
    public int HoverIndex => _hover;

    private List<BarSegment> Parts => (Segments ?? []).Where(s => double.IsFinite(s.Value) && s.Value > 0).ToList();

    /// <summary>Each part's share of the whole (0 when there's nothing).</summary>
    public static double[] Shares(IReadOnlyList<BarSegment> parts)
    {
        var total = parts.Sum(p => p.Value);
        return parts.Select(p => total > 0 ? p.Value / total : 0).ToArray();
    }

    private IBrush Ink(BarSegment part) => part.Hex is { } hex ? RosterControl.UI.ViewModels.Palette.Hex(hex) : ChartInk.Series(this, part.Slot);

    private List<(FormattedText Text, double X, int Row)> Legend(double width, IReadOnlyList<BarSegment> parts, IBrush ink)
    {
        var shares = Shares(parts);
        var items = new List<(FormattedText, double, int)>();
        double x = 0;
        var row = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var text = ChartInk.Text(parts[i].Label + " " + ChartInk.Percent(shares[i]), 11.5, ink);
            var w = Swatch + 5 + text.Width;
            if (x > 0 && x + w > width) { x = 0; row++; }
            items.Add((text, x, row));
            x += w + ItemGap;
        }
        return items;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 240 : availableSize.Width;
        var parts = Parts;
        if (parts.Count == 0) return new Size(width, BarHeight);
        var rows = ShowLegend ? Legend(width, parts, Brushes.Black).Max(l => l.Row) + 1 : 0;
        return new Size(width, BarHeight + (rows > 0 ? LegendGap + rows * LegendRow : 0));
    }

    private List<Rect> Layout(IReadOnlyList<BarSegment> parts)
    {
        const double gap = 2;
        var shares = Shares(parts);
        var room = Math.Max(0, Bounds.Width - gap * (parts.Count - 1));
        var rects = new List<Rect>();
        double x = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var w = Math.Max(1, shares[i] * room);
            rects.Add(new Rect(x, 0, w, BarHeight));
            x += w + gap;
        }
        return rects;
    }

    protected override void HoverAt(Point position)
    {
        var hover = -1;
        if (position.Y <= BarHeight + LegendGap)
        {
            var rects = Layout(Parts);
            for (var i = 0; i < rects.Count; i++)
                if (position.X >= rects[i].Left - 1 && position.X <= rects[i].Right + 1) { hover = i; break; }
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
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var parts = Parts;
        if (parts.Count == 0)
        {
            context.DrawRectangle(ChartInk.Brush(this, "Brush.SurfaceSunken", "#10151B"), null, new Rect(0, 0, Bounds.Width, BarHeight), 4, 4);
            return;
        }
        var rects = Layout(parts);
        using (context.PushClip(new RoundedRect(new Rect(0, 0, Bounds.Width, BarHeight), 4)))
            for (var i = 0; i < parts.Count; i++)
            {
                var brush = Ink(parts[i]);
                context.DrawRectangle(brush, null, rects[i], 1.5, 1.5);
                if (_hover >= 0 && i != _hover)
                    context.FillRectangle(ChartInk.Brush(this, "Brush.ScrimSoft", "#99060A11"), rects[i]);
            }

        var secondary = ChartInk.Brush(this, "Brush.TextSecondary", "#A09B8C");
        if (ShowLegend)
        {
            var legend = Legend(Bounds.Width, parts, secondary);
            for (var i = 0; i < legend.Count; i++)
            {
                var (text, x, row) = legend[i];
                var y = BarHeight + LegendGap + row * LegendRow;
                context.DrawRectangle(Ink(parts[i]), null, new Rect(x, y + (LegendRow - Swatch) / 2 - 1, Swatch, Swatch), 2, 2);
                context.DrawText(text, new Point(x + Swatch + 5, y + (LegendRow - text.Height) / 2 - 1));
            }
        }

        if (_hover >= 0 && _hover < parts.Count) DrawDetails(context, parts[_hover], Shares(parts)[_hover], rects[_hover]);
    }

    private void DrawDetails(DrawingContext context, BarSegment part, double share, Rect under)
    {
        var value = part.ValueText.Length > 0 ? part.ValueText + " · " + ChartInk.Percent(share) : ChartInk.Percent(share);
        var text = ChartInk.Text(part.Label + ": " + value, 11.5, ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), FontWeight.SemiBold);
        var width = Math.Min(text.Width + 16, Bounds.Width);
        var box = new Rect(Math.Clamp(under.Center.X - width / 2, 0, Math.Max(0, Bounds.Width - width)), BarHeight + 3, width, text.Height + 8);
        ChartInk.Box(this, context, box);
        context.DrawText(text, new Point(box.Left + 8, box.Top + 4));
    }
}

/// <summary>
/// Progress towards one target as a ring, with the number in the middle (a goal: 7 of 10 wins). Teal, green once the
/// target is reached, unless given a <see cref="Stroke"/>.
/// </summary>
public sealed class ProgressRing : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Value));
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<ProgressRing, string?>(nameof(Text));
    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<ProgressRing, double>(nameof(Thickness), 6);

    /// <summary>The ring's colour (e.g. a goal's state); unset: teal, green once reached.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<ProgressRing, IBrush?>(nameof(Stroke));

    static ProgressRing()
    {
        AffectsRender<ProgressRing>(ValueProperty, TextProperty, ThicknessProperty, StrokeProperty);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public ProgressRing()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>How far along, 0–1 (more is shown as full).</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = double.IsNaN(Width) ? 56 : Width;
        return new Size(size, double.IsNaN(Height) ? size : Height);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        var t = Math.Min(Thickness, size / 4);
        var r = size / 2 - t / 2;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        context.DrawEllipse(null, new Pen(ChartInk.Brush(this, "Brush.SurfaceSunken", "#10151B"), t), c, r, r);
        var value = double.IsFinite(Value) ? Math.Clamp(Value, 0, 1) : 0;
        var brush = Stroke ?? (value >= 1 ? ChartInk.Brush(this, "Brush.Good", "#3FB68B") : ChartInk.Brush(this, "Brush.Teal", "#0AC8B9"));
        if (value >= 1) context.DrawEllipse(null, new Pen(brush, t), c, r, r);
        else if (value > 0)
        {
            var angle = Math.Max(value * 2 * Math.PI, 0.08);
            var start = new Point(c.X, c.Y - r);
            var end = new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(start, false);
                g.ArcTo(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise);
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(brush, t, lineCap: PenLineCap.Round), arc);
        }
        if (Text is { Length: > 0 } text)
        {
            var formatted = ChartInk.Text(text, Math.Max(10, size * 0.24), ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), FontWeight.SemiBold);
            context.DrawText(formatted, new Point(c.X - formatted.Width / 2, c.Y - formatted.Height / 2));
        }
    }
}

/// <summary>
/// A lead from zero as a bar: right and green when ahead, left and red when behind, the whole half at
/// <see cref="Range"/> (give rows in one list the same range so they compare). Faded under
/// <see cref="WinRateBar.FewGames"/> games.
/// </summary>
public sealed class DeltaBar : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<DeltaBar, double>(nameof(Value), double.NaN);
    public static readonly StyledProperty<double> RangeProperty = AvaloniaProperty.Register<DeltaBar, double>(nameof(Range), 1);
    public static readonly StyledProperty<int> GamesProperty = AvaloniaProperty.Register<DeltaBar, int>(nameof(Games), int.MaxValue);

    static DeltaBar()
    {
        AffectsRender<DeltaBar>(ValueProperty, RangeProperty, GamesProperty);
    }

    public DeltaBar()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Range
    {
        get => GetValue(RangeProperty);
        set => SetValue(RangeProperty, value);
    }

    public int Games
    {
        get => GetValue(GamesProperty);
        set => SetValue(GamesProperty, value);
    }

    /// <summary>A shared range for a list of leads: the furthest one, at least <paramref name="floor"/>.</summary>
    public static double RangeOf(IEnumerable<double> values, double floor) =>
        Math.Max(floor, values.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max());

    protected override Size MeasureOverride(Size availableSize) =>
        // Asks for little and stretches to its column.
        new(Math.Min(60, availableSize.Width), double.IsNaN(Height) ? 8 : Height);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Math.Min(Bounds.Height, 8);
        var top = (Bounds.Height - h) / 2;
        var mid = w / 2;
        context.DrawRectangle(ChartInk.Brush(this, "Brush.SurfaceSunken", "#10151B"), null, new Rect(0, top, w, h), h / 2, h / 2);
        if (double.IsFinite(Value) && Value != 0 && Range > 0)
        {
            var offset = Math.Clamp(Value / Range, -1, 1) * mid;
            var rect = offset > 0 ? new Rect(mid, top, Math.Max(3, offset), h) : new Rect(mid + Math.Min(-3, offset), top, Math.Max(3, -offset), h);
            using var faded = context.PushOpacity(Games < WinRateBar.FewGames ? 0.35 : 1);
            context.DrawRectangle(Value > 0 ? ChartInk.Brush(this, "Brush.Good", "#3FB68B") : ChartInk.Brush(this, "Brush.Bad", "#E05555"), null, rect, h / 2, h / 2);
        }
        context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70"), 1), new Point(mid, top - 2), new Point(mid, top + h + 2));
    }
}

/// <summary>One game on a <see cref="PipStrip"/>: won, lost or neither (a remake), with a line for the hover box.</summary>
public sealed record Pip(bool? Win, string Detail);

/// <summary>
/// Games in order as small squares, oldest first: filled green for a win, a red outline for a loss (so the shape tells
/// them apart too), grey for a remake. Hovering or tapping one shows its line. Shows the newest that fit.
/// </summary>
public sealed class PipStrip : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<Pip>?> PipsProperty = AvaloniaProperty.Register<PipStrip, IReadOnlyList<Pip>?>(nameof(Pips));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<PipStrip, double>(nameof(Size), 10);

    /// <summary>A column, oldest at the bottom (a day's games), instead of a row.</summary>
    public static readonly StyledProperty<bool> VerticalProperty = AvaloniaProperty.Register<PipStrip, bool>(nameof(Vertical));

    private const double Gap = 3;
    private int _hover = -1;

    static PipStrip()
    {
        AffectsRender<PipStrip>(PipsProperty, SizeProperty, VerticalProperty);
        AffectsMeasure<PipStrip>(PipsProperty, SizeProperty, VerticalProperty);
    }

    public PipStrip()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<Pip>? Pips
    {
        get => GetValue(PipsProperty);
        set => SetValue(PipsProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public bool Vertical
    {
        get => GetValue(VerticalProperty);
        set => SetValue(VerticalProperty, value);
    }

    private double Length => Vertical ? Bounds.Height : Bounds.Width;

    /// <summary>The pip under the pointer or finger (−1 = none); exposed for tests.</summary>
    public int HoverIndex => _hover;

    private int Count => Pips?.Count ?? 0;

    /// <summary>As many as fit (the newest kept), each <see cref="Size"/> wide.</summary>
    private int Shown(double width) => Math.Min(Count, Math.Max(1, (int)((width + Gap) / (Size + Gap))));

    protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize)
    {
        var want = Math.Max(0, Count * (Size + Gap) - Gap);
        if (Vertical) return new Avalonia.Size(Count == 0 ? 0 : Size, double.IsInfinity(availableSize.Height) ? want : Math.Min(want, availableSize.Height));
        var width = double.IsInfinity(availableSize.Width) ? want : Math.Min(want, availableSize.Width);
        return new Avalonia.Size(width, Count == 0 ? 0 : Size);
    }

    protected override void HoverAt(Point position)
    {
        var shown = Shown(Length);
        var (along, across) = Vertical ? (Bounds.Height - position.Y, position.X) : (position.X, position.Y);
        var i = (int)Math.Floor(along / (Size + Gap));
        var hover = i >= 0 && i < shown && across >= -4 && across <= Size + 4 ? Count - shown + i : -1;
        if (hover == _hover) return;
        _hover = hover;
        // A real tooltip: a box drawn here would sit under the rows below.
        var detail = hover >= 0 ? Pips![hover].Detail : "";
        ToolTip.SetTip(this, detail.Length > 0 ? detail : null);
        ToolTip.SetIsOpen(this, detail.Length > 0);
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_hover < 0) return;
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Pips is not { Count: > 0 } pips) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var good = ChartInk.Brush(this, "Brush.Good", "#3FB68B");
        var bad = ChartInk.Brush(this, "Brush.Bad", "#E05555");
        var grey = ChartInk.Brush(this, "Brush.BorderStrong", "#5B5A56");
        var shown = Shown(Length);
        var first = pips.Count - shown;
        for (var i = 0; i < shown; i++)
        {
            var pip = pips[first + i];
            var r = Vertical ? new Rect(0, Bounds.Height - Size - i * (Size + Gap), Size, Size) : new Rect(i * (Size + Gap), 0, Size, Size);
            if (first + i == _hover) context.DrawRectangle(null, new Pen(ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), 1.5), r.Inflate(2), 3, 3);
            switch (pip.Win)
            {
                case true: context.DrawRectangle(good, null, r, 2, 2); break;
                case false: context.DrawRectangle(null, new Pen(bad, 2), r.Deflate(1), 2, 2); break;
                default: context.DrawRectangle(grey, null, r.Deflate(Size / 4), 1, 1); break;
            }
        }
    }
}

/// <summary>One bar under a <see cref="PipStrip"/>'s square: a change (LP) or NaN for none, faded when it's an estimate.</summary>
public sealed record PipBar(double Value, string Detail, bool Faded = false);

/// <summary>
/// Small bars that line up under a <see cref="PipStrip"/> of the same <see cref="Size"/> (one per game): up and green
/// for a gain, down and red for a loss, from a zero line, all against the biggest. Hovering or tapping one shows its line.
/// </summary>
public sealed class PipBars : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<PipBar>?> BarsProperty = AvaloniaProperty.Register<PipBars, IReadOnlyList<PipBar>?>(nameof(Bars));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<PipBars, double>(nameof(Size), 10);

    private const double Gap = 3;
    private int _hover = -1;

    static PipBars()
    {
        AffectsRender<PipBars>(BarsProperty, SizeProperty);
        AffectsMeasure<PipBars>(BarsProperty, SizeProperty);
    }

    public PipBars()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<PipBar>? Bars
    {
        get => GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    public double Size
    {
        get => GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private int Count => Bars?.Count ?? 0;

    /// <summary>As many as fit, the newest kept (as the strip above does).</summary>
    private int Shown(double width) => Math.Min(Count, Math.Max(1, (int)((width + Gap) / (Size + Gap))));

    protected override Avalonia.Size MeasureOverride(Avalonia.Size availableSize)
    {
        var want = Math.Max(0, Count * (Size + Gap) - Gap);
        var width = double.IsInfinity(availableSize.Width) ? want : Math.Min(want, availableSize.Width);
        return new Avalonia.Size(width, Count == 0 ? 0 : double.IsNaN(Height) ? 32 : Height);
    }

    protected override void HoverAt(Point position)
    {
        var shown = Shown(Bounds.Width);
        var i = (int)Math.Floor(position.X / (Size + Gap));
        var hover = i >= 0 && i < shown ? Count - shown + i : -1;
        if (hover >= 0 && !double.IsFinite(Bars![hover].Value)) hover = -1;
        if (hover == _hover) return;
        _hover = hover;
        var detail = hover >= 0 ? Bars![hover].Detail : "";
        ToolTip.SetTip(this, detail.Length > 0 ? detail : null);
        ToolTip.SetIsOpen(this, detail.Length > 0);
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_hover < 0) return;
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bars is not { Count: > 0 } bars) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var values = bars.Select(b => b.Value).Where(double.IsFinite).ToList();
        if (values.Count == 0) return;
        var (max, min) = (Math.Max(0, values.Max()), Math.Min(0, values.Min()));
        var span = Math.Max(1e-9, max - min);
        var zero = Bounds.Height * max / span;
        var shown = Shown(Bounds.Width);
        var first = bars.Count - shown;
        context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.Border", "#3C3C41"), 1), new Point(0, zero), new Point(shown * (Size + Gap) - Gap, zero));
        var good = ChartInk.Brush(this, "Brush.Good", "#3FB68B");
        var bad = ChartInk.Brush(this, "Brush.Bad", "#E05555");
        for (var i = 0; i < shown; i++)
        {
            var bar = bars[first + i];
            if (!double.IsFinite(bar.Value) || bar.Value == 0) continue;
            var h = Math.Max(2, Math.Abs(bar.Value) / span * Bounds.Height);
            var x = i * (Size + Gap);
            var rect = bar.Value > 0 ? new Rect(x, zero - h, Size, h) : new Rect(x, zero, Size, h);
            using var faded = context.PushOpacity(bar.Faded ? 0.4 : first + i == _hover ? 1 : 0.85);
            context.DrawRectangle(bar.Value > 0 ? good : bad, null, rect, 2, 2);
        }
    }
}
