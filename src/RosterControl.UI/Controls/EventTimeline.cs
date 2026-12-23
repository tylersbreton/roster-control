using Avalonia;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>How a mark on an <see cref="EventTimeline"/> is drawn.</summary>
public enum EventShape
{
    Dot,
    Ring,
    Cross,
    Diamond,
    Square,
    Triangle,
}

/// <summary>One mark: when (seconds), its shape, whether it went your way (null: neither, drawn in the row's colour), and its line for the hover box.</summary>
/// <param name="Big">Drawn larger (Baron, the Elder, an inhibitor).</param>
public sealed record EventMark(double T, EventShape Shape, bool? Good, string Detail, bool Big = false);

/// <summary>A row of an <see cref="EventTimeline"/>: its name and its marks; <see cref="Slot"/> colours its neutral marks.</summary>
public sealed record EventRow(string Label, IReadOnlyList<EventMark> Marks, int Slot = 0);

/// <summary>
/// A game on one time axis: a row per kind of event (kills, deaths, objectives, items, levels), each a mark at its time,
/// green when it went your way and red when it didn't, with a shape per kind so colour isn't the only cue. Hovering or
/// tapping a mark shows its line. Grows to fit its rows.
/// </summary>
public sealed class EventTimeline : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<EventRow>?> RowsProperty =
        AvaloniaProperty.Register<EventTimeline, IReadOnlyList<EventRow>?>(nameof(Rows));

    /// <summary>The game's length in seconds (the axis's end).</summary>
    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<EventTimeline, double>(nameof(Duration), 1800);

    private const double RowHeight = 24, AxisHeight = 18, Gap = 10, Pad = 6;
    private (int Row, int Mark) _hover = (-1, -1);

    static EventTimeline()
    {
        AffectsRender<EventTimeline>(RowsProperty, DurationProperty);
        AffectsMeasure<EventTimeline>(RowsProperty);
    }

    public EventTimeline()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<EventRow>? Rows
    {
        get => GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    /// <summary>The hovered mark's line (empty: none); exposed for tests.</summary>
    public string HoverText => Hovered?.Detail ?? "";

    private EventMark? Hovered => _hover.Row >= 0 && _hover.Row < AllRows.Count && _hover.Mark < AllRows[_hover.Row].Marks.Count
        ? AllRows[_hover.Row].Marks[_hover.Mark] : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // New rows: the old hover points at nothing.
        if (change.Property == RowsProperty) _hover = (-1, -1);
    }

    private IReadOnlyList<EventRow> AllRows => Rows ?? [];

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, AllRows.Count == 0 ? 0 : AllRows.Count * RowHeight + AxisHeight + 2);

    private double LabelWidth(IBrush ink) =>
        Math.Min(AllRows.Select(r => ChartInk.Text(r.Label, 11.5, ink).Width).DefaultIfEmpty(0).Max(), Bounds.Width * 0.3);

    private (double Left, double Width) Plot(double labelWidth)
    {
        var left = labelWidth + Gap + Pad;
        return (left, Math.Max(20, Bounds.Width - left - Pad));
    }

    private double X(double t, double left, double width) => left + Math.Clamp(t / Math.Max(60, Duration), 0, 1) * width;

    protected override void HoverAt(Point position)
    {
        var rows = AllRows;
        var row = (int)Math.Floor(position.Y / RowHeight);
        var hover = (-1, -1);
        if (row >= 0 && row < rows.Count && rows[row].Marks.Count > 0)
        {
            var (left, width) = Plot(LabelWidth(Brushes.Black));
            var nearest = rows[row].Marks.Select((m, i) => (Distance: Math.Abs(X(m.T, left, width) - position.X), i)).MinBy(m => m.Distance);
            if (nearest.Distance <= 12) hover = (row, nearest.i);
        }
        if (hover == _hover) return;
        _hover = hover;
        InvalidateVisual();
    }

    protected override void ClearHover()
    {
        if (_hover.Row < 0) return;
        _hover = (-1, -1);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rows = AllRows;
        if (rows.Count == 0) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var secondary = ChartInk.Brush(this, "Brush.TextSecondary", "#A09B8C");
        var muted = ChartInk.Brush(this, "Brush.TextMuted", "#7D7A70");
        var good = ChartInk.Brush(this, "Brush.Good", "#3FB68B");
        var bad = ChartInk.Brush(this, "Brush.Bad", "#E05555");
        var surface = ChartInk.Brush(this, "Brush.Surface", "#0C131D");
        var labelWidth = LabelWidth(secondary);
        var (left, width) = Plot(labelWidth);
        var bottom = rows.Count * RowHeight;

        // Minute lines: every 5 minutes (10 in long games), labelled under the rows.
        var minutes = Math.Max(1, Duration / 60);
        var step = minutes > 40 ? 10 : 5;
        var grid = new Pen(ChartInk.Brush(this, "Brush.BorderSubtle", "#2A2E35"), 1);
        for (var m = 0; m <= minutes; m += step)
        {
            var x = X(m * 60, left, width);
            context.DrawLine(grid, new Point(x, 0), new Point(x, bottom));
            var t = ChartInk.Text(m.ToString(L.Culture) + ":00", 10.5, muted);
            context.DrawText(t, new Point(Math.Max(left - 4, Math.Min(x - t.Width / 2, Bounds.Width - t.Width)), bottom + 3));
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var mid = r * RowHeight + RowHeight / 2;
            var label = ChartInk.Text(rows[r].Label, 11.5, secondary);
            using (context.PushClip(new Rect(0, r * RowHeight, labelWidth, RowHeight)))
                context.DrawText(label, new Point(labelWidth - Math.Min(label.Width, labelWidth), mid - label.Height / 2));
            context.DrawLine(new Pen(ChartInk.Brush(this, "Brush.Border", "#3C3C41"), 1), new Point(left, mid), new Point(left + width, mid));
            var neutral = ChartInk.Series(this, rows[r].Slot);
            for (var i = 0; i < rows[r].Marks.Count; i++)
            {
                var mark = rows[r].Marks[i];
                var brush = mark.Good switch { true => good, false => bad, _ => neutral };
                var size = mark.Big ? 6.5 : 4.5;
                var at = new Point(X(mark.T, left, width), mid);
                if (_hover == (r, i)) context.DrawEllipse(null, new Pen(ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), 1.5), at, size + 3.5, size + 3.5);
                DrawMark(context, mark.Shape, at, size, brush, surface);
            }
        }

        if (Hovered is { } hovered) DrawDetails(context, hovered, X(hovered.T, left, width), _hover.Row);
    }

    /// <summary>The mark with a thin ring in the surface colour, so close marks stay apart.</summary>
    internal static void DrawMark(DrawingContext context, EventShape shape, Point at, double size, IBrush brush, IBrush surface)
    {
        var ring = new Pen(surface, 1.5);
        switch (shape)
        {
            case EventShape.Dot:
                context.DrawEllipse(brush, ring, at, size, size);
                break;
            case EventShape.Ring:
                context.DrawEllipse(null, new Pen(brush, 2), at, size - 0.5, size - 0.5);
                break;
            case EventShape.Cross:
                var pen = new Pen(brush, 2.4, lineCap: PenLineCap.Round);
                context.DrawLine(pen, new Point(at.X - size, at.Y - size), new Point(at.X + size, at.Y + size));
                context.DrawLine(pen, new Point(at.X - size, at.Y + size), new Point(at.X + size, at.Y - size));
                break;
            case EventShape.Square:
                context.DrawRectangle(brush, ring, new Rect(at.X - size, at.Y - size, size * 2, size * 2), 1.5, 1.5);
                break;
            default:
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    if (shape == EventShape.Diamond)
                    {
                        var d = size * 1.25;
                        g.BeginFigure(new Point(at.X, at.Y - d), true);
                        g.LineTo(new Point(at.X + d, at.Y));
                        g.LineTo(new Point(at.X, at.Y + d));
                        g.LineTo(new Point(at.X - d, at.Y));
                    }
                    else
                    {
                        var d = size * 1.2;
                        g.BeginFigure(new Point(at.X, at.Y - d), true);
                        g.LineTo(new Point(at.X + d, at.Y + d * 0.8));
                        g.LineTo(new Point(at.X - d, at.Y + d * 0.8));
                    }
                    g.EndFigure(true);
                }
                context.DrawGeometry(brush, ring, geometry);
                break;
        }
    }

    private void DrawDetails(DrawingContext context, EventMark mark, double x, int row)
    {
        var text = ChartInk.Text(mark.Detail, 11.5, ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2"), FontWeight.SemiBold);
        var width = Math.Min(text.Width + 16, Bounds.Width);
        var height = text.Height + 8;
        // Under the row, or above it near the bottom.
        var top = (row + 1) * RowHeight + 2;
        if (top + height > Bounds.Height) top = Math.Max(0, row * RowHeight - height - 2);
        var box = new Rect(Math.Clamp(x - width / 2, 0, Math.Max(0, Bounds.Width - width)), top, width, height);
        ChartInk.Box(this, context, box);
        context.DrawText(text, new Point(box.Left + 8, box.Top + 4));
    }
}
