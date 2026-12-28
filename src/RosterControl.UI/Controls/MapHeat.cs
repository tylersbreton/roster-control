using Avalonia;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>A heat map's cell: its column and row (from the top left), how hot it is (0–1) and its hover text.</summary>
public sealed record MapHeatCell(int Column, int Row, double Weight, string Detail);

/// <summary>
/// Where time was spent, over a map picture (an <see cref="AssetImage"/> under it in the same panel): square, the map dimmed,
/// a grid of <see cref="Cells"/> squares in one colour, stronger where more minute marks fell; the hovered cell outlined
/// with its text in a box.
/// </summary>
public sealed class MapHeat : HoverChart
{
    public static readonly StyledProperty<IReadOnlyList<MapHeatCell>?> HeatProperty =
        AvaloniaProperty.Register<MapHeat, IReadOnlyList<MapHeatCell>?>(nameof(Heat));

    public static readonly StyledProperty<int> CellsProperty = AvaloniaProperty.Register<MapHeat, int>(nameof(Cells), 24);

    private int _hover = -1;

    static MapHeat()
    {
        AffectsRender<MapHeat>(HeatProperty, CellsProperty);
    }

    public MapHeat()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<MapHeatCell>? Heat { get => GetValue(HeatProperty); set => SetValue(HeatProperty, value); }
    public int Cells { get => GetValue(CellsProperty); set => SetValue(CellsProperty, value); }

    /// <summary>The cell under the pointer (-1: none), for tests.</summary>
    public int HoverIndex => _hover;

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(double.IsInfinity(availableSize.Width) ? 360 : availableSize.Width, double.IsInfinity(availableSize.Height) ? double.MaxValue : availableSize.Height);
        return new Size(side, side);
    }

    protected override void HoverAt(Point p)
    {
        var size = Bounds.Width / Math.Max(1, Cells);
        var (column, row) = ((int)(p.X / size), (int)(p.Y / size));
        var cells = Heat ?? [];
        var hover = -1;
        for (var i = 0; i < cells.Count; i++)
            if (cells[i].Column == column && cells[i].Row == row) { hover = i; break; }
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
        if (w <= 0 || h <= 0) return;
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x77, 0, 0, 0)), null, new Rect(0, 0, w, h), 6, 6);
        var size = w / Math.Max(1, Cells);
        var hot = ChartInk.Brush(this, "Brush.Series1", "#338CED") is ISolidColorBrush b ? b.Color : Color.Parse("#338CED");
        var cells = Heat ?? [];
        foreach (var c in cells)
        {
            var alpha = (byte)Math.Round(255 * (0.25 + 0.7 * Math.Clamp(c.Weight, 0, 1)));
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(alpha, hot.R, hot.G, hot.B)), null,
                new Rect(c.Column * size + 1, c.Row * size + 1, Math.Max(1, size - 2), Math.Max(1, size - 2)), 2, 2);
        }
        if (_hover < 0 || _hover >= cells.Count) return;
        var cell = cells[_hover];
        var at = new Rect(cell.Column * size, cell.Row * size, size, size);
        var ink = ChartInk.Brush(this, "Brush.TextPrimary", "#F0E6D2");
        context.DrawRectangle(null, new Pen(ink, 2), at, 2, 2);
        var text = ChartInk.Text(cell.Detail, 11.5, ink);
        var box = new Rect(0, 0, text.Width + 12, text.Height + 8);
        var x = at.Right + 6 + box.Width > w ? at.X - 6 - box.Width : at.Right + 6;
        var y = Math.Clamp(at.Center.Y - box.Height / 2, 0, Math.Max(0, h - box.Height));
        box = box.WithX(Math.Max(0, x)).WithY(y);
        ChartInk.Box(this, context, box);
        context.DrawText(text, new Point(box.X + 6, box.Y + 4));
    }
}
