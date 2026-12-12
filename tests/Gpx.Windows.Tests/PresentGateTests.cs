using Gpx.Platform.Windows.Rendering;
using Gpx.Renderer.Wgpu;

namespace Gpx.Windows.Tests;

/// <summary>WG1: every wgpu surface configure/acquire on a live window is gated, and a block that persists switches the window to
/// software-gdi. Needs an interactive desktop (console or RDP session).</summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by WgpuDesktop()
static class PresentGateTests
{
    static WindowsWindow Open() => WindowFixture.WgpuWindow("gpx-wgpu-gate", new Bounds(60, 60, 160, 100));

    public static void Register(TestRegistry t) => t.Group("wgpu/gate", t =>
    {
        t.WgpuDesktop("the window hands its present gate to the wgpu renderer; the gate is open on this desktop", () =>
        {
            using var w = Open();
            Assert.Equal("wgpu", w.RendererName, "fell back: " + w.FallbackReason);
            var r = (WgpuRenderer)w.Renderer!;
            Assert.True(w.PresentGate is not null && r.PresentPrecondition is not null, "gate wired");
            Assert.Null(w.PresentGate!.Check(), "gate open on an interactive desktop: " + w.PresentGate.Reason);
            w.DrawSolid(new Rgba(0, 1, 0, 1));
            Assert.Null(r.PresentBlockedReason);
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.WgpuDesktop("GPX_WINDOWS_FORCE_PRESENT_BLOCK mid-session: frames and a resize skip without configure; clearing it reconfigures once at the new size", () =>
        {
            var w = Open();
            try
            {
                var r = (WgpuRenderer)w.Renderer!;
                r.FallbackAfter = null;
                w.DrawSolid(new Rgba(0, 0, 1, 1));
                long configures = r.ConfigureCount, presented = r.PresentedFrames;
                Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, "1");
                try
                {
                    w.DrawSolid(new Rgba(1, 0, 0, 1));
                    w.Resize(new Size(200, 130));        // WM_SIZE: Resize + forced redraw, both blocked
                    Shared.Pump();
                    w.DrawSolid(new Rgba(1, 0, 0, 1));
                    Assert.Equal(configures, r.ConfigureCount, "no configure while blocked");
                    Assert.Equal(presented, r.PresentedFrames, "no present while blocked");
                    Assert.True(r.PresentBlockedReason?.Contains(WindowsPresentGate.ForceBlockVariable) == true, r.PresentBlockedReason ?? "not blocked");
                }
                finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); }
                w.DrawSolid(new Rgba(1, 0, 0, 1));
                Assert.Null(r.PresentBlockedReason);
                Assert.Equal(configures + 1, r.ConfigureCount, "one reconfigure on recovery");
                w.CheckCaptureWidth();
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); w.Dispose(); }
        });

        t.WgpuDesktop("a block past FallbackAfter switches the window to software-gdi outside Draw; drawing and capture keep working", () =>
        {
            using var w = Open();
            var r = (WgpuRenderer)w.Renderer!;
            r.FallbackAfter = TimeSpan.FromMilliseconds(100);
            w.DrawSolid(new Rgba(0, 0, 1, 1));
            Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, "1");
            try { w.DrawSolid(Rgba.White); Thread.Sleep(150); w.DrawSolid(Rgba.White); }
            finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); }
            Assert.Equal("wgpu", w.RendererName, "the switch is posted, never done inside Draw");
            Shared.Pump();
            Assert.Equal("software-gdi", w.RendererName);
            Assert.Equal(1, w.RendererSwitches);
            Assert.True(w.FallbackReason?.Contains("presenting stayed blocked") == true, w.FallbackReason ?? "-");
            w.DrawSolid(new Rgba(0, 1, 0, 1));
            w.CheckCaptureWidth();
        });
    });
}
