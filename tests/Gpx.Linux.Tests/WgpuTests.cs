using System.Runtime.Versioning;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Text;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Agent W's wgpu renderer on Linux: offscreen on whatever adapter wgpu-native picks (a Linux headless host: Vulkan via Mesa lavapipe,
/// a CPU rasterizer — reported as software), glyphs from the Linux text system through the wgpu atlas, and an Xlib-window
/// Vulkan surface presented through Xvfb and read back from the X server.</summary>
static class WgpuTests
{
    public static void Register(TestRegistry t)
    {
        const string resize = "wgpu/X11 resize presents matching swapchain pixels at three sizes";
        if (!OperatingSystem.IsLinux()) t.Skip(resize, "Linux only");
        else t.Test(resize, CheckPresentedResize);

        if (!OperatingSystem.IsLinux()) { t.Skip("wgpu/*", "Linux only"); return; }
        t.Group("wgpu", Linux);
    }

    [SupportedOSPlatform("linux")]
    static void CheckPresentedResize()
    {
        RequireWindow();
        using var platform = new LinuxPlatform();
        using (var window = platform.OpenX11Window(new WindowOptions
        {
            Title = "gpx-x11-resize", Show = false, Focus = false,
            Bounds = new Bounds(40, 40, 176, 112), Renderer = RendererPreference.Wgpu,
        }))
        {
            Assert.Equal("wgpu", window.RendererName, window.FallbackReason);
            Assert.Equal("Vulkan", window.RendererInfo.Backend);
            var renderer = (WgpuRenderer)window.Renderer!;
            // X11 has no resize handshake for a post-present GPU wait to order, so resized presents never block (R14 bench/compare).
            Assert.False(renderer.SyncResizePresent, "Xlib surface: resized presents do not wait for the GPU");
            long syncBefore = renderer.SyncResizePresents;
            Gpx.Wgpu.Tests.PresentedResize.Check(window, renderer, expected =>
            {
                Assert.True(platform.RunUntil(() => window.DevicePixelSize == expected, TimeSpan.FromSeconds(3)),
                    $"ConfigureNotify: expected {expected}, got {window.DevicePixelSize}");
                Assert.False(window.IsMapped, "hidden test window was mapped");
            });
            Assert.Equal(syncBefore, renderer.SyncResizePresents, "no resized present waited for the GPU");
        }
        var errors = WgpuContext.DrainErrors();
        Assert.True(errors.Length == 0, string.Join(" | ", errors));
    }

