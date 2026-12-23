using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace RosterControl.UI.Controls;

/// <summary>
/// A mark on a <see cref="PurseChart"/>'s line (a kill, an assist, a death) at its time and the gold on hand then; or,
/// with <see cref="OnStrip"/>, along the strip at the bottom (an epic monster, a tower). <see cref="Flag"/>: a death holding
/// enough for the next item, ringed in gold.
/// </summary>
public sealed record PurseMark(double T, double Gold, EventShape Shape, bool? Good, string Detail, bool Flag = false, bool OnStrip = false, bool Big = false);

/// <summary>
/// A trip to the shop on a <see cref="PurseChart"/>: when, the gold on hand before (the top of the drop), the icon of the
/// best item bought (null: parts only, a small dot), and its line for the hover box. <see cref="Flag"/>: left the shop
/// with enough for the next item, ringed in gold.
/// </summary>
public sealed record PurseStopMark(double T, double Gold, string? IconUrl, string Detail, bool Flag = false);

/// <summary>
/// A game's gold on hand over time: your line (gold) falling at each trip to the shop, your lane opponent's beside it
/// (faint), the shops' item icons along the top, kills, assists and deaths on the line, and epic monsters and towers along
/// the bottom. Pointing at a mark or an icon shows its line; anywhere else, the gold on hand then. Sized by its container.
/// </summary>
public sealed class PurseChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<TrendPoint>?> PointsProperty =
        AvaloniaProperty.Register<PurseChart, IReadOnlyList<TrendPoint>?>(nameof(Points));

    public static readonly StyledProperty<IReadOnlyList<TrendPoint>?> ComparePointsProperty =
        AvaloniaProperty.Register<PurseChart, IReadOnlyList<TrendPoint>?>(nameof(ComparePoints));

    public static readonly StyledProperty<IReadOnlyList<PurseMark>?> MarksProperty =
        AvaloniaProperty.Register<PurseChart, IReadOnlyList<PurseMark>?>(nameof(Marks));

    public static readonly StyledProperty<IReadOnlyList<PurseStopMark>?> StopsProperty =
        AvaloniaProperty.Register<PurseChart, IReadOnlyList<PurseStopMark>?>(nameof(Stops));

    /// <summary>The game's length in seconds (the axis's end).</summary>
    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<PurseChart, double>(nameof(Duration), 1800);

    private const double Right = 10, IconRow = 24, IconSize = 18, StripHeight = 16, AxisHeight = 18, Pad = 4;
    private (int Kind, int Index) _hover = (-1, -1);
    private readonly Dictionary<string, Bitmap?> _icons = [];

    static PurseChart()
    {
        AffectsRender<PurseChart>(PointsProperty, ComparePointsProperty, MarksProperty, StopsProperty, DurationProperty);
    }

    public PurseChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<TrendPoint>? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public IReadOnlyList<TrendPoint>? ComparePoints { get => GetValue(ComparePointsProperty); set => SetValue(ComparePointsProperty, value); }
    public IReadOnlyList<PurseMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }
    public IReadOnlyList<PurseStopMark>? Stops { get => GetValue(StopsProperty); set => SetValue(StopsProperty, value); }
    public double Duration { get => GetValue(DurationProperty); set => SetValue(DurationProperty, value); }

    /// <summary>The hover box's text (empty: none); exposed for tests.</summary>
    public string HoverText => Hovered() ?? "";

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PointsProperty || change.Property == MarksProperty || change.Property == StopsProperty) _hover = (-1, -1);
        if (change.Property == StopsProperty) LoadIcons();
    }

    private void LoadIcons()
    {
        if (AssetImage.Images is not { } images) return;
        foreach (var url in (Stops ?? []).Select(s => s.IconUrl).OfType<string>().Distinct())
        {
            if (_icons.ContainsKey(url)) continue;
            if (images.TryGet(url, 48, false) is { } ready) { _icons[url] = ready; continue; }
            _icons[url] = null;
            _ = images.GetAsync(url, 48, false).ContinueWith(t =>
            {
                if (t.Result is null) return;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { _icons[url] = t.Result; InvalidateVisual(); });
            }, TaskScheduler.Default);
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 200 : Math.Min(availableSize.Height, 220));

    private static List<TrendPoint> Clean(IReadOnlyList<TrendPoint>? points) =>
        (points ?? []).Where(p => double.IsFinite(p.X) && double.IsFinite(p.Y)).ToList();

    private sealed record Frame(double Left, double Width, double Top, double Height, double Max, double Step)
    {
        public double X(double t, double duration) => Left + Math.Clamp(t / Math.Max(60, duration), 0, 1) * Width;
        public double Y(double gold) => Top + Height - Math.Clamp(gold / Max, 0, 1) * Height;
        public double StripY => Top + Height + StripHeight / 2 + 2;
    }

    private Frame Layout()
    {
        var all = Clean(Points).Concat(Clean(ComparePoints)).Select(p => p.Y).DefaultIfEmpty(0).Max();
        var (_, max, step) = LevelChart.NiceRange(0, Math.Max(1000, all));
        var muted = ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70");
        var left = Enumerable.Range(0, (int)Math.Round(max / step) + 1).Select(i => ChartInk.Text(Gold(i * step), 10.5, muted).Width).DefaultIfEmpty(20).Max() + 10;
        left = Math.Min(left, Bounds.Width / 3);
        var top = IconRow + Pad;
        var height = Math.Max(20, Bounds.Height - top - StripHeight - AxisHeight - 4);
        return new Frame(left, Math.Max(20, Bounds.Width - left - Right), top, height, max, step);
    }

    private static string Gold(double v) => v >= 1000 ? (v / 1000).ToString("0.#", L.Culture) + "k" : v.ToString("0", L.Culture);

    /// <summary>Icons that would overlap the one before are shown as a small dot.</summary>
    private List<(PurseStopMark Stop, double X, bool Icon)> IconSlots(Frame f)
    {
        var slots = new List<(PurseStopMark, double, bool)>();
        var lastIcon = double.NegativeInfinity;
        foreach (var s in Stops ?? [])
        {
            var x = f.X(s.T, Duration);
            var icon = s.IconUrl is not null && x - lastIcon >= IconSize + 2;
            if (icon) lastIcon = x;
            slots.Add((s, x, icon));
        }
        return slots;
    }

    private string? Hovered()
    {
        var (kind, index) = _hover;
        return kind switch
        {
            0 when Stops is { } s && index < s.Count => s[index].Detail,
            1 when Marks is { } m && index < m.Count => m[index].Detail,
            2 when Clean(Points) is var p && index < p.Count => p[index].Detail,
            _ => null,
        };
    }

    protected override void HoverAt(Point position)
    {
        var hover = (-1, -1);
        if (Bounds.Width >= 60 && Clean(Points).Count > 0)
        {
            var f = Layout();
            double best = 12;
            // An item icon (top row), or a stop's drop on the line.
            var slots = IconSlots(f);
            for (var i = 0; i < slots.Count; i++)
            {
                var dx = Math.Abs(slots[i].X - position.X);
                var onRow = position.Y <= IconRow + Pad;
                var dy = Math.Abs(f.Y(slots[i].Stop.Gold) - position.Y);
                var d = onRow ? dx : Math.Max(dx, dy);
                if (d < best) { best = d; hover = (0, i); }
            }
            var marks = Marks ?? [];
            for (var i = 0; i < marks.Count; i++)
            {
                var m = marks[i];
                var y = m.OnStrip ? f.StripY : f.Y(m.Gold);
                var d = Math.Max(Math.Abs(f.X(m.T, Duration) - position.X), Math.Abs(y - position.Y));
                if (d < best) { best = d; hover = (1, i); }
            }
            if (hover.Item1 < 0 && position.X >= f.Left - 4)
            {
                var points = Clean(Points);
                var nearest = points.Select((p, i) => (D: Math.Abs(f.X(p.X, Duration) - position.X), i)).MinBy(p => p.D);
                if (nearest.D < 30) hover = (2, nearest.i);
            }
        }
        if (hover == _hover) return;
        _hover = hover;
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_hover.Kind < 0) return;
        _hover = (-1, -1);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var muted = ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70");
        var points = Clean(Points);
        if (Bounds.Width < 60 || Bounds.Height < 60) return;
        if (points.Count == 0)
        {
            var empty = ChartInk.Text(L.T("No numbers yet."), 12, muted);
            context.DrawText(empty, new Point((Bounds.Width - empty.Width) / 2, (Bounds.Height - empty.Height) / 2));
            return;
        }
        var f = Layout();
        var surface = ChartInk.Brush(this, "Brush.Surface", "#0C131D");
        var gold = ChartInk.Brush(this, "Brush.Gold", "#C8AA6E");
        var good = ChartInk.Brush(this, "Brush.Good", "#3FB68B");
        var bad = ChartInk.Brush(this, "Brush.Bad", "#E05555");
        var grid = new Pen(ChartInk.Brush(this, "Brush.BorderSubtle", "#2A2E35"), 1);
        var bottom = f.Top + f.Height;

        // Gold grid with labels on the left.
        for (var v = 0.0; v <= f.Max + f.Step / 2; v += f.Step)
        {
            var y = f.Y(v);
            context.DrawLine(grid, new Point(f.Left, y), new Point(f.Left + f.Width, y));
            var label = ChartInk.Text(Gold(v), 10.5, muted);
            context.DrawText(label, new Point(f.Left - 6 - label.Width, y - label.Height / 2));
        }
        // Minutes under the strip: every 5 (10 in long games).
        var minutes = Math.Max(1, Duration / 60);
        var stepMinutes = minutes > 40 ? 10 : 5;
        var axisTop = bottom + StripHeight + 4;
        context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.Border", "#3C3C41"), 1), new Point(f.Left, bottom), new Point(f.Left + f.Width, bottom));
        for (var m = 0; m <= minutes; m += stepMinutes)
        {
            var x = f.X(m * 60, Duration);
            context.DrawLine(grid, new Point(x, f.Top), new Point(x, bottom + StripHeight));
            var t = ChartInk.Text(m.ToString(L.Culture) + ":00", 10.5, muted);
            context.DrawText(t, new Point(Math.Max(f.Left - 4, Math.Min(x - t.Width / 2, Bounds.Width - t.Width)), axisTop + 1));
        }

        // The lane opponent's line (faint), then yours over it.
        var compare = Clean(ComparePoints);
        if (compare.Count > 1)
        {
            var faint = new Pen(ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70"), 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, faint, Line(compare, f));
        }
        var fill = Line(points, f, close: true);
        if (gold is ISolidColorBrush g)
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x22, g.Color.R, g.Color.G, g.Color.B)), null, fill);
        context.DrawGeometry(null, new Pen(gold, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Line(points, f));

        // Shops: a faint line from the icon down to the drop, the icon (or a dot for parts only), gold ring when flagged.
        var flag = gold;
        var slots = IconSlots(f);
        for (var i = 0; i < slots.Count; i++)
        {
            var (stop, x, icon) = slots[i];
            var lit = _hover == (0, i);
            var y = f.Y(stop.Gold);
            context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.BorderStrong", "#5B5A56"), 1, new DashStyle([2, 3], 0)), new Point(x, IconRow), new Point(x, y));
            if (icon && stop.IconUrl is { } url && _icons.GetValueOrDefault(url) is { } bitmap)
            {
                var rect = new Rect(x - IconSize / 2, Pad + (IconRow - IconSize) / 2, IconSize, IconSize);
                using (context.PushClip(new RoundedRect(rect, 4)))
                    context.DrawImage(bitmap, new Rect(bitmap.Size), rect);
                if (stop.Flag || lit)
                    context.DrawRectangle(null, new Pen(lit ? ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2") : flag, stop.Flag ? 2 : 1.5), rect.Inflate(1.5), 5, 5);
            }
            else
            {
                var at = new Point(x, Pad + IconRow / 2);
                context.DrawEllipse(stop.Flag ? flag : muted, new Pen(surface, 1.5), at, icon ? 5 : 3.5, icon ? 5 : 3.5);
                if (lit) context.DrawEllipse(null, new Pen(ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), 1.5), at, 7, 7);
            }
            context.DrawEllipse(stop.Flag ? flag : surface, new Pen(gold, 1.4), new Point(x, y), 3, 3);
        }

        // Marks on the line and along the strip.
        var marks = Marks ?? [];
        for (var i = 0; i < marks.Count; i++)
        {
            var m = marks[i];
            var at = new Point(f.X(m.T, Duration), m.OnStrip ? f.StripY : f.Y(m.Gold));
            var size = m.Big ? 5.5 : 4.2;
            var brush = m.Good switch { true => good, false => bad, _ => muted };
            if (m.Flag) context.DrawEllipse(null, new Pen(flag, 2), at, size + 3.5, size + 3.5);
            if (_hover == (1, i)) context.DrawEllipse(null, new Pen(ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), 1.5), at, size + 5.5, size + 5.5);
            EventTimeline.DrawMark(context, m.Shape, at, size, brush, surface);
        }

        // The hover box: a point on the line gets a guide and a dot.
        if (Hovered() is not { } text) return;
        double hx;
        double hy;
        if (_hover.Kind == 2)
        {
            var p = points[_hover.Index];
            hx = f.X(p.X, Duration);
            hy = f.Y(p.Y);
            context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.BorderStrong", "#5B5A56"), 1), new Point(hx, f.Top), new Point(hx, bottom));
            context.DrawEllipse(gold, null, new Point(hx, hy), 4.5, 4.5);
        }
        else if (_hover.Kind == 0)
        {
            // Under the icons, so the other trips stay in sight.
            hx = slots[_hover.Index].X;
            hy = double.NaN;
        }
        else
        {
            var m = marks[_hover.Index];
            hx = f.X(m.T, Duration);
            hy = m.OnStrip ? f.StripY - 40 : f.Y(m.Gold);
        }
        var formatted = ChartInk.Text(text, 11.5, ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"));
        formatted.MaxTextWidth = Math.Max(80, Math.Min(300, Bounds.Width - 20));
        var width = formatted.Width + 12;
        var height = formatted.Height + 8;
        var bx = hx + 10 + width > Bounds.Width ? Math.Max(0, hx - 10 - width) : hx + 10;
        var by = double.IsNaN(hy) ? IconRow + Pad + 4 : Math.Clamp(hy - height / 2, 0, Math.Max(0, Bounds.Height - height));
        var box = new Rect(bx, by, width, height);
        ChartInk.Box(this, context, box);
        context.DrawText(formatted, new Point(box.X + 6, box.Y + 4));
    }

    private StreamGeometry Line(List<TrendPoint> points, Frame f, bool close = false)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        var bottom = f.Top + f.Height;
        var first = new Point(f.X(points[0].X, Duration), f.Y(points[0].Y));
        g.BeginFigure(close ? new Point(first.X, bottom) : first, close);
        if (close) g.LineTo(first);
        foreach (var p in points.Skip(1)) g.LineTo(new Point(f.X(p.X, Duration), f.Y(p.Y)));
        if (close) g.LineTo(new Point(f.X(points[^1].X, Duration), bottom));
        g.EndFigure(close);
        return geometry;
    }
}
