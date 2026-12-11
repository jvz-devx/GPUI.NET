// Main-thread dispatcher (upstream gpui_windows dispatcher.rs): work is queued and the UI thread is woken by one message per batch
// posted to the platform's message-only window.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsDispatcher : IPlatformDispatcher
{
    internal const uint WM_GPX_DISPATCH = WM.APP + 1;
    readonly DispatcherTimers _timers;
    // Guarded by the timers' gate, which every submission holds so that the closed check, the append and the wake-up are one step.
    readonly DispatchTurns _turns;
    readonly Action<nint> _postWake;
    readonly TimeProvider _clock;
    int _posted, _wakeRequests;
    // Guarded by the gate. _wakeFailing: a failed post was reported and no post has succeeded since. _retryDeadline: timestamp
    // until which the armed retry timer is still pending, so a run of failures arms one timer, not one per failure.
    bool _wakeFailing;
    long _retryDeadline = long.MinValue;
    // The first failure of a run, waiting for a thread that leaves the gate to report it. Set under the gate, taken by exchange.
    Exception? _unreportedWake;
    static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(16);
    internal nint MessageWindow;
    public int MainThreadId { get; }

    internal WindowsDispatcher(TimeProvider? clock = null, Action<nint>? postWake = null)
    {
        _clock = clock ?? TimeProvider.System;
        _timers = new DispatcherTimers(_clock, DispatchOnMainThread, ReportWakeFailure);
        _turns = new DispatchTurns(_timers.Gate, static e => WindowsPlatform.ReportException("dispatch", e));
        _postWake = postWake ?? PostNativeWake;
        MainThreadId = Environment.CurrentManagedThreadId;
    }

    // PostMessageW fails when the thread's message queue is full (10,000 posted messages); Wake retries instead of latching.
    internal static void PostNativeWake(nint window)
    {
        if (User32.PostMessageW(window, WM_GPX_DISPATCH, 0, 0) == 0) throw new InvalidOperationException("PostMessageW failed to wake the UI thread");
    }

    public bool IsMainThread => Environment.CurrentManagedThreadId == MainThreadId;

    // FIFO from any thread; ignored after shutdown.
    public void DispatchOnMainThread(Action action)
    {
        lock (_timers.Gate)
        {
            if (_timers.IsClosed) return;
            _turns.Add(action);
            if (_posted == 0) { _posted = 1; Wake(); }
        }
        ReportWakeFailure();
    }

    // Called under the gate. Keeps the failure for ReportWakeFailure, which runs once the gate is released: the report runs the
    // app's OnCallbackException handler, which may dispatch or wait for a thread that does. Only the first failure of a run is kept,
    // so a handler that dispatches while posts keep failing cannot recurse.
    void Wake()
    {
        Interlocked.Increment(ref _wakeRequests);
        if (MessageWindow == 0) return;
        try
        {
            _postWake(MessageWindow);
            _wakeFailing = false;
        }
        catch (Exception error)
        {
            // A failed post must not latch _posted: the next submission posts again, and a short timer submits one so queued
            // work runs even if nothing else is dispatched. The timer re-arms when it fires into another failure.
            _posted = 0;
            long now = _clock.GetTimestamp();
            if (now >= _retryDeadline)
            {
                _retryDeadline = now + RetryDelay.Ticks * _clock.TimestampFrequency / TimeSpan.TicksPerSecond;
                _timers.Schedule(RetryDelay, static () => { });
            }
            if (_wakeFailing) return;
            _wakeFailing = true;
            _unreportedWake = error;
        }
    }

    // Reports a kept wake failure once this thread holds no gate. A post can fail under a gate the caller already holds: DispatchAfter
    // and a timer alarm post due work from inside the timers' gate, and Wake schedules its retry there. Those return here through
    // the timers' released callback, and only the outermost exit, where the gate is free, reports.
    void ReportWakeFailure()
    {
        if (_timers.Gate.IsHeldByCurrentThread || Volatile.Read(ref _unreportedWake) is null) return;
        if (Interlocked.Exchange(ref _unreportedWake, null) is { } error) WindowsPlatform.ReportException("dispatcher wake", error);
    }

    internal int WakeRequests => Volatile.Read(ref _wakeRequests);

    public void DispatchAfter(TimeSpan delay, Action action) => _timers.Schedule(delay, action);

    // WM_GPX_DISPATCH (and once at loop start). Work submitted during the turn waits for the next one and requests a wake-up.
    internal void Drain()
    {
        lock (_timers.Gate)
        {
            _posted = 0;
            if (!_turns.Take()) return;
        }
        _turns.Run();
        lock (_timers.Gate)
            if (!_timers.IsClosed && _turns.HasWaiting && _posted == 0) { _posted = 1; Wake(); }
        ReportWakeFailure();
    }

    internal int Pending { get { lock (_timers.Gate) return _timers.IsClosed ? 0 : _turns.Count; } }

    internal void Shutdown()
    {
        try
        {
            lock (_timers.Gate)
            {
                try { _timers.Close(); }
                finally { _turns.Close(IsMainThread); }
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
