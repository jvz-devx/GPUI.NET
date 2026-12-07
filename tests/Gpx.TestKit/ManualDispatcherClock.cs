namespace Gpx.Testing;

public sealed class ManualDispatcherClock(long timestamp = 0) : TimeProvider
{
    readonly List<Alarm> _alarms = [];
    long _elapsed;

    public override long TimestampFrequency => 1_000_000_000;
    public override long GetTimestamp() => unchecked(timestamp + _elapsed);
    public Action? Arming { get; set; }
    public int ArmedCount => _alarms.Count(alarm => alarm.Due is not null);
    public int ActiveCount => _alarms.Count(alarm => !alarm.Disposed);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var alarm = new Alarm(this, () => callback(state));
        _alarms.Add(alarm);
        if (dueTime != Timeout.InfiniteTimeSpan) alarm.Change(dueTime, period);
        return alarm;
    }

    public void Advance(TimeSpan by) => _elapsed += by.Ticks * 100;

    public void DeliverDueNewestFirst()
    {
        foreach (var alarm in _alarms.ToArray().Reverse())
            if (alarm.Due is { } deadline && deadline <= _elapsed) alarm.Fire();
    }

    public void FireEarly() => _alarms.First(alarm => alarm.Due is not null).Fire();
    public Action CaptureWake() => _alarms.First(alarm => alarm.Due is not null).Callback;
    public Action CaptureCreatedWake() => _alarms.Single().Callback;

    sealed class Alarm(ManualDispatcherClock clock, Action callback) : ITimer
    {
        public Action Callback { get; } = callback;
        public long? Due { get; private set; }
        public bool Disposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            clock.Arming?.Invoke();
            ObjectDisposedException.ThrowIf(Disposed, this);
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._elapsed + dueTime.Ticks * 100;
            return true;
        }

        public void Fire() { Due = null; Callback(); }
        public void Dispose() { Disposed = true; Due = null; }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}
