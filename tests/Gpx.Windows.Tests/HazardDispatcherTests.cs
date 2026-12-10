using Gpx.Platform.Windows;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

#pragma warning disable CA1416
// R11 race hunt: the Windows dispatcher under failing wake posts and concurrent submitters.
static class HazardDispatcherTests
{
    public static void Register(TestRegistry tests)
    {
        // fix "R11-HAZ: Keep the Windows dispatcher waking after a failed PostMessage"
        tests.Test("regress/dispatcher: a failed wake post never latches the queue and every item runs once", () =>
            Prop.ForAll(g => (Failures: g.Int(1, 4), Items: g.Int(1, 24), Threads: g.Int(1, 4)), input =>
            {
                var clock = new ManualDispatcherClock();
                int failuresLeft = input.Failures, posts = 0, consumed = 0, escaped = 0;
                var dispatcher = new WindowsDispatcher(clock, _ =>
                {
                    if (Interlocked.Decrement(ref failuresLeft) >= 0) throw new InvalidOperationException("PostMessageW failed: queue full");
                    Interlocked.Increment(ref posts);
                }) { MessageWindow = 1 };
                var ran = new int[input.Items];
                using var start = new Barrier(input.Threads);
                var workers = Enumerable.Range(0, input.Threads).Select(t => new Thread(() =>
                {
                    start.SignalAndWait();
                    for (int i = t; i < input.Items; i += input.Threads)
                    {
                        int index = i;
                        try { dispatcher.DispatchOnMainThread(() => ran[index]++); }
                        catch (InvalidOperationException) { Interlocked.Increment(ref escaped); }
                    }
                })).ToList();
                workers.ForEach(worker => worker.Start());
                foreach (var worker in workers) Assert.True(worker.Join(TimeSpan.FromSeconds(10)), "a submitter deadlocked");
                Assert.Equal(0, escaped, "a failed wake post threw into the submitting thread");
                // The UI thread's message loop: one Drain per delivered post; when nothing is posted, let time pass so a retry fires.
                for (int round = 0; round < 64 && ran.Any(count => count == 0); round++)
                {
                    if (Volatile.Read(ref posts) > consumed) { consumed++; dispatcher.Drain(); }
                    else { clock.Advance(TimeSpan.FromMilliseconds(100)); clock.DeliverDueNewestFirst(); }
                }
                Assert.Equal(string.Join(",", Enumerable.Repeat(1, input.Items)), string.Join(",", ran), "every item runs exactly once");
                dispatcher.Shutdown();
            }, cases: 60));
    }
}
