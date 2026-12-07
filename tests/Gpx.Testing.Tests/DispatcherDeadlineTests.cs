using Gpx.Headless;
using Gpx.Platform.Mac;

namespace Gpx.Testing.Tests;

static class DispatcherDeadlineTests
{
    public static void Register(TestRegistry suite) => suite.Group("dispatcher/DispatchAfter", tests =>
    {
        tests.Test("Headless rejects a delay outside the common range even after its clock advances", () =>
        {
            var dispatcher = new HeadlessDispatcher();
            dispatcher.AdvanceClock(TimeSpan.FromTicks(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => dispatcher.DispatchAfter(TimeSpan.MaxValue, () => { }));
            Assert.Equal(0, dispatcher.PendingTimers);
        });

        tests.Test("Mac Quit stops each manually driven dispatcher even if native Quit returns early", () =>
        {
            var queue = new Queue<Action>();
            int Pump(double seconds)
            {
                int count = 0;
                while (queue.TryDequeue(out var action)) { action(); count++; }
                return count;
            }
            MacPlatform? first = null;
            var nativeQuit = new Action(() =>
            {
                first?.HandleWillTerminate();
                first = null;
            });
            first = new MacPlatform(new MacDispatcher(post: queue.Enqueue), nativeQuit, Pump);
            first.PumpEvents(0);
            first.Quit();
            var second = new MacPlatform(new MacDispatcher(post: queue.Enqueue), nativeQuit, Pump);
            int calls = 0;
            second.Dispatcher.DispatchAfter(TimeSpan.Zero, () => calls++);
            second.Quit();
            second.Dispatcher.DispatchAfter(TimeSpan.Zero, () => calls++);
            second.PumpEvents(0);
            Assert.Equal(0, calls);
        });

        tests.Test("Mac posts overdue timers in deadline order and rejects over-range delays", () =>
        {
            var clock = new ManualDispatcherClock();
            var queue = new Queue<Action>();
            var dispatcher = new MacDispatcher(clock, queue.Enqueue);
            var order = new List<int>();
            Assert.Throws<ArgumentOutOfRangeException>(() => dispatcher.DispatchAfter(TimeSpan.MaxValue, () => { }));
            dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(20), () => order.Add(2));
            dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(10), () => order.Add(1));
            clock.Advance(TimeSpan.FromMilliseconds(20));
            dispatcher.DispatchAfter(TimeSpan.Zero, () => order.Add(3));
            clock.DeliverDueNewestFirst();
            while (queue.TryDequeue(out var action)) action();
            Assert.SequenceEqual(new[] { 1, 2, 3 }, order);
            dispatcher.Shutdown();
        });
    });
}
