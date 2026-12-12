using System.Diagnostics;
using Gpx.Testing;

namespace Gpx.TestShared;

/// <summary>Exercise the real executor while each backend drives its own native event loop.</summary>
sealed class ExecutorChecks(App app, IPlatformDispatcher dispatcher, Action<Func<bool>, double, string> pumpUntil,
    Func<uint>? nativeId = null, Func<int>? nativeMain = null)
{
    readonly int main = Environment.CurrentManagedThreadId;
    readonly uint? uiThread = nativeId?.Invoke();

    static string ThreadLabel(int tid, uint? native) => native is null ? tid.ToString() : $"{tid}/{native}";

    // Win32 supplies a thread id, AppKit a pthread_main_np flag, Linux the dispatcher check.
    (int Tid, uint? Native, bool IsMain, bool IsWorker) ThreadInfo()
    {
        uint? id = nativeId?.Invoke();
        int flag = nativeMain?.Invoke() ?? (dispatcher.IsMainThread ? 1 : 0);
        return (Environment.CurrentManagedThreadId, id, flag == 1 && id == uiThread, flag == 0 && (id == null || id != uiThread));
    }

    public void Concurrency()
    {
        Assert.True(dispatcher.IsMainThread && ThreadInfo().IsMain, "the test runs on the main thread");
        Assert.True(dispatcher is not IDeterministicScheduler, "real dispatcher, not a seeded test scheduler");
        const int n = 4;
        using var barrier = new Barrier(n);
        var tasks = Enumerable.Range(0, n).Select(_ => app.BackgroundExecutor.Run(() =>
        {
            bool met = barrier.SignalAndWait(TimeSpan.FromSeconds(20));
            return (Thread: ThreadInfo(), Main: dispatcher.IsMainThread, Pool: Thread.CurrentThread.IsThreadPoolThread, Met: met);
        })).ToArray();
        Assert.True(Task.WaitAll(tasks, TimeSpan.FromSeconds(30)), "background items finished while the main thread was blocked");
        var r = tasks.Select(x => x.Result).ToArray();
        var workers = r.Select(x => ThreadLabel(x.Thread.Tid, x.Thread.Native));
        Console.WriteLine($"[x2] threads: main={ThreadLabel(main, uiThread)} bg=[{string.Join(",", workers)}] pool={r.All(x => x.Pool)}");
        Assert.True(r.All(x => x.Met), $"{n} items ran at the same time (barrier met)");
        Assert.Equal(n, r.Select(x => x.Thread.Native ?? (uint)x.Thread.Tid).Distinct().Count(), "one OS thread per concurrent item");
        Assert.True(r.All(x => x.Thread.Tid != main && x.Thread.IsWorker && !x.Main), "never the main thread");
        Assert.Equal(0, app.BackgroundExecutor.PendingCount);
    }

    public void Marshal()
    {
        var task = app.Spawn(async a =>
        {
            int before = Environment.CurrentManagedThreadId;
            bool mainBefore = dispatcher.IsMainThread;
            var (worker, sum) = await a.BackgroundExecutor.Run(() =>
            {
                long s = 0;
                for (int i = 1; i <= 1_000_000; i++) s += i;
                return (ThreadInfo(), s);
            });
            var after = ThreadInfo();
            bool mainAfter = dispatcher.IsMainThread;
            var asyncTid = await a.BackgroundExecutor.Run(async () =>
            {
                await Task.Delay(5).ConfigureAwait(false);
                return Environment.CurrentManagedThreadId;
            });
            return (before, mainBefore, worker, sum, after, mainAfter, asyncTid, end: Environment.CurrentManagedThreadId);
        });
        pumpUntil(() => task.IsCompleted, 10, "the spawned task");
        var r = task.Result;
        Console.WriteLine($"[x2] marshal: main={main} before={r.before} bg={ThreadLabel(r.worker.Tid, r.worker.Native)} after={r.after.Tid} asyncBg={r.asyncTid} end={r.end}");
        Assert.True(r.before == main && r.mainBefore, "Spawn starts on the main thread");
        Assert.True(r.worker.Tid != main && r.worker.IsWorker, "work ran off the main thread");
        Assert.Equal(500000500000L, r.sum, "result carried back");
        Assert.True(r.after.Tid == main && r.mainAfter && r.after.IsMain, "continuation after await is on the main thread");
        Assert.True(r.asyncTid != main && r.end == main, "async background work off-main, continuation on main");
    }

    public void Timers(double maxLateMs = 500)
    {
        var fired = new List<(int Ms, double Actual, int Tid)>();
        var start = Stopwatch.GetTimestamp();
        var now0 = dispatcher.Now;
        var tasks = new[] { 90, 30, 60 }.Select(ms => app.Spawn(async a =>
        {
            await a.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(ms));
            fired.Add((ms, Stopwatch.GetElapsedTime(start).TotalMilliseconds, Environment.CurrentManagedThreadId));
        })).ToArray();
        int afterTid = -1;
        double afterMs = -1;
        dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(45), () =>
        {
            afterTid = Environment.CurrentManagedThreadId;
            afterMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        });
        pumpUntil(() => tasks.All(x => x.IsCompleted) && afterTid != -1, 10, "timers");
        var elapsedNow = (dispatcher.Now - now0).TotalMilliseconds;
        Console.WriteLine($"[x2] timers: {string.Join(" ", fired.Select(f => $"{f.Ms}ms->{f.Actual:F1}"))} after45->{afterMs:F1} now+{elapsedNow:F1}");
        Assert.SequenceEqual(new[] { 30, 60, 90 }, fired.Select(f => f.Ms), "fire order follows the delays");
        foreach (var f in fired)
        {
            Assert.True(f.Actual >= f.Ms - 1, $"{f.Ms} ms timer not early ({f.Actual:F1} ms)");
            Assert.True(f.Actual <= f.Ms + maxLateMs, $"{f.Ms} ms timer within {maxLateMs} ms ({f.Actual:F1} ms)");
            Assert.Equal(main, f.Tid, "timer continuation on the main thread");
        }
        Assert.True(afterTid == main && afterMs >= 44 && afterMs <= 45 + maxLateMs, $"DispatchAfter on main, real clock ({afterMs:F1} ms)");
        Assert.True(elapsedNow >= 89, $"Dispatcher.Now is the real monotonic clock (+{elapsedNow:F1} ms)");
    }
}
