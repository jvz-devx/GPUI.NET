namespace Gpx.Platform.Linux.Wayland.Windowing;

internal enum FrameState
{
    Unconfigured, Ticking, RescheduleRequested, PresentationFailed, AwaitingCallback, Scheduled, RetryScheduled, Parked
}

internal sealed class WaylandFrameLoop(Action schedule, Action scheduleRetry)
{
    internal FrameState State { get; private set; } = FrameState.Unconfigured;
    bool _pending, _presented, _idled;

    /// <summary>How many presented frames may wait for their <c>wl_callback.done</c> at once. 1 starts a frame only after the
    /// previous one was shown. 2 starts the next frame while the previous one waits for the compositor, so its CPU and GPU work
    /// overlap the wait; <see cref="WaylandFramePacing"/> picks it (docs/WAYLAND-BACKEND.md section 7.3).</summary>
    internal int Depth { get; set; } = 1;
    /// <summary>Presented frames whose <c>wl_callback.done</c> has not arrived.</summary>
    internal int InFlight { get; private set; }

    internal void Configure()
    {
        if (State != FrameState.Unconfigured) return;
        State = FrameState.Parked;
        Request();
    }

    internal void Request()
    {
        switch (State)
        {
            case FrameState.Parked:
                State = FrameState.Scheduled;
                schedule();
                break;
            case FrameState.Ticking:
                State = FrameState.RescheduleRequested;
                break;
            case FrameState.AwaitingCallback:
                _pending = true;
                break;
        }
    }

    internal bool BeginTick(bool retry = false)
    {
        if (State != (retry ? FrameState.RetryScheduled : FrameState.Scheduled)) return false;
        State = FrameState.Ticking;
        _presented = false;
        return true;
    }

    internal void Presented(bool success)
    {
        _presented = success;
        if (success) InFlight++;
        else State = FrameState.PresentationFailed;
    }

    internal void EndTick()
    {
        if (State == FrameState.Unconfigured) return; // closed inside the frame
        if (State == FrameState.PresentationFailed)
        {
            State = FrameState.RetryScheduled;
            scheduleRetry();
            return;
        }
        _pending = State == FrameState.RescheduleRequested;
        if (_presented && InFlight < Depth)
        {
            // Room for another frame in flight: a requested frame starts now instead of on wl_callback.done.
            State = FrameState.Parked;
            if (_pending) Request();
            else _idled = true;
            _pending = false;
            return;
        }
        State = _presented ? FrameState.AwaitingCallback : FrameState.Parked;
        if (!_presented && _pending)
        {
            State = FrameState.RetryScheduled;
            scheduleRetry();
        }
        else if (!_presented) _idled = true;
    }

    /// <summary>True when frames ran without a break (the loop never went idle) since the previous call; resets the flag.
    /// The window reads it at each <c>wl_callback.done</c>, so an interval between two of them measures pacing only when
    /// this is true.</summary>
    internal bool TakeContinuous()
    {
        bool continuous = !_idled;
        _idled = false;
        return continuous;
    }

    /// <summary>A frame callback fired. <paramref name="presentedFrame"/> is false for a callback that rode a commit without a
    /// presented frame (it is not counted in <see cref="InFlight"/>).</summary>
    internal void CallbackDone(bool presentedFrame = true)
    {
        if (presentedFrame && InFlight > 0) InFlight--;
        if (State != FrameState.AwaitingCallback || (presentedFrame && InFlight >= Depth)) return;
        State = FrameState.Parked;
        if (_pending) Request();
        else _idled = true;
        _pending = false;
    }

    internal void Stop() => State = FrameState.Unconfigured;
}
