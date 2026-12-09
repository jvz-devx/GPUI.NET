using System.Runtime.CompilerServices;
using Gpx.Platform.Windows;
using Gpx.Testing;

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
            var ran = new List<int>();
            int next = 0, wakes = dispatcher.WakeRequests;
            foreach (int burst in new[] { 1, 2, 15, 16, 17, 31, 32, 33, 64, 1000, 3, 5000, 1 })
            {
                int first = next;
                for (int i = 0; i < burst; i++) { int id = next++; dispatcher.DispatchOnMainThread(() => ran.Add(id)); }
                Assert.Equal(burst, dispatcher.Pending);
                Assert.Equal(++wakes, dispatcher.WakeRequests, $"one wake-up for a burst of {burst}");
                dispatcher.Drain();
                Assert.Equal(0, dispatcher.Pending);
                Assert.SequenceEqual(Enumerable.Range(first, burst), ran.Skip(first), $"burst of {burst} in submission order");
            }
            Assert.Equal(next, ran.Count);
            dispatcher.Drain();
            Assert.Equal(wakes, dispatcher.WakeRequests, "an idle turn requests no wake-up");
            dispatcher.Shutdown();
        });

        tests.Test("shutdown from a running item drops the rest of the turn and later submissions, and releases them", () =>
        {
            var dispatcher = New();
            int ran = 0;
            dispatcher.DispatchOnMainThread(() => ran++);
            dispatcher.DispatchOnMainThread(() => { ran++; dispatcher.Shutdown(); dispatcher.DispatchOnMainThread(() => ran += 100); });
            var dropped = Enumerable.Range(0, 40).Select(_ => SubmitTracked(dispatcher, () => ran += 100)).ToArray();
            int wakes = dispatcher.WakeRequests;
            dispatcher.Drain();
            Assert.Equal(2, ran, "nothing after the item that shut the dispatcher down");
            Assert.Equal(0, dispatcher.Pending);
            Assert.Equal(wakes, dispatcher.WakeRequests, "a closed dispatcher requests no wake-up");
            dispatcher.Drain();
            Assert.Equal(2, ran);
            GC.Collect();
            Assert.True(dropped.All(reference => !reference.IsAlive), "dropped work is no longer referenced");
            GC.KeepAlive(dispatcher);
        });

        tests.Test("shutdown from another thread stops the turn before its next item", () =>
        {
            var dispatcher = New();
            int ran = 0;
            using var started = new ManualResetEventSlim();
            using var stopped = new ManualResetEventSlim();
            dispatcher.DispatchOnMainThread(() =>
            {
                ran++;
                started.Set();
                Assert.True(stopped.Wait(TimeSpan.FromSeconds(10)), "the other thread did not shut the dispatcher down");
            });
            var dropped = Enumerable.Range(0, 40).Select(_ => SubmitTracked(dispatcher, () => ran += 100)).ToArray();
            var stopper = new Thread(() =>
            {
                Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
                dispatcher.Shutdown();
                stopped.Set();
            }) { IsBackground = true };
            stopper.Start();
            dispatcher.Drain();
            Assert.True(stopper.Join(TimeSpan.FromSeconds(10)));
            Assert.Equal(1, ran, "only the item that was already running");
            Assert.Equal(0, dispatcher.Pending);
            GC.Collect();
            Assert.True(dropped.All(reference => !reference.IsAlive), "dropped work is no longer referenced");
            GC.KeepAlive(dispatcher);
        });

    });

    static WindowsDispatcher New() => new(postWake: static _ => { }) { MessageWindow = 1 };

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference SubmitTracked(WindowsDispatcher dispatcher, Action body)
    {
        var target = new object();
        dispatcher.DispatchOnMainThread(() => { GC.KeepAlive(target); body(); });
        return new WeakReference(target);
    }
}
#pragma warning restore CA1416
