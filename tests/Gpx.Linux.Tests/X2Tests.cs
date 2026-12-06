using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Interop;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>
/// G8 X2 (lane L4): the executor on the real Linux dispatcher, no seeded scheduler (the Linux counterpart of Gpx.Render.Tests
/// "dispatcher/" on macOS). Upstream gpui_linux dispatcher.rs @7c643f45: main-thread work goes through a queue that wakes the event loop
/// (calloop ping; here an eventfd polled next to the X connection), background work runs on worker threads, timers fire from a timer
/// thread onto the main loop. "dispatcher/" tests drive LinuxDispatcher directly (Linux, no X server needed); "executor/" tests run a Gpx
/// App on a live LinuxPlatform (X server needed). Measured values are printed so repeated runs leave evidence.
/// </summary>
static class X2Tests
{
    static LinuxPlatform? s_p;
    [SupportedOSPlatform("linux")] static LinuxPlatform P => s_p ??= new LinuxPlatform();
    sealed class Holder { }

    public static void Register(TestRegistry t) => t.Group("x2", t =>
    {
        t.LinuxTest("dispatcher/8 threads enqueue at once: every item runs exactly once on the main thread, FIFO per thread; the eventfd wakes poll and Drain clears it", () =>
        {
            if (OperatingSystem.IsLinux()) ConcurrentEnqueue();
        });
        t.LinuxTest("dispatcher/work queued while draining runs on the next turn and re-arms the wakeup (input is not starved)", () =>
        {
            if (OperatingSystem.IsLinux()) Reentrant();
        });
        t.LinuxTest("dispatcher/DispatchAfter: real clock, not early, within bounds, in order, on the main thread", () =>
        {
            if (OperatingSystem.IsLinux()) Timers();
        });
        t.LinuxTest("dispatcher/Dispose cancels pending timers and closes the eventfd", () =>
        {
            if (OperatingSystem.IsLinux()) DisposeCancels();
        });
        t.DisplayTest("executor/background work runs concurrently on real OS threads, never the main thread (no seeded scheduler)", () =>
        {
            if (OperatingSystem.IsLinux()) Concurrency();
        });
        t.DisplayTest("executor/awaiting background work inside Spawn resumes on the main thread with the result", () =>
        {
            if (OperatingSystem.IsLinux()) Marshal();
        });
        t.DisplayTest("executor/releasing the owning entity cancels the task; the continuation never runs; the token reaches running background work", () =>
        {
            if (OperatingSystem.IsLinux()) ReleaseCancels();
        });
        t.DisplayTest("executor/timers use the real clock: not early, within bounds, in order, on the main thread; Now advances", () =>
        {
            if (OperatingSystem.IsLinux()) ExecutorTimers();
        });
    });

    // ---- LinuxDispatcher directly ------------------------------------------------------------------------------------------------
    [SupportedOSPlatform("linux")]
    static unsafe bool Readable(int fd, int timeoutMs)
    {
        var f = new LibC.PollFd { fd = fd, events = LibC.POLLIN };
        return LibC.poll(&f, 1, timeoutMs) == 1 && (f.revents & LibC.POLLIN) != 0;
    }

    /// <summary>The run loop's shape: wait on the eventfd, then Drain, until done or the deadline.</summary>
    [SupportedOSPlatform("linux")]
    static bool Loop(LinuxDispatcher d, Func<bool> done, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (!done())
        {
            if (sw.ElapsedMilliseconds > ms) return false;
            if (Readable(d.WakeFd, 5)) d.Drain();
        }
        return true;
    }

