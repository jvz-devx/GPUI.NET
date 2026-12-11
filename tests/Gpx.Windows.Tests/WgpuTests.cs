using Gpx.Platform.Windows;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>The wgpu renderer on the Windows platform: adapter report (DX12), offscreen readback and the HWND surface path. The
/// offscreen pixel test also runs on macOS (Metal) when the dylib is present.</summary>
#pragma warning disable CA1416 // Windows-only bodies are guarded by Win()
static class WgpuTests
{
    static bool LibraryAvailable() { try { return WgpuContext.IsLibraryAvailable; } catch (Exception) { return false; } }

    static Scene NewScene(int w, int h, Rgba clear) => new() { ViewportSize = new IntSize(w, h), ClearColor = clear, ScaleFactor = 1 };

    static Quad Fill(Bounds b, Rgba c) => new()
    {
        Bounds = b, ContentMask = new Bounds(-1e6f, -1e6f, 2e6f, 2e6f), Background = Background.Solid(c),
        CornerRadii = Corners.All(0), BorderWidths = Edges.All(0), BorderColor = Rgba.Transparent,
    };

    static (int R, int G, int B, int A) Px(RgbaImage img, int x, int y)
    {
        int i = (y * img.Width + x) * 4;
        return (img.Pixels[i], img.Pixels[i + 1], img.Pixels[i + 2], img.Pixels[i + 3]);
    }

    static void Expect(RgbaImage img, int x, int y, int r, int g, int b, int tol = 2)
    {
        var p = Px(img, x, y);
        Assert.True(Math.Abs(p.R - r) <= tol && Math.Abs(p.G - g) <= tol && Math.Abs(p.B - b) <= tol, $"pixel ({x},{y}) = {p}, expected ({r},{g},{b})");
    }

    static string Describe(RendererInfo i) =>
        $"renderer={i.Renderer} backend={i.Backend} adapter='{i.Adapter}' device_type={i.DeviceType} software={i.IsSoftware} driver='{i.Driver}'";

    // D3D12 unless the render-only rule fired (a GPU without outputs behind Microsoft's basic display adapter, as on the R14 VM).
    static string ExpectedBackend(WgpuContext context) => context.RenderOnlyVulkan ? "Vulkan" : "Dx12";

    public static void Register(TestRegistry t) => t.Group("wgpu", t =>
    {
        bool lib = LibraryAvailable();
        void Any(string name, Action body)
        {
            if (lib || OperatingSystem.IsWindows()) t.Test(name, body); // on Windows a missing wgpu_native.dll is a failure
            else t.Skip(name, "wgpu-native library not loadable on this machine");
        }
        void Win(string name, Action body) => t.WindowsOnly(name, "Windows only (DX12 backend, HWND surface)", body);

        Win("library loads and the registered factory supports Win32Hwnd surfaces", () =>
        {
            Assert.True(lib, "wgpu_native.dll not loadable (expected next to the exe)");
            var f = Assert.NotNull(Renderers.FindBackend("wgpu"));
            Assert.True(f.Supports(SurfaceKind.Win32Hwnd), "Supports(Win32Hwnd)");
            Console.WriteLine("   wgpu-native " + WgpuContext.LibraryVersion);
        });

        Win("offscreen adapter report: backend Dx12, or Vulkan on a render-only GPU (adapter, device type and reason printed)", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(16, 16), 1);
            Console.WriteLine("   adapter: " + Describe(r.Info) + "; backend reason: " + r.Context.BackendReason);
            Assert.Equal(ExpectedBackend(r.Context), r.Info.Backend, r.Context.BackendReason);
        });

