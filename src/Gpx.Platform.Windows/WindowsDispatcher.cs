// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_windows/src/dispatcher.rs: work is queued and the UI thread is
// woken with a posted message to a message-only window).
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

/// <summary>Main-thread dispatcher: work queued from any thread runs on the UI thread, which is woken by a message posted to the
/// platform's message-only window.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsDispatcher : IPlatformDispatcher
{
    internal const uint WM_GPX_DISPATCH = WM.APP + 1;
    readonly DispatcherTimers _timers;
    // Waiting work and the running turn. Guarded by the timers' gate, which every submission holds anyway so that the closed check,
    // the append and the wake-up are one step.
    readonly DispatchTurns _turns;
    readonly Action<nint> _postWake;
    int _posted, _wakeRequests;
    internal nint MessageWindow;
    /// <summary>Managed thread id of the UI thread (the thread that created the <see cref="WindowsPlatform"/>).</summary>
    public int MainThreadId { get; }

    internal WindowsDispatcher(TimeProvider? clock = null, Action<nint>? postWake = null)
    {
        _timers = new DispatcherTimers(clock ?? TimeProvider.System, DispatchOnMainThread);
        _turns = new DispatchTurns(_timers.Gate, static e => WindowsPlatform.ReportException("dispatch", e));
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
            _turns.Add(action);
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
            if (!_turns.Take()) return;
        }
        _turns.Run();
        lock (_timers.Gate)
            if (!_timers.IsClosed && _turns.HasWaiting && _posted == 0) { _posted = 1; Wake(); }
    }

    /// <summary>Submitted work that has not started yet.</summary>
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