    [SupportedOSPlatform("linux")]
    static void ConcurrentEnqueue()
    {
        using var d = new LinuxDispatcher();
        Assert.True(d.IsMainThread, "the creating thread is the main thread");
        Assert.False(Readable(d.WakeFd, 0), "nothing queued: not readable");
        const int threads = 8, per = 400;
        var ran = new List<(int T, int I)>();   // appended on the main thread only
        int offMain = 0;
        using var barrier = new Barrier(threads);
        var workers = Enumerable.Range(0, threads).Select(ti => new Thread(() =>
        {
            barrier.SignalAndWait();
            bool main = d.IsMainThread;
            if (main) Interlocked.Increment(ref offMain);   // a worker must never count as the main thread
            for (int i = 0; i < per; i++) { int ii = i; d.DispatchOnMainThread(() => { ran.Add((ti, ii)); if (!d.IsMainThread) offMain++; }); }
        }) { IsBackground = true }).ToArray();
        foreach (var w in workers) w.Start();
        foreach (var w in workers) Assert.True(w.Join(10_000), "worker finished");
        Assert.True(Readable(d.WakeFd, 1000), "eventfd readable after cross-thread enqueue");
        Assert.Equal(0, ran.Count, "nothing runs before the main thread drains");
        Assert.Equal(threads * per, d.Pending);
        d.Drain();
        Assert.Equal(threads * per, ran.Count, "every item ran once");
        Assert.Equal(0, offMain, "all on the main thread");
        for (int ti = 0; ti < threads; ti++)
            Assert.SequenceEqual(Enumerable.Range(0, per).ToArray(), ran.Where(r => r.T == ti).Select(r => r.I).ToArray(), "FIFO for thread " + ti);
        Assert.False(Readable(d.WakeFd, 0), "Drain cleared the eventfd");
        Console.WriteLine($"[x2-linux] concurrent enqueue: {threads}x{per} items, all on main thread {d.MainThreadId}");
    }

    [SupportedOSPlatform("linux")]
    static void Reentrant()
    {
        using var d = new LinuxDispatcher();
        var order = new List<string>();
        d.DispatchOnMainThread(() => { order.Add("a"); d.DispatchOnMainThread(() => order.Add("c")); });
        d.DispatchOnMainThread(() => order.Add("b"));
        d.Drain();
        Assert.SequenceEqual(new[] { "a", "b" }, order.ToArray(), "work queued during a turn waits for the next one");
        Assert.True(Readable(d.WakeFd, 0), "the wakeup is re-armed for it");
        d.Drain();
        Assert.SequenceEqual(new[] { "a", "b", "c" }, order.ToArray());
        Assert.False(Readable(d.WakeFd, 0));
        var thrown = 0;
        d.DispatchOnMainThread(() => { thrown++; throw new InvalidOperationException("test: dispatched work throws"); });
        d.DispatchOnMainThread(() => order.Add("after-throw"));
        d.Drain();
        Assert.Equal(1, thrown);
        Assert.Equal("after-throw", order[^1], "an exception in one item does not drop the rest");
    }

    [SupportedOSPlatform("linux")]
    static void Timers()
    {
        using var d = new LinuxDispatcher();
        int mainTid = Environment.CurrentManagedThreadId;
        var start = Stopwatch.GetTimestamp();
        var fired = new List<(int Ms, double At, int Tid)>();
        foreach (int ms in new[] { 90, 30, 60, 0 })
        {
            int m = ms;
            d.DispatchAfter(TimeSpan.FromMilliseconds(m), () => fired.Add((m, Stopwatch.GetElapsedTime(start).TotalMilliseconds, Environment.CurrentManagedThreadId)));
        }
        Assert.True(Loop(d, () => fired.Count == 4, 5000), "timers fired: " + fired.Count);
        Console.WriteLine($"[x2-linux] timers: {string.Join(" ", fired.Select(f => $"{f.Ms}ms->{f.At:F1}"))}");
        Assert.SequenceEqual(new[] { 0, 30, 60, 90 }, fired.Select(f => f.Ms).ToArray(), "fire order follows the delays");
        foreach (var f in fired)
        {
            Assert.True(f.At >= f.Ms - 1, $"{f.Ms} ms timer not early ({f.At:F1} ms)");
            Assert.True(f.At <= f.Ms + 500, $"{f.Ms} ms timer within 500 ms ({f.At:F1} ms)");
            Assert.Equal(mainTid, f.Tid, "runs on the main thread");
        }
    }

