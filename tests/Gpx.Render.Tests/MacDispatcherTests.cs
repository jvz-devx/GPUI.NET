using System.Diagnostics;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Native;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>
/// The executor on the real macOS dispatcher, no seeded scheduler. Background work runs on real OS threads
/// off the main thread (several at once), awaits marshal results back to the main thread through the GCD main queue, releasing the
/// owning entity cancels the task (pending continuation dropped, token cancelled, also seen by work still running on another thread),
/// and timers fire on the real clock within bounds and in order. Measured values are printed so repeated runs leave evidence.
/// </summary>
static class MacDispatcherTests
{
    static MacPlatform P => WindowTests.P;
    const string DarwinBgChildEnv = "GPX_RENDER_DARWIN_BG_CHILD";
    sealed class Holder { }

    static void PumpUntil(Func<bool> done, double seconds, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!done())
        {
            if (sw.Elapsed.TotalSeconds > seconds) Assert.Fail($"timed out after {seconds}s waiting for {what}");
            P.PumpEvents(0.005);
        }
    }

    public static void Register(TestRegistry t) => t.Group("dispatcher", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        if (Environment.GetEnvironmentVariable(DarwinBgChildEnv) == "1")
        {
            // Runs only in the child process below, which first makes itself a darwin background process.
            t.Test("darwin-bg child: DispatchAfter(20 ms) runs on time", () =>
            {
                Assert.Equal(0, H.EnterDarwinBackground(), "setpriority(PRIO_DARWIN_PROCESS, PRIO_DARWIN_BG)");
                _ = P;
                // The first DispatchAfter in a process loads and compiles its path: on the GitHub runner its hop to the main thread
                // took up to 158 ms against 0.1 ms afterwards, so one untimed round goes first.
                long warm = 0;
                P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(20), () => warm = Stopwatch.GetTimestamp());
                PumpUntil(() => warm != 0, 5, "warm-up DispatchAfter(20 ms)");
                var late = new List<double>();
                for (int i = 0; i < 15; i++)
                {
                    long t0 = Stopwatch.GetTimestamp(), t1 = 0;
                    P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(20), () => t1 = Stopwatch.GetTimestamp());
                    PumpUntil(() => t1 != 0, 5, "DispatchAfter(20 ms)");
                    late.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds - 20);
                }
                late.Sort();
                double p50 = late[7], p75 = late[11];
                string s = FormattableString.Invariant($"late by p50={p50:F2} p75={p75:F2} max={late[^1]:F2} ms (n={late.Count})");
                Console.WriteLine("[darwin-bg] DispatchAfter(20 ms) " + s);
                // Coalescing, the failure this guards against, makes most calls late: on the GitHub macOS runner, a dispatcher on
                // System.Threading.Timer had per-run p50 41-128 ms and p75 81-196 ms (15 runs). The strict timer had p50 at most 2.0
                // and p75 at most 8.8 ms (60 runs). Single late samples are the runner, not the dispatcher: in the slowest ones a bare
                // strict timer armed at the same moment was late too (by 31 of 49 ms, 150 of 169 ms), so the process was not running.
                Assert.True(p50 <= 10 && p75 <= 30, "on time in a darwin background process: " + s);
            });
            return;
        }

        // GitHub's macOS runners start jobs as darwin background processes (PRIO_DARWIN_BG). The kernel then coalesces ordinary timers:
        // DispatchAfter(20 ms) on System.Threading.Timer ran 77-100 ms late, and throttled windows drew a third of their frames
        // (R12-MACCI). The dispatcher arms a strict GCD timer instead (MacStrictTimeProvider).
        t.Test("timers stay on time when the process runs as a darwin background process (taskpolicy -b, GitHub macOS runners)", () =>
        {
            var exe = Environment.ProcessPath ?? throw new AssertionException("no process path");
            var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add("--filter"); psi.ArgumentList.Add("dispatcher/darwin-bg child");
            psi.Environment[DarwinBgChildEnv] = "1";
            psi.Environment["GPX_NO_ACTIVATE"] = "1"; psi.Environment["GPX_BACKGROUND"] = "1";
            using var p = Process.Start(psi) ?? throw new AssertionException("child did not start");
            var so = p.StandardOutput.ReadToEndAsync(); var se = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(60_000)) { p.Kill(); throw new AssertionException("child timed out"); }
            var output = (so.Result + se.Result).Trim();
            Console.WriteLine(string.Join('\n', output.Split('\n').Where(l => l.StartsWith("[darwin-bg]"))));
            Assert.True(p.ExitCode == 0 && output.Contains("1 passed, 0 failed"), $"child exit {p.ExitCode}: {output}");
        });

        t.Test("X2: background work runs concurrently on real OS threads, never the main thread (no seeded scheduler)", () =>
        {
            var app = Gpx.Application.New(P).App;
            int mainTid = Environment.CurrentManagedThreadId;
            Assert.True(P.Dispatcher.IsMainThread && N.gpx_is_main_thread() == 1, "the test runs on the process main thread");
            Assert.True(P.Dispatcher is not IDeterministicScheduler, "real dispatcher, not a seeded test scheduler");
            const int n = 4;
            using var barrier = new Barrier(n);
            var tasks = Enumerable.Range(0, n).Select(_ => app.BackgroundExecutor.Run(() =>
            {
                bool met = barrier.SignalAndWait(TimeSpan.FromSeconds(20));   // only passes when n threads run at the same time
                return (Tid: Environment.CurrentManagedThreadId, Main: P.Dispatcher.IsMainThread, NativeMain: N.gpx_is_main_thread(),
                    Pool: Thread.CurrentThread.IsThreadPoolThread, Met: met);
            })).ToArray();
            Assert.True(Task.WaitAll(tasks, TimeSpan.FromSeconds(30)), "background items finished while the main thread was blocked");
            var r = tasks.Select(x => x.Result).ToArray();
            Console.WriteLine($"[x2] threads: main={mainTid} bg=[{string.Join(",", r.Select(x => x.Tid))}] pool={r.All(x => x.Pool)}");
            Assert.True(r.All(x => x.Met), $"{n} items ran at the same time (barrier met)");
            Assert.Equal(n, r.Select(x => x.Tid).Distinct().Count(), "one OS thread per concurrent item");
            Assert.True(r.All(x => x.Tid != mainTid && !x.Main && x.NativeMain == 0), "never the main thread (managed id, dispatcher, pthread_main_np)");
            Assert.Equal(0, app.BackgroundExecutor.PendingCount);
        });

        t.Test("X2: awaiting background work inside Spawn resumes on the main thread with the result", () =>
        {
            var app = Gpx.Application.New(P).App;
            int mainTid = Environment.CurrentManagedThreadId;
            var task = app.Spawn(async a =>
            {
                int before = Environment.CurrentManagedThreadId;
                bool mainBefore = P.Dispatcher.IsMainThread;
                var (bgTid, bgMain, sum) = await a.BackgroundExecutor.Run(() =>
                {
                    long s = 0; for (int i = 1; i <= 1_000_000; i++) s += i;
                    return (Environment.CurrentManagedThreadId, N.gpx_is_main_thread(), s);
                });
                int after = Environment.CurrentManagedThreadId;
                bool mainAfter = P.Dispatcher.IsMainThread && N.gpx_is_main_thread() == 1;
                var asyncResult = await a.BackgroundExecutor.Run(async () => { await Task.Delay(5).ConfigureAwait(false); return Environment.CurrentManagedThreadId; });
                return (before, mainBefore, bgTid, bgMain, sum, after, mainAfter, asyncTid: asyncResult, end: Environment.CurrentManagedThreadId);
            });
            PumpUntil(() => task.IsCompleted, 10, "the spawned task");
            var r = task.Result;
            Console.WriteLine($"[x2] marshal: main={mainTid} before={r.before} bg={r.bgTid} after={r.after} asyncBg={r.asyncTid} end={r.end}");
            Assert.True(r.before == mainTid && r.mainBefore, "Spawn starts on the main thread");
            Assert.True(r.bgTid != mainTid && r.bgMain == 0, "work ran off the main thread");
            Assert.Equal(500000500000L, r.sum, "result carried back");
            Assert.True(r.after == mainTid && r.mainAfter, "continuation after await is on the main thread");
            Assert.True(r.asyncTid != mainTid && r.end == mainTid, "async background work off-main, continuation on main");
        });

        t.Test("X2: releasing the owning entity cancels the task; the continuation never runs; the token reaches running background work", () =>
        {
            var app = Gpx.Application.New(P).App;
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
                    resumed = true;   // must never run: the entity was released while the work was in flight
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
            var sw = Stopwatch.StartNew();
            while (!bgFinished && sw.Elapsed < TimeSpan.FromSeconds(10)) P.PumpEvents(0.005);
            for (int i = 0; i < 20; i++) P.PumpEvents(0.005);   // give a (wrong) continuation every chance to run
            Assert.True(bgFinished, "the in-flight work itself finished (threads are not killed)");
            Assert.False(resumed, "continuation after release never ran");
        });

        t.Test("X2: timers use the real clock: not early, within bounds, in order, on the main thread; Now advances", () =>
        {
            var app = Gpx.Application.New(P).App;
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
            Console.WriteLine($"[x2] timers: {string.Join(" ", fired.Select(f => $"{f.Ms}ms->{f.Actual:F1}"))} after45->{afterMs:F1} now+{elapsedNow:F1}");
            Assert.SequenceEqual(new[] { 30, 60, 90 }, order, "fire order follows the delays");
            foreach (var f in fired)
            {
                Assert.True(f.Actual >= f.Ms - 1, $"{f.Ms} ms timer not early ({f.Actual:F1} ms)");
                Assert.True(f.Actual <= f.Ms + 500, $"{f.Ms} ms timer within 500 ms ({f.Actual:F1} ms)");
                Assert.Equal(mainTid, f.Tid, "timer continuation on the main thread");
            }
            Assert.True(afterTid == mainTid && afterMs >= 44 && afterMs <= 545, $"DispatchAfter on main, real clock ({afterMs:F1} ms)");
            Assert.True(elapsedNow >= 89, $"Dispatcher.Now is the real monotonic clock (+{elapsedNow:F1} ms)");
        });
    });
}
