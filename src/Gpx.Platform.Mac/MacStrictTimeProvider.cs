using System.Runtime.InteropServices;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// The system clock with strict GCD timers (gpx_timer_*: DISPATCH_TIMER_STRICT, no leeway) instead of System.Threading.Timer. The Mac
/// dispatcher arms its alarm here, so DispatchAfter, and with it the frame throttle's deferred-frame retry, stays on time when the
/// process runs as a darwin background process (PRIO_DARWIN_BG, e.g. `taskpolicy -b` or a GitHub macOS runner). There the kernel
/// coalesces ordinary timers: a 20 ms System.Threading.Timer fired 97 ms late, a strict GCD timer 0.03 ms (MacBook, R12-MACCI).
/// </summary>
internal sealed unsafe class MacStrictTimeProvider : TimeProvider
{
    internal static readonly MacStrictTimeProvider Instance = new();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new StrictTimer(callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    sealed class StrictTimer : ITimer
    {
        readonly TimerCallback _callback;
        readonly object? _state;
        readonly Lock _gate = new();
        nint _native;

        internal StrictTimer(TimerCallback callback, object? state)
        {
            _callback = callback;
            _state = state;
            // The handle keeps this object alive while GCD can still call back; the cancel handler frees it.
            var self = GCHandle.ToIntPtr(GCHandle.Alloc(this));
            _native = N.gpx_timer_create(&Fire, &Cancelled, self);
            if (_native == 0)
            {
                GCHandle.FromIntPtr(self).Free();
                throw new InvalidOperationException("gpx_timer_create failed");
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_gate)
            {
                if (_native == 0) return false;
                N.gpx_timer_set(_native, Nanoseconds(dueTime), Nanoseconds(period));
                return true;
            }
        }

        // Infinite (-1 ms) = never; other values are validated by the callers (DispatcherDelay) and clamped to zero here.
        static long Nanoseconds(TimeSpan t) => t == Timeout.InfiniteTimeSpan ? -1 : t <= TimeSpan.Zero ? 0
            : t.Ticks > long.MaxValue / 100 ? long.MaxValue : t.Ticks * 100;

        public void Dispose()
        {
            lock (_gate)
            {
                if (_native == 0) return;
                N.gpx_timer_destroy(_native);
                _native = 0;
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        [UnmanagedCallersOnly]
        static void Fire(nint ctx)
        {
            var timer = (StrictTimer)GCHandle.FromIntPtr(ctx).Target!;
            timer._callback(timer._state);
        }

        [UnmanagedCallersOnly]
        static void Cancelled(nint ctx) => GCHandle.FromIntPtr(ctx).Free();
    }
}
