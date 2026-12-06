// Axis lock for trackpad scroll gestures under Style.RestrictScrollToAxis (lane C4). GPUI: OngoingScroll::filter in
// gpui/src/gestures.rs and its use in div.rs paint_scroll_listener (@7c643f45). Behaviour mirrored, code written fresh.
namespace Gpx;

/// <summary>
/// Keeps a precise (trackpad) scroll gesture on the axis it started on. A gesture starts with TouchPhase.Started, or after a pause of
/// at least 28 ms between events; its first non-zero delta picks the dominant axis (vertical on a tie). Later deltas lose the other
/// axis until one event clearly turns: the other axis moves at least 6 px and 1.9 times as far as the locked one, which unlocks the
/// rest of the gesture. Ended resets.
/// </summary>
internal sealed class ScrollAxisLock
{
    static readonly TimeSpan Separation = TimeSpan.FromMilliseconds(28);
    const float UnlockRatio = 1.9f, UnlockMinimum = 6f;
    enum Axis { Horizontal, Vertical }
    TimeSpan? _lastEvent;
    Axis? _axis;

    public Point Filter(Point delta, TouchPhase phase, TimeSpan now)
    {
        if (phase == TouchPhase.Ended) { _lastEvent = null; _axis = null; return delta; }
        float x = MathF.Abs(delta.X), y = MathF.Abs(delta.Y);
        if (x == 0 && y == 0)
        {
            if (phase == TouchPhase.Started) { _lastEvent = null; _axis = null; }
            return delta;
        }
        bool newGesture = phase == TouchPhase.Started || _lastEvent is not { } last || now - last >= Separation;
        var axis = _axis;
        if (newGesture) axis = x <= y ? Axis.Vertical : Axis.Horizontal;
        else if (MathF.Max(x, y) >= UnlockMinimum)
        {
            if (axis == Axis.Vertical && x > y && x >= y * UnlockRatio) axis = null;
            else if (axis == Axis.Horizontal && y > x && y >= x * UnlockRatio) axis = null;
        }
        _lastEvent = now;
        _axis = axis;
        return axis switch
        {
            Axis.Vertical => delta with { X = 0 },
            Axis.Horizontal => delta with { Y = 0 },
            _ => delta,
        };
    }
}

public sealed partial class ScrollHandle
{
    /// <summary>Gesture axis state used when the scroll container restricts scrolling to the input's axis.</summary>
    internal readonly ScrollAxisLock AxisLock = new();
}
