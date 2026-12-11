using System.Diagnostics;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>
/// The core frame throttle (src/Gpx/Window/Window.FrameThrottle.cs; GPUI window.rs minimum_frame_interval / FramePacer
/// @7c643f45) measured on a real background NSWindow driven by its CADisplayLink. The window is never activated (no-activation mode), so it
/// is inactive for the whole test. A view that requests the next frame from every render gives continuous demand; frames are counted over a
/// fixed wall-clock window with Stopwatch timestamps taken in Render. Every test prints a "[m3-throttle]" line with the raw numbers; the
/// bounds below are derived from the pacer's rules and the display period measured in the same run (see docs/WINDOW-CHROME.md, "Frame
/// throttle on macOS").
/// </summary>
static class MacFrameThrottleTests
{
    static MacPlatform P => WindowTests.P;
    const double MeasureSeconds = 1.0;

    sealed class Spinner : IRender<Spinner>
    {
        public readonly List<long> Stamps = [];
        public bool Run = true;
        public Window? Win;
        public IIntoElement Render(Window window, Context<Spinner> cx)
        {
            Win = window;
            Stamps.Add(Stopwatch.GetTimestamp());
            if (Run) window.RequestAnimationFrame();   // continuous demand: every frame asks for the next one
            return Div().Id("spin").W(160).H(90).Bg(new Rgba((Stamps.Count % 7) / 7f, 0.4f, 0.6f, 1));
        }
    }

    /// <summary>One measured run. Rate = frames per second over the window; Intervals = gaps between consecutive renders (ms).</summary>
    sealed record Run(string Name, long Frames, long Throttled, double Seconds, double Rate, double[] Intervals, TimeSpan? MinInterval,
        bool Active, bool HighRate, long DisplayLinkCallbacks)
    {
        public double Pct(double p)
        {
            if (Intervals.Length == 0) return double.NaN;
            var s = Intervals.OrderBy(x => x).ToArray();
            return s[Math.Clamp((int)Math.Round(p / 100 * (s.Length - 1)), 0, s.Length - 1)];
        }
        public override string ToString() => FormattableString.Invariant(
            $"[m3-throttle] {Name}: frames={Frames} seconds={Seconds:F3} rate={Rate:F1}/s throttled={Throttled} minInterval={(MinInterval is { } m ? m.TotalMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "null")} ") + FormattableString.Invariant(
            $"active={Active} highRate={HighRate} displayLink={DisplayLinkCallbacks} gap_ms min={Pct(0):F2} p50={Pct(50):F2} p95={Pct(95):F2} max={Pct(100):F2}");
    }

