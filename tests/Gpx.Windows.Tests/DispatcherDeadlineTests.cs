using System.Runtime.CompilerServices;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
static class DispatcherDeadlineTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/dispatcher/DispatchAfter", tests =>
    {
        tests.Test("orders overdue deadlines, ties and zero delay despite delayed alarm delivery", () =>
        {
            var clock = new ManualDispatcherClock();
            var dispatcher = new WindowsDispatcher(clock);
            var order = new List<int>();
            Assert.Throws<ArgumentOutOfRangeException>(() => dispatcher.DispatchAfter(TimeSpan.MaxValue, () => { }));
            foreach (var (delay, registration) in new[] { (90, 0), (30, 1), (60, 2), (30, 3) })
                dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(delay), () => order.Add(registration));
            clock.FireEarly();
            Assert.Equal(0, dispatcher.Pending);
            clock.Advance(TimeSpan.FromMilliseconds(100));
            dispatcher.DispatchAfter(TimeSpan.Zero, () => order.Add(4));
            clock.DeliverDueNewestFirst();
            dispatcher.Drain();
            Assert.SequenceEqual(new[] { 1, 3, 2, 0, 4 }, order);
            dispatcher.Shutdown();
        });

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
