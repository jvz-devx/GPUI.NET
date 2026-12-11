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

        // fix "R11-HAZ: Report a failed dispatcher wake outside the gate and once per run of failures"; R13-REVIEW5 finding 2: the
        // first failing post can also come from DispatchAfter(0) or a timer alarm, which post due work while holding the gate.
        tests.Test("regress/dispatcher: a wake-failure handler that dispatches runs outside the gate, never recurses, and every item still runs once", () =>
            Prop.ForAll(g => (Failures: g.Int(2, 40), Items: g.Int(1, 24), Inline: g.Int(1, 3), Path: g.Pick(Submit.Dispatch, Submit.AfterZero, Submit.Alarm)), input =>
            {
                var clock = new ManualDispatcherClock();
                int failuresLeft = input.Failures, posts = 0, consumed = 0;
                int depth = 0, maxDepth = 0, reports = 0, gateHeld = 0, extraSubmitted = 0, extraRan = 0;
                var testThread = Thread.CurrentThread;
                WindowsDispatcher dispatcher = null!;
                dispatcher = new WindowsDispatcher(clock, _ =>
                {
                    if (Interlocked.Decrement(ref failuresLeft) >= 0) throw new InvalidOperationException("PostMessageW failed: queue full");
                    Interlocked.Increment(ref posts);
                }) { MessageWindow = 1 };
                var previous = CallbackDiagnostics.OnCallbackException;
                // An app handler that shows the error in the UI: it dispatches inline and from another thread. Before the fix it ran
                // under the dispatcher gate and each inline dispatch failed and reported again, recursing until the stack overflowed;
                // the depth cap stops well before that so the test fails instead of crashing.
                CallbackDiagnostics.OnCallbackException = _ =>
                {
                    Interlocked.Increment(ref reports);
                    if (Thread.CurrentThread != testThread) return;
                    maxDepth = Math.Max(maxDepth, ++depth);
                    try
                    {
                        if (depth > 8) return;
                        var other = new Thread(() => { Interlocked.Increment(ref extraSubmitted); dispatcher.DispatchOnMainThread(() => extraRan++); });
                        other.Start();
                        if (!other.Join(TimeSpan.FromSeconds(1))) gateHeld++;
                        for (int i = 0; i < input.Inline; i++) { Interlocked.Increment(ref extraSubmitted); dispatcher.DispatchOnMainThread(() => extraRan++); }
                    }
                    finally { depth--; }
                };
                try
                {
                    var ran = new int[input.Items];
                    for (int i = 0; i < input.Items; i++)
                    {
                        int index = i;
                        if (input.Path == Submit.Dispatch) dispatcher.DispatchOnMainThread(() => ran[index]++);
                        else dispatcher.DispatchAfter(input.Path == Submit.AfterZero ? TimeSpan.Zero : TimeSpan.FromMilliseconds(10), () => ran[index]++);
                    }
                    if (input.Path == Submit.Alarm)
                    {
                        Assert.Equal(0, reports, "nothing is posted before the alarm");
                        clock.Advance(TimeSpan.FromMilliseconds(20));
                        clock.DeliverDueNewestFirst(); // the alarm posts the due items, and the first post fails
                    }
                    Assert.True(maxDepth <= 1, $"the wake-failure handler re-entered itself {maxDepth} deep");
                    Assert.Equal(0, gateHeld, "the handler ran while holding the dispatcher gate");
                    Assert.Equal(1, reports, "one report per run of failed wake posts");
                    int pending = dispatcher.Pending;
                    clock.Advance(TimeSpan.FromMilliseconds(100));
                    clock.DeliverDueNewestFirst();
                    Assert.True(dispatcher.Pending - pending <= 1, $"{dispatcher.Pending - pending} retry timers fired for one run of failures");
                    for (int round = 0; round < 200 && (ran.Any(count => count == 0) || extraRan < extraSubmitted); round++)
                    {
                        if (Volatile.Read(ref posts) > consumed) { consumed++; dispatcher.Drain(); }
                        else { clock.Advance(TimeSpan.FromMilliseconds(100)); clock.DeliverDueNewestFirst(); }
                    }
                    Assert.Equal(string.Join(",", Enumerable.Repeat(1, input.Items)), string.Join(",", ran), "every item runs exactly once");
                    Assert.Equal(extraSubmitted, extraRan, "items the handler dispatched run once");
                }
                finally
                {
                    CallbackDiagnostics.OnCallbackException = previous;
                    dispatcher.Shutdown();
                }
            }, cases: 40));
    }

    // How the property submits its items: each path makes the first wake post, which fails.
    enum Submit { Dispatch, AfterZero, Alarm }
}
