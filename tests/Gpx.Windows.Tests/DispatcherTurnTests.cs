using Gpx.TestShared;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
/// <summary>What one Drain turn of the Windows dispatcher runs, which wake-ups it requests, and what shutdown drops (no Win32 call: the
/// wake-up is injected). The shared turn queue's own ordering is tested in tests/Gpx.Core.Tests/DispatchTurnsTests.cs.</summary>
static class DispatcherTurnTests
{
    public static void Register(TestRegistry suite) => suite.Group("portable/dispatcher/turn", tests =>
    {
        tests.Test("bursts of every size around the buffer growth points run once each in submission order, one wake-up per burst", () =>
        {
            var dispatcher = New();
            int wakes = dispatcher.WakeRequests;
            Checks(dispatcher).Bursts((_, burst) =>
                Assert.Equal(++wakes, dispatcher.WakeRequests, $"one wake-up for a burst of {burst}"));
            dispatcher.Drain();
            Assert.Equal(wakes, dispatcher.WakeRequests, "an idle turn requests no wake-up");
            dispatcher.Shutdown();
        });

        tests.Test("shutdown from a running item drops the rest of the turn and later submissions, and releases them", () =>
        {
            var dispatcher = New();
            int wakes = 0;
            Checks(dispatcher).StopFromItem(
                beforeDrain: () => wakes = dispatcher.WakeRequests,
                afterDrain: () => Assert.Equal(wakes, dispatcher.WakeRequests, "a closed dispatcher requests no wake-up"));
        });

        tests.Test("shutdown from another thread stops the turn before its next item", () =>
        {
            var dispatcher = New();
            Checks(dispatcher).StopFromOtherThread();
        });
    });

    static WindowsDispatcher New() => new(postWake: static _ => { }) { MessageWindow = 1 };

    static DispatcherTurnChecks Checks(WindowsDispatcher dispatcher) =>
        new(dispatcher, dispatcher.Drain, () => dispatcher.Pending, dispatcher.Shutdown);
}
#pragma warning restore CA1416