        Any("offscreen quad pixels read back exactly", () =>
        {
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(40, 30), 1);
            var s = NewScene(40, 30, Rgba.White);
            s.Insert(Fill(new Bounds(10, 5, 20, 10), new Rgba(1, 0, 0, 1)));
            var img = r.Render(s);
            var errors = WgpuContext.DrainErrors();
            Assert.True(errors.Length == 0, "wgpu errors: " + string.Join(" | ", errors));
            Assert.Equal(40, img.Width); Assert.Equal(30, img.Height);
            Expect(img, 10, 5, 255, 0, 0); Expect(img, 29, 14, 255, 0, 0);
            Expect(img, 9, 5, 255, 255, 255); Expect(img, 30, 14, 255, 255, 255); Expect(img, 10, 15, 255, 255, 255);
            Console.WriteLine("   offscreen: " + Describe(r.Info));
        });

        const string resize = "HWND resize presents matching swapchain pixels at three sizes";
        if (OperatingSystem.IsWindows() && (WindowsEnvironment.SessionId == 0 || !WindowsEnvironment.WindowStationVisible))
            t.Skip(resize, "no interactive desktop for an HWND swapchain");
        else if (OperatingSystem.IsWindows() && Shared.NonWgpuRendererForced is not null)
            t.Skip(resize, Shared.ForcedRendererSkipReason);
        else Win(resize, CheckPresentedResize);

        // Without a visible window station (OpenSSH, session 0) DXGI has no swap chain and the window falls back to software-gdi.
        if (OperatingSystem.IsWindows() && !WindowsEnvironment.WindowStationVisible)
            t.Skip("HWND surface: hidden window renders through wgpu (Renderer = Wgpu) and reads back the frame",
                $"no interactive desktop (window station not visible, session {WindowsEnvironment.SessionId}): no swap chain possible; see wgpu/fallback tests");
        else if (OperatingSystem.IsWindows() && Shared.NonWgpuRendererForced is not null)
            t.Skip("HWND surface: hidden window renders through wgpu (Renderer = Wgpu) and reads back the frame", Shared.ForcedRendererSkipReason);
        else Win("HWND surface: hidden window renders through wgpu (Renderer = Wgpu) and reads back the frame", () =>
        {
            var w = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions { Title = "gpx-wgpu-test", Show = false, Focus = false,
                Bounds = new Bounds(new Point(50, 50), new Size(120, 80)), Renderer = RendererPreference.Wgpu });
            try
            {
                Console.WriteLine("   window renderer: " + Describe(w.RendererInfo) + " fallback=" + (w.FallbackReason ?? "-"));
                Assert.True(w.RendererInfo.Renderer == "wgpu", "expected the wgpu renderer, fell back because: " + w.FallbackReason);
                var size = w.DevicePixelSize;
                var s = new Scene { ViewportSize = size, ClearColor = new Rgba(0, 0, 1, 1), ScaleFactor = w.ScaleFactor };
                s.Insert(Fill(new Bounds(0, 0, size.Width / 2, size.Height), new Rgba(0, 1, 0, 1)));
                w.Draw(s);
                var errors = WgpuContext.DrainErrors();
                Assert.True(errors.Length == 0, "wgpu errors: " + string.Join(" | ", errors));
                var img = Assert.NotNull(w.CaptureFrame());
                Assert.Equal(size.Width, img.Width); Assert.Equal(size.Height, img.Height);
                Expect(img, 2, size.Height / 2, 0, 255, 0);
                Expect(img, size.Width - 3, size.Height / 2, 0, 0, 255);
                bool swap = w.Renderer is WgpuRenderer wr && wr.CapturesSwapchainTexture;
                Console.WriteLine($"   readback from swapchain texture: {swap}");

                // DX13: the window exposes the renderer's surface host; an uploaded CPU surface draws as a SurfaceSprite
                var host = Assert.NotNull(w.SurfaceHost, "SurfaceHost on the wgpu window");
                Assert.True(host is INativeSurfaceHost, "wgpu also offers native targets");
                var id = new SurfaceId(4242);
                host.UploadSurface(id, 1, new IntSize(2, 2), [255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255]);
                var s2 = new Scene { ViewportSize = size, ClearColor = new Rgba(0, 0, 1, 1), ScaleFactor = w.ScaleFactor };
                s2.Insert(new SurfaceSprite { Bounds = new Bounds(0, 0, size.Width / 2, size.Height), ContentMask = new Bounds(0, 0, size.Width, size.Height),
                    SurfaceId = id, Opacity = 1, Generation = 1 });
                w.Draw(s2);
                errors = WgpuContext.DrainErrors();
                Assert.True(errors.Length == 0, "wgpu errors (surface): " + string.Join(" | ", errors));
                var img2 = Assert.NotNull(w.CaptureFrame());
                Expect(img2, 2, size.Height / 2, 255, 0, 0);
                Expect(img2, size.Width - 3, size.Height / 2, 0, 0, 255);
                host.DestroySurface(id);
            }
            finally { w.Dispose(); Shared.Pump(); }
        });
    });

    static void CheckPresentedResize()
    {
        // Keep the native instance alive so objects retained by a disposed window remain observable.
        var context = WgpuContext.Acquire();
        try
        {
            int references = WgpuContext.References;
            var baseline = WgpuRegistryCounts.Read(context);
            var window = (WindowsWindow)Shared.Platform.OpenWindow(new WindowOptions
                { Title = "gpx-hwnd-resize", Show = false, Focus = false, Bounds = new Bounds(40, 40, 176, 112), Renderer = RendererPreference.Wgpu });
            try
            {
                Assert.Equal("wgpu", window.RendererName, window.FallbackReason);
                Assert.Equal(ExpectedBackend(context), window.RendererInfo.Backend, context.BackendReason);
                // Pipelines are context-owned and outlive the window: create every one for this swapchain format (the background
                // prewarm may be doing the same) before counting them into the baseline.
                window.Draw(new Scene { ViewportSize = window.DevicePixelSize, ScaleFactor = window.ScaleFactor, ClearColor = Rgba.White });
                ((WgpuRenderer)window.Renderer!).CreateAllPipelines();
                WgpuRegistryCounts.IncludeCachedPipelines(context, baseline);
                Gpx.Wgpu.Tests.PresentedResize.Check(window, (WgpuRenderer)window.Renderer!, expected =>
                {
                    Shared.Pump();
                    Assert.Equal(expected, window.DevicePixelSize, "HWND client size after resize");
                });
            }
            finally { window.Dispose(); Shared.Pump(); }
            Assert.Equal(references, WgpuContext.References, "renderer released its shared context");
            WgpuRegistryCounts.AssertRestored(baseline, WgpuRegistryCounts.Read(context));
        }
        finally { context.Release(); }
        var errors = WgpuContext.DrainErrors();
        Assert.True(errors.Length == 0, string.Join(" | ", errors));
    }
}
#pragma warning restore CA1416
