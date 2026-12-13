using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>
/// A small line without axes, scaled to its own values (a row's trend, e.g. a champion's win rate over the patch), with a
/// dot on the newest value. The row around it says the numbers.
/// </summary>
public sealed class Sparkline : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<Sparkline, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sparkline, IBrush?>(nameof(Stroke));

    static Sparkline()
    {
        AffectsRender<Sparkline>(ValuesProperty, StrokeProperty);
    }

    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 80 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 24 : availableSize.Height);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var values = (Values ?? []).Where(double.IsFinite).ToList();
        if (values.Count < 2 || Stroke is not { } brush) return;
        const double pad = 3;
        var w = Math.Max(1, Bounds.Width - pad * 2);
        var h = Math.Max(1, Bounds.Height - pad * 2);
        var (min, max) = (values.Min(), values.Max());
        var span = max - min > 1e-9 ? max - min : 1;
        Point At(int i) => new(pad + i * w / (values.Count - 1), pad + h - (max - min > 1e-9 ? (values[i] - min) / span * h : h / 2));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(0), false);
            for (var i = 1; i < values.Count; i++) g.LineTo(At(i));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        context.DrawEllipse(brush, null, At(values.Count - 1), 2.6, 2.6);
    }
}
