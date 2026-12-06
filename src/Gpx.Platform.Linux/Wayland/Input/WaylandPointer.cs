namespace Gpx.Platform.Linux.Wayland.Input;

internal interface IWaylandInputTarget
{
    nint WlSurfaceHandle { get; }
    float ScaleFactor { get; }
    bool IsBlockedByModal { get; }
    IPlatformInputHandler? InputHandler { get; }
    bool IsFocusedInputSecure { get; }
    DispatchEventResult DispatchInput(PlatformInput input);
    void SetKeyboardFocused(bool focused);
}

internal interface IWaylandInputHost
{
    IWaylandInputTarget? TryFindTarget(nint wlSurfaceHandle);
    void OnKeyboardLayoutChanged();
    void PostToUi(Action work);
    bool IsSurfaceAlive(nint wlSurfaceHandle);
}

internal static class WaylandButtonMap
{
    internal static MouseButton? Map(uint code) => code switch
    {
        0x110 => MouseButton.Left,
        0x111 => MouseButton.Right,
        0x112 => MouseButton.Middle,
        >= 0x113 and <= 0x116 => MouseButton.Navigate,
        _ => null
    };
}

internal sealed class WaylandClicks
{
    nint _surface;
    uint _button, _time;
    int _count;
    Point _position;
    bool _first;

    internal void Enter(nint surface)
    {
        if (_surface != surface) _count = 0;
        _surface = surface;
        _first = false;
    }

    internal void FocusEntered(nint surface) => _first = _surface == surface;
    internal void ClearFirst() => _first = false;

    internal (int Count, bool First) Press(uint button, Point position, uint time)
    {
        _count = _button == button && unchecked(time - _time) <= 400
            && Math.Abs(position.X - _position.X) <= 5 && Math.Abs(position.Y - _position.Y) <= 5 ? _count + 1 : 1;
        var first = _first;
        _first = false;
        _button = button;
        _time = time;
        _position = position;
        return (_count, first);
    }
}

internal sealed class WaylandPointerAccumulator
{
    struct Axis
    {
        internal float Pixels;
        internal int? Discrete, Value120;
        internal readonly float Lines => Value120 is int v ? v / 40f : (Discrete ?? 0) * 3f;
        internal readonly bool HasLines => Value120.HasValue || Discrete.HasValue;
    }

    readonly Axis[] _axes = new Axis[2]; // protocol axis 0 is vertical
    internal uint? Source { get; set; }
    internal bool Stopped { get; set; }

    internal void AxisValue(uint axis, float value) { if (axis < 2) _axes[axis].Pixels += value; }
    internal void Discrete(uint axis, int value) { if (axis < 2) _axes[axis].Discrete = (_axes[axis].Discrete ?? 0) + value; }
    internal void Value120(uint axis, int value) { if (axis < 2) _axes[axis].Value120 = (_axes[axis].Value120 ?? 0) + value; }

    internal ScrollWheelEvent? Flush(Point position, Modifiers mods)
    {
        var line = _axes.Any(a => a.HasLines);
        var delta = line ? new Point(-_axes[1].Lines, -_axes[0].Lines)
            : new Point(-_axes[1].Pixels, -_axes[0].Pixels);
        bool wheel = Source is 0 or 3;
        bool stopped = Stopped;
        Reset();
        if (wheel && !line) return null;
        if (delta == default && !stopped) return null;
        if (mods.Shift) delta = new Point(delta.X + delta.Y, 0);
        return new(position, new(delta, !line), mods, stopped && !wheel ? TouchPhase.Ended : TouchPhase.Moved);
    }

    internal void Reset() { Array.Clear(_axes); Source = null; Stopped = false; }
}

internal readonly record struct WaylandRepeatSchedule(int Rate, int DelayMs)
{
    internal static WaylandRepeatSchedule Default => new(16, 500);
    internal long IntervalNs => Rate > 0 ? Math.Max(1L, 1_000_000_000L / Rate) : 0;
    internal long InitialNs => Rate > 0 ? Math.Max(1L, (long)DelayMs * 1_000_000) : 0;
}
