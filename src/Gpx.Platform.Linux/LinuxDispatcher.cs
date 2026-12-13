// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_linux/src/linux/dispatcher.rs in spirit: work queued from any
// thread wakes the single UI thread, which runs it between X event batches). The wakeup is an eventfd that the platform's poll()
// loop watches next to the display connection and a one-shot CLOCK_MONOTONIC timerfd.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Main-thread work queue for the Linux platform. Thread-safe enqueue; the UI thread drains it.</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class LinuxDispatcher : IPlatformDispatcher, IDisposable
{
    readonly DispatcherTimers _timers;
    // Waiting work and the running turn, guarded by the timers' gate.
    readonly DispatchTurns _turns;
    readonly IDispatcherWakeFd _wake;
    // True from the eventfd write until the read that clears it (both under the gate), so the descriptor is readable exactly
    // while this is set: no second write for a pending wakeup, and no read when there is nothing to clear.
    bool _signaled;

    internal LinuxDispatcher(TimeProvider? clock = null, IDispatcherWakeFd? wake = null)
    {
        _timers = new DispatcherTimers(clock ?? TimeProvider.System, DispatchOnMainThread, armPoll: clock is null ? Arm : null);
        _turns = new DispatchTurns(_timers.Gate, static e => LinuxPlatform.ReportException("dispatch", e));
        _wake = wake ?? EventFd.Instance;
        MainThreadId = Environment.CurrentManagedThreadId;
        WakeFd = _wake.Open();
        if (WakeFd < 0) throw new InvalidOperationException("eventfd failed (errno " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError() + ")");
        if (clock is null)
        {
            TimerFd = LibC.timerfd_create(1, LibC.EFD_CLOEXEC | LibC.EFD_NONBLOCK);
            if (TimerFd < 0)
            {
                int error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
                _wake.Close(WakeFd);
                throw new InvalidOperationException($"timerfd_create failed (errno {error})");
            }
        }
    }

    /// <summary>Managed thread id of the UI thread (the one that created the platform).</summary>
    public int MainThreadId { get; }
    internal int WakeFd { get; private set; }
    internal int TimerFd { get; private set; } = -1;
    bool _armed;

    // Called with the deadline queue locked, including for submissions from other threads.
    // Replacing an alarm also clears the old expiration, even while the UI is in poll.
    void Arm(TimeSpan delay)
    {
        long ticks = delay == Timeout.InfiniteTimeSpan ? 0 : delay.Ticks;
        LibC.TimerSpec spec = new() { DelaySeconds = ticks / TimeSpan.TicksPerSecond, DelayNs = ticks % TimeSpan.TicksPerSecond * 100 };
        if (LibC.timerfd_settime(TimerFd, 0, &spec, null) != 0)
            throw new InvalidOperationException($"timerfd_settime failed (errno {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()})");
        _armed = ticks > 0;
    }
    /// <summary>Whether the caller runs on the UI thread.</summary>
    public bool IsMainThread => Environment.CurrentManagedThreadId == MainThreadId;

    /// <inheritdoc/>
    public void DispatchOnMainThread(Action action)
    {
        lock (_timers.Gate)
        {
            if (_timers.IsClosed) return;
            _turns.Add(action);
            Signal();
        }
    }

    /// <inheritdoc/>
    public void DispatchAfter(TimeSpan delay, Action action) => _timers.Schedule(delay, action);

    /// <summary>Clears a pending wakeup and runs the work queued before this turn (new work re-signals, so input is not starved).
    /// A turn with nothing queued and no wakeup pending makes no system call.</summary>
    internal void Drain()
    {
        lock (_timers.Gate)
        {
            if (_timers.IsClosed) { _turns.Drop(); return; }
            ulong expirations;
            if (_armed && LibC.read(TimerFd, &expirations, sizeof(ulong)) == sizeof(ulong))
            {
                _armed = false;
                _timers.PollAlarm();
            }
            if (_signaled)
            {
                _wake.Clear(WakeFd);
                _signaled = false;
            }
            if (!_turns.Take()) return;
        }
        _turns.Run();
        lock (_timers.Gate)
            if (_turns.HasWaiting) Signal();
    }

    void Signal()
    {
        if (!_signaled)
        {
            _signaled = true;
            _wake.Signal(WakeFd);
        }
    }

    /// <summary>Submitted work that has not started yet.</summary>
    internal int Pending { get { lock (_timers.Gate) return _timers.IsClosed ? 0 : _turns.Count; } }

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
                _turns.Close(IsMainThread);
                int fd = WakeFd;
                WakeFd = -1;
                _wake.Close(fd);
                if (TimerFd >= 0) LibC.close(TimerFd);
                TimerFd = -1;
            }
        }
        finally { if (closed) DispatcherLifecycle.Stop(this); }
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
