// Frame-rate limits for inactive windows, Low Power Mode and thermal pressure. Behaviour follows GPUI window.rs @7c643f45
// (minimum_frame_interval, FramePacer, InputRateTracker and the on_request_frame throttle); the implementation is original.
// The policy itself is FrameIntervalPolicy (Platform.cs); this file is the scheduler side.
namespace Gpx;

public sealed partial class Window
{
    /// <summary>
    /// The frame-rate limit the last frame request was checked against, or null for none (GPUI: the window's minimum frame interval).
    /// Inactive windows without sustained high-rate input use <see cref="WindowOptions.InactiveFrameInterval"/>, Low Power Mode
    /// <see cref="WindowOptions.LowPowerFrameInterval"/>, serious or critical thermal pressure <see cref="WindowOptions.ThermalFrameInterval"/>;
    /// the longest that applies wins. Redraws the OS requires (live resize, a window being uncovered) are never limited.
    /// </summary>
    public TimeSpan? MinimumFrameInterval => _frames.MinimumFrameInterval;


    internal bool IsHighRateInput => _frames.IsHighRateInput;
    internal bool IsWalkingInput => _inputWalks != 0;
    internal void RetryDeferredFrameNow() => _frames.RetryDeferredFrameNow();

    DispatchEventResult DispatchInputThrottled(PlatformInput e)
    {
        long before = _frames.InvalidationCount;
        var r = _core.Batch((Window: this, e), static input => input.Window.IsClosed
            ? DispatchEventResult.Unhandled : input.Window.DispatchInputTracked(input.e, input.Window._core.Root));
        _frames.AfterInput(before);
        return r;
    }
}

// One owner for frame demand, input/update deferrals and the throttle deadline. Only a draw
// consumes demand: redraws requested during render must survive until the next platform tick.
internal sealed class WindowFrameScheduler(Window window, AppCore core, WindowOptions options)
{
    readonly TimeSpan? _inactiveFrameInterval = options.InactiveFrameInterval;
    readonly TimeSpan? _lowPowerFrameInterval = options.LowPowerFrameInterval;
    readonly TimeSpan? _thermalFrameInterval = options.ThermalFrameInterval;
    readonly Queue<Action<Window, App>> _nextFrameCallbacks = new();
    readonly InputRateTracker _inputRate = new();
    FramePacer _framePacer;
    bool _dirty = true;
    bool _paintDirty, _animationFramePending, _animationPaintPending, _forceFramePending;
    bool _frameRetryQueued, _inputFramePending, _throttleRetryArmed;

    internal long InvalidationCount { get; private set; }
    internal TimeSpan? MinimumFrameInterval { get; private set; }
    internal bool IsHighRateInput => _inputRate.IsHighRate(core.Platform.Dispatcher.Now);
    internal bool HasCallbacks => _nextFrameCallbacks.Count != 0;
    bool HasFullFrameDemand => _dirty || HasCallbacks;
    internal bool HasFullDemand => HasFullFrameDemand;
    internal bool HasDemand => HasFullFrameDemand || _paintDirty || _animationFramePending || _animationPaintPending || _forceFramePending;

    internal void NoteInvalidation() => InvalidationCount++;
    internal void AddCallback(Action<Window, App> callback) => _nextFrameCallbacks.Enqueue(callback);
    internal void Close() => _nextFrameCallbacks.Clear();

    internal void RequestPaint()
    {
        if (_dirty || _paintDirty) return;
        _paintDirty = true;
        window.PlatformWindow.RequestFrame();
    }

    internal void RequestFull()
    {
        if (_dirty && window.FrameCount > 0) return;
        _dirty = true;
        window.PlatformWindow.RequestFrame();
    }

    internal void RequestAnimation()
    {
        if (_animationFramePending) return;
        _animationFramePending = true;
        window.PlatformWindow.RequestAnimationFrame();
    }

    // A paint-only animation frame waits for the display's refresh, as a full animation frame does.
    internal void RequestAnimationPaint()
    {
        if (_animationPaintPending) return;
        _animationPaintPending = true;
        window.PlatformWindow.RequestAnimationFrame();
    }

    internal void BeginFullFrame() => _dirty = _paintDirty = _animationFramePending = _animationPaintPending = false;
    internal void BeginPaintOnly() => _paintDirty = false;

    internal bool DeferDirectDraw(bool paintOnly)
    {
        if (!FrameBlocked) return false;
        if (paintOnly) _paintDirty = true;
        else _forceFramePending = true;
        QueueFrameRetry();
        return true;
    }