    static void RequireWindow()
    {
        if (!Env.HasDisplay) WgpuPrerequisite.Unavailable("no DISPLAY for the X11 wgpu window");
        if (Renderers.EnvironmentOverride is { } choice && choice.ToLowerInvariant() is not ("wgpu" or "auto"))
            WgpuPrerequisite.Unavailable($"GPX_RENDERER={choice} overrides the wgpu window");
        WgpuChecks.Native.Check();
    }

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        WgpuChecks.Native.Test(t, "library loads (pinned wgpu-native)", () =>
        {
            WgpuChecks.Offscreen();
            Report.Add("wgpu.library_version", WgpuContext.LibraryVersion);
        });
        WgpuChecks.Native.Test(t, "offscreen quad readback (adapter reported honestly)", () =>
        {
            using var r = new WgpuRendererFactory().CreateOffscreen(new IntSize(96, 64), 1);
            Report.Add("wgpu.offscreen_info", r.Info.ToString());
            Assert.Equal("wgpu", r.Info.Renderer);
            if (r.Info.Adapter.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase))
                Assert.True(r.Info.IsSoftware && r.Info.DeviceType == "Cpu", "lavapipe must be reported as a CPU/software adapter: " + r.Info);
            var green = Rgba.FromRgb(0x30c050);
            r.Draw(Pixels.QuadScene(new IntSize(96, 64), Rgba.FromRgb(0x000000), new Bounds(32, 16, 32, 32), green));
            var img = r.Capture()!;
            Assert.True(Pixels.Near(Pixels.At(img, 48, 32), green, 0.02f), "center " + Pixels.Hex(Pixels.At(img, 48, 32)));
            Assert.True(Pixels.Near(Pixels.At(img, 4, 4), Rgba.FromRgb(0)), "clear " + Pixels.Hex(Pixels.At(img, 4, 4)));
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });
        WgpuChecks.Native.Test(t, "offscreen FreeType glyph through the wgpu atlas", () =>
        {
            using var ts = new LinuxTextSystem();
            using var r = new WgpuRendererFactory().CreateOffscreen(new IntSize(64, 64), 2);
            var font = ts.ResolveFont(new Font("DejaVu Sans", FontWeight.Bold));
            var p = new RenderGlyphParams(font, ts.GlyphForChar(font, 'H')!.Value, 20, 0, 0, 2, false);
            var b = ts.GlyphRasterBounds(p);
            var tile = r.Atlas.GetOrInsertWith(new AtlasKey(AtlasTextureKind.Monochrome, p), () => (new IntSize(b.Width, b.Height), ts.RasterizeGlyph(p, b)!))!.Value;
            var s = new Scene { ViewportSize = new IntSize(64, 64), ScaleFactor = 2, ClearColor = Rgba.FromRgb(0) };
            s.Insert(new MonochromeSprite { Bounds = new Bounds(10, 50 + b.Y, b.Width, b.Height), ContentMask = new Bounds(0, 0, 64, 64), Color = Rgba.FromRgb(0xffffff), Tile = tile });
            r.Draw(s);
            var img = r.Capture()!;
            int bright = Pixels.Bright(img, 0, 0, 64, 64, 0.8f);
            Report.Add("wgpu.glyph_bright_pixels", bright);
            Assert.True(bright > 60, "glyph pixels " + bright);
        });
        // Partial redraw on a surface: each frame is drawn into the retained texture (in full or inside its damage) and copied into
        // the swapchain image. The presented image is read back and compared with an offscreen full redraw (DamageTests).
        t.Test("X11 differential: partially redrawn presents equal full redraws pixel for pixel", () =>
        {
            RequireWindow();
            using var p = new LinuxPlatform();
            using var w = p.OpenX11Window(new WindowOptions
            {
                Title = "gpx-partial", Show = false, Focus = false, Bounds = new Bounds(40, 40, 96, 64), Renderer = RendererPreference.Wgpu,
            });
            Assert.Equal("wgpu", w.RendererName, w.FallbackReason);
            var r = (WgpuRenderer)w.Renderer!;
            Assert.True(r.CapturesSwapchainTexture, "surface must support COPY_SRC for presented-frame readback");
            using var full = WgpuRenderer.CreateOffscreen(w.DevicePixelSize, 1);
            r.ReadBackPresentedFrames = true;
            try
            {
                Gpx.Wgpu.Tests.DamageTests.Differential(r, full, w.DevicePixelSize, scene =>
                {
                    w.Draw(scene);
                    Assert.Equal(0L, r.PresentErrors, "present errors");
                    return Assert.NotNull(r.LastPresentedImage, $"presented frame ({r.LastSkipReason})");
                }, cases: 25);
            }
            finally { r.ReadBackPresentedFrames = false; }
        });

        t.Test("X11 window Vulkan surface presents through Xvfb", () =>
        {
            RequireWindow();
            using var p = new LinuxPlatform();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var w = p.OpenX11Window(new WindowOptions { Title = "gpx-wgpu", Bounds = new Bounds(30, 30, 300, 180), Renderer = RendererPreference.Wgpu });
            Report.Add("wgpu.window_renderer_create_ms", sw.Elapsed.TotalMilliseconds.ToString("F1"));
            Assert.True(w.RendererName == "wgpu", "renderer " + w.RendererInfo + " fallback: " + w.FallbackReason);
            Report.Add("wgpu.window_info", w.RendererInfo.ToString());
            Assert.True(p.RunUntil(() => w.IsMapped, TimeSpan.FromSeconds(5)), "mapped");
            var orange = Rgba.FromRgb(0xf08020);
            sw.Restart();
            w.Draw(Pixels.QuadScene(w.DevicePixelSize, Rgba.FromRgb(0x203040), new Bounds(100, 60, 100, 60), orange));
            Report.Add("wgpu.window_first_draw_ms", sw.Elapsed.TotalMilliseconds.ToString("F1"));
            p.RunUntil(() => false, TimeSpan.FromMilliseconds(100));
            var img = w.CaptureFromServer()!;
            Assert.True(Pixels.Near(Pixels.At(img, 150, 90), orange, 0.03f), "presented quad " + Pixels.Hex(Pixels.At(img, 150, 90)));
            Assert.True(Pixels.Near(Pixels.At(img, 10, 10), Rgba.FromRgb(0x203040), 0.03f), "presented clear " + Pixels.Hex(Pixels.At(img, 10, 10)));
            var cap = w.CaptureFrame();
            if (cap is not null) Assert.True(Pixels.Near(Pixels.At(cap, 150, 90), orange, 0.03f), "renderer readback " + Pixels.Hex(Pixels.At(cap, 150, 90)));
            w.Resize(new Size(360, 220));
            Assert.True(p.RunUntil(() => w.DevicePixelSize == new IntSize(360, 220), TimeSpan.FromSeconds(3)), "resized");
            w.Draw(Pixels.QuadScene(w.DevicePixelSize, Rgba.FromRgb(0x203040), new Bounds(300, 160, 40, 40), orange));
            p.RunUntil(() => false, TimeSpan.FromMilliseconds(100));
            img = w.CaptureFromServer()!;
            Assert.Equal(360, img.Width);
            Assert.True(Pixels.Near(Pixels.At(img, 320, 180), orange, 0.03f), "after resize " + Pixels.Hex(Pixels.At(img, 320, 180)));
            var errs = WgpuContext.DrainErrors();
            Assert.True(errs.Length == 0, string.Join("; ", errs));
        });
        // DX13 regression (a Linux desktop host, 2026-12-06): X11Window did not forward IPlatformWindow.SurfaceHost, so core reported
        // "renderer 'wgpu' does not implement ISurfaceHost" and app surfaces were never drawn on Linux. The forward test and the
        // app test below fail without X11Window.SurfaceHost => _renderer as ISurfaceHost; the software-fallback test guards the null case.
        // The app test's GPU-target step only proves INativeSurfaceHost is reachable (TryCreateNativeTarget); it does not draw on the GPU.
        t.Test("X11 wgpu window forwards SurfaceHost (DX13): upload, new generation, resize", () =>
        {
            RequireWindow();
            using var p = new LinuxPlatform();
            var w = p.OpenX11Window(new WindowOptions { Title = "gpx-wgpu-surfacehost", Bounds = new Bounds(40, 40, 300, 180), Renderer = RendererPreference.Wgpu });
            try
            {
                Assert.True(w.RendererName == "wgpu", "renderer " + w.RendererInfo + " fallback: " + w.FallbackReason);
                Assert.True(p.RunUntil(() => w.IsMapped, TimeSpan.FromSeconds(5)), "mapped");
                IPlatformWindow pw = w;
                var host = Assert.NotNull(pw.SurfaceHost, "IPlatformWindow.SurfaceHost on the X11 wgpu window");
                Assert.True(ReferenceEquals(host, w.Renderer), "SurfaceHost is the window's renderer");
                Assert.True(host is INativeSurfaceHost, "wgpu also offers native GPU targets");
                var blue = Rgba.FromRgb(0x0000ff);
                var id = new SurfaceId(4243);
                Scene SpriteScene(IntSize size, ulong gen)
                {
                    var s = new Scene { ViewportSize = size, ClearColor = blue, ScaleFactor = w.ScaleFactor };
                    s.Insert(new SurfaceSprite { Bounds = new Bounds(0, 0, size.Width / 2, size.Height), ContentMask = new Bounds(0, 0, size.Width, size.Height),
                        SurfaceId = id, Opacity = 1, Generation = gen });
                    return s;
                }
                void Present(IntSize size, ulong gen, Rgba expectLeft, string what)
                {
                    w.Draw(SpriteScene(size, gen));
                    p.RunUntil(() => false, TimeSpan.FromMilliseconds(100));
                    var errs = WgpuContext.DrainErrors();
                    Assert.True(errs.Length == 0, what + " wgpu errors: " + string.Join("; ", errs));
                    foreach (var (kind, img) in new[] { ("x-server", w.CaptureFromServer()), ("renderer", w.CaptureFrame()) })
                    {
                        if (img is null) { Assert.True(kind == "renderer", "x-server readback is null"); continue; }
                        Assert.Equal(size.Width, img.Width, what + " " + kind + " width");
                        Assert.True(Pixels.Near(Pixels.At(img, 3, size.Height / 2), expectLeft, 0.03f), $"{what} {kind} surface " + Pixels.Hex(Pixels.At(img, 3, size.Height / 2)));
                        Assert.True(Pixels.Near(Pixels.At(img, size.Width - 4, size.Height / 2), blue, 0.03f), $"{what} {kind} clear " + Pixels.Hex(Pixels.At(img, size.Width - 4, size.Height / 2)));
                    }
                }
                static byte[] Solid(int n, byte r, byte g, byte b) { var px = new byte[n * 4]; for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = 255; } return px; }
                host.UploadSurface(id, 1, new IntSize(2, 2), Solid(4, 255, 0, 0));
                Present(w.DevicePixelSize, 1, Rgba.FromRgb(0xff0000), "gen 1 red");
                host.UploadSurface(id, 2, new IntSize(4, 4), Solid(16, 0, 255, 0));
                Present(w.DevicePixelSize, 2, Rgba.FromRgb(0x00ff00), "gen 2 green");
                w.Resize(new Size(360, 220));
                Assert.True(p.RunUntil(() => w.DevicePixelSize == new IntSize((int)MathF.Round(360 * w.ScaleFactor), (int)MathF.Round(220 * w.ScaleFactor)), TimeSpan.FromSeconds(3)), "resized to " + w.DevicePixelSize);
                Assert.True(ReferenceEquals(pw.SurfaceHost, host), "same SurfaceHost after resize");
                Present(w.DevicePixelSize, 2, Rgba.FromRgb(0x00ff00), "after resize");
                host.DestroySurface(id);
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { w.Dispose(); p.PumpEvents(); }
            Assert.True(((IPlatformWindow)w).SurfaceHost is null, "no SurfaceHost after Dispose");
        });
        t.Test("X11 software-fallback window has no SurfaceHost (core reports Unsupported)", () =>
        {
            if (!Env.HasDisplay) throw new TestSkippedException("requires an active X11 backend and DISPLAY");
            if (Renderers.EnvironmentOverride is { } o && o != "software") { Console.WriteLine("  (GPX_RENDERER=" + o + " → skipping)"); return; }
            using var p = new LinuxPlatform();
            using var w = p.OpenX11Window(new WindowOptions { Title = "gpx-sw-surfacehost", Bounds = new Bounds(40, 40, 120, 80), Renderer = RendererPreference.CoreGraphics });
            Assert.True(w.RendererInfo.IsSoftware && w.RendererName.StartsWith("software", StringComparison.Ordinal), "expected the X11 software fallback, got " + w.RendererInfo);
            Assert.True(((IPlatformWindow)w).SurfaceHost is null, "X11SoftwareRenderer is not an ISurfaceHost");
        });
        t.Test("X11 app: SurfaceSource CPU frame, native GPU target and resize through the wgpu SurfaceHost", () =>
        {
            RequireWindow();
            var failures = new List<string>();
            var platform = new LinuxPlatform();
            Application.New(platform).Run(cx =>
            {
                var src = SurfaceSource.Create(cx);
                cx.OpenWindow(new WindowOptions { Title = "gpx-wgpu-surface-app", Bounds = new Bounds(40, 40, 240, 160), BackgroundColor = SurfaceAppView.Background, Renderer = RendererPreference.Wgpu },
                    (window, c) => c.New<SurfaceAppView>(_ => new SurfaceAppView(src)));
                var xw = (X11Window)platform.LastOpenedPlatformWindow!;
                platform.Dispatcher.DispatchAfter(TimeSpan.FromSeconds(30), () => { failures.Add("watchdog: surface app test did not finish in 30 s"); cx.Quit(); });
                _ = Drive();

                async Task Drive()
                {
                    try
                    {
                        await Until(platform, () => xw.IsMapped && xw.DrawCount >= 1 && src.Size.Width > 0, 5000, "first frame with a laid-out surface");
                        Check(failures, xw.RendererName == "wgpu", "renderer " + xw.RendererInfo + " fallback: " + xw.FallbackReason);
                        int pad = (int)MathF.Round(SurfaceAppView.Pad * xw.ScaleFactor);
                        Check(failures, src.Size == new IntSize(xw.DevicePixelSize.Width - 2 * pad, xw.DevicePixelSize.Height - 2 * pad), $"surface {src.Size} = window {xw.DevicePixelSize} minus padding {pad}");

                        // 1. CPU frame through ISurfaceHost.UploadSurface
                        await SubmitSolid(src, 255, 0, 0);
                        await Until(platform, () => src.Status == SurfaceStatus.Active, 3000, "CPU frame → Active");
                        Check(failures, src.LastError is null, "LastError " + (src.LastError ?? "-"));
                        await Delay(platform, 100);
                        Probe(xw, pad, Rgba.FromRgb(0xff0000), "CPU frame", failures);

                        // 2. Native GPU target (INativeSurfaceHost): wgpu zero-initialises the texture, so presenting it replaces red with
                        //    transparent (background shows through) without any CPU upload.
                        var target = src.TryCreateNativeTarget(out var why);
                        Check(failures, target is not null, "TryCreateNativeTarget: " + (why ?? "ok"));
                        if (target is not null)
                        {
                            Check(failures, target.Backend == "wgpu" && target.Size == src.Size, $"target {target.Backend} {target.Size}");
                            long d0 = xw.DrawCount;
                            Check(failures, src.PresentNative(target), "PresentNative");
                            await Until(platform, () => xw.DrawCount > d0 && src.NativePresentedGeneration > 0, 3000, "GPU present → repaint");
                            await Delay(platform, 100);
                            Probe(xw, pad, SurfaceAppView.Background, "GPU target (zero-initialised)", failures);
                            target.Dispose();
                        }

                        // 3. Resize: the surface follows the window and a CPU frame at the new size draws
                        var before = src.Size;
                        xw.Resize(new Size(300, 200));
                        await Until(platform, () => src.Size != before && src.Size.Width > 0, 3000, "surface resized with the window");
                        await SubmitSolid(src, 0, 255, 0);
                        long d1 = xw.DrawCount;
                        await Until(platform, () => xw.DrawCount > d1, 3000, "redraw after resize");
                        await Delay(platform, 100);
                        Probe(xw, pad, Rgba.FromRgb(0x00ff00), "after resize", failures);
                        Check(failures, src.Status == SurfaceStatus.Active && src.LastError is null, $"status {src.Status}, LastError {src.LastError ?? "-"}");
                        var errs = WgpuContext.DrainErrors();
                        Check(failures, errs.Length == 0, "wgpu errors: " + string.Join("; ", errs));
                    }
                    catch (Exception e) { failures.Add("exception: " + e); }
                    finally { src.Dispose(); cx.Quit(); }
                }
            });
            platform.Dispose();
            Assert.True(failures.Count == 0, string.Join(" | ", failures));
        });
        t.Test("X11 wgpu windows open/close cycles", () =>
        {
            RequireWindow();
            using var p = new LinuxPlatform();
            for (int i = 0; i < 4; i++)
            {
                var w = p.OpenX11Window(new WindowOptions { Title = "cycle " + i, Bounds = new Bounds(20, 20, 160, 120), Renderer = RendererPreference.Wgpu });
                Assert.Equal("wgpu", w.RendererName);
                p.RunUntil(() => w.IsMapped, TimeSpan.FromSeconds(3));
                w.Draw(Pixels.QuadScene(w.DevicePixelSize, Rgba.FromRgb(0x102030), new Bounds(10, 10, 20, 20), Rgba.White));
                w.Dispose();
                p.PumpEvents();
            }
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });
    }
    /// <summary>A surface filling the window inside a padding of <see cref="Pad"/> logical px.</summary>
    sealed class SurfaceAppView(SurfaceSource src) : IRender<SurfaceAppView>
    {
        public const int Pad = 16;
        public static readonly Rgba Background = Rgba.FromRgb(0x203040);
        public IIntoElement Render(Window window, Context<SurfaceAppView> cx) =>
            Ui.Div().SizeFull().Bg(Background).P4().Child(Ui.Surface(src).SizeFull());
    }

    [SupportedOSPlatform("linux")]
    static void Probe(X11Window xw, int pad, Rgba inside, string what, List<string> failures)
    {
        var size = xw.DevicePixelSize;
        foreach (var (kind, img) in new[] { ("x-server", xw.CaptureFromServer()), ("renderer", xw.CaptureFrame()) })
        {
            if (img is null) { Check(failures, kind == "renderer", what + ": x-server readback is null"); continue; }
            Check(failures, img.Width == size.Width && img.Height == size.Height, $"{what} {kind} {img.Width}x{img.Height} = {size}");
            var c = Pixels.At(img, size.Width / 2, size.Height / 2);
            var br = Pixels.At(img, size.Width - pad - 3, size.Height - pad - 3);
            var outside = Pixels.At(img, pad / 2, pad / 2);
            Check(failures, Pixels.Near(c, inside, 0.03f) && Pixels.Near(br, inside, 0.03f), $"{what} {kind} surface centre {Pixels.Hex(c)} / bottom-right {Pixels.Hex(br)} ≈ {Pixels.Hex(inside)}");
            Check(failures, Pixels.Near(outside, SurfaceAppView.Background, 0.03f), $"{what} {kind} padding {Pixels.Hex(outside)}");
        }
    }

    static async Task SubmitSolid(SurfaceSource src, byte r, byte g, byte b)
    {
        SurfaceFrame? f = null;
        for (int i = 0; i < 100 && (f = src.TryBeginFrame()) is null; i++) await Task.Delay(10);
        if (f is null) throw new TimeoutException("TryBeginFrame stayed null");
        var px = f.Pixels;
        for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = 255; }
        if (!f.Submit()) throw new InvalidOperationException("Submit returned false");
    }

    static void Check(List<string> failures, bool ok, string what) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failures.Add(what); }

    [SupportedOSPlatform("linux")]
    static Task Delay(LinuxPlatform p, int ms)
    {
        var tcs = new TaskCompletionSource();
        p.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(ms), () => tcs.TrySetResult());
        return tcs.Task;
    }

    [SupportedOSPlatform("linux")]
    static async Task Until(LinuxPlatform p, Func<bool> cond, int timeoutMs, string what)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!cond())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException(what);
            await Delay(p, 15);
        }
        Console.WriteLine($"  ok   {what} ({sw.ElapsedMilliseconds} ms)");
    }
}
