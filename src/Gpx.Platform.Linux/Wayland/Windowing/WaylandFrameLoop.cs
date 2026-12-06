namespace Gpx.Platform.Linux.Wayland.Windowing;

internal enum FrameState
{
    Unconfigured, Ticking, RescheduleRequested, PresentationFailed, AwaitingCallback, Scheduled, RetryScheduled, Parked
}

internal sealed class WaylandFrameLoop(Action schedule, Action scheduleRetry)
{
    internal FrameState State { get; private set; } = FrameState.Unconfigured;
    bool _pending, _presented;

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
        if (!success) State = FrameState.PresentationFailed;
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
        State = _presented ? FrameState.AwaitingCallback : FrameState.Parked;
        if (!_presented && _pending)
        {
            State = FrameState.RetryScheduled;
            scheduleRetry();
        }
    }

    internal void CallbackDone()
    {
        if (State != FrameState.AwaitingCallback) return;
        State = FrameState.Parked;
        if (_pending) Request();
        _pending = false;
    }

    internal void Stop() => State = FrameState.Unconfigured;
}
