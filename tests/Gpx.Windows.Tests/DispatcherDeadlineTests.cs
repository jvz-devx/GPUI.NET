using System.Runtime.CompilerServices;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
static class DispatcherDeadlineTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/dispatcher/DispatchAfter", tests =>
    {

        tests.Test("shutdown releases queued and future timers and ignores a stale alarm", () =>
        {
            var clock = new ManualDispatcherClock();
            var dispatcher = new WindowsDispatcher(clock);
            var posted = RegisterTarget(dispatcher, TimeSpan.FromMilliseconds(10));
            var future = RegisterTarget(dispatcher, TimeSpan.FromDays(1));
            var staleWake = clock.CaptureWake();
            clock.Advance(TimeSpan.FromMilliseconds(10));
            clock.DeliverDueNewestFirst();
            Assert.Equal(1, dispatcher.Pending);
            dispatcher.Shutdown();
            dispatcher.Shutdown();
            int wakes = dispatcher.WakeRequests;
            staleWake();
            dispatcher.DispatchOnMainThread(() => { });
            dispatcher.DispatchAfter(TimeSpan.Zero, () => { });
            Assert.Equal(wakes, dispatcher.WakeRequests);
            Assert.Equal(0, dispatcher.Pending);
            Assert.Equal(0, clock.ActiveCount);
            GC.Collect();
            Assert.False(posted.IsAlive);
            Assert.False(future.IsAlive);
        });
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference RegisterTarget(WindowsDispatcher dispatcher, TimeSpan delay)
    {
        var target = new object();
        dispatcher.DispatchAfter(delay, () => GC.KeepAlive(target));
        return new WeakReference(target);
    }
}
#pragma warning restore CA1416