    [SupportedOSPlatform("linux")]
    static void DisposeCancels()
    {
        var d = new LinuxDispatcher();
        bool fired = false;
        d.DispatchAfter(TimeSpan.FromMilliseconds(80), () => fired = true);
        d.Dispose();
        Assert.Equal(-1, d.WakeFd, "eventfd closed");
        Thread.Sleep(250);
        Assert.Equal(0, d.Pending, "the timer never queued its work");
        Assert.False(fired);
    }

    // ---- executor on a live platform (Mac counterpart: Gpx.Render.Tests MacDispatcherTests) ----------------------------------------
    [SupportedOSPlatform("linux")]
    static void PumpUntil(Func<bool> done, double seconds, string what)
    {
        if (!P.RunUntil(done, TimeSpan.FromSeconds(seconds))) Assert.Fail($"timed out after {seconds}s waiting for {what}");
    }

    [SupportedOSPlatform("linux")]
    static Gpx.App NewApp()
    {
        var p = P;
        p.SystemBusFactory = () => throw new IOException("test: no system bus"); // keep the App's power watch off the host's bus
        return Gpx.Application.New(p).App;
    }

    [SupportedOSPlatform("linux")]
    static void Concurrency()
    {
        var app = NewApp();
        int mainTid = Environment.CurrentManagedThreadId;
        Assert.True(P.Dispatcher.IsMainThread, "the test runs on the platform's main thread");
        Assert.True(P.Dispatcher is not IDeterministicScheduler, "real dispatcher, not a seeded test scheduler");
        const int n = 4;
        using var barrier = new Barrier(n);
        var tasks = Enumerable.Range(0, n).Select(_ => app.BackgroundExecutor.Run(() =>
        {
            bool met = barrier.SignalAndWait(TimeSpan.FromSeconds(20)); // only passes when n threads run at the same time
            return (Tid: Environment.CurrentManagedThreadId, Main: P.Dispatcher.IsMainThread, Pool: Thread.CurrentThread.IsThreadPoolThread, Met: met);
        })).ToArray();
        Assert.True(Task.WaitAll(tasks, TimeSpan.FromSeconds(30)), "background items finished while the main thread was blocked");
        var r = tasks.Select(x => x.Result).ToArray();
        Console.WriteLine($"[x2-linux] threads: main={mainTid} bg=[{string.Join(",", r.Select(x => x.Tid))}] pool={r.All(x => x.Pool)}");
        Assert.True(r.All(x => x.Met), $"{n} items ran at the same time (barrier met)");
        Assert.Equal(n, r.Select(x => x.Tid).Distinct().Count(), "one OS thread per concurrent item");
        Assert.True(r.All(x => x.Tid != mainTid && !x.Main), "never the main thread");
        Assert.Equal(0, app.BackgroundExecutor.PendingCount);
    }

    [SupportedOSPlatform("linux")]
    static void Marshal()
    {
        var app = NewApp();
        int mainTid = Environment.CurrentManagedThreadId;
        var task = app.Spawn(async a =>
        {
            int before = Environment.CurrentManagedThreadId;
            bool mainBefore = P.Dispatcher.IsMainThread;
            var (bgTid, bgMain, sum) = await a.BackgroundExecutor.Run(() =>
            {
                long s = 0; for (int i = 1; i <= 1_000_000; i++) s += i;
                return (Environment.CurrentManagedThreadId, P.Dispatcher.IsMainThread, s);
            });
            int after = Environment.CurrentManagedThreadId;
            bool mainAfter = P.Dispatcher.IsMainThread;
            var asyncTid = await a.BackgroundExecutor.Run(async () => { await Task.Delay(5).ConfigureAwait(false); return Environment.CurrentManagedThreadId; });
            return (before, mainBefore, bgTid, bgMain, sum, after, mainAfter, asyncTid, end: Environment.CurrentManagedThreadId);
        });
        PumpUntil(() => task.IsCompleted, 10, "the spawned task");
        var r = task.Result;
        Console.WriteLine($"[x2-linux] marshal: main={mainTid} before={r.before} bg={r.bgTid} after={r.after} asyncBg={r.asyncTid} end={r.end}");
        Assert.True(r.before == mainTid && r.mainBefore, "Spawn starts on the main thread");
        Assert.True(r.bgTid != mainTid && !r.bgMain, "work ran off the main thread");
        Assert.Equal(500000500000L, r.sum, "result carried back");
        Assert.True(r.after == mainTid && r.mainAfter, "continuation after await is on the main thread");
        Assert.True(r.asyncTid != mainTid && r.end == mainTid, "async background work off-main, continuation on main");
    }

