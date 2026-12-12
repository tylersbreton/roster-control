using Avalonia;
using Avalonia.Controls;

namespace RosterControl.UI.Controls;

/// <summary>
/// Children side by side in equal columns that fill the width exactly. A UniformGrid rounds each column's width, so
/// many columns can add up to a few pixels more than there is (the last ones then get clipped); here the column edges
/// are rounded instead.
/// </summary>
public sealed class EvenColumns : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Children.Count;
        if (count == 0) return default;
        var slot = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : availableSize.Width / count;
        double widest = 0, tallest = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(slot, availableSize.Height));
            widest = Math.Max(widest, child.DesiredSize.Width);
            tallest = Math.Max(tallest, child.DesiredSize.Height);
        }
        return new Size(widest * count, tallest);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = Children.Count;
        for (var i = 0; i < count; i++)
        {
            var left = Math.Round(finalSize.Width * i / count);
            var right = Math.Round(finalSize.Width * (i + 1) / count);
            Children[i].Arrange(new Rect(left, 0, right - left, finalSize.Height));
        }
        return finalSize;
    }
}
