// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_linux/src/linux/dispatcher.rs in spirit: work queued from any
// thread wakes the single UI thread, which runs it between X event batches). The wakeup is an eventfd that the platform's poll()
// loop watches next to the X connection fd. Timers use System.Threading.Timer and then queue onto the main thread.
using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Main-thread work queue for the Linux platform. Thread-safe enqueue; the UI thread drains it.</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe class LinuxDispatcher : IPlatformDispatcher, IDisposable
{
    readonly ConcurrentQueue<Action> _queue = new();
    readonly HashSet<Timer> _timers = [];
    int _signaled;

    internal LinuxDispatcher()
    {
        MainThreadId = Environment.CurrentManagedThreadId;
        WakeFd = LibC.eventfd(0, LibC.EFD_NONBLOCK | LibC.EFD_CLOEXEC);
        if (WakeFd < 0) throw new InvalidOperationException("eventfd failed (errno " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError() + ")");
    }

    /// <summary>Managed thread id of the UI thread (the one that created the platform).</summary>
    public int MainThreadId { get; }
    internal int WakeFd { get; private set; }
    /// <summary>Whether the caller runs on the UI thread.</summary>
    public bool IsMainThread => Environment.CurrentManagedThreadId == MainThreadId;

    /// <summary>Queues work for the UI thread and wakes its poll loop.</summary>
    public void DispatchOnMainThread(Action action)
    {
        _queue.Enqueue(action);
        if (Interlocked.Exchange(ref _signaled, 1) == 0 && WakeFd >= 0)
        {
            ulong one = 1;
            LibC.write(WakeFd, &one, 8);
        }
    }

    /// <summary>Runs action on the UI thread after the delay.</summary>
    public void DispatchAfter(TimeSpan delay, Action action)
    {
        if (delay <= TimeSpan.Zero) { DispatchOnMainThread(action); return; }
        Timer? t = null;
        t = new Timer(_ =>
        {
            lock (_timers) _timers.Remove(t!);
            t!.Dispose();
            DispatchOnMainThread(action);
        });
        lock (_timers) _timers.Add(t);
        t.Change(delay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Clears the eventfd and runs the work queued before this turn (new work re-signals, so input is not starved).</summary>
    internal void Drain()
    {
        ulong v;
        LibC.read(WakeFd, &v, 8);
        Volatile.Write(ref _signaled, 0);
        int budget = _queue.Count;
        while (budget-- > 0 && _queue.TryDequeue(out var a))
        {
            try { a(); }
            catch (Exception e) { LinuxPlatform.ReportException("dispatch", e); }
        }
        if (!_queue.IsEmpty && Interlocked.Exchange(ref _signaled, 1) == 0)
        {
            ulong one = 1;
            LibC.write(WakeFd, &one, 8);
        }
    }

    internal int Pending => _queue.Count;

    /// <summary>Closes the eventfd and cancels pending timers.</summary>
    public void Dispose()
    {
        lock (_timers) { foreach (var t in _timers) t.Dispose(); _timers.Clear(); }
        if (WakeFd >= 0) { LibC.close(WakeFd); WakeFd = -1; }
    }
}
