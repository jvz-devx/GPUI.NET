using System.Diagnostics;
using Gpx.Platform.Mac.Native;
using Gpx.TestShared;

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

    static ExecutorChecks Executor() => new(Gpx.Application.New(P).App, P.Dispatcher, PumpUntil, nativeMain: N.gpx_is_main_thread);

    static void PumpUntil(Func<bool> done, double seconds, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!done())
        {
            if (sw.Elapsed.TotalSeconds > seconds) Assert.Fail($"timed out after {seconds}s waiting for {what}");
            P.PumpEvents(0.005);
        }
    }

    public static void Register(TestRegistry t) => t.WindowGroup("dispatcher", t =>
    {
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

        t.Test("X2: background work runs concurrently on real OS threads, never the main thread (no seeded scheduler)", () => Executor().Concurrency());

        t.Test("X2: awaiting background work inside Spawn resumes on the main thread with the result", () => Executor().Marshal());

        t.Test("X2: releasing the owning entity cancels the task; the continuation never runs; the token reaches running background work", () =>
        {
            var app = Gpx.Application.New(P).App;
            DispatcherReleaseChecks.ReleaseCancels(app, PumpUntil, () =>
            {
                for (int i = 0; i < 20; i++) P.PumpEvents(0.005);
            });
        });

        t.Test("X2: timers use the real clock: not early, within bounds, in order, on the main thread; Now advances", () => Executor().Timers());
    });
}
