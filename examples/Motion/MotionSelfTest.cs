using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace MotionExample;

/// <summary>GPX_SELFTEST=1: real clicks through AppKit, then counts core frames (Window.Diagnostics.Frames) and reads bar widths.</summary>
static class MotionSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<MotionView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            async Task F(int n = 1) => await SelfTestRunner.Frames(window, n);
            async Task<long> FramesOver(int ms) { long a = window.Diagnostics.Frames; await SelfTestRunner.Delay(ms); return window.Diagnostics.Frames - a; }
            float W(string probe) => Probe.BoundsOf(probe)?.Width ?? -1;
            const float Full = MotionView.TrackWidth;
            await F(3);
            t.Renderer(native);
            await SelfTestRunner.Delay(400);                       // let the spring's first mount settle (From(0).To(0): no motion)

            long idle = await FramesOver(400);
            t.Check("motion:idle-draws-nothing", idle == 0, $"{idle} frames in 400 ms with nothing moving");

            // ---- one-shot
            native.SimulateClick(Probe.CenterOf("run"));
            await SelfTestRunner.Delay(60);
            float mid = W("fill-bar");
            long during = await FramesOver(200);
            await SelfTestRunner.Delay(150);
            float end = W("fill-bar");
            long after = await FramesOver(400);
            t.Check("motion:oneshot-in-progress", mid > 0 && mid < Full, $"width {mid:0.0} px ~60 ms after the click (0 < w < {Full})");
            t.Check("motion:oneshot-requests-frames", during >= 6, $"{during} frames in 200 ms while animating");
            t.Check("motion:oneshot-ends-at-target", MathF.Abs(end - Full) < 0.5f, $"width {end:0.0} px after 410 ms (target {Full})");
            t.Check("motion:oneshot-then-idle", after == 0, $"{after} frames in the 400 ms after it finished");

            // ---- repeating while busy
            native.SimulateClick(Probe.CenterOf("busy"));
            await SelfTestRunner.Delay(100);
            float p1 = W("pulse-bar");
            long busyFrames = await FramesOver(500);
            float p2 = W("pulse-bar");
            var capBusy = t.Capture("motion-busy", native);
            t.Check("motion:repeat-runs-while-busy", busyFrames >= 15 && MathF.Abs(p1 - p2) > 1, $"{busyFrames} frames in 500 ms; width {p1:0.0} → {p2:0.0} px");
            native.SimulateClick(Probe.CenterOf("busy"));
            await F(2);
            long offFrames = await FramesOver(400);
            t.Check("motion:repeat-stops-when-off", offFrames == 0 && MathF.Abs(W("pulse-bar") - 40) < 0.5f, $"{offFrames} frames in 400 ms after switching off; width {W("pulse-bar"):0.0} px");

            // ---- spring
            native.SimulateClick(Probe.CenterOf("spring-100"));
            await SelfTestRunner.Delay(80);
            float s1 = W("spring-bar");
            await SelfTestRunner.Delay(1500);
            float s2 = W("spring-bar");
            long springAfter = await FramesOver(400);
            t.Check("motion:spring-moves", s1 > 0 && s1 < Full, $"width {s1:0.0} px 80 ms after choosing 100%");
            t.Check("motion:spring-settles-and-stops", MathF.Abs(s2 - Full) <= 1 && springAfter == 0, $"width {s2:0.0} px after 1.6 s; {springAfter} frames in the next 400 ms");
            t.Capture("motion-settled", native);
        }, TimeSpan.FromSeconds(60));
    }
}