    /// <summary>Opens a background window with continuous demand, waits for the first frame, then counts frames over MeasureSeconds.
    /// GPX_FRAME_THROTTLE is read when the App is created (AppCore), so throttleEnv is applied only around Application.New.</summary>
    static Run Measure(string name, WindowOptions options, string? throttleEnv = null, Action<MacWindow, Spinner>? during = null)
    {
        var prev = Environment.GetEnvironmentVariable("GPX_FRAME_THROTTLE");
        App app;
        Environment.SetEnvironmentVariable("GPX_FRAME_THROTTLE", throttleEnv);
        try { app = Gpx.Application.New(P).App; }
        finally { Environment.SetEnvironmentVariable("GPX_FRAME_THROTTLE", prev); }
        var spin = new Spinner();
        app.OpenWindow(options, (w, cx) => cx.New<Spinner>(_ => spin));
        var mw = P.NativeWindows[^1];
        try
        {
            for (int i = 0; i < 200 && spin.Stamps.Count < 3; i++) P.PumpEvents(0.01);
            Assert.True(spin.Stamps.Count >= 3 && spin.Win is not null, $"{name}: the window draws (renders={spin.Stamps.Count})");
            var win = spin.Win!;
            P.PumpEvents(0.05);   // settle after the first frames
            long f0 = win.Diagnostics.Frames, th0 = win.Diagnostics.ThrottledFrames, dl0 = MacTestDiagnostics.Counters().DisplayLinkCallbacks;
            int s0 = spin.Stamps.Count;
            long t0 = Stopwatch.GetTimestamp();
            bool duringDone = during is null;
            while (Stopwatch.GetElapsedTime(t0).TotalSeconds < MeasureSeconds)
            {
                P.PumpEvents(0.004);
                if (!duringDone && Stopwatch.GetElapsedTime(t0).TotalSeconds > MeasureSeconds / 2) { during!(mw, spin); duringDone = true; }
            }
            double secs = Stopwatch.GetElapsedTime(t0).TotalSeconds;
            long frames = win.Diagnostics.Frames - f0;
            var stamps = spin.Stamps.Skip(s0).ToArray();
            var gaps = new double[Math.Max(0, stamps.Length - 1)];
            for (int i = 1; i < stamps.Length; i++) gaps[i - 1] = Stopwatch.GetElapsedTime(stamps[i - 1], stamps[i]).TotalMilliseconds;
            var run = new Run(name, frames, win.Diagnostics.ThrottledFrames - th0, secs, frames / secs, gaps, win.MinimumFrameInterval,
                mw.IsActive, win.IsHighRateInput, MacTestDiagnostics.Counters().DisplayLinkCallbacks - dl0);
            Console.WriteLine(run);
            return run;
        }
        finally { spin.Run = false; mw.Dispose(); P.PumpEvents(0.02); }
    }

    static WindowOptions Opts(string title, int slot, TimeSpan? inactive = null, bool noLimits = false) => new()
    {
        Title = title, Bounds = new Bounds(360 + slot * 12, 300 + slot * 12, 200, 120),
        InactiveFrameInterval = noLimits ? null : inactive ?? FrameIntervalPolicy.DefaultInactive,
        LowPowerFrameInterval = noLimits ? null : FrameIntervalPolicy.DefaultLowPower,
        ThermalFrameInterval = noLimits ? null : FrameIntervalPolicy.DefaultThermal,
    };

    /// <summary>Most frames a pacer with limit i can let through in a window of w seconds: slots are at least i apart, a frame may run
    /// 1 ms before its slot (FramePacer.Tolerance) and up to i/4 after it without resetting the cadence.</summary>
    static long Upper(double iMs, double w) => (long)Math.Floor((w * 1000 + 1 + iMs / 4) / iMs) + 1;
    /// <summary>Fewest frames under continuous demand: a deferred frame is re-requested by a timer at its deadline and then waits for
    /// the next display-link tick, so a gap is at most i + one display period (+ 8 ms allowance for timer and run-loop latency on a busy
    /// machine; the largest extra seen over 10 runs is in the [m3-throttle] lines).</summary>
    static long Lower(double iMs, double periodMs, double w) => (long)Math.Floor(w * 1000 / (iMs + periodMs + 8)) - 1;

    static double? s_period;
    /// <summary>The display-link period of the panel the test windows are on (ms), measured once without any limit.</summary>
    static double DisplayPeriodMs()
    {
        if (s_period is { } p) return p;
        var r = Measure("display-period", Opts("m3 display", 9, noLimits: true));
        s_period = r.Pct(50);
        Console.WriteLine(FormattableString.Invariant($"[m3-throttle] display period p50={s_period:F3} ms ({1000 / s_period:F1} Hz)"));
        s_probe = ProbeLatency();
        Console.WriteLine(s_probe);
        return s_period.Value;
    }