    internal void AfterInput(long before)
    {
        if (!window.IsClosed && InvalidationCount != before)
        {
            _inputRate.RecordInput(core.Platform.Dispatcher.Now);
            RetryDeferredFrameNow();
        }
        if (_inputFramePending && !FrameBlocked) OnPlatformRequestFrame(default);
    }

    internal void RunCallbacks()
    {
        // Drawing runs in an update, so nested draws are deferred. Drain just this frame's
        // prefix: callbacks enqueued by a callback belong to the next tick.
        var errors = new CallbackErrors();
        for (int remaining = _nextFrameCallbacks.Count; remaining > 0; remaining--)
        {
            var callback = _nextFrameCallbacks.Dequeue();
            try { callback(window, core.Root); }
            catch (Exception error) { errors.Add(error); }
            if (window.IsClosed) break;
        }
        // A callback that registers another one runs while _dirty is still set for this frame, so MarkDirty requested nothing.
        if (!window.IsClosed && (HasCallbacks || errors.HasErrors))
        {
            if (errors.HasErrors)
            {
                _dirty = true;
                errors.Run(window.PlatformWindow.RequestFrame);
            }
            else window.PlatformWindow.RequestFrame();
        }
        errors.ThrowPrimary();
    }

    internal void OnPlatformRequestFrame(RequestFrameOptions options)
    {
        if (window.IsClosed) return;
        bool force = options.ForceRender || _forceFramePending;
        // Idle ticks neither take a frame slot nor arm a retry: only frames with work are limited (GPUI: has_frame_demand).
        if (!force && !HasDemand)
        {
            _inputFramePending = false;
            return;
        }
        if (FrameBlocked)
        {
            _forceFramePending = force;
            QueueFrameRetry();
            return;
        }
        _inputFramePending = false;
        if (_animationFramePending) { _animationFramePending = false; _dirty = true; }
        if (_animationPaintPending) { _animationPaintPending = false; _paintDirty = true; }
        // ForceRender is a redraw the OS needs now (live resize, a window being uncovered): never limited (GPUI: require_presentation).
        if (DeferFrameForThrottle(mandatory: force)) return;
        _forceFramePending = false;
        window.DrawScheduledFrame(force, paintOnly: !HasFullFrameDemand && !force);
    }

    bool FrameBlocked => core.UpdateDepth != 0 || window.IsWalkingInput;

    void QueueFrameRetry()
    {
        if (window.IsWalkingInput) _inputFramePending = true;
        if (_frameRetryQueued) return;
        _frameRetryQueued = true;
        if (core.UpdateDepth != 0) core.Defer(_ => RequestDeferredFrame());
    }

    internal void RequestDeferredFrame()
    {
        if (!_frameRetryQueued || window.IsWalkingInput) return;
        _frameRetryQueued = false;
        if (!window.IsClosed) window.PlatformWindow.RequestFrame();
    }

    /// <summary>Asks the platform for a frame now when one is waiting out a limit, so a limit that no longer applies (the window
    /// became active, input became high-rate, power or thermal state changed) does not delay it. Still-applying limits defer it again.</summary>
    internal void RetryDeferredFrameNow()
    {
        if (_throttleRetryArmed && !window.IsClosed) window.PlatformWindow.RequestFrame();
    }

    /// <summary>
    /// Decides whether a frame request with pending work must wait for the window's frame-rate limit (GPUI on_request_frame throttle).
    /// When it must, a single timer re-requests the frame at the deadline (no polling), and true is returned with all pending work kept.
    /// </summary>
    bool DeferFrameForThrottle(bool mandatory)
    {
        if (!core.FrameThrottling) { MinimumFrameInterval = null; return false; }
        var platform = core.Platform;
        var now = platform.Dispatcher.Now;
        bool highRate = _inputRate.IsHighRate(now);
        var min = FrameIntervalPolicy.MinimumFrameInterval(!mandatory, !mandatory && !window.PlatformWindow.IsActive && !highRate,
            _inactiveFrameInterval, _lowPowerFrameInterval, _thermalFrameInterval, platform.ThermalState, platform.PowerMode);
        MinimumFrameInterval = min;
        if (!_framePacer.ShouldDefer(now, min, out var wait)) return false;
        window.Diagnostics.ThrottledFrames++;
        if (!_throttleRetryArmed)
        {
            _throttleRetryArmed = true;
            platform.Dispatcher.DispatchAfter(wait, () =>
            {
                _throttleRetryArmed = false;
                if (!window.IsClosed) window.PlatformWindow.RequestFrame();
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
internal struct FramePacer
{
    internal static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(1);
    TimeSpan? _last;

    /// <summary>The time the cadence counts from (the last frame's slot), or null before the first frame.</summary>
    public readonly TimeSpan? LastFrame => _last;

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