    [SupportedOSPlatform("linux")]
    static void ReleaseCancels()
    {
        var app = NewApp();
        var e = app.New(() => new Holder());
        using var gate = new ManualResetEventSlim(false);
        using var started = new ManualResetEventSlim(false);
        bool resumed = false, sawCancel = false, bgFinished = false;
        Task? task = null; CancellationToken token = default;
        e.Update(app, (h, cx) =>
        {
            token = cx.SpawnToken;
            task = cx.Spawn(async (weak, a) =>
            {
                await a.BackgroundExecutor.Run(() => { started.Set(); gate.Wait(TimeSpan.FromSeconds(20)); bgFinished = true; });
                resumed = true; // must never run: the entity was released while the work was in flight
            });
        });
        var watcher = app.BackgroundExecutor.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            while (!token.IsCancellationRequested && sw.Elapsed < TimeSpan.FromSeconds(20)) Thread.Sleep(1);
            sawCancel = token.IsCancellationRequested;
        });
        PumpUntil(() => started.IsSet, 10, "background work to start");
        e.Release(app);
        Assert.True(task!.IsCanceled, "task completes as cancelled at release (GPUI: dropping the Task cancels it)");
        Assert.True(watcher.Wait(TimeSpan.FromSeconds(20)) && sawCancel, "a running background thread observed the cancellation");
        gate.Set();
        P.RunUntil(() => bgFinished, TimeSpan.FromSeconds(10));
        P.RunUntil(() => false, TimeSpan.FromMilliseconds(100)); // give a (wrong) continuation every chance to run
        Assert.True(bgFinished, "the in-flight work itself finished (threads are not killed)");
        Assert.False(resumed, "continuation after release never ran");
    }

    [SupportedOSPlatform("linux")]
    static void ExecutorTimers()
    {
        var app = NewApp();
        int mainTid = Environment.CurrentManagedThreadId;
        var order = new List<int>();
        var fired = new List<(int Ms, double Actual, int Tid)>();
        var start = Stopwatch.GetTimestamp();
        var now0 = P.Dispatcher.Now;
        var tasks = new[] { 90, 30, 60 }.Select(ms => app.Spawn(async a =>
        {
            await a.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(ms));
            order.Add(ms);
            fired.Add((ms, Stopwatch.GetElapsedTime(start).TotalMilliseconds, Environment.CurrentManagedThreadId));
        })).ToArray();
        int afterTid = -1; double afterMs = -1;
        P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(45), () => { afterTid = Environment.CurrentManagedThreadId; afterMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds; });
        PumpUntil(() => tasks.All(x => x.IsCompleted) && afterTid != -1, 10, "timers");
        var elapsedNow = (P.Dispatcher.Now - now0).TotalMilliseconds;
        Console.WriteLine($"[x2-linux] timers: {string.Join(" ", fired.Select(f => $"{f.Ms}ms->{f.Actual:F1}"))} after45->{afterMs:F1} now+{elapsedNow:F1}");
        Assert.SequenceEqual(new[] { 30, 60, 90 }, order.ToArray(), "fire order follows the delays");
        foreach (var f in fired)
        {
            Assert.True(f.Actual >= f.Ms - 1, $"{f.Ms} ms timer not early ({f.Actual:F1} ms)");
            Assert.True(f.Actual <= f.Ms + 500, $"{f.Ms} ms timer within 500 ms ({f.Actual:F1} ms)");
            Assert.Equal(mainTid, f.Tid, "timer continuation on the main thread");
        }
        Assert.True(afterTid == mainTid && afterMs >= 44 && afterMs <= 545, $"DispatchAfter on main, real clock ({afterMs:F1} ms)");
        Assert.True(elapsedNow >= 89, $"Dispatcher.Now is the real monotonic clock (+{elapsedNow:F1} ms)");
    }
}
