// Deterministic main-thread dispatcher with a virtual clock (GPUI: TestDispatcher).
using System.Collections.Concurrent;

namespace Gpx.Headless;

/// <summary>
/// Queues main-thread work; DispatchAfter uses a virtual clock advanced explicitly (AdvanceClock) or when idle in Run.
/// With a seed (GPUI: TestDispatcher seed), background-executor work also runs here, on the test thread: main-thread items
/// keep their FIFO order, and the seed decides how background items interleave with them and with each other.
/// </summary>
public sealed class HeadlessDispatcher : IPlatformDispatcher, IDeterministicScheduler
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
    /// <inheritdoc/>
    public bool RunsBackgroundDeterministically => Seed is not null;
    /// <inheritdoc/>
    public bool InBackground => _inBackground;
    /// <summary>Background items queued (seeded mode).</summary>
    public int BackgroundQueuedCount { get { lock (_backgroundLock) return _background.Count; } }
    /// <inheritdoc/>
    public void DispatchBackground(Action work)
    {
        lock (_backgroundLock) _background.Add(work);
        _signal.Release();
    }
    readonly ConcurrentQueue<Action> _queue = new();
    readonly List<(TimeSpan Due, long Seq, Action Action)> _timers = new();
    readonly Lock _timerLock = new();
    readonly SemaphoreSlim _signal = new(0);
    long _seq;

    /// <inheritdoc/>
    public bool IsMainThread => Environment.CurrentManagedThreadId == _mainThreadId && !_inBackground;
    /// <summary>Virtual time since creation.</summary>
    public TimeSpan Now { get; private set; }
    /// <summary>Number of queued main-thread actions.</summary>
    public int QueuedCount => _queue.Count;
    /// <summary>Number of armed timers.</summary>
    public int PendingTimers { get { lock (_timerLock) return _timers.Count; } }

    /// <inheritdoc/>
    public void DispatchOnMainThread(Action action) { _queue.Enqueue(action); _signal.Release(); }

    /// <inheritdoc/>
    public void DispatchAfter(TimeSpan delay, Action action)
    {
        delay = DispatcherDelay.Validate(delay);
        lock (_timerLock)
        {
            if (Now > TimeSpan.MaxValue - delay) throw new ArgumentOutOfRangeException(nameof(delay));
            _timers.Add((Now + delay, _seq++, action));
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
            else if (_queue.TryDequeue(out var a)) a();
            else continue;
            n++;
        }
    }

    /// <summary>Moves the virtual clock forward and queues timers that became due (in due order).</summary>
    public void AdvanceClock(TimeSpan by)
    {
        lock (_timerLock)
        {
            Now += by;
            _timers.Sort((a, b) => a.Due != b.Due ? a.Due.CompareTo(b.Due) : a.Seq.CompareTo(b.Seq));
            while (_timers.Count > 0 && _timers[0].Due <= Now) { _queue.Enqueue(_timers[0].Action); _timers.RemoveAt(0); }
        }
    }

    /// <summary>Advances the clock to the next timer, if any. Returns false when there is none.</summary>
    public bool AdvanceToNextTimer()
    {
        TimeSpan next;
        lock (_timerLock)
        {
            if (_timers.Count == 0) return false;
            next = _timers.Min(t => t.Due);
        }
        AdvanceClock(next > Now ? next - Now : TimeSpan.Zero);
        return true;
    }

    internal bool Wait(TimeSpan timeout) => _signal.Wait(timeout);
}
