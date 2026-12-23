using Avalonia;
using Avalonia.Controls;

namespace RosterControl.UI.Controls;

/// <summary>
/// Two children side by side when there's room (at least <see cref="WideAt"/> wide), the first taking
/// <see cref="Share"/> of the width; stacked one above the other when narrower. Hidden children take no space.
/// </summary>
public sealed class SideBySide : Panel
{
    public static readonly StyledProperty<double> WideAtProperty =
        AvaloniaProperty.Register<SideBySide, double>(nameof(WideAt), 760);

    public static readonly StyledProperty<double> ShareProperty =
        AvaloniaProperty.Register<SideBySide, double>(nameof(Share), 0.5);

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<SideBySide, double>(nameof(Spacing), 16);

    static SideBySide() => AffectsMeasure<SideBySide>(WideAtProperty, ShareProperty, SpacingProperty);

    public double WideAt { get => GetValue(WideAtProperty); set => SetValue(WideAtProperty, value); }
    public double Share { get => GetValue(ShareProperty); set => SetValue(ShareProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private List<Control> Shown() => Children.Where(c => c.IsVisible).ToList();

    private bool IsWide(double width, int shown) => shown == 2 && !double.IsInfinity(width) && width >= WideAt;

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown();
        foreach (var hidden in Children.Where(c => !c.IsVisible)) hidden.Measure(default);
        if (IsWide(availableSize.Width, shown.Count))
        {
            var (first, second) = Widths(availableSize.Width);
            shown[0].Measure(new Size(first, availableSize.Height));
            shown[1].Measure(new Size(second, availableSize.Height));
            return new Size(availableSize.Width, Math.Max(shown[0].DesiredSize.Height, shown[1].DesiredSize.Height));
        }
        double width = 0, height = 0;
        foreach (var child in shown)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }
        if (shown.Count > 1) height += Spacing * (shown.Count - 1);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown();
        if (IsWide(finalSize.Width, shown.Count))
        {
            var (first, second) = Widths(finalSize.Width);
            shown[0].Arrange(new Rect(0, 0, first, finalSize.Height));
            shown[1].Arrange(new Rect(finalSize.Width - second, 0, second, finalSize.Height));
            return finalSize;
        }
        double top = 0;
        foreach (var child in shown)
        {
            child.Arrange(new Rect(0, top, finalSize.Width, child.DesiredSize.Height));
            top += child.DesiredSize.Height + Spacing;
        }
        return finalSize;
    }

    private (double First, double Second) Widths(double width)
    {
        var room = Math.Max(0, width - Spacing);
        var first = Math.Round(room * Math.Clamp(Share, 0.1, 0.9));
        return (first, room - first);
    }
}
