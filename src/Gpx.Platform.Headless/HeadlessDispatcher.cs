// Deterministic main-thread dispatcher with a virtual clock (GPUI: TestDispatcher).
using System.Collections.Concurrent;

namespace Gpx.Headless;

/// <summary>
/// Queues main-thread work; DispatchAfter uses a virtual clock advanced explicitly (AdvanceClock) or when idle in Run.
/// With a seed (GPUI: TestDispatcher seed), background-executor work also runs here, on the test thread: main-thread items
/// keep their FIFO order, and the seed decides how background items interleave with them and with each other.
/// </summary>
public sealed partial class HeadlessDispatcher : IPlatformDispatcher, IDeterministicScheduler
{
    readonly int _mainThreadId = Environment.CurrentManagedThreadId;
    readonly List<Action> _background = new();
    readonly Lock _backgroundLock = new();
    bool _inBackground;

    /// <summary>Creates the dispatcher; a seed turns on deterministic background scheduling.</summary>
    public HeadlessDispatcher(int? seed = null)
    {
        Seed = seed;
        if (seed is { } s) Random = new Random(s);
    }

    /// <summary>The scheduling seed, or null when background work runs on the thread pool.</summary>
    public int? Seed { get; }
    /// <summary>Seeded random source (null without a seed); tests may draw from it for their own randomized steps.</summary>
    public Random? Random { get; }
    /// <summary>True with a seed: background work runs on the test thread in seeded order (IDeterministicScheduler).</summary>
    internal bool RunsBackgroundDeterministically => Seed is not null;
    /// <summary>True while seeded background work runs (IDeterministicScheduler).</summary>
    internal bool InBackground => _inBackground;
    bool IDeterministicScheduler.RunsBackgroundDeterministically => RunsBackgroundDeterministically;
    bool IDeterministicScheduler.InBackground => InBackground;
    void IDeterministicScheduler.DispatchBackground(Action work) => DispatchBackground(work);
    bool IDeterministicScheduler.RunAsMainThread(Action work)
    {
        if (!_inBackground || Environment.CurrentManagedThreadId != _mainThreadId) return false;
        _inBackground = false;
        try { work(); } finally { _inBackground = true; }
        return true;
    }
    /// <summary>Background items queued (seeded mode).</summary>
    internal int BackgroundQueuedCount { get { lock (_backgroundLock) return _background.Count; } }
    /// <summary>Queues background work for the seeded scheduler (IDeterministicScheduler).</summary>
    internal void DispatchBackground(Action work)
    {
        lock (_backgroundLock) _background.Add(work);
        _signal.Release();
    }
    readonly ConcurrentQueue<Action> _queue = new();
    readonly PriorityQueue<Action, (TimeSpan Due, long Seq)> _timers = new();
    readonly Lock _timerLock = new();
    readonly SemaphoreSlim _signal = new(0);
    long _seq;

    internal bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId && !_inBackground;
    /// <summary>Virtual time since creation.</summary>
    internal TimeSpan Now { get; private set; }
    /// <summary>Number of queued main-thread actions.</summary>
    public int QueuedCount => _queue.Count;
    /// <summary>Number of armed timers.</summary>
    public int PendingTimers { get { lock (_timerLock) return _timers.Count; } }

    internal void DispatchOnMainThread(Action action) { _queue.Enqueue(action); _signal.Release(); }

    /// <summary>Wakes a blocked <see cref="Wait"/> without queueing work (the platform's Quit uses it).</summary>
    internal void Wake() => _signal.Release();

    internal void DispatchAfter(TimeSpan delay, Action action)
    {
        delay = DispatcherDelay.Validate(delay);
        lock (_timerLock)
        {
            if (Now > TimeSpan.MaxValue - delay) throw new ArgumentOutOfRangeException(nameof(delay));
            _timers.Enqueue(action, (Now + delay, _seq++));
        }
        _signal.Release();
    }

    /// <summary>Runs queued main-thread work until the queue is empty. Returns the number of items run.</summary>
    public int RunQueued()
    {
        int n = 0;
        while (true)
        {
            int bg;
            lock (_backgroundLock) bg = _background.Count;
            bool main = !_queue.IsEmpty;
            if (!main && bg == 0) return n;
            // Seeded: a coin flip between the next main-thread item and a random background item. Unseeded: main first.
            if (bg > 0 && (!main || Random!.Next(2) == 0))
            {
                Action work;
                lock (_backgroundLock)
                {
                    int i = Random is { } r ? r.Next(_background.Count) : 0;
                    work = _background[i];
                    _background.RemoveAt(i);
                }
                _inBackground = true;
                try { work(); } finally { _inBackground = false; }
            }
            else if (_queue.TryDequeue(out var a))
            {
                try { a(); }
                catch (Exception error) { CallbackDiagnostics.Report("gpx-headless", "dispatch", error); throw; }
            }
            else continue;
            n++;
        }
    }

    /// <summary>Runs queued work and timers as the virtual clock advances through each deadline.</summary>
    public void AdvanceClock(TimeSpan by) => AdvanceClock(by, () => RunQueued());

    internal void AdvanceClock(TimeSpan by, Action pump)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        TimeSpan target;
        lock (_timerLock)
            target = Now + by;

        pump();
        while (true)
        {
            lock (_timerLock)
            {
                if (!_timers.TryPeek(out _, out var deadline) || deadline.Due > target)
                {
                    if (target > Now) Now = target;
                    return;
                }
                QueueTimersThrough(deadline.Due);
            }
            pump();
        }
    }

    /// <summary>Advances the clock to the next timer, if any. Returns false when there is none.</summary>
    public bool AdvanceToNextTimer()
    {
        lock (_timerLock)
        {
            if (!_timers.TryPeek(out _, out var deadline)) return false;
            QueueTimersThrough(deadline.Due);
            return true;
        }
    }

    void QueueTimersThrough(TimeSpan deadline)
    {
        if (deadline > Now) Now = deadline;
        while (_timers.TryPeek(out _, out var next) && next.Due <= Now)
            _queue.Enqueue(_timers.Dequeue());
    }

    internal bool Wait(TimeSpan timeout) => _signal.Wait(timeout);
}
