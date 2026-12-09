// Main-thread dispatcher (GPUI: PlatformDispatcher; mirrors gpui_linux/src/linux/dispatcher.rs in spirit: work queued from any
// thread wakes the single UI thread, which runs it between X event batches). The wakeup is an eventfd that the platform's poll()
// loop watches next to the X connection fd. Timers use System.Threading.Timer and then queue onto the main thread.
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>Main-thread work queue for the Linux platform. Thread-safe enqueue; the UI thread drains it.</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe class LinuxDispatcher : IPlatformDispatcher, IDisposable
{
    // Work waiting for a turn, in submission order. Guarded by the timers' gate.
    Action?[] _pending = new Action?[16];
    int _pendingCount;
    // The turn being run: Drain swaps the waiting work in under the gate once, then the UI thread runs it without locking.
    // The array and _turnEnd change only on the UI thread under the gate; _turnNext only advances, on the UI thread.
    Action?[] _turn = new Action?[16];
    int _turnNext, _turnEnd;
    // Set under the gate by Dispose; the UI thread reads it between two items of a turn.
    volatile bool _closed;
    readonly DispatcherTimers _timers;
    readonly IDispatcherWakeFd _wake;
    // True from the eventfd write until the read that clears it (both under the gate), so the descriptor is readable exactly
    // while this is set: no second write for a pending wakeup, and no read when there is nothing to clear.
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
            if (_pendingCount == _pending.Length) Array.Resize(ref _pending, _pendingCount * 2);
            _pending[_pendingCount++] = action;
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
            if (_timers.IsClosed) { DropTurn(); return; }
            if (_signaled)
            {
                _wake.Clear(WakeFd);
                _signaled = false;
            }
            TakeTurn();
            if (_turnNext == _turnEnd) return;
        }
        RunTurn();
        lock (_timers.Gate)
            if (_pendingCount != 0) Signal();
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
            // A Drain inside a running item (PumpEvents from dispatched work): the rest of the outer turn runs first.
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
            catch (Exception e) { LinuxPlatform.ReportException("dispatch", e); }
        }
    }

    /// <summary>Forgets the part of the turn that has not run. Gate held, UI thread.</summary>
    void DropTurn()
    {
        Array.Clear(_turn, _turnNext, _turnEnd - _turnNext);
        _turnNext = _turnEnd;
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
    internal int Pending { get { lock (_timers.Gate) return _timers.IsClosed ? 0 : _pendingCount + (_turnEnd - _turnNext); } }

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
                Array.Clear(_pending, 0, _pendingCount);
                _pendingCount = 0;
                _closed = true;
                // On the UI thread the rest of a running turn is dropped here; from another thread the UI thread drops it
                // before its next item.
                if (IsMainThread) DropTurn();
                int fd = WakeFd;
                WakeFd = -1;
                _wake.Close(fd);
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
