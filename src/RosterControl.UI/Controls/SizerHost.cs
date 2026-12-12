using Avalonia;
using Avalonia.Controls;

namespace RosterControl.UI.Controls;

/// <summary>
/// Lays its content out at the available width but takes no room and shows nothing: content that only feeds shared size
/// groups (<see cref="DefinitionBase.SharedSizeGroup"/>). A virtualized list builds only the rows on screen, so a sizer
/// holding its widest rows keeps the columns as wide as the widest row, whichever rows are showing.
/// </summary>
public sealed class SizerHost : Decorator
{
    static SizerHost()
    {
        // Not IsVisible=False: hidden controls aren't measured, and then they'd size nothing.
        OpacityProperty.OverrideDefaultValue<SizerHost>(0);
        IsHitTestVisibleProperty.OverrideDefaultValue<SizerHost>(false);
        ClipToBoundsProperty.OverrideDefaultValue<SizerHost>(true);
        FocusableProperty.OverrideDefaultValue<SizerHost>(false);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // As wide as the list (so its rows go narrow when the list's do), clipped to no height.
        Child?.Arrange(new Rect(0, 0, finalSize.Width, Child.DesiredSize.Height));
        return finalSize;
    }
}
