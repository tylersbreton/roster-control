using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace RosterControl.UI.Controls;

/// <summary>
/// Fades the edge of a sideways-scrolling row where there's more to scroll to (a row of tabs too wide for a phone or the
/// folded Duo), so it's clear the row goes on, and brings the chosen tab into view: <c>c:ScrollFade.Edges="True"</c> on
/// the ScrollViewer.
/// </summary>
public static class ScrollFade
{
    public static readonly AttachedProperty<bool> EdgesProperty = AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("Edges", typeof(ScrollFade));

    /// <summary>How far the fade reaches into the row.</summary>
    private const double Width = 28;

    static ScrollFade() => EdgesProperty.Changed.AddClassHandler<ScrollViewer>((viewer, e) =>
    {
        if (e.NewValue is not true) return;
        viewer.ScrollChanged += (_, _) => Update(viewer);
        viewer.SizeChanged += (_, _) => Update(viewer);
        // The chosen tab comes into view (one picked from elsewhere, e.g. a champion opened on Meta).
        viewer.AddHandler(ToggleButton.IsCheckedChangedEvent, (_, args) =>
        {
            if (args.Source is ToggleButton { IsChecked: true } chosen) chosen.BringIntoView();
        });
        Update(viewer);
    });

    public static bool GetEdges(ScrollViewer viewer) => viewer.GetValue(EdgesProperty);
    public static void SetEdges(ScrollViewer viewer, bool value) => viewer.SetValue(EdgesProperty, value);

    private static void Update(ScrollViewer viewer)
    {
        var width = viewer.Viewport.Width;
        var before = viewer.Offset.X > 0.5;
        var after = viewer.Offset.X + width < viewer.Extent.Width - 0.5;
        if (width <= 0 || !before && !after)
        {
            viewer.OpacityMask = null;
            return;
        }
        var edge = Math.Min(0.4, Width / width);
        viewer.OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(before ? Colors.Transparent : Colors.Black, 0),
                new GradientStop(Colors.Black, before ? edge : 0),
                new GradientStop(Colors.Black, after ? 1 - edge : 1),
                new GradientStop(after ? Colors.Transparent : Colors.Black, 1),
            },
        };
    }
}
