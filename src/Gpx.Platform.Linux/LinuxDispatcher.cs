// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_linux/src/linux/dispatcher.rs in spirit: work queued from any
// thread wakes the single UI thread, which runs it between X event batches). The wakeup is an eventfd that the platform's poll()
// loop watches next to the X connection fd. Timers use System.Threading.Timer and then queue onto the main thread.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Main-thread work queue for the Linux platform. Thread-safe enqueue; the UI thread drains it.</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe class LinuxDispatcher : IPlatformDispatcher, IDispatcherLifecycle, IDisposable
{
    readonly Queue<Action> _queue = new();
    readonly DispatcherTimers _timers;
    readonly IDispatcherWakeFd _wake;
    readonly CancellationTokenSource _shutdown = new();
    CancellationToken IDispatcherLifecycle.ShutdownToken => _shutdown.Token;
    bool _signaled;

    internal LinuxDispatcher(TimeProvider? clock = null, IDispatcherWakeFd? wake = null)
    {
        _timers = new DispatcherTimers(clock ?? TimeProvider.System, DispatchOnMainThread);
        _wake = wake ?? EventFd.Instance;
        MainThreadId = Environment.CurrentManagedThreadId;
        WakeFd = _wake.Open();
        if (WakeFd < 0) throw new InvalidOperationException("eventfd failed (errno " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError() + ")");
    }

    /// <summary>Managed thread id of the UI thread (the one that created the platform).</summary>
    public int MainThreadId { get; }
    internal int WakeFd { get; private set; }
    /// <summary>Whether the caller runs on the UI thread.</summary>
    public bool IsMainThread => Environment.CurrentManagedThreadId == MainThreadId;

    /// <inheritdoc/>
    public void DispatchOnMainThread(Action action)
    {
        lock (_timers.Gate)
        {
            if (_timers.IsClosed) return;
            _queue.Enqueue(action);
            Signal();
        }
    }

    /// <inheritdoc/>
    public void DispatchAfter(TimeSpan delay, Action action) => _timers.Schedule(delay, action);

    /// <summary>Clears the eventfd and runs the work queued before this turn (new work re-signals, so input is not starved).</summary>
    internal void Drain()
    {
        int budget;
        lock (_timers.Gate)
        {
            if (_timers.IsClosed) return;
            _wake.Clear(WakeFd);
            _signaled = false;
            budget = _queue.Count;
        }
        while (budget-- > 0)
        {
            Action? action;
            lock (_timers.Gate)
                if (!_queue.TryDequeue(out action)) return;
            try { action(); }
            catch (Exception e) { LinuxPlatform.ReportException("dispatch", e); }
        }
        lock (_timers.Gate)
            if (_queue.Count != 0) Signal();
    }

    void Signal()
    {
        if (!_signaled)
        {
            _signaled = true;
            _wake.Signal(WakeFd);
        }
    }

    internal int Pending { get { lock (_timers.Gate) return _queue.Count; } }

    /// <summary>Closes the eventfd and drops timers and queued work not yet claimed by the UI thread.</summary>
    public void Dispose()
    {
        bool closed = false;
        try
        {
            lock (_timers.Gate)
            {
                if (_timers.IsClosed) return;
                _timers.Close();
                closed = true;
                _queue.Clear();
                int fd = WakeFd;
                WakeFd = -1;
                _wake.Close(fd);
            }
        }
        finally { if (closed) _shutdown.Cancel(); }
    }

    sealed class EventFd : IDispatcherWakeFd
    {
        internal static readonly EventFd Instance = new();
        public int Open() => LibC.eventfd(0, LibC.EFD_NONBLOCK | LibC.EFD_CLOEXEC);
        public void Signal(int fd) { ulong one = 1; LibC.write(fd, &one, sizeof(ulong)); }
        public void Clear(int fd) { ulong value; LibC.read(fd, &value, sizeof(ulong)); }
        public void Close(int fd) => LibC.close(fd);
    }
}

internal interface IDispatcherWakeFd
{
    int Open();
    void Signal(int fd);
    void Clear(int fd);
    void Close(int fd);
}
