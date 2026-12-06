// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_windows/src/dispatcher.rs: work is queued and the UI thread is
// woken with a posted message to a message-only window).
using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

/// <summary>Main-thread dispatcher: work queued from any thread runs on the UI thread, which is woken by a message posted to the
/// platform's message-only window. Timers use thread-pool timers that queue the action when they fire.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDispatcher : IPlatformDispatcher
{
    internal const uint WM_GPX_DISPATCH = WM.APP + 1;
    readonly ConcurrentQueue<Action> _queue = new();
    readonly HashSet<Timer> _timers = [];
    int _posted, _wakeRequests;
    internal nint MessageWindow;
    /// <summary>Managed thread id of the UI thread (the thread that created the <see cref="WindowsPlatform"/>).</summary>
    public int MainThreadId { get; }

    internal WindowsDispatcher() => MainThreadId = Environment.CurrentManagedThreadId;

    /// <summary>True on the UI thread.</summary>
    public bool IsMainThread => Environment.CurrentManagedThreadId == MainThreadId;

    /// <summary>Queues <paramref name="action"/> to run on the UI thread in FIFO order. Callable from any thread; one wake-up message is
    /// posted per batch.</summary>
    public void DispatchOnMainThread(Action action)
    {
        _queue.Enqueue(action);
        if (Interlocked.Exchange(ref _posted, 1) == 0) Wake();
    }

    /// <summary>One wake-up per batch (as upstream's wake_posted flag): posts WM_GPX_DISPATCH to the message window.</summary>
    void Wake()
    {
        Interlocked.Increment(ref _wakeRequests);
        if (MessageWindow != 0) User32.PostMessageW(MessageWindow, WM_GPX_DISPATCH, 0, 0);
    }

    /// <summary>Wake-ups requested so far (tests: one per batch of queued work, not one per item).</summary>
    internal int WakeRequests => Volatile.Read(ref _wakeRequests);

    /// <summary>Runs <paramref name="action"/> on the UI thread after <paramref name="delay"/> (timer resolution about 15 ms on Windows).
    /// Never early on the monotonic clock (<see cref="IPlatformDispatcher.Now"/>): a timer that fires before the due time (.NET timers
    /// follow the coarse system tick) is re-armed for the rest, as upstream's kernel thread-pool timers never fire early. A delay of
    /// zero or less queues it immediately.</summary>
    public void DispatchAfter(TimeSpan delay, Action action)
    {
        if (delay <= TimeSpan.Zero) { DispatchOnMainThread(action); return; }
        long due = System.Diagnostics.Stopwatch.GetTimestamp() + (long)Math.Ceiling(delay.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
        Timer? t = null;
        t = new Timer(_ =>
        {
            var left = System.Diagnostics.Stopwatch.GetElapsedTime(System.Diagnostics.Stopwatch.GetTimestamp(), due);
            if (left > TimeSpan.Zero) { t!.Change(TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds)), Timeout.InfiniteTimeSpan); return; }
            lock (_timers) _timers.Remove(t!);
            t!.Dispose();
            DispatchOnMainThread(action);
        });
        lock (_timers) _timers.Add(t);
        t.Change(delay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Runs queued work on the UI thread (called for WM_GPX_DISPATCH and once when the loop starts).</summary>
    internal void Drain()
    {
        Volatile.Write(ref _posted, 0);
        int budget = _queue.Count; // don't starve input: run what was queued before this turn, re-post for the rest
        while (budget-- > 0 && _queue.TryDequeue(out var a))
        {
            try { a(); }
            catch (Exception e) { WindowsPlatform.ReportException("dispatch", e); }
        }
        if (!_queue.IsEmpty && Interlocked.Exchange(ref _posted, 1) == 0) Wake();
    }

    internal int Pending => _queue.Count;
}
