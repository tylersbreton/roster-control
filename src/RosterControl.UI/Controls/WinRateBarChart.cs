using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>One bar on a <see cref="WinRateBarChart"/>: a name, a win rate, and lines for the hover box.</summary>
/// <param name="Muted">Drawn quieter (e.g. a champion outside your roster).</param>
public sealed record WinRateBarItem(string Label, double Value, IReadOnlyList<string> Details, bool Muted = false);

/// <summary>
/// Win rates as bars growing from 50%: green past it, red short of it, a row each with the name on the left and the rate
/// on the right (so colour isn't the only cue). Hovering or tapping a row shows its details (e.g. the rate against each
/// enemy). Grows to fit its rows.
/// </summary>
public sealed class WinRateBarChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<WinRateBarItem>?> ItemsProperty =
        AvaloniaProperty.Register<WinRateBarChart, IReadOnlyList<WinRateBarItem>?>(nameof(Items));

    private const double RowHeight = 26, AxisHeight = 20, ValueWidth = 52, Gap = 10;
    private int _hover = -1;

    static WinRateBarChart()
    {
        AffectsRender<WinRateBarChart>(ItemsProperty);
        AffectsMeasure<WinRateBarChart>(ItemsProperty);
    }

    public WinRateBarChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<WinRateBarItem>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    /// <summary>The row under the pointer or finger (−1 = none); exposed for tests.</summary>
    public int HoverIndex => _hover;

    private IReadOnlyList<WinRateBarItem> Rows => Items ?? [];

    /// <summary>Tall enough for its rows, and for the biggest details box (a few rows with five enemies each).</summary>
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width,
            Rows.Count == 0 ? 0 : Math.Max(AxisHeight + Rows.Count * RowHeight + 4, (Rows.Max(r => r.Details.Count) + 1) * 18 + 14));

    protected override void HoverAt(Point position)
    {
        var row = (int)Math.Floor((position.Y - AxisHeight) / RowHeight);
        var hover = row >= 0 && row < Rows.Count ? row : -1;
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

    private IBrush Brush(string key, string fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : new SolidColorBrush(Color.Parse(fallback));

    private static FormattedText Text(string text, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);

    private static string Percent(double v) => (v * 100).ToString("0.0", L.Culture) + "%";

    /// <summary>How far either side of 50% the bars reach: the furthest value, rounded up to 5 points (at least 5).</summary>
    public static double Spread(IEnumerable<double> values) =>
        Math.Max(0.05, Math.Ceiling(values.Select(v => Math.Abs(v - 0.5)).DefaultIfEmpty(0).Max() * 20 - 1e-9) / 20);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rows = Rows;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (rows.Count == 0) return;
        var primary = Brush("Brush.TextPrimary", "#F0E6D2");
        var muted = Brush("Brush.TextMuted", "#7D7A70");
        var good = Brush("Brush.Good", "#3FB68B");
        var bad = Brush("Brush.Bad", "#E05555");

        var labels = rows.Select(r => Text(r.Label, 12.5, r.Muted ? muted : primary, r.Muted ? FontWeight.Normal : FontWeight.SemiBold)).ToList();
        var labelWidth = Math.Min(labels.Max(t => t.Width), Bounds.Width * 0.35);
        var left = labelWidth + Gap;
        var right = Bounds.Width - ValueWidth;
        var width = Math.Max(20, right - left - Gap);
        var mid = left + width / 2;
        var spread = Spread(rows.Select(r => r.Value));
        double X(double v) => mid + Math.Clamp((v - 0.5) / spread, -1, 1) * width / 2;

        // Axis: 50% in the middle, the spread either side.
        foreach (var v in new[] { 0.5 - spread, 0.5, 0.5 + spread })
        {
            var t = Text((v * 100).ToString("0", L.Culture) + "%", 10.5, muted);
            context.DrawText(t, new Point(Math.Clamp(X(v) - t.Width / 2, left - 4, right - t.Width), 2));
        }
        var axisPen = new Pen(Brush("Brush.BorderStrong", "#5B5A56"), 1, new DashStyle([3, 3], 0));
        context.DrawLine(axisPen, new Point(mid, AxisHeight - 2), new Point(mid, AxisHeight + rows.Count * RowHeight));

        for (var i = 0; i < rows.Count; i++)
        {
            var top = AxisHeight + i * RowHeight;
            if (i == _hover) context.FillRectangle(Brush("Brush.SurfaceHover", "#1C2530"), new Rect(0, top, Bounds.Width, RowHeight), 4);
            var label = labels[i];
            using (context.PushClip(new Rect(0, top, labelWidth, RowHeight)))
                context.DrawText(label, new Point(labelWidth - Math.Min(label.Width, labelWidth), top + (RowHeight - label.Height) / 2));
            var value = rows[i].Value;
            var x = X(value);
            var bar = new Rect(Math.Min(x, mid), top + 7, Math.Max(2, Math.Abs(x - mid)), RowHeight - 14);
            var brush = value >= 0.5 ? good : bad;
            context.DrawRectangle(brush, null, bar, 3, 3);
            var valueText = Text(Percent(value), 12, rows[i].Muted ? muted : primary, FontWeight.SemiBold);
            context.DrawText(valueText, new Point(Bounds.Width - valueText.Width, top + (RowHeight - valueText.Height) / 2));
        }

        if (_hover >= 0 && _hover < rows.Count) DrawDetails(context, rows[_hover], AxisHeight + (_hover + 1) * RowHeight, primary, muted);
    }

    private void DrawDetails(DrawingContext context, WinRateBarItem row, double below, IBrush primary, IBrush muted)
    {
        var lines = new List<FormattedText> { Text(row.Label + " · " + Percent(row.Value), 12, primary, FontWeight.SemiBold) };
        lines.AddRange(row.Details.Select(d => Text(d, 11.5, muted)));
        var width = Math.Min(lines.Max(t => t.Width) + 16, Bounds.Width);
        var height = lines.Sum(t => t.Height + 2) + 10;
        // Under the row, or above it when there's no room below.
        var top = below + 2 + height <= Bounds.Height ? below + 2 : Math.Max(0, below - RowHeight - 2 - height);
        var box = new Rect(Math.Max(0, Bounds.Width - width - ValueWidth), top, width, height);
        context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 5, 5);
        var y = box.Top + 5;
        foreach (var t in lines)
        {
            context.DrawText(t, new Point(box.Left + 8, y));
            y += t.Height + 2;
        }
    }
}
