using System.Runtime.CompilerServices;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Mutation testing (R11) found DispatcherTimers' delay bounds, alarm arming and rounding, Post and Close untested, and
// DispatchTurns' nested-drain growth, close accounting and release of finished work untested. The timer property runs random
// operations on a fake clock against a model of the deadline queue and the one alarm.
static class SchedulerProperties
{
    // A clock that moves only when told to, at a chosen timestamp frequency, with one alarm the test fires by hand.
    sealed class FakeClock(long frequency) : TimeProvider
    {
        public long Now = 5;
        public FakeTimer? Timer;
        public int Created;
        public override long TimestampFrequency => frequency;
        public override long GetTimestamp() => Now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Created++;
            Assert.Equal((Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan), (dueTime, period), "the alarm starts disarmed");
            return Timer = new FakeTimer(this, callback, state);
        }
    }

    sealed class FakeTimer(FakeClock clock, TimerCallback callback, object? state) : ITimer
    {
        public TimeSpan? DueTime;
        public long SetAt;
        public int Changes;
        public bool Disposed;
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Changes++;
            DueTime = dueTime == Timeout.InfiniteTimeSpan ? null : dueTime;
            SetAt = clock.Now;
            return true;
        }
        public bool IsDue => DueTime is { } d && (Int128)(clock.Now - SetAt) * TimeSpan.TicksPerSecond >= (Int128)d.Ticks * clock.TimestampFrequency;
        public void Fire() => callback(state);
        public void Dispose() => Disposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }

    // The documented behavior: deadlines in clock units scaled by TimeSpan.TicksPerSecond, due work posted in (deadline, order)
    // order, and one alarm set to the earliest deadline rounded up to a millisecond, changed only when that deadline changes.
    sealed class Model(long frequency, long start)
    {
        Int128 _elapsed;
        long _last = start, _sequence;
        Int128? _armed;
        readonly List<(Int128 Deadline, long Sequence, int Id)> _pending = [];
        readonly Dictionary<long, int> _ready = [];
        public readonly Queue<long> Posted = new();
        public readonly List<int> Ran = [];
        public bool Closed, HasAlarm, Disposed;
        public TimeSpan? Due;
        public int Changes;

        Int128 Read(long now) { _elapsed += (Int128)(now - _last) * TimeSpan.TicksPerSecond; _last = now; return _elapsed; }

        void PostReady(int id) { long seq = _sequence++; _ready.Add(seq, id); Posted.Enqueue(seq); }

        void PostDue(Int128 now)
        {
            _pending.Sort((a, b) => a.Deadline != b.Deadline ? a.Deadline.CompareTo(b.Deadline) : a.Sequence.CompareTo(b.Sequence));
            while (_pending.Count > 0 && _pending[0].Deadline <= now) { PostReady(_pending[0].Id); _pending.RemoveAt(0); }
        }

        void Arm(Int128 now)
        {
            if (_pending.Count == 0)
            {
                if (_armed is not null) { Due = null; Changes++; }
                _armed = null;
                return;
            }
            var deadline = _pending.Min(p => p.Deadline);
            if (_armed == deadline) return;
            HasAlarm = true;
            var unit = (Int128)frequency * TimeSpan.TicksPerMillisecond;
            var ms = (deadline - now + unit - 1) / unit;
            Due = TimeSpan.FromMilliseconds((int)Int128.Min(ms, int.MaxValue));
            Changes++;
            _armed = deadline;
        }

        public void Schedule(long now, TimeSpan delay, int id)
        {
            if (Closed) return;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            var at = Read(now);
            _pending.Add((at + (Int128)delay.Ticks * frequency, _sequence++, id));
            PostDue(at);
            Arm(at);
        }

        public void Post(int id) { if (!Closed) PostReady(id); }

        public void Alarm(long now)
        {
            if (Closed) return;
            _armed = null;
            var at = Read(now);
            PostDue(at);
            Arm(at);
        }

        public void RunPosted() { if (_ready.Remove(Posted.Dequeue(), out int id)) Ran.Add(id); }

        public void Close()
        {
            if (Closed) return;
            Closed = true;
            _pending.Clear();
            _ready.Clear();
            if (HasAlarm) Disposed = true;
        }
    }

    static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromMilliseconds(-3), TimeSpan.Zero, TimeSpan.FromTicks(1), TimeSpan.FromMilliseconds(1), TimeSpan.FromTicks(10_001),
        TimeSpan.FromTicks(25_000), TimeSpan.FromMilliseconds(40), TimeSpan.FromSeconds(1), DispatcherDelay.Maximum,
        DispatcherDelay.Maximum + TimeSpan.FromTicks(1),
    ];

    sealed class Turns
    {
        public readonly Lock Gate = new();
        public readonly List<Exception> Reported = [];
        public readonly DispatchTurns Queue;
        public Turns() => Queue = new DispatchTurns(Gate, Reported.Add);
        public void Submit(Action action) { lock (Gate) Queue.Add(action); }
        public int Pending { get { lock (Gate) return Queue.Count; } }
        public void Drain()
        {
            lock (Gate) if (!Queue.Take()) return;
            Queue.Run();
        }
        public void Close(bool onUiThread) { lock (Gate) Queue.Close(onUiThread); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference SubmitTracked(Turns turns, List<int> ran, int id)
    {
        var payload = new int[16];
        turns.Submit(() => { payload[0]++; ran.Add(id); });
        return new WeakReference(payload);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Work, WeakReference Alarm) ScheduleTracked(DispatcherTimers timers, FakeClock clock)
    {
        var payload = new int[16];
        timers.Schedule(TimeSpan.FromSeconds(1), () => payload[0]++);
        var alarm = new WeakReference(clock.Timer);
        clock.Timer = null;
        return (new WeakReference(payload), alarm);
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/dispatcher delay: up to the maximum passes, beyond it throws, and a negative delay is zero", () =>
        {
            Assert.Equal(TimeSpan.FromMilliseconds(uint.MaxValue - 1), DispatcherDelay.Maximum);
            Assert.Equal(DispatcherDelay.Maximum, DispatcherDelay.Validate(DispatcherDelay.Maximum));
            Assert.Throws<ArgumentOutOfRangeException>(() => DispatcherDelay.Validate(DispatcherDelay.Maximum + TimeSpan.FromTicks(1)));
            Assert.Equal(TimeSpan.Zero, DispatcherDelay.Validate(TimeSpan.FromTicks(-1)));
            Assert.Equal(TimeSpan.FromTicks(1), DispatcherDelay.Validate(TimeSpan.FromTicks(1)));
        });

        t.Test("regress/dispatcher timers: schedule, post, alarms early or on time, and close follow a model of the deadline queue and its one alarm", () =>
            Prop.ForAll(g => (Frequency: g.Pick(1L, 1000L, TimeSpan.TicksPerSecond, 1_000_000_000L),
                Steps: g.List(1, 40, g2 => (Kind: g2.Int(0, 8), Delay: g2.Int(0, Delays.Length - 1), Step: g2.Int(0, 4)))), x =>
            {
                var clock = new FakeClock(x.Frequency);
                var posted = new Queue<Action>();
                var ran = new List<int>();
                var timers = new DispatcherTimers(clock, posted.Enqueue);
                var m = new Model(x.Frequency, clock.Now);
                for (int i = 0; i < x.Steps.Count; i++)
                {
                    var (kind, d, step) = x.Steps[i];
                    int id = i;
                    switch (kind)
                    {
                        case 0 or 1:
                            var delay = Delays[d];
                            if (delay > DispatcherDelay.Maximum && !m.Closed)
                                Assert.Throws<ArgumentOutOfRangeException>(() => timers.Schedule(delay, () => ran.Add(id)));
                            else { timers.Schedule(delay, () => ran.Add(id)); m.Schedule(clock.Now, delay, id); }
                            break;
                        case 2: timers.Post(() => ran.Add(id)); m.Post(id); break;
                        case 3:
                            clock.Now += step switch { 0 => 0, 1 => 1, 2 => x.Frequency / 1000, 3 => x.Frequency / 25, _ => x.Frequency * 2 };
                            if (clock.Timer is { IsDue: true } due) { due.Fire(); m.Alarm(clock.Now); }
                            break;
                        // An alarm can fire before its time (clock skew between the timer and the timestamp source).
                        case 4 when clock.Timer is { } early: early.Fire(); m.Alarm(clock.Now); break;
                        case 5 or 6:
                            while (posted.TryDequeue(out var run)) { run(); m.RunPosted(); }
                            break;
                        case 7 when step == 0: timers.Close(); m.Close(); break;
                        // Or late: the clock passes its time first, and a schedule can find every deadline already due.
                        case 8: clock.Now += step switch { 0 => 1, 1 => x.Frequency / 25, _ => x.Frequency * 2 }; break;
                    }
                    string at = $"step {i} ({kind}, {Delays[d]}, {step})";
                    Assert.SequenceEqual(m.Ran, ran, at + " ran");
                    Assert.Equal(m.Posted.Count, posted.Count, at + " posted");
                    Assert.Equal(m.Closed, timers.IsClosed, at + " closed");
                    Assert.Equal(m.HasAlarm ? 1 : 0, clock.Created, at + " alarms created");
                    if (clock.Timer is { } timer)
                        Assert.Equal((m.Due, m.Changes, m.Disposed), (timer.DueTime, timer.Changes, timer.Disposed), at + " alarm");
                }
            }, cases: 400));

        t.Test("regress/dispatcher timers: the alarm never carries the scheduling caller's execution context, whether or not its flow is suppressed", () =>
        {
            var local = new AsyncLocal<string>();
            foreach (bool suppressed in new[] { false, true })
            {
                string? seen = "unset";
                using var done = new ManualResetEventSlim();
                var timers = new DispatcherTimers(TimeProvider.System, action => { seen = local.Value; action(); });
                local.Value = "caller";
                if (suppressed)
                {
                    using var flow = ExecutionContext.SuppressFlow();
                    timers.Schedule(TimeSpan.FromMilliseconds(1), done.Set);
                }
                else timers.Schedule(TimeSpan.FromMilliseconds(1), done.Set);
                local.Value = null!;
                Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "the alarm fired");
                Assert.Null(seen, $"the alarm saw the caller's value (flow suppressed: {suppressed})");
                timers.Close();
            }
        });

        t.Test("regress/dispatcher timers: closing lets go of the work still waiting for its deadline and of the alarm", () =>
        {
            var clock = new FakeClock(1000);
            var timers = new DispatcherTimers(clock, _ => throw new InvalidOperationException("nothing is due"));
            var (work, alarm) = ScheduleTracked(timers, clock);
            timers.Close();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(work.IsAlive, "the waiting work is still referenced after Close");
            Assert.False(alarm.IsAlive, "the disposed alarm is still referenced after Close");
            GC.KeepAlive(timers);
        });

        t.Test("regress/dispatch turns: closing on the UI thread drops the rest of the turn at once, from another thread only before the next item", () =>
        {
            foreach (bool onUiThread in new[] { true, false })
            {
                var turns = new Turns();
                var counts = new List<int>();
                var ran = new List<int>();
                turns.Submit(() => { turns.Close(onUiThread); counts.Add(turns.Pending); });
                turns.Submit(() => ran.Add(1));
                turns.Submit(() => ran.Add(2));
                turns.Drain();
                Assert.SequenceEqual(new[] { onUiThread ? 0 : 2 }, counts, $"pending right after Close(onUiThread: {onUiThread})");
                Assert.Equal(0, ran.Count, "nothing ran after the close");
                Assert.Equal(0, turns.Pending);
            }
        });

        t.Test("regress/dispatch turns: a nested drain that outgrows the turn runs the outer turn, then the new work, each once", () =>
        {
            foreach (int outer in new[] { 1, 15, 16, 17 })
                foreach (int nested in new[] { 1, 16, 40, 100 })
                {
                    var turns = new Turns();
                    var ran = new List<int>();
                    turns.Submit(() =>
                    {
                        for (int k = 0; k < nested; k++) { int id = 1000 + k; turns.Submit(() => ran.Add(id)); }
                        turns.Drain();
                    });
                    for (int k = 1; k < outer; k++) { int id = k; turns.Submit(() => ran.Add(id)); }
                    turns.Drain();
                    Assert.Equal(0, turns.Reported.Count, $"outer {outer}, nested {nested}: {string.Join("; ", turns.Reported.Select(e => e.Message))}");
                    Assert.SequenceEqual(Enumerable.Range(1, outer - 1).Concat(Enumerable.Range(1000, nested)), ran, $"outer {outer}, nested {nested}");
                    Assert.Equal(0, turns.Pending);
                }
        });

        t.Test("regress/dispatch turns: work that ran, in a turn or a nested drain, is no longer referenced", () =>
        {
            var turns = new Turns();
            var ran = new List<int>();
            var refs = new List<WeakReference>();
            for (int k = 0; k < 5; k++) refs.Add(SubmitTracked(turns, ran, k));
            turns.Drain();
            turns.Submit(() => { for (int k = 10; k < 13; k++) refs.Add(SubmitTracked(turns, ran, k)); turns.Drain(); });
            turns.Submit(() => ran.Add(99));
            turns.Drain();
            Assert.SequenceEqual(new[] { 0, 1, 2, 3, 4, 99, 10, 11, 12 }, ran);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.True(refs.All(r => !r.IsAlive), $"{refs.Count(r => r.IsAlive)} of {refs.Count} finished items still referenced");
            GC.KeepAlive(turns);
        });
    }
}
