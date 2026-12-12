using System.Diagnostics;
using Gpx.Platform.Linux.Interop;
using Gpx.TestShared;

namespace Gpx.Linux.Tests;

/// <summary>
/// The executor on the real Linux dispatcher, no seeded scheduler (the Linux counterpart of Gpx.Render.Tests
/// "dispatcher/" on macOS). Upstream gpui_linux dispatcher.rs @7c643f45: main-thread work goes through a queue that wakes the event loop
/// (calloop ping; here an eventfd polled next to the X connection), background work runs on worker threads, timers fire from a timer
/// thread onto the main loop. "dispatcher/" tests drive LinuxDispatcher directly (Linux, no X server needed); "executor/" tests run a Gpx
/// App on a live LinuxPlatform (X server needed). Measured values are printed so repeated runs leave evidence.
/// </summary>
static class X2Tests
{
    static LinuxPlatform? s_p;
    [SupportedOSPlatform("linux")] static LinuxPlatform P => s_p ??= new LinuxPlatform();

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
        t.LinuxTest("dispatcher/DispatchAfter: real clock, not early, in order, on the main thread", () =>
        {
            if (OperatingSystem.IsLinux()) Timers();
        });
        t.DesktopTest("executor/background work runs concurrently on real OS threads, never the main thread (no seeded scheduler)", () =>
        {
            if (OperatingSystem.IsLinux()) Executor().Concurrency();
        });
        t.DesktopTest("executor/awaiting background work inside Spawn resumes on the main thread with the result", () =>
        {
            if (OperatingSystem.IsLinux()) Executor().Marshal();
        });
        t.DesktopTest("executor/releasing the owning entity cancels the task; the continuation never runs; the token reaches running background work", () =>
        {
            if (OperatingSystem.IsLinux()) ReleaseCancels();
        });
        t.DesktopTest("executor/timers use the real clock: not early, in order, on the main thread; Now advances", () =>
        {
            if (OperatingSystem.IsLinux()) Executor().Timers(double.PositiveInfinity);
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
            Assert.Equal(mainTid, f.Tid, "runs on the main thread");
        }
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
    static ExecutorChecks Executor() => new(NewApp(), P.Dispatcher, PumpUntil);

    [SupportedOSPlatform("linux")]
    static void ReleaseCancels()
    {
        var app = NewApp();
        DispatcherReleaseChecks.ReleaseCancels(app, PumpUntil, () => P.RunUntil(() => false, TimeSpan.FromMilliseconds(100)));
    }
}
