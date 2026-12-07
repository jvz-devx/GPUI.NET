using System.Diagnostics;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class ExecutorThreadTests
{
    static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    static void RunUntil(TestAppContext cx, Func<bool> done, string what)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            cx.Platform.RunUntilParked();
            if (done()) return;
            if (elapsed.Elapsed >= WaitLimit) Assert.Fail($"timed out waiting for {what}");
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

        t.Test("a second background worker runs while the first is held", () =>
        {
            using var cx = TestAppContext.New();
            var firstStarted = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = cx.App.BackgroundExecutor.Run(() =>
            {
                firstStarted.SetResult(Environment.CurrentManagedThreadId);
                releaseFirst.Task.GetAwaiter().GetResult();
            });
            try
            {
                Assert.True(firstStarted.Task.Wait(WaitLimit), "first worker started");
                var second = cx.App.BackgroundExecutor.Run(() => Environment.CurrentManagedThreadId);
                Assert.True(second.Wait(WaitLimit), "second worker finished while the first was held");
                Assert.NotEqual(firstStarted.Task.Result, second.Result, "different worker threads");
            }
            finally { releaseFirst.SetResult(); }
            Assert.True(first.Wait(WaitLimit), "first worker finished after release");
            Assert.Equal(0, cx.App.BackgroundExecutor.PendingCount);
        });

        t.Test("entity access off the main thread throws with a fix; dispatching to the main thread is thread-safe and FIFO per sender", () =>
        {
            using var cx = TestAppContext.New();
            var e = cx.New(() => new Counter());
            Exception? offThread = null;
            var update = cx.App.BackgroundExecutor.Run(() => { try { e.Update(cx.App, (c, _) => c.Count++); } catch (Exception x) { offThread = x; } });
            Assert.True(update.Wait(WaitLimit), "off-thread update finished");
            Assert.True(offThread is InvalidOperationException ioe && ioe.Message.Contains("not the main (UI) thread"), offThread?.ToString() ?? "nothing thrown");
            Assert.Equal(0, cx.Read(e).Count);

            const int Senders = 4, Each = 250;
            var seen = new List<(int Sender, int Seq, bool Main)>();
            var senders = Enumerable.Range(0, Senders).Select(s => Task.Run(() =>
            {
                for (int i = 0; i < Each; i++) { int seq = i; cx.Dispatcher.DispatchOnMainThread(() => seen.Add((s, seq, cx.Dispatcher.IsMainThread))); }
            })).ToArray();
            Assert.True(Task.WaitAll(senders, WaitLimit), "all senders posted to the dispatcher");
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
            Assert.Equal(1, cx.Dispatcher.PendingTimers, "the executor armed a virtual timer");
            var tick = TimeSpan.FromTicks(1);
            cx.AdvanceClock(TimeSpan.FromSeconds(5) - tick);
            Assert.False(task!.IsCompleted, "the task is still suspended before the timer is due");
            Assert.Equal(1, cx.Dispatcher.PendingTimers);
            cx.AdvanceClock(tick);
            Assert.Equal(0, cx.Dispatcher.PendingTimers);
            RunUntil(cx, () => task.IsCompleted, "the timer continuation");
            Assert.True(task.IsCompletedSuccessfully, task.Exception?.ToString());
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
