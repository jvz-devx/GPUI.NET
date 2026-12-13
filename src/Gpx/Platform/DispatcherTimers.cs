namespace Gpx;

internal static class DispatcherDelay
{
    internal static readonly TimeSpan Maximum = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    internal static TimeSpan Validate(TimeSpan delay)
    {
        if (delay > Maximum) throw new ArgumentOutOfRangeException(nameof(delay));
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }
}

// released: called after each Schedule, Post and alarm has left the gate, so the owner can report what a post under the gate failed
// to deliver (WindowsDispatcher's wake failure) outside it. It also runs on a nested call, where the caller still holds the gate.
internal sealed class DispatcherTimers(TimeProvider clock, Action<Action> post, Action? released = null, Action<TimeSpan>? armPoll = null)
{
    readonly PriorityQueue<Action, (Int128 Deadline, long Sequence)> _pending = new();
    readonly Dictionary<long, Action> _ready = new();
    readonly long _frequency = clock.TimestampFrequency;
    long _lastTimestamp = clock.GetTimestamp(), _sequence;
    Int128 _elapsed;
    Int128? _armedDeadline;
    ITimer? _alarm;

    internal Lock Gate { get; } = new();
    internal bool IsClosed { get; private set; }

    internal void Schedule(TimeSpan delay, Action action)
    {
        lock (Gate)
        {
            if (IsClosed) return;
            delay = DispatcherDelay.Validate(delay);
            var now = ReadClock();
            _pending.Enqueue(action, (now + (Int128)delay.Ticks * _frequency, _sequence++));
            PostDue(now);
            Arm(now);
        }
        released?.Invoke();
    }

    internal void Post(Action action)
    {
        lock (Gate)
            if (!IsClosed) PostReady(action);
        released?.Invoke();
    }

    Int128 ReadClock()
    {
        long timestamp = clock.GetTimestamp();
        long delta = unchecked(timestamp - _lastTimestamp);
        _lastTimestamp = timestamp;
        _elapsed += (Int128)delta * TimeSpan.TicksPerSecond;
        return _elapsed;
    }

    void PostDue(Int128 now)
    {
        while (_pending.TryPeek(out _, out var priority) && priority.Deadline <= now)
            PostReady(_pending.Dequeue());
    }

    void PostReady(Action action)
    {
        long id = _sequence++;
        _ready.Add(id, action);
        post(() => RunReady(id));
    }

    void RunReady(long id)
    {
        Action? action;
        lock (Gate)
            if (!_ready.Remove(id, out action)) return;
        action();
    }

    void Arm(Int128 now)
    {
        if (!_pending.TryPeek(out _, out var priority))
        {
            if (_armedDeadline is not null)
            {
                if (armPoll is not null) armPoll(Timeout.InfiniteTimeSpan);
                else _alarm!.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
            _armedDeadline = null;
            return;
        }
        if (_armedDeadline == priority.Deadline) return;
        if (armPoll is not null)
        {
            long ticks = (long)((priority.Deadline - now + _frequency - 1) / _frequency);
            armPoll(TimeSpan.FromTicks(ticks));
            _armedDeadline = priority.Deadline;
            return;
        }
        _alarm ??= CreateAlarm();
        var unitsPerMillisecond = (Int128)_frequency * TimeSpan.TicksPerMillisecond;
        var milliseconds = (priority.Deadline - now + unitsPerMillisecond - 1) / unitsPerMillisecond;
        _alarm.Change(TimeSpan.FromMilliseconds((int)Int128.Min(milliseconds, int.MaxValue)), Timeout.InfiniteTimeSpan);
        _armedDeadline = priority.Deadline;
    }

    ITimer CreateAlarm()
    {
        if (ExecutionContext.IsFlowSuppressed())
            return clock.CreateTimer(OnAlarm, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        using (ExecutionContext.SuppressFlow())
            return clock.CreateTimer(OnAlarm, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    internal void PollAlarm() => OnAlarm(null);

    void OnAlarm(object? state)
    {
        lock (Gate)
        {
            if (IsClosed) return;
            _armedDeadline = null;
            var now = ReadClock();
            PostDue(now);
            Arm(now);
        }
        released?.Invoke();
    }

    internal void Close()
    {
        lock (Gate)
        {
            if (IsClosed) return;
            IsClosed = true;
            _pending.Clear();
            _ready.Clear();
            _alarm?.Dispose();
            _alarm = null;
        }
    }
}
