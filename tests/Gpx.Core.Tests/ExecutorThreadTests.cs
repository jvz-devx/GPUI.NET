using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Lane C1 (X2, core part): executor semantics with real threads. TestAppContext.New() without a seed runs background-executor work on
// the .NET thread pool (real threads); only main-thread work and timers go through the headless dispatcher. Complements lane M2's macOS
// test (Render group "dispatcher": the real AppKit main queue). Waits are bounded (10 s) and sleep between checks; nothing spins.
static class ExecutorThreadTests
{
    static void RunUntil(TestAppContext cx, Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            cx.RunUntilParked();
            if (done()) return;
            if (DateTime.UtcNow > deadline) Assert.Fail($"timed out waiting for {what}");
            Thread.Sleep(1);
        }
    }

    public static void Register(TestRegistry t) => t.Group("executor-threads", t =>
    {
        t.Test("unseeded headless app: background work runs on pool threads, awaits in Spawn resume on the main thread", () =>
        {
            using var cx = TestAppContext.New();
            Assert.False(cx.Dispatcher.RunsBackgroundDeterministically, "no seed: real threads");
            int main = Environment.CurrentManagedThreadId;
            int worker = -1, resumed = -1; bool workerSawMain = true, resumedOnMain = false;
            var task = cx.App.Spawn(async app =>
            {
                worker = await app.BackgroundExecutor.Run(() => { workerSawMain = cx.Dispatcher.IsMainThread; return Environment.CurrentManagedThreadId; });
                resumed = Environment.CurrentManagedThreadId;
                resumedOnMain = cx.Dispatcher.IsMainThread;
            });
            RunUntil(cx, () => task.IsCompleted, "the spawned task");
            Assert.True(task.IsCompletedSuccessfully, task.Exception?.ToString());
            Assert.NotEqual(main, worker, "work ran off the main thread");
            Assert.False(workerSawMain, "IsMainThread is false on the worker");
            Assert.Equal(main, resumed, "continuation back on the main thread");
            Assert.True(resumedOnMain);
        });

        t.Test("background items run in parallel (two items meet at a barrier)", () =>
        {
            using var cx = TestAppContext.New();
            using var barrier = new Barrier(2);
            var a = cx.App.BackgroundExecutor.Run(() => barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            var b = cx.App.BackgroundExecutor.Run(() => barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
            Assert.True(Task.WaitAll([a, b], TimeSpan.FromSeconds(15)), "both finished");
            Assert.True(a.Result && b.Result, "both reached the barrier together: real concurrency");
            RunUntil(cx, () => cx.App.BackgroundExecutor.PendingCount == 0, "pending count back to 0");
        });

        t.Test("entity access off the main thread throws with a fix; dispatching to the main thread is thread-safe and FIFO per sender", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            Exception? offThread = null;
            cx.App.BackgroundExecutor.Run(() => { try { e.Update(cx.App, (c, _) => c.Count++); } catch (Exception x) { offThread = x; } }).Wait(TimeSpan.FromSeconds(10));
            Assert.True(offThread is InvalidOperationException ioe && ioe.Message.Contains("not the main (UI) thread"), offThread?.ToString() ?? "nothing thrown");
            Assert.Equal(0, cx.Read(e).Count);

            const int Senders = 4, Each = 250;
            var seen = new List<(int Sender, int Seq, bool Main)>();
            var senders = Enumerable.Range(0, Senders).Select(s => Task.Run(() =>
            {
                for (int i = 0; i < Each; i++) { int seq = i; cx.Dispatcher.DispatchOnMainThread(() => seen.Add((s, seq, cx.Dispatcher.IsMainThread))); }
            })).ToArray();
            Assert.True(Task.WaitAll(senders, TimeSpan.FromSeconds(10)));
            RunUntil(cx, () => seen.Count == Senders * Each, "all posts");
            Assert.True(seen.TrueForAll(x => x.Main), "every post ran on the main thread");
            for (int s = 0; s < Senders; s++)
                Assert.SequenceEqual(Enumerable.Range(0, Each), seen.Where(x => x.Sender == s).Select(x => x.Seq), $"sender {s} in order");
        });

        t.Test("results from pool threads reach entities through the main thread; timers stay on the virtual clock", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            Task? task = null;
            cx.Update(app => e.Update(app, (c, ecx) =>
            {
                task = ecx.Spawn(async (weak, acx) =>
                {
                    var sums = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => acx.BackgroundExecutor.Run(() => Enumerable.Range(0, 1000).Sum() + i)));
                    weak.Update(acx, (cc, ccx) => { cc.Count = sums.Sum(); ccx.Notify(); });
                    await acx.BackgroundExecutor.Timer(TimeSpan.FromSeconds(5));
                    weak.Update(acx, (cc, _) => cc.Count = -1);
                });
            }));
            RunUntil(cx, () => cx.Read(e).Count != 0, "background sums applied");
            Assert.Equal(8 * 499500 + 28, cx.Read(e).Count);
            Thread.Sleep(50);
            cx.RunUntilParked();
            Assert.False(task!.IsCompleted, "the 5 s timer waits for virtual time, not wall time");
            cx.AdvanceClock(TimeSpan.FromSeconds(5));
            Assert.True(task.IsCompletedSuccessfully);
            Assert.Equal(-1, cx.Read(e).Count);
        });

        t.Test("App PRIMARY selection wrappers round-trip on the headless platform and stay apart from the clipboard", () =>
        {
            using var cx = TestAppContext.New();
            var app = cx.App;
            Assert.Null(app.ReadFromPrimary());
            app.WritePrimaryText("middle-click me");
            Assert.Equal("middle-click me", app.ReadPrimaryText());
            Assert.Equal("middle-click me", app.ReadFromPrimary()!.Text);
            app.WriteToPrimary(ClipboardItem.FromStringWithMetadata("sel", "{\"k\":1}"));
            Assert.Equal(ClipboardItem.FromStringWithMetadata("sel", "{\"k\":1}"), app.ReadFromPrimary(), "item kept as written");
            Assert.Null(app.ReadFromClipboard(), "clipboard untouched");
        });
    });
}