    static string s_probe = "";
    /// <summary>The two hops of a deferred frame, measured apart on a plain background window: how late DispatchAfter(20 ms) runs
    /// (the throttle's retry timer), and how long a RequestFrame made from a dispatched callback takes to reach the window's
    /// display-link frame (the paused CADisplayLink resuming).</summary>
    static string ProbeLatency()
    {
        using var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "m3 probe", Bounds = new Bounds(372, 312, 120, 80) });
        long frameAt = 0;
        ((IPlatformWindow)w).OnRequestFrame = _ => frameAt = Stopwatch.GetTimestamp();
        for (int i = 0; i < 50 && frameAt == 0; i++) P.PumpEvents(0.01);
        var timer = new List<double>(); var link = new List<double>();
        for (int i = 0; i < 15; i++)
        {
            long scheduled = Stopwatch.GetTimestamp(), fired = 0;
            frameAt = 0;
            P.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(20), () => { fired = Stopwatch.GetTimestamp(); ((IPlatformWindow)w).RequestFrame(); });
            for (int j = 0; j < 500 && (fired == 0 || frameAt == 0); j++) P.PumpEvents(0.002);
            if (fired == 0 || frameAt == 0) continue;
            timer.Add(Stopwatch.GetElapsedTime(scheduled, fired).TotalMilliseconds - 20);
            link.Add(Stopwatch.GetElapsedTime(fired, frameAt).TotalMilliseconds);
        }
        // Where the timer lateness comes from: a raw System.Threading.Timer stamped on its own callback thread, and a 20 ms run-loop
        // wait on the main thread with nothing pending.
        var raw = new List<double>(); var wait = new List<double>();
        for (int i = 0; i < 15; i++)
        {
            long t0 = Stopwatch.GetTimestamp(), t1 = 0;
            using var done = new ManualResetEventSlim();
            using (new Timer(_ => { t1 = Stopwatch.GetTimestamp(); done.Set(); }, null, 20, Timeout.Infinite)) done.Wait(2000);
            if (t1 != 0) raw.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds - 20);
            long t2 = Stopwatch.GetTimestamp();
            P.PumpEvents(0.02);
            wait.Add(Stopwatch.GetElapsedTime(t2).TotalMilliseconds - 20);
        }
        static string Stats(List<double> v) => v.Count == 0 ? "none" : FormattableString.Invariant(
            $"p50={v.Order().ElementAt(v.Count / 2):F2} max={v.Max():F2} n={v.Count}");
        return $"[m3-throttle] probe: DispatchAfter(20 ms) late by {Stats(timer)}; RequestFrame -> display-link frame {Stats(link)}; " +
            $"Threading.Timer(20 ms) late by {Stats(raw)}; PumpEvents(20 ms) over by {Stats(wait)}; " +
            $"occlusion {w.Occlusion}; virtual machine {H.IsVirtualMachine}";
    }

    static void AssertLimited(Run r, double iMs)
    {
        double period = DisplayPeriodMs();
        long hi = Upper(iMs, r.Seconds), lo = Lower(iMs, period, r.Seconds);
        Assert.True(!r.Active && !r.HighRate, $"{r.Name}: window inactive, no high-rate input ({r})");
        Assert.True(r.MinInterval is { } m && Math.Abs(m.TotalMilliseconds - iMs) < 0.01, $"{r.Name}: Window.MinimumFrameInterval = {iMs} ms ({r})");
        Assert.True(r.Throttled > 0, $"{r.Name}: frames were deferred ({r})");
        Assert.True(r.Frames <= hi && r.Frames >= lo, $"{r.Name}: frames {r.Frames} within [{lo}, {hi}] for {iMs} ms over {r.Seconds:F3} s, display {period:F2} ms ({r}) {s_probe}");
        Assert.True(r.Pct(50) >= iMs - 1.5 && r.Pct(50) <= iMs + period + 1.5, $"{r.Name}: median gap {r.Pct(50):F2} ms in [{iMs - 1.5:F1}, {iMs + period + 1.5:F1}] ({r}) gaps [{string.Join(" ", r.Intervals.Select(g => g.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)))}]");
        Assert.True(r.Pct(0) >= 0.75 * iMs - 2, $"{r.Name}: shortest gap {r.Pct(0):F2} ms ≥ 3/4 of the limit − 2 ms ({r})");
    }

    static void AssertUnlimited(Run r)
    {
        Assert.True(!r.Active, $"{r.Name}: window inactive ({r})");
        Assert.True(r.MinInterval is null && r.Throttled == 0, $"{r.Name}: no limit, nothing deferred ({r})");
        Assert.True(r.Rate >= 45, $"{r.Name}: display rate (≥ 45 fps on any ≥ 60 Hz panel), not 30 ({r})");
        Assert.True(r.Frames >= r.DisplayLinkCallbacks * 9 / 10, $"{r.Name}: a frame on (almost) every display-link tick ({r})");
        Assert.True(r.Frames > Upper(FrameIntervalPolicy.DefaultInactive.TotalMilliseconds, r.Seconds) + 10, $"{r.Name}: clearly above the inactive limit ({r})");
    }

    public static void Register(TestRegistry t) => t.Group("throttle", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        double defaultMs = FrameIntervalPolicy.DefaultInactive.TotalMilliseconds;

        t.Test("M3/A9: an inactive background window without high-rate input draws at InactiveFrameInterval (default 33.3 ms) under continuous demand", () =>
            AssertLimited(Measure("inactive-default", Opts("m3 limited", 1)), defaultMs));

        t.Test("M3/A9: the limit follows WindowOptions.InactiveFrameInterval (100 ms → about 10 frames per second)", () =>
            AssertLimited(Measure("inactive-100ms", Opts("m3 100ms", 2, inactive: TimeSpan.FromMilliseconds(100))), 100));

        t.Test("M3/A9: with every limit null the inactive window draws at the display rate and nothing is deferred", () =>
            AssertUnlimited(Measure("limits-null", Opts("m3 free", 3, noLimits: true))));

        t.Test("M3/A9: GPX_FRAME_THROTTLE=0 turns the limits off (default WindowOptions)", () =>
            AssertUnlimited(Measure("env-off", Opts("m3 env off", 4), throttleEnv: "0")));

        t.Test("M3/A9: ForceRender frames (live-resize redraws) are drawn at once inside the throttled cadence; the limit resumes after", () =>
        {
            var steps = new List<(long Frames, long Throttled, double Ms)>();
            long th0 = 0;
            var r = Measure("forced", Opts("m3 forced", 5), during: (mw, spin) =>
            {
                var win = spin.Win!;
                th0 = win.Diagnostics.ThrottledFrames;
                for (int i = 0; i < 5; i++)
                {
                    long f = win.Diagnostics.Frames, th = win.Diagnostics.ThrottledFrames, ts = System.Diagnostics.Stopwatch.GetTimestamp();
                    mw.Resize(new Size(i % 2 == 0 ? 216 : 200, 120));   // AppKit -setFrameSize: → synchronous win_frame(force) (gpx_window.m sizeChanged)
                    steps.Add((win.Diagnostics.Frames - f, win.Diagnostics.ThrottledFrames - th, System.Diagnostics.Stopwatch.GetElapsedTime(ts).TotalMilliseconds));
                }
            });
            Console.WriteLine("[m3-throttle] forced steps: " + string.Join(" ", steps.Select(s => FormattableString.Invariant($"+{s.Frames}f/{s.Throttled}t/{s.Ms:F2}ms"))));
            Assert.Equal(5, steps.Count, "the resizes ran mid-measurement");
            Assert.True(steps.All(s => s.Frames == 1 && s.Throttled == 0), "each forced redraw drew one frame synchronously, inside the resize call, never deferred");
            Assert.True(r.Throttled > 0 && r.MinInterval is { } m && Math.Abs(m.TotalMilliseconds - defaultMs) < 0.01, $"the limit applies again afterwards ({r})");
            Assert.True(r.Frames <= Upper(defaultMs, r.Seconds) + 5 + 1, $"5 forced frames on top of the limited cadence, no catch-up burst ({r})");
        });
    });
}
