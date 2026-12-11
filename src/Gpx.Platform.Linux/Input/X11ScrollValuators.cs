// XInput 2.1 smooth-scroll valuator tracking. Behavior mirrors gpui_linux x11/client.rs (scroll axes per slave pointer
// from XIQueryDevice scroll classes; delta = (previous - current) / increment; the first value after a reset only sets the base;
// reset on enter/leave and on device changes) — not its code. Upstream reports these as fractional LINE deltas (ScrollDelta::Lines),
// not pixels, and so does Gpx (ScrollDelta.Precise = false; X11 scroll valuators carry no pixel meaning). Pure logic: unit-tested on
// every OS; the X11 window feeds it from XI_Motion events.
namespace Gpx.Platform.Linux.Input;

/// <summary>One scroll axis of a pointer device (XIScrollClassInfo).</summary>
internal readonly record struct ScrollAxis(int Valuator, double Increment, bool Horizontal);

/// <summary>Per-device scroll valuator state → line deltas.</summary>
internal sealed class X11ScrollValuators
{
    /// <summary>Lines per scroll increment; one increment is one wheel notch, so this equals X11InputMapping.ScrollLines (upstream's
    /// multiplier is SCROLL_LINES / increment).</summary>
    public const float LinesPerIncrement = X11InputMapping.ScrollLines;

    sealed class Axis(ScrollAxis info) { public readonly ScrollAxis Info = info; public double? Last; }
    readonly Dictionary<int, Axis[]> _devices = new();

    /// <summary>Devices that have at least one scroll axis.</summary>
    public IReadOnlyCollection<int> Devices => _devices.Keys;

    /// <summary>Replaces the device table (after XIQueryDevice / hierarchy changes); previous values are kept for unchanged axes.</summary>
    public void SetDevices(IEnumerable<(int DeviceId, IReadOnlyList<ScrollAxis> Axes)> devices)
    {
        var old = new Dictionary<int, Axis[]>(_devices);
        _devices.Clear();
        foreach (var (id, axes) in devices)
        {
            if (axes.Count == 0) continue;
            var arr = new Axis[axes.Count];
            for (int i = 0; i < arr.Length; i++)
            {
                arr[i] = new Axis(axes[i]);
                if (old.TryGetValue(id, out var prev) && prev.FirstOrDefault(a => a.Info == axes[i]) is { } same) arr[i].Last = same.Last;
            }
            _devices[id] = arr;
        }
    }

    /// <summary>Adds or replaces one device's scroll axes (tests; hot-plug paths use SetDevices).</summary>
    public void SetDevice(int deviceId, IReadOnlyList<ScrollAxis> axes)
    {
        if (axes.Count == 0) { _devices.Remove(deviceId); return; }
        _devices[deviceId] = axes.Select(a => new Axis(a)).ToArray();
    }

    /// <summary>Forget the last values of every device (pointer left/entered a window: the valuators are global, so the next
    /// event would otherwise produce a large jump).</summary>
    public void ResetAll() { foreach (var axes in _devices.Values) foreach (var a in axes) a.Last = null; }
    /// <summary>Forget the last values of one device (XI_DeviceChanged).</summary>
    public void Reset(int deviceId) { if (_devices.TryGetValue(deviceId, out var axes)) foreach (var a in axes) a.Last = null; }

    /// <summary>True when bit n is set in an XI mask.</summary>
    public static bool MaskBit(ReadOnlySpan<byte> mask, int n) => n >> 3 < mask.Length && (mask[n >> 3] & (1 << (n & 7))) != 0;

    /// <summary>Index of valuator n in the packed values array: the number of set mask bits below n.</summary>
    public static int PackedIndex(ReadOnlySpan<byte> mask, int n)
    {
        int count = 0;
        for (int i = 0; i < n; i++) if (MaskBit(mask, i)) count++;
        return count;
    }

    /// <summary>Line delta (x, y) for a motion event of sourceId with valuator mask + packed values, or null when the event carries
    /// no scroll valuator of a known device or only re-bases an axis. Sign: valuator increasing (scroll down/right) → negative,
    /// the same convention as wheel buttons 5/7.</summary>
    public Point? Delta(int sourceId, ReadOnlySpan<byte> mask, ReadOnlySpan<double> values)
    {
        if (!_devices.TryGetValue(sourceId, out var axes)) return null;
        float dx = 0, dy = 0; bool any = false;
        foreach (var a in axes)
        {
            if (!MaskBit(mask, a.Info.Valuator)) continue;
            int idx = PackedIndex(mask, a.Info.Valuator);
            if (idx >= values.Length) continue;
            double v = values[idx];
            if (a.Last is double last && a.Info.Increment != 0)
            {
                float d = (float)((last - v) / a.Info.Increment * LinesPerIncrement);
                if (a.Info.Horizontal) dx += d; else dy += d;
                any = true;
            }
            a.Last = v;
        }
        return any ? new Point(dx, dy) : null;
    }
}
