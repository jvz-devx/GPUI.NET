// Frame-rate limits for inactive windows, Low Power Mode and thermal pressure. Behaviour follows GPUI window.rs @7c643f45
// (minimum_frame_interval, FramePacer, InputRateTracker and the on_request_frame throttle); the implementation is original.
// The policy itself is FrameIntervalPolicy (Platform.cs); this file is the scheduler side.
namespace Gpx;

public sealed partial class Window
{
    TimeSpan? _inactiveFrameInterval, _lowPowerFrameInterval, _thermalFrameInterval;
    readonly FramePacer _framePacer = new();
    readonly InputRateTracker _inputRate = new();
    bool _throttleRetryArmed;
    long _invalidationSeq;   // bumped by every redraw request; input that bumps it counts toward the input rate

    void InitFrameThrottle(WindowOptions options)
    {
        _inactiveFrameInterval = options.InactiveFrameInterval;
        _lowPowerFrameInterval = options.LowPowerFrameInterval;
        _thermalFrameInterval = options.ThermalFrameInterval;
    }

    /// <summary>
    /// The frame-rate limit the last frame request was checked against, or null for none (GPUI: the window's minimum frame interval).
    /// Inactive windows without sustained high-rate input use <see cref="WindowOptions.InactiveFrameInterval"/>, Low Power Mode
    /// <see cref="WindowOptions.LowPowerFrameInterval"/>, serious or critical thermal pressure <see cref="WindowOptions.ThermalFrameInterval"/>;
    /// the longest that applies wins. Redraws the OS requires (live resize, a window being uncovered) are never limited.
    /// </summary>
    public TimeSpan? MinimumFrameInterval { get; private set; }

    /// <summary>True while input that changed what the window shows arrives at 60 events per second or more, and for one second
    /// after (GPUI: InputRateTracker::is_high_rate). It lifts the inactive-window limit only.</summary>
    internal bool IsHighRateInput => _inputRate.IsHighRate(_core.Platform.Dispatcher.Now);

    void NoteInvalidation() => _invalidationSeq++;

    /// <summary>Wraps an input dispatch: input that caused a redraw request counts toward the input rate (GPUI: record_input after a
    /// dispatch whose invalidator update count grew). A frame waiting out a limit is re-requested so a lifted limit applies at once.</summary>
    DispatchEventResult DispatchInputThrottled(PlatformInput e)
    {
        long before = _invalidationSeq;
        var r = _core.Batch(() => IsClosed ? DispatchEventResult.Unhandled : DispatchInputTracked(e, _core.Root));
        if (!IsClosed && _invalidationSeq != before)
        {
            _inputRate.RecordInput(_core.Platform.Dispatcher.Now);
            RetryDeferredFrameNow();
        }
        if (_inputFramePending && !FrameBlocked) OnPlatformRequestFrame(default);
        return r;
    }

    /// <summary>Asks the platform for a frame now when one is waiting out a limit, so a limit that no longer applies (the window
    /// became active, input became high-rate, power or thermal state changed) does not delay it. Still-applying limits defer it again.</summary>
    internal void RetryDeferredFrameNow()
    {
        if (_throttleRetryArmed && !IsClosed) PlatformWindow.RequestFrame();
    }

    /// <summary>
    /// Decides whether a frame request with pending work must wait for the window's frame-rate limit (GPUI on_request_frame throttle).
    /// When it must, a single timer re-requests the frame at the deadline (no polling), and true is returned with all pending work kept.
    /// </summary>
    bool DeferFrameForThrottle(bool mandatory)
    {
        if (!_core.FrameThrottling) { MinimumFrameInterval = null; return false; }
        var platform = _core.Platform;
        var now = platform.Dispatcher.Now;
        bool highRate = _inputRate.IsHighRate(now);
        var min = FrameIntervalPolicy.MinimumFrameInterval(!mandatory, !mandatory && !PlatformWindow.IsActive && !highRate,
            _inactiveFrameInterval, _lowPowerFrameInterval, _thermalFrameInterval, platform.ThermalState, platform.PowerMode);
        MinimumFrameInterval = min;
        if (!_framePacer.ShouldDefer(now, min, out var wait)) return false;
        Diagnostics.ThrottledFrames++;
        if (!_throttleRetryArmed)
        {
            _throttleRetryArmed = true;
            platform.Dispatcher.DispatchAfter(wait, () =>
            {
                _throttleRetryArmed = false;
                if (!IsClosed) PlatformWindow.RequestFrame();
            });
        }
        return true;
    }
}

/// <summary>
/// Keeps throttled frames on a steady cadence (GPUI window.rs FramePacer). A frame is deferred while it is more than 1 ms before
/// the previous frame plus the limit. A frame up to a quarter of the limit late keeps the cadence (the next deadline counts from
/// the missed one); a later frame restarts the cadence from now, so a stall is never followed by closely spaced catch-up frames.
/// </summary>
internal sealed class FramePacer
{
    internal static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(1);
    TimeSpan? _last;

    /// <summary>The time the cadence counts from (the last frame's slot), or null before the first frame.</summary>
    public TimeSpan? LastFrame => _last;

    /// <summary>True when a frame at now must wait; wait is then the time until its deadline. False claims the frame slot.</summary>
    public bool ShouldDefer(TimeSpan now, TimeSpan? minimumInterval, out TimeSpan wait)
    {
        wait = TimeSpan.Zero;
        if (minimumInterval is { } interval && _last is { } last)
        {
            var deadline = last + interval;
            if (now + Tolerance < deadline) { wait = deadline - now; return true; }
            _last = now - deadline <= interval / 4 ? deadline : now;
        }
        else _last = now;
        return false;
    }
}

/// <summary>
/// Whether input arrives at a high rate (GPUI window.rs InputRateTracker): at least 60 events per second, measured as 6 events within
/// the last 100 ms, keeps the rate "high" until 1 s after the last such burst. Times come from the platform clock (virtual in tests).
/// </summary>
internal sealed class InputRateTracker
{
    static readonly TimeSpan Window = TimeSpan.FromMilliseconds(100), Sustain = TimeSpan.FromSeconds(1);
    const int BurstSize = 6;
    readonly Queue<TimeSpan> _times = new(BurstSize);
    TimeSpan? _sustainUntil;

    public void RecordInput(TimeSpan now)
    {
        // Only the six newest events can establish a burst, even when the clock hasn't advanced.
        if (_times.Count == BurstSize) _times.Dequeue();
        _times.Enqueue(now);
        if (_times.Count == BurstSize && now - _times.Peek() <= Window) _sustainUntil = now + Sustain;
    }

    public bool IsHighRate(TimeSpan now) => _sustainUntil is { } until && now < until;
}
