using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using RosterControl.UI.ViewModels;

namespace RosterControl.UI.Controls;

/// <summary>One row on a <see cref="RowBarChart"/>.</summary>
/// <param name="Strong">Drawn bold (you, on a scoreboard).</param>
/// <param name="GroupStart">Starts a new group (the other team): a gap above it.</param>
public sealed record RowBarItem(string Label, double Value, string ValueText, string Detail, string ColorHex, bool Strong = false, bool GroupStart = false);

/// <summary>
/// Horizontal bars from zero, a row each with the name on the left and the value on the right (so colour isn't the only
/// cue): the players of a game by damage, gold or vision. Hovering or tapping a row shows its detail. Grows to fit its rows.
/// </summary>
public sealed class RowBarChart : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<RowBarItem>?> ItemsProperty =
        AvaloniaProperty.Register<RowBarChart, IReadOnlyList<RowBarItem>?>(nameof(Items));

    private const double RowHeight = 24, GroupGap = 10, ValueWidth = 58, Gap = 10;
    private int _hover = -1;

    static RowBarChart()
    {
        AffectsRender<RowBarChart>(ItemsProperty);
        AffectsMeasure<RowBarChart>(ItemsProperty);
    }

    public RowBarChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<RowBarItem>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    /// <summary>The row under the pointer or finger (−1 = none); exposed for tests.</summary>
    public int HoverIndex => _hover;

    private IReadOnlyList<RowBarItem> Rows => Items ?? [];

    /// <summary>Where each row starts: rows are <see cref="RowHeight"/> apart, with a gap before each new group.</summary>
    private List<double> Tops()
    {
        var tops = new List<double>(Rows.Count);
        var y = 0.0;
        for (var i = 0; i < Rows.Count; i++)
        {
            if (i > 0 && Rows[i].GroupStart) y += GroupGap;
            tops.Add(y);
            y += RowHeight;
        }
        return tops;
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, Rows.Count == 0 ? 0 : Tops()[^1] + RowHeight + 2);

    protected override void HoverAt(Point position)
    {
        var tops = Tops();
        var hover = tops.FindIndex(t => position.Y >= t && position.Y < t + RowHeight);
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

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rows = Rows;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (rows.Count == 0) return;
        var primary = Brush("Brush.TextPrimary", "#F0E6D2");
        var secondary = Brush("Brush.TextSecondary", "#A09B8C");
        var tops = Tops();

        var labels = rows.Select(r => Text(r.Label, 12, r.Strong ? primary : secondary, r.Strong ? FontWeight.Bold : FontWeight.Normal)).ToList();
        var labelWidth = Math.Min(labels.Max(t => t.Width), Bounds.Width * 0.35);
        var left = labelWidth + Gap;
        var width = Math.Max(20, Bounds.Width - ValueWidth - left - Gap);
        var max = Math.Max(1e-9, rows.Max(r => r.Value));

        for (var i = 0; i < rows.Count; i++)
        {
            var top = tops[i];
            var row = rows[i];
            if (i == _hover) context.FillRectangle(Brush("Brush.SurfaceHover", "#1C2530"), new Rect(0, top, Bounds.Width, RowHeight), 4);
            var label = labels[i];
            using (context.PushClip(new Rect(0, top, labelWidth, RowHeight)))
                context.DrawText(label, new Point(labelWidth - Math.Min(label.Width, labelWidth), top + (RowHeight - label.Height) / 2));
            var c = Palette.Themed(row.ColorHex);
            var fill = new SolidColorBrush(Color.FromArgb(row.Strong || i == _hover ? (byte)0xFF : (byte)0xB0, c.R, c.G, c.B));
            var length = Math.Max(2, Math.Clamp(row.Value / max, 0, 1) * width);
            context.DrawRectangle(fill, null, new Rect(left, top + 6, length, RowHeight - 12), 3, 3);
            var value = Text(row.ValueText, 12, row.Strong ? primary : secondary, FontWeight.SemiBold);
            context.DrawText(value, new Point(Bounds.Width - value.Width, top + (RowHeight - value.Height) / 2));
        }

        if (_hover >= 0 && _hover < rows.Count && rows[_hover].Detail.Length > 0)
        {
            var text = Text(rows[_hover].Detail, 11.5, primary);
            var boxWidth = Math.Min(text.Width + 16, Bounds.Width);
            var height = text.Height + 10;
            var below = tops[_hover] + RowHeight;
            var top = below + 2 + height <= Bounds.Height ? below + 2 : Math.Max(0, tops[_hover] - 2 - height);
            var box = new Rect(Math.Max(0, Bounds.Width - boxWidth - ValueWidth), top, boxWidth, height);
            context.DrawRectangle(Brush("Brush.SurfaceElevated", "#1E2328"), new Pen(Brush("Brush.Border", "#3C3C41"), 1), box, 5, 5);
            using (context.PushClip(box))
                context.DrawText(text, new Point(box.Left + 8, box.Top + 5));
        }
    }
}
