using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Rendering;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// Lane WG1 (draft for tests/Gpx.Windows.Tests/PresentGateTests.cs; register with PresentGateTests.Register in Program.cs): every later
/// wgpu surface configure/acquire on a live window is gated (src/Gpx.Platform.Windows/Rendering/PresentGate.cs), and a block that
/// persists switches the window to software-gdi. Windows only; needs an interactive desktop (console or RDP session).
/// </summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by Win()
static class PresentGateTests
{
    static void Win(TestRegistry t, string name, Action body)
    {
        if (!OperatingSystem.IsWindows()) t.Skip(name, "Windows only (HWND surface, DXGI)");
        else if (!WindowsEnvironment.WindowStationVisible) t.Skip(name, "no interactive desktop: windows start on software-gdi (W2 preflight)");
        else if (Shared.NonWgpuRendererForced is not null) t.Skip(name, Shared.ForcedRendererSkipReason);
        else t.Test(name, body);
    }

    static WindowsWindow Open() => (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
    {
        Title = "gpx-wgpu-gate", Show = false, Focus = false, Bounds = new Bounds(new Point(60, 60), new Size(160, 100)),
        Renderer = RendererPreference.Wgpu,
    });

    static void DrawSolid(WindowsWindow w, Rgba c) => w.Draw(new Scene { ViewportSize = w.DevicePixelSize, ClearColor = c, ScaleFactor = w.ScaleFactor });

    public static void Register(TestRegistry t) => t.Group("wgpu/gate", t =>
    {
        Win(t, "the window hands its present gate to the wgpu renderer; the gate is open on this desktop", () =>
        {
            var w = Open();
            try
            {
                Assert.Equal("wgpu", w.RendererName, "fell back: " + w.RendererFallbackReason);
                var r = (WgpuRenderer)w.Renderer!;
                Assert.True(w.PresentGate is not null && r.PresentPrecondition is not null, "gate wired");
                Assert.Null(w.PresentGate!.Check(), "gate open on an interactive desktop: " + w.PresentGate.Reason);
                DrawSolid(w, new Rgba(0, 1, 0, 1));
                Assert.Null(r.PresentBlockedReason);
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { w.Dispose(); }
        });

        Win(t, "GPX_WINDOWS_FORCE_PRESENT_BLOCK mid-session: frames and a resize skip without configure; clearing it reconfigures once at the new size", () =>
        {
            var w = Open();
            try
            {
                var r = (WgpuRenderer)w.Renderer!;
                r.FallbackAfter = null;
                DrawSolid(w, new Rgba(0, 0, 1, 1));
                long configures = r.ConfigureCount, presented = r.PresentedFrames;
                Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, "1");
                try
                {
                    DrawSolid(w, new Rgba(1, 0, 0, 1));
                    w.Resize(new Size(200, 130));        // WM_SIZE: Resize + forced redraw, both blocked
                    Shared.Pump();
                    DrawSolid(w, new Rgba(1, 0, 0, 1));
                    Assert.Equal(configures, r.ConfigureCount, "no configure while blocked");
                    Assert.Equal(presented, r.PresentedFrames, "no present while blocked");
                    Assert.True(r.PresentBlockedReason?.Contains(WindowsPresentGate.ForceBlockVariable) == true, r.PresentBlockedReason ?? "not blocked");
                }
                finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); }
                DrawSolid(w, new Rgba(1, 0, 0, 1));
                Assert.Null(r.PresentBlockedReason);
                Assert.Equal(configures + 1, r.ConfigureCount, "one reconfigure on recovery");
                var img = Assert.NotNull(w.CaptureFrame());
                Assert.Equal(w.DevicePixelSize.Width, img.Width);
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); w.Dispose(); }
        });

        Win(t, "a block past FallbackAfter switches the window to software-gdi outside Draw; drawing and capture keep working", () =>
        {
            var w = Open();
            try
            {
                var r = (WgpuRenderer)w.Renderer!;
                r.FallbackAfter = TimeSpan.FromMilliseconds(100);
                DrawSolid(w, new Rgba(0, 0, 1, 1));
                Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, "1");
                try { DrawSolid(w, Rgba.White); Thread.Sleep(150); DrawSolid(w, Rgba.White); }
                finally { Environment.SetEnvironmentVariable(WindowsPresentGate.ForceBlockVariable, null); }
                Assert.Equal("wgpu", w.RendererName, "the switch is posted, never done inside Draw");
                Shared.Pump();
                Assert.Equal("software-gdi", w.RendererName);
                Assert.Equal(1, w.RendererSwitches);
                Assert.True(w.RendererFallbackReason?.Contains("presenting stayed blocked") == true, w.RendererFallbackReason ?? "-");
                DrawSolid(w, new Rgba(0, 1, 0, 1));
                var img = Assert.NotNull(w.CaptureFrame());
                Assert.Equal(w.DevicePixelSize.Width, img.Width);
            }
            finally { w.Dispose(); }
        });
    });
}
