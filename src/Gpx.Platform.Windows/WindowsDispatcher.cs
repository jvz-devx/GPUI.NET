// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_windows/src/dispatcher.rs: work is queued and the UI thread is
// woken with a posted message to a message-only window).
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

/// <summary>Main-thread dispatcher: work queued from any thread runs on the UI thread, which is woken by a message posted to the
/// platform's message-only window.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDispatcher : IPlatformDispatcher
{
    internal const uint WM_GPX_DISPATCH = WM.APP + 1;
    // Work waiting for a turn, in submission order. Guarded by the timers' gate, which every submission holds anyway so that the
    // closed check, the append and the wake-up are one step.
    Action?[] _pending = new Action?[16];
    int _pendingCount;
    // The turn being run: Drain swaps the waiting work in under the gate once, then the UI thread runs it without locking.
    // The array and _turnEnd change only on the UI thread under the gate; _turnNext only advances, on the UI thread.
    Action?[] _turn = new Action?[16];
    int _turnNext, _turnEnd;
    // Set under the gate by Shutdown; the UI thread reads it between two items of a turn.
    volatile bool _closed;
    readonly DispatcherTimers _timers;
    readonly Action<nint> _postWake;
    int _posted, _wakeRequests;
    internal nint MessageWindow;
    /// <summary>Managed thread id of the UI thread (the thread that created the <see cref="WindowsPlatform"/>).</summary>
    public int MainThreadId { get; }

    internal WindowsDispatcher(TimeProvider? clock = null, Action<nint>? postWake = null)
    {
        _timers = new DispatcherTimers(clock ?? TimeProvider.System, DispatchOnMainThread);
        _postWake = postWake ?? PostNativeWake;
        MainThreadId = Environment.CurrentManagedThreadId;
    }

    static void PostNativeWake(nint window) => User32.PostMessageW(window, WM_GPX_DISPATCH, 0, 0);

    /// <summary>True on the UI thread.</summary>
    public bool IsMainThread => Environment.CurrentManagedThreadId == MainThreadId;

    /// <summary>Queues <paramref name="action"/> to run on the UI thread in FIFO order. Callable from any thread; one wake-up message is
    /// posted per batch. Submissions after shutdown are ignored.</summary>
    public void DispatchOnMainThread(Action action)
    {
        lock (_timers.Gate)
        {
            if (_timers.IsClosed) return;
            if (_pendingCount == _pending.Length) Array.Resize(ref _pending, _pendingCount * 2);
            _pending[_pendingCount++] = action;
            if (_posted == 0) { _posted = 1; Wake(); }
        }
    }

    /// <summary>One wake-up per batch (as upstream's wake_posted flag): posts WM_GPX_DISPATCH to the message window.</summary>
    void Wake()
    {
        Interlocked.Increment(ref _wakeRequests);
        if (MessageWindow != 0) _postWake(MessageWindow);
    }

    /// <summary>Wake-ups requested so far (tests: one per batch of queued work, not one per item).</summary>
    internal int WakeRequests => Volatile.Read(ref _wakeRequests);

    /// <inheritdoc/>
    public void DispatchAfter(TimeSpan delay, Action action) => _timers.Schedule(delay, action);

    /// <summary>Runs queued work on the UI thread (called for WM_GPX_DISPATCH and once when the loop starts). Work submitted during
    /// the turn waits for the next one and requests a wake-up.</summary>
    internal void Drain()
    {
        lock (_timers.Gate)
        {
            _posted = 0;
            TakeTurn();
            if (_turnNext == _turnEnd) return;
        }
        RunTurn();
        lock (_timers.Gate)
            if (!_timers.IsClosed && _pendingCount != 0 && _posted == 0) { _posted = 1; Wake(); }
    }

    /// <summary>Moves the waiting work into the turn. Gate held, UI thread.</summary>
    void TakeTurn()
    {
        if (_pendingCount == 0) return;
        if (_turnNext == _turnEnd)
        {
            // Every slot of a finished turn is null again, so the two arrays just trade places.
            (_turn, _pending) = (_pending, _turn);
            _turnNext = 0;
            _turnEnd = _pendingCount;
        }
        else
        {
            // A Drain inside a running item (a nested message loop): the rest of the outer turn runs first.
            if (_turnEnd + _pendingCount > _turn.Length) Array.Resize(ref _turn, Math.Max(_turn.Length * 2, _turnEnd + _pendingCount));
            Array.Copy(_pending, 0, _turn, _turnEnd, _pendingCount);
            Array.Clear(_pending, 0, _pendingCount);
            _turnEnd += _pendingCount;
        }
        _pendingCount = 0;
    }

    void RunTurn()
    {
        while (true)
        {
            if (_closed) { lock (_timers.Gate) DropTurn(); return; }
            int next = _turnNext;
            if (next >= _turnEnd) return;
            var turn = _turn;
            var action = turn[next]!;
            turn[next] = null;
            _turnNext = next + 1;
            try { action(); }
            catch (Exception e) { WindowsPlatform.ReportException("dispatch", e); }
        }
    }

    /// <summary>Forgets the part of the turn that has not run. Gate held, UI thread.</summary>
    void DropTurn()
    {
        Array.Clear(_turn, _turnNext, _turnEnd - _turnNext);
        _turnNext = _turnEnd;
    }

    /// <summary>Submitted work that has not started yet.</summary>
    internal int Pending { get { lock (_timers.Gate) return _timers.IsClosed ? 0 : _pendingCount + (_turnEnd - _turnNext); } }

    internal void Shutdown()
    {
        try
        {
            lock (_timers.Gate)
            {
                try { _timers.Close(); }
                finally
                {
                    Array.Clear(_pending, 0, _pendingCount);
                    _pendingCount = 0;
                    _closed = true;
                    // On the UI thread the rest of a running turn is dropped here; from another thread the UI thread drops it
                    // before its next item.
                    if (IsMainThread) DropTurn();
                }
            }
        }
        finally
        {
            if (!_timers.Gate.IsHeldByCurrentThread) DispatcherLifecycle.Stop(this);
            else ThreadPool.UnsafeQueueUserWorkItem(static (WindowsDispatcher dispatcher) =>
            {
                lock (dispatcher._timers.Gate) { }
                DispatcherLifecycle.Stop(dispatcher);
            }, this, preferLocal: false);
        }
    }
}
