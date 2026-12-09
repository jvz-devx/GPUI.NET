using System.Runtime.CompilerServices;
using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
/// <summary>What one Drain turn of the Windows dispatcher runs, in which order, and what shutdown drops (no Win32 call: the wake-up
/// is injected).</summary>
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

        tests.Test("pending counts work that has not started: the rest of the turn plus work submitted meanwhile", () =>
        {
            var dispatcher = New();
            var seen = new List<int>();
            dispatcher.DispatchOnMainThread(() => seen.Add(dispatcher.Pending));
            dispatcher.DispatchOnMainThread(() =>
            {
                dispatcher.DispatchOnMainThread(() => seen.Add(dispatcher.Pending));
                dispatcher.DispatchOnMainThread(() => { });
                seen.Add(dispatcher.Pending);
            });
            dispatcher.DispatchOnMainThread(() => seen.Add(dispatcher.Pending));
            Assert.Equal(3, dispatcher.Pending);
            dispatcher.Drain();
            Assert.SequenceEqual(new[] { 2, 3, 2 }, seen, "inside the first turn");
            Assert.Equal(2, dispatcher.Pending, "work submitted during the turn waits for the next one");
            dispatcher.Drain();
            Assert.SequenceEqual(new[] { 2, 3, 2, 1 }, seen);
            Assert.Equal(0, dispatcher.Pending);
            dispatcher.Shutdown();
        });

        tests.Test("a drain inside a running item finishes the outer turn first, then newer work, each item once", () =>
        {
            var dispatcher = New();
            var log = new List<string>();
            dispatcher.DispatchOnMainThread(() =>
            {
                log.Add("a:start");
                dispatcher.DispatchOnMainThread(() => log.Add("d"));
                dispatcher.Drain();
                log.Add("a:end");
            });
            dispatcher.DispatchOnMainThread(() => log.Add("b"));
            dispatcher.DispatchOnMainThread(() => { log.Add("c"); dispatcher.DispatchOnMainThread(() => log.Add("e")); });
            dispatcher.Drain();
            Assert.SequenceEqual(new[] { "a:start", "b", "c", "d", "a:end" }, log.Take(5));
            while (dispatcher.Pending > 0) dispatcher.Drain();
            Assert.SequenceEqual(new[] { "a:start", "b", "c", "d", "a:end", "e" }, log);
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

        tests.Test("producers on four threads racing the draining thread lose nothing and keep their own order", () =>
        {
            var dispatcher = New();
            const int producers = 4, each = 20_000;
            var last = new int[producers];
            Array.Fill(last, -1);
            int ran = 0, outOfOrder = 0;
            using var start = new ManualResetEventSlim();
            var threads = Enumerable.Range(0, producers).Select(producer => new Thread(() =>
            {
                start.Wait();
                for (int i = 0; i < each; i++)
                {
                    int item = i;
                    dispatcher.DispatchOnMainThread(() => { if (last[producer] != item - 1) outOfOrder++; last[producer] = item; ran++; });
                }
            }) { IsBackground = true }).ToArray();
            foreach (var thread in threads) thread.Start();
            start.Set();
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (ran < producers * each && DateTime.UtcNow < deadline) dispatcher.Drain();
            foreach (var thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
            while (dispatcher.Pending > 0) dispatcher.Drain();
            Assert.Equal(producers * each, ran);
            Assert.Equal(0, outOfOrder);
            dispatcher.Shutdown();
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
