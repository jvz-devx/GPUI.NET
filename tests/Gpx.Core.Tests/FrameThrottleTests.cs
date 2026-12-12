using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Lane C1: frame-rate limits (GPUI window.rs @7c643f45: minimum_frame_interval, FramePacer, InputRateTracker, the on_request_frame
// throttle). Headless, virtual clock. The headless platform runs without throttling by default (upstream's test mode bypasses it), so
// every test here turns it on with App.Core.FrameThrottling.
static class FrameThrottleTests
{
    static readonly TimeSpan Ms33 = TimeSpan.FromMicroseconds(33_333), Ms16 = TimeSpan.FromMicroseconds(16_667), Ms1 = TimeSpan.FromMilliseconds(1);

    sealed class Rig : IDisposable
    {
        public readonly TestAppContext Cx;
        public readonly WindowHandle<FnView> H;
        public readonly HeadlessWindow Pw;
        public readonly List<TimeSpan> Frames = new();   // virtual time of every full render
        public Rig(WindowOptions? options = null, bool throttle = true, bool notifyOnMouseMove = false)
        {
            Cx = TestAppContext.New();
            Cx.App.Core.FrameThrottling = throttle;
            H = Cx.OpenWindow(() => new FnView((v, w, c) =>
            {
                Frames.Add(c.Now);
                var d = Ui.Div().Size(400);
                return notifyOnMouseMove ? d.OnMouseMove((e, w2, app) => w2.Refresh()) : d;
            }), options);
            Pw = Cx.PlatformWindow(H.Window);
            Frames.Clear();
        }
        public Window W => H.Window;
        public TimeSpan Now => Cx.Dispatcher.Now;
        /// <summary>Requests a redraw, then advances the clock by step (firing due retry timers) and runs until parked.</summary>
        public void Demand(TimeSpan step) { W.Refresh(); Cx.AdvanceClock(step); }
        public void Dispose() => Cx.Dispose();
    }

    public static void Register(TestRegistry t) => t.Group("frame-throttle", t =>
    {
        t.Test("pacer: 1 ms tolerance, cadence kept for frames up to a quarter interval late, restarted after a stall, reset by a mandatory frame", () =>
        {
            var p = new FramePacer();
            var iv = TimeSpan.FromMilliseconds(10);
            TimeSpan T(double ms) => TimeSpan.FromMilliseconds(ms);
            Assert.False(p.ShouldDefer(T(0), iv, out _), "first frame never waits");
            Assert.True(p.ShouldDefer(T(5), iv, out var wait) && wait == T(5), "5 ms early: waits until the deadline");
            Assert.False(p.ShouldDefer(T(9.5), iv, out _), "within 1 ms of the deadline: drawn");
            Assert.Equal(T(10), p.LastFrame, "an early frame inside the tolerance takes the deadline slot");
            Assert.False(p.ShouldDefer(T(22), iv, out _));
            Assert.Equal(T(20), p.LastFrame, "2 ms late (<= 2.5 ms): cadence kept");
            Assert.False(p.ShouldDefer(T(40), iv, out _));
            Assert.Equal(T(40), p.LastFrame, "10 ms late: cadence restarts at now (no catch-up burst)");
            Assert.True(p.ShouldDefer(T(45), iv, out _));
            Assert.False(p.ShouldDefer(T(46), null, out _), "no limit (mandatory frame) is never deferred");
            Assert.Equal(T(46), p.LastFrame, "and starts a fresh cadence");
            Assert.True(p.ShouldDefer(T(51), iv, out wait) && wait == T(5));
        });

        t.Test("input rate: 6 inputs within 100 ms make it high-rate, which lasts 1 s after the last burst", () =>
        {
            var r = new InputRateTracker();
            TimeSpan T(double ms) => TimeSpan.FromMilliseconds(ms);
            for (int i = 0; i < 5; i++) r.RecordInput(T(i * 10));
            Assert.False(r.IsHighRate(T(45)), "5 events in 100 ms: below 60/s");
            r.RecordInput(T(50));
            Assert.True(r.IsHighRate(T(50)), "6th event within 100 ms");
            Assert.True(r.IsHighRate(T(1049)));
            Assert.False(r.IsHighRate(T(1050)), "sustained for 1 s");
            for (int i = 0; i < 10; i++) r.RecordInput(T(2000 + i * 50));   // 20/s
            Assert.False(r.IsHighRate(T(2450)), "slow input never counts");
        });

        t.Test("input rate: a burst at one timestamp uses bounded storage and expires normally", () =>
        {
            var tracker = new InputRateTracker();
            for (int i = 0; i < 10; i++) tracker.RecordInput(TimeSpan.Zero);
            long allocated = Alloc.Measure(() =>
            {
                for (int i = 0; i < 100_000; i++) tracker.RecordInput(TimeSpan.Zero);
            });
            Assert.True(allocated < 1024, $"a sustained burst allocated {allocated} bytes");
            Assert.True(tracker.IsHighRate(TimeSpan.FromMilliseconds(999)));
            Assert.False(tracker.IsHighRate(TimeSpan.FromSeconds(1)));
        });

        t.Test("headless default: no throttling (upstream test mode), inactive windows draw at once", () =>
        {
            using var r = new Rig(throttle: false);
            Assert.False(r.Cx.App.Core.FrameThrottling, "headless platform starts with throttling off");
            r.Pw.SimulateActivation(false);
            r.Cx.RunUntilParked();
            r.W.Refresh(); r.Cx.RunUntilParked();
            Assert.Equal(2, r.Frames.Count, "both frames at the same virtual instant");
            Assert.Null(r.W.MinimumFrameInterval);
            Assert.Equal(0L, r.W.Diagnostics.ThrottledFrames);
        });

        t.Test("active window, nominal power and thermal state: no limit, every requested frame is drawn", () =>
        {
            using var r = new Rig();
            for (int i = 0; i < 20; i++) r.Demand(Ms1);
            Assert.Equal(20, r.Frames.Count);
            Assert.Null(r.W.MinimumFrameInterval);
            Assert.Equal(0L, r.W.Diagnostics.ThrottledFrames);
            Assert.Equal(0, r.Cx.Dispatcher.PendingTimers, "nothing armed");
        });

        t.Test("inactive window: frames on a steady 33.333 ms cadence under continuous demand (30 in 1 s), deferred frames wait on one timer", () =>
        {
            using var r = new Rig();
            r.Pw.SimulateActivation(false);   // demand at t=0, right after the last frame: deferred
            r.Cx.RunUntilParked();
            Assert.Equal(0, r.Frames.Count, "deferred, not drawn");
            Assert.Equal(Ms33, r.W.MinimumFrameInterval);
            Assert.Equal(1, r.Cx.Dispatcher.PendingTimers, "one retry timer at the deadline");
            int requests = r.Pw.RequestFrameCount;
            r.Cx.RunUntilParked(); r.Cx.RunUntilParked();
            Assert.Equal(requests, r.Pw.RequestFrameCount, "no polling while deferred");
            for (int i = 0; i < 1000; i++) r.Demand(Ms1);
            Assert.Equal(30, r.Frames.Count, "1000 ms / 33.333 ms");
            for (int k = 0; k < r.Frames.Count; k++)
            {
                var due = Ms33 * (k + 1);
                Assert.True(r.Frames[k] >= due - Ms1 && r.Frames[k] < due + Ms1, $"frame {k + 1} at {r.Frames[k].TotalMilliseconds} ms, slot {due.TotalMilliseconds} ms");
            }
            Assert.True(r.W.Diagnostics.ThrottledFrames >= 30, "deferrals counted");
        });

        t.Test("inactive window with a high-rate input burst: not throttled while input is high-rate, throttled again 1 s after it stops", () =>
        {
            using var r = new Rig(notifyOnMouseMove: true);
            r.Pw.SimulateActivation(false);
            r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(100));   // settle: the deferred activation frame is drawn
            r.Frames.Clear();
            var step = TimeSpan.FromMilliseconds(8);   // 125 events/s
            int drawnAfterWarmup = 0, eventsAfterWarmup = 0;
            for (int i = 0; i < 40; i++)
            {
                int before = r.Frames.Count;
                r.Cx.SimulateMouseMove(new Point(10 + i, 10), window: r.W);
                if (i >= 6) { eventsAfterWarmup++; if (r.Frames.Count > before) drawnAfterWarmup++; Assert.True(r.W.IsHighRateInput, $"high-rate at event {i}"); Assert.Null(r.W.MinimumFrameInterval, $"no limit at event {i}"); }
                r.Cx.AdvanceClock(step);
            }
            Assert.Equal(eventsAfterWarmup, drawnAfterWarmup, "every event of the burst drawn at once (8 ms apart, below the 33 ms limit)");
            // Input stops; demand continues without input. The sustain keeps the limit off for 1 s, then the inactive limit returns.
            var stop = r.Now;
            r.Frames.Clear();
            while (r.Now < stop + TimeSpan.FromMilliseconds(950)) r.Demand(TimeSpan.FromMilliseconds(5));
            Assert.True(r.Frames.Count >= 180, $"unthrottled during the sustain: {r.Frames.Count} frames at 5 ms steps");
            while (r.Now < stop + TimeSpan.FromMilliseconds(1100)) r.Demand(TimeSpan.FromMilliseconds(5));
            r.Frames.Clear();
            for (int i = 0; i < 200; i++) r.Demand(TimeSpan.FromMilliseconds(5));   // 1 s
            Assert.False(r.W.IsHighRateInput);
            Assert.Equal(Ms33, r.W.MinimumFrameInterval);
            Assert.True(r.Frames.Count is >= 29 and <= 31, $"throttled again: {r.Frames.Count} frames in 1 s");
        });

        t.Test("Low Power Mode limits an active window to 33.333 ms, also during high-rate input (upstream: input lifts only the inactive limit)", () =>
        {
            using var r = new Rig(notifyOnMouseMove: true);
            r.Cx.Platform.SimulatePowerModeChange(PowerMode.LowPower);
            r.Cx.RunUntilParked();
            r.Frames.Clear();
            for (int i = 0; i < 125; i++)   // 1 s of 125 Hz input that redraws every time
            {
                r.Cx.SimulateMouseMove(new Point(10 + i % 50, 10), window: r.W);
                r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(8));
            }
            Assert.True(r.W.IsHighRateInput);
            Assert.Equal(Ms33, r.W.MinimumFrameInterval);
            Assert.True(r.Frames.Count is >= 29 and <= 31, $"{r.Frames.Count} frames in 1 s at 30 fps");
        });

        t.Test("thermal: Serious and Critical limit to 16.667 ms, Fair does not; Critical + Low Power takes the longer 33.333 ms", () =>
        {
            using var r = new Rig();
            TimeSpan? MinAfter(ThermalState ts, PowerMode pm)
            {
                r.Cx.Platform.SimulateThermalStateChange(ts);
                r.Cx.Platform.SimulatePowerModeChange(pm);
                r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
                r.Demand(TimeSpan.FromMilliseconds(100));
                return r.W.MinimumFrameInterval;
            }
            Assert.Null(MinAfter(ThermalState.Fair, PowerMode.Unknown));
            Assert.Equal(Ms16, MinAfter(ThermalState.Serious, PowerMode.Balanced));
            Assert.Equal(Ms16, MinAfter(ThermalState.Critical, PowerMode.HighPower));
            Assert.Equal(Ms33, MinAfter(ThermalState.Critical, PowerMode.LowPower));
            Assert.Null(MinAfter(ThermalState.Nominal, PowerMode.Unknown));
            r.Cx.Platform.SimulateThermalStateChange(ThermalState.Serious);
            r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
            r.Frames.Clear();
            for (int i = 0; i < 500; i++) r.Demand(Ms1);
            Assert.True(r.Frames.Count is >= 29 and <= 31, $"{r.Frames.Count} frames in 500 ms at 60 fps");
        });

        t.Test("a null interval in WindowOptions turns that limit off", () =>
        {
            using var r = new Rig(new WindowOptions { InactiveFrameInterval = null, LowPowerFrameInterval = null });
            r.Pw.SimulateActivation(false);
            r.Cx.Platform.SimulatePowerModeChange(PowerMode.LowPower);
            r.Cx.RunUntilParked();
            r.Frames.Clear();
            for (int i = 0; i < 20; i++) r.Demand(Ms1);
            Assert.Equal(20, r.Frames.Count);
            Assert.Null(r.W.MinimumFrameInterval);
            r.Cx.Platform.SimulateThermalStateChange(ThermalState.Serious);
            r.Cx.RunUntilParked();
            r.Demand(Ms1);
            Assert.Equal(Ms16, r.W.MinimumFrameInterval, "the thermal limit still applies");
        });

        t.Test("a redraw the OS requires (ForceRender: live resize, uncovered window) is never limited and restarts the cadence", () =>
        {
            using var r = new Rig();
            r.Pw.SimulateActivation(false);
            r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
            r.Frames.Clear();
            r.Demand(TimeSpan.FromMilliseconds(10));   // demand 10 ms after the last frame: deferred
            Assert.Equal(0, r.Frames.Count);
            r.Pw.ProcessFrameRequest(force: true);
            Assert.Equal(1, r.Frames.Count, "forced frame drawn at once");
            Assert.Null(r.W.MinimumFrameInterval, "no limit for a mandatory frame");
            var forcedAt = r.Now;
            r.Demand(TimeSpan.FromMilliseconds(20));
            Assert.Equal(1, r.Frames.Count, "next demand waits a full interval after the forced frame");
            r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(14));
            Assert.Equal(2, r.Frames.Count);
            Assert.True(r.Frames[1] - forcedAt >= Ms33 - Ms1, "cadence counted from the forced frame");
        });

        t.Test("a deferred frame is drawn at once when the limit lifts: activation, power-mode change; idle ticks arm nothing", () =>
        {
            using var r = new Rig();
            r.Pw.SimulateActivation(false);
            r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
            r.Frames.Clear();
            r.Demand(TimeSpan.FromMilliseconds(5));
            Assert.Equal(0, r.Frames.Count, "deferred while inactive");
            r.Pw.SimulateActivation(true);
            r.Cx.RunUntilParked();
            Assert.Equal(1, r.Frames.Count, "activation draws the waiting frame now, not at the deadline");
            r.Cx.AdvanceClock(TimeSpan.FromMilliseconds(100));   // the stale retry timer fires: no work, nothing drawn, nothing re-armed
            Assert.Equal(1, r.Frames.Count);
            Assert.Equal(0, r.Cx.Dispatcher.PendingTimers, "idle: no timer");

            r.Cx.Platform.SimulatePowerModeChange(PowerMode.LowPower);
            r.Cx.RunUntilParked();
            r.Demand(TimeSpan.FromMilliseconds(1));
            r.Demand(TimeSpan.FromMilliseconds(1));
            int before = r.Frames.Count;
            Assert.Equal(Ms33, r.W.MinimumFrameInterval);
            r.Cx.Platform.SimulatePowerModeChange(PowerMode.Unknown);
            r.Cx.RunUntilParked();
            Assert.Equal(before + 1, r.Frames.Count, "power-mode change re-checks the waiting frame");
            Assert.Null(r.W.MinimumFrameInterval);
        });

        t.Test("App exposes thermal state and power mode with change observers on the main thread", () =>
        {
            using var cx = TestAppContext.New();
            int thermal = 0, power = 0;
            var sub = cx.App.OnThermalStateChange(app => { Assert.True(cx.Dispatcher.IsMainThread); Assert.Equal(ThermalState.Critical, app.ThermalState); thermal++; });
            cx.App.OnPowerModeChange(app => { Assert.Equal(PowerMode.LowPower, app.PowerMode); power++; });
            cx.Platform.SimulateThermalStateChange(ThermalState.Critical);
            cx.Platform.SimulatePowerModeChange(PowerMode.LowPower);
            cx.RunUntilParked();
            Assert.Equal(1, thermal); Assert.Equal(1, power);
            sub.Dispose();
            cx.Platform.SimulateThermalStateChange(ThermalState.Critical);
            cx.RunUntilParked();
            Assert.Equal(1, thermal, "disposed subscription stops");
        });
    });
}
