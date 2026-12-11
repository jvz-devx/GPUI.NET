using System.Diagnostics;
using System.Globalization;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

// R14-FLEX diagnostic branch only (never merged): where does DispatchAfter(20 ms) lose time in a darwin background process?
// Stamps the strict GCD alarm callback (worker thread) and the action on the main thread separately, under three pump cadences,
// plus a main-queue hop posted from a spinning thread (no timer involved).
static class MacDispatchDiag
{
    static MacPlatform P => WindowTests.P;
    static void Log(string line)
    {
        Console.WriteLine(line);
        File.AppendAllText(Environment.GetEnvironmentVariable("GPX_R14_MACDIAG_OUT") ?? "macdiag.txt", line + "\n");
    }

    sealed class StampingClock(TimeProvider inner) : TimeProvider
    {
        internal long LastFire;
        public override long GetTimestamp() => inner.GetTimestamp();
        public override long TimestampFrequency => inner.TimestampFrequency;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            inner.CreateTimer(s => { Volatile.Write(ref LastFire, Stopwatch.GetTimestamp()); callback(s); }, state, dueTime, period);
    }

    static string Stats(List<double> v)
    {
        var s = v.OrderBy(x => x).ToList();
        return string.Create(CultureInfo.InvariantCulture, $"p50={s[s.Count / 2]:F2} p90={s[(int)(s.Count * 0.9)]:F2} max={s[^1]:F2} [{string.Join(' ', v.Select(x => x.ToString("F1", CultureInfo.InvariantCulture)))}]");
    }

    static void Pump(double seconds, Func<bool> done)
    {
        var sw = Stopwatch.StartNew();
        while (!done())
        {
            if (sw.Elapsed.TotalSeconds > 5) throw new AssertionException("timed out");
            P.PumpEvents(seconds);
        }
    }

    static void Measure(string label) => Measure(label, [("pump5ms", 0.005), ("pump50ms", 0.05), ("spin", 0.0)], true);

    static void Measure(string label, (string, double)[] modes, bool postHop)
    {
        _ = P;
        foreach (var (name, pump) in modes)
        {
            var clock = new StampingClock(MacStrictTimeProvider.Instance);
            var d = new MacDispatcher(clock);
            List<double> fireLate = [], hop = [], total = [];
            for (int i = 0; i < 15; i++)
            {
                long t0 = Stopwatch.GetTimestamp(), t1 = 0;
                d.DispatchAfter(TimeSpan.FromMilliseconds(20), () => t1 = Stopwatch.GetTimestamp());
                Pump(pump, () => t1 != 0);
                long tf = Volatile.Read(ref clock.LastFire);
                fireLate.Add(Stopwatch.GetElapsedTime(t0, tf).TotalMilliseconds - 20);
                hop.Add(Stopwatch.GetElapsedTime(tf, t1).TotalMilliseconds);
                total.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds - 20);
            }
            d.Shutdown();
            Log($"[diag] {label} {name} alarm-late {Stats(fireLate)}");
            Log($"[diag] {label} {name} main-hop   {Stats(hop)}");
            Log($"[diag] {label} {name} total-late {Stats(total)}");
            if (!postHop) continue;

            // Main-queue hop with no timer: a thread spins 10 ms (no sleep, so nothing is coalesced), then posts.
            List<double> post = [];
            for (int i = 0; i < 15; i++)
            {
                long tPost = 0, tRun = 0;
                var th = new Thread(() =>
                {
                    var sw = Stopwatch.StartNew();
                    while (sw.Elapsed.TotalMilliseconds < 10) Thread.SpinWait(50);
                    Volatile.Write(ref tPost, Stopwatch.GetTimestamp());
                    P.Dispatcher.DispatchOnMainThread(() => tRun = Stopwatch.GetTimestamp());
                }) { IsBackground = true };
                th.Start();
                Pump(pump, () => tRun != 0);
                th.Join();
                post.Add(Stopwatch.GetElapsedTime(Volatile.Read(ref tPost), tRun).TotalMilliseconds);
            }
            Log($"[diag] {label} {name} post-hop   {Stats(post)}");
        }
    }

    public static void Register(TestRegistry t) => t.Group("macdiag", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_R14_MACDIAG") != "1") { t.Skip("all", "GPX_R14_MACDIAG unset"); return; }
        t.Test("dispatch timing, normal then darwin background", () =>
        {
            Log($"[diag] cpus {Environment.ProcessorCount}");
            Measure("normal");
            Assert.Equal(0, H.EnterDarwinBackground(), "setpriority");
            Measure("darwin-bg");
        });
        // A fresh process that goes to the background first: the first DispatchAfter pays for loading and compiling its path.
        t.Test("cold darwin-bg process", () =>
        {
            if (Environment.GetEnvironmentVariable("GPX_R14_MACDIAG_COLD") != "1") return;
            Assert.Equal(0, H.EnterDarwinBackground(), "setpriority");
            Measure("cold-bg", [("pump5ms", 0.005)], false);
        });
    });
}
