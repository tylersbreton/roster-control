using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace RosterControl.UI.Controls;

/// <summary>
/// A chart that shows the values under the pointer: the mouse hovers; a finger taps to show them and drags sideways to
/// move along the chart, and they hide when it lifts. A finger that moves up or down first is scrolling the page, so the
/// chart lets it go (charts fill phone screens; they mustn't trap the scroll).
/// </summary>
public abstract class HoverChart : Control
{
    /// <summary>How far a finger moves before it counts as scrubbing (sideways) or scrolling (up or down).</summary>
    private const double Slop = 8;

    private IPointer? _finger;
    private Point _start;
    private bool _scrubbing;

    /// <summary>Shows the values nearest <paramref name="position"/> (in the chart's coordinates).</summary>
    protected abstract void HoverAt(Point position);

    /// <summary>Hides the values.</summary>
    protected abstract void ClearHover();

    /// <summary>
    /// A click: the mouse pressed, or a finger lifted where it went down (not after scrubbing or scrolling), so a chart
    /// that does something on a click (the calendar picks a day) doesn't do it when the page is only being scrolled.
    /// </summary>
    protected virtual void OnTap(Point position)
    {
    }

    private static bool IsFinger(PointerEventArgs e) => e.Pointer.Type is PointerType.Touch or PointerType.Pen;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsFinger(e))
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) OnTap(e.GetPosition(this));
            return;
        }
        _finger = e.Pointer;
        _start = e.GetPosition(this);
        _scrubbing = false;
        HoverAt(_start);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (!IsFinger(e))
        {
            HoverAt(position);
            return;
        }
        if (!ReferenceEquals(e.Pointer, _finger)) return;
        if (!_scrubbing)
        {
            var dx = Math.Abs(position.X - _start.X);
            var dy = Math.Abs(position.Y - _start.Y);
            if (dy > Slop && dy >= dx)
            {
                // Scrolling the page: the scroller takes the finger.
                _finger = null;
                ClearHover();
                return;
            }
            if (dx <= Slop) return;
            _scrubbing = true;
            e.Pointer.Capture(this);
        }
        e.PreventGestureRecognition();
        HoverAt(position);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(e.Pointer, _finger)) return;
        var tapped = !_scrubbing;
        EndFinger();
        if (tapped) OnTap(e.GetPosition(this));
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        // Also when the page's scroller takes the finger: the release then never reaches the chart.
        if (ReferenceEquals(e.Pointer, _finger)) EndFinger();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_finger is null) ClearHover();
    }

    private void EndFinger()
    {
        if (_scrubbing && ReferenceEquals(_finger?.Captured, this)) _finger.Capture(null);
        _finger = null;
        _scrubbing = false;
        ClearHover();
    }
}
