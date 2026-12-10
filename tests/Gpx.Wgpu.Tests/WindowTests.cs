using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// Real NSWindow drawn by wgpu through the CAMetalLayer surface that MacWindow exposes (WindowOptions.Renderer = Wgpu).
/// Background windows (no activation), in-process readback of the presented swapchain texture — no OS permissions.
/// </summary>
static class WindowTests
{
    static MacPlatform? s_platform;
    // Background = false: windows are ordered front (never activated, so focus stays where it is). A window ordered behind other
    // apps' windows is occluded, and wgpu then hands out no surface texture (status Occluded), so nothing would be presented.
    static MacPlatform P => s_platform ??= new MacPlatform(new MacPlatformOptions { Background = Environment.GetEnvironmentVariable("GPX_WGPU_TEST_BACKGROUND") == "1", ActivationPolicy = MacActivationPolicy.Accessory, InstallDefaultMenus = false });

    static Scene SceneFor(MacWindow w, IPlatformAtlas atlas, Rgba bg, Rgba fg)
    {
        var scale = w.ScaleFactor; var size = w.ContentSize;
        var s = new Scene { ScaleFactor = scale, ViewportSize = new IntSize((int)(size.Width * scale), (int)(size.Height * scale)), ClearColor = bg };
        s.Insert(Quad(new Bounds(20, 20, 60, 40).Scale(scale), fg, radius: 6 * scale));
        InsertText(s, atlas, "wgpu", 100 * scale, 50 * scale, 14, scale, Rgba.White);
        return s;
    }

    public static void Register(TestRegistry t) => t.Group("window", t =>
    {
        Renderers.Register(new WgpuRendererFactory());

        const string NeedsMacWindow = "macOS only: requires an NSWindow with a CAMetalLayer";

        t.MacOnly("NSWindow renders through wgpu surface and captures the presented frame", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "gpx wgpu test", Bounds = new Bounds(80, 80, 200, 120), Renderer = RendererPreference.Wgpu });
            try
            {
                Assert.Equal("wgpu", w.RendererName);
                var info = w.RendererInfo;
                Console.WriteLine($"    window renderer: {info}");
                Assert.Equal("Metal", info.Backend);
                Assert.False(info.IsSoftware);
                var r = (WgpuRenderer)w.ExternalRenderer!;
                Assert.False(r.IsOffscreen);
                Assert.True(ReferenceEquals(w.SpriteAtlas, r.Atlas), "window atlas is the wgpu atlas");
                int frames = 0;
                w.OnRequestFrame = _ => { frames++; w.Draw(SceneFor(w, w.SpriteAtlas, new Rgba(0, 0, 0.5f, 1), new Rgba(1, 0.5f, 0, 1))); };
                w.RequestFrame();
                for (int i = 0; i < 50 && frames == 0; i++) P.PumpEvents(0.02);
                Assert.True(frames >= 1, "display link delivered a frame");
                // The window server reports occlusion asynchronously; give it up to 1.5 s to become visible.
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && wait.ElapsedMilliseconds < 1500) { w.RequestFrame(); P.PumpEvents(0.05); }
                Console.WriteLine($"    presented {r.PresentedFrames}, skipped {r.SkippedFrames} ({r.LastSkipReason ?? "-"}), visible {w.IsVisible}, after {wait.ElapsedMilliseconds} ms");
                Assert.True(r.PresentedFrames >= 1, $"Draw presented to the surface (skipped {r.SkippedFrames}: {r.LastSkipReason}; an occluded window — covered, other Space, locked screen — gets no surface texture from wgpu)");
                var img = w.CaptureFrame() ?? throw new AssertionException("capture failed");
                float sc = w.ScaleFactor;
                Console.WriteLine($"    scale {sc}, capture {img.Width}x{img.Height} from {r.LastCaptureSource}, swapchain COPY_SRC: {r.CapturesSwapchainTexture}, target {r.TargetFormat}");
                Assert.Equal("swapchain", r.LastCaptureSource, "capture read the presented surface texture");
                Assert.Equal((int)(200 * sc), img.Width);
                Dump(img, "window-capture", "wgpu");
                Color(img, (int)(50 * sc), (int)(40 * sc), 255, 128, 0, tol: 2, what: "quad in window");
                Color(img, (int)(5 * sc), (int)(5 * sc), 0, 0, 128, tol: 2, what: "clear color");
                int white = 0;
                for (int y = (int)(30 * sc); y < (int)(55 * sc); y++) for (int x = (int)(100 * sc); x < (int)(150 * sc); x++) if (Px(img, x, y).R > 200) white++;
                Assert.True(white > 20, $"glyph pixels expected in the window, got {white}");
                int before = frames;
                P.PumpEvents(0.2);
                Assert.Equal(before, frames, "idle window renders no frames");
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { w.Close(); w.Dispose(); }
        });

        if (IsMac && Environment.GetEnvironmentVariable("GPX_WGPU_TEST_BACKGROUND") == "1")
            t.Skip("a skipped first frame is presented later without another frame request (deferred present)", "GPX_WGPU_TEST_BACKGROUND=1: windows are ordered behind other apps (orderBack); a fully covered window gets no drawable from wgpu until uncovered");
        else t.MacOnly("a skipped first frame is presented later without another frame request (deferred present)", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu deferred", Bounds = new Bounds(120, 120, 160, 100), Renderer = RendererPreference.Wgpu });
            try
            {
                var r = (WgpuRenderer)w.ExternalRenderer!;
                // Draw exactly once, right after opening (the window server has not reported it visible yet), then only pump events.
                w.Draw(SceneFor(w, w.SpriteAtlas, new Rgba(0.1f, 0.6f, 0.3f, 1), Rgba.White));
                bool skipped = r.HasPendingPresent;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && sw.ElapsedMilliseconds < 3000) P.PumpEvents(0.02);
                Console.WriteLine($"    first draw skipped: {skipped} ({r.LastSkipReason ?? "-"}); presented {r.PresentedFrames} (deferred {r.DeferredPresents}) after {sw.ElapsedMilliseconds} ms");
                Assert.True(r.PresentedFrames >= 1, $"frame presented without a second Draw (skipped {r.SkippedFrames}: {r.LastSkipReason})");
                Assert.False(r.HasPendingPresent);
                if (skipped) Assert.True(r.DeferredPresents >= 1, "the deferred present delivered the skipped frame");
            }
            finally { w.Close(); w.Dispose(); }
        });

        t.MacOnly("window SurfaceHost is the wgpu renderer and draws an uploaded surface (DX13)", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu surface", Bounds = new Bounds(90, 90, 160, 100), Renderer = RendererPreference.Wgpu });
            try
            {
                var host = w.SurfaceHost;
                Assert.True(host is WgpuRenderer, $"SurfaceHost is {host?.GetType().Name ?? "null"}");
                var id = new SurfaceId(4242);
                var px = new byte[8 * 8 * 4];
                for (int i = 0; i < 64; i++) { px[i * 4] = 0; px[i * 4 + 1] = 160; px[i * 4 + 2] = 80; px[i * 4 + 3] = 255; }
                host!.UploadSurface(id, 1, new IntSize(8, 8), px);
                float sc = w.ScaleFactor;
                w.OnRequestFrame = _ =>
                {
                    var s = SceneFor(w, w.SpriteAtlas, Rgba.White, Rgba.Black);
                    s.Insert(new SurfaceSprite { Bounds = new Bounds(90, 20, 60, 60).Scale(sc), ContentMask = Everything, CornerRadii = Corners.All(8 * sc), SurfaceId = id, Opacity = 1, Generation = 1 });
                    w.Draw(s);
                };
                w.RequestFrame();
                for (int i = 0; i < 50; i++) P.PumpEvents(0.02);
                var img = w.CaptureFrame() ?? throw new AssertionException("capture failed");
                Dump(img, "window-surface", "wgpu");
                Color(img, (int)(120 * sc), (int)(50 * sc), 0, 160, 80, what: "surface in the window");
                Color(img, (int)(90 * sc) + 1, (int)(20 * sc) + 1, 255, 255, 255, what: "rounded corner in the window");
                host.DestroySurface(id);
                Assert.Equal(0, ((WgpuRenderer)host).SurfaceCount);
            }
            finally { w.Close(); w.Dispose(); }
        });

        t.MacOnly("presented window frames carry GPU timing (gpu_ms, present call after submit, display interval)", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu timing", Bounds = new Bounds(140, 140, 180, 110), Renderer = RendererPreference.Wgpu });
            try
            {
                var r = (WgpuRenderer)w.ExternalRenderer!;
                w.OnRequestFrame = _ => w.Draw(SceneFor(w, w.SpriteAtlas, new Rgba(0.2f, 0.2f, 0.25f, 1), Red));
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && wait.ElapsedMilliseconds < 1500) { w.RequestFrame(); P.PumpEvents(0.03); }
                Assert.True(r.PresentedFrames >= 1, $"window presented (skipped {r.SkippedFrames}: {r.LastSkipReason})");
                Assert.True(r.WaitForFrameTimings(TimeSpan.FromSeconds(5)));
                var list = new List<WgpuFrameTiming>();
                r.DrainFrameTimings(list);
                list.Clear();
                long before = r.PresentedFrames;
                for (int i = 0; i < 12; i++) { w.RequestFrame(); P.PumpEvents(0.02); }
                Assert.True(r.WaitForFrameTimings(TimeSpan.FromSeconds(5)), "timings resolved");
                r.DrainFrameTimings(list);
                var presented = list.Where(f => f.Presented).ToList();
                Console.WriteLine($"    {r.PresentedFrames - before} presents, {presented.Count} timed; gpu_ms {string.Join(", ", presented.Take(6).Select(f => f.GpuMs?.ToString("F3") ?? "null"))}; interval {r.DisplayIntervalNs} ns");
                Assert.True(presented.Count >= 3, $"at least 3 presented frames timed, got {presented.Count}");
                Assert.Equal((int)(r.PresentedFrames - before), presented.Count, "one timing per present");
                foreach (var f in presented)
                {
                    Assert.True(f.GpuMs is > 0 and < 1000, $"gpu_ms {f.GpuMs?.ToString() ?? "null"} ({f.GpuMsUnavailableReason})");
                    Assert.True(f.PresentCallUptimeNs >= f.SubmitUptimeNs, "present call after submit");
                }
                for (int i = 1; i < presented.Count; i++) Assert.True(presented[i].Frame > presented[i - 1].Frame && presented[i].SubmitUptimeNs >= presented[i - 1].SubmitUptimeNs, "monotonic");
                Assert.True(r.DisplayIntervalNs is >= 2_000_000 and <= 50_000_000, $"display interval {r.DisplayIntervalNs} ns from NSScreen.maximumFramesPerSecond");
            }
            finally { w.Close(); w.Dispose(); }
        });

        t.MacOnly("resize cycles present synchronously at the new size: readback of every presented frame matches it", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu live resize", Bounds = new Bounds(160, 160, 200, 120), Renderer = RendererPreference.Wgpu });
            try
            {
                var r = (WgpuRenderer)w.ExternalRenderer!;
                var edge = new Rgba(1, 0, 1, 1);
                // Frame content depends on the size: a 3 px magenta frame along every window edge plus a centered quad.
                w.OnRequestFrame = _ =>
                {
                    float sc = w.ScaleFactor; var cs = w.ContentSize;
                    int dw = (int)(cs.Width * sc), dh = (int)(cs.Height * sc);
                    var s = new Scene { ScaleFactor = sc, ViewportSize = new IntSize(dw, dh), ClearColor = Rgba.White };
                    s.Insert(Quad(new Bounds(0, 0, dw, dh), Rgba.White, border: 3 * sc, borderColor: edge));
                    s.Insert(Quad(new Bounds(dw / 2f - 10 * sc, dh / 2f - 10 * sc, 20 * sc, 20 * sc), Blue));
                    w.Draw(s);
                };
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && wait.ElapsedMilliseconds < 1500) { w.RequestFrame(); P.PumpEvents(0.03); }
                Assert.True(r.PresentedFrames >= 1, $"window presented (skipped {r.SkippedFrames}: {r.LastSkipReason})");
                r.ReadBackPresentedFrames = true;
                var sizes = new (int W, int H)[] { (260, 150), (300, 200), (220, 130), (340, 230), (180, 110), (320, 160), (240, 240), (200, 120) };
                long syncBefore = r.SyncResizePresents;
                var waits = new List<double>();
                foreach (var (cw, ch) in sizes)
                {
                    long presentedBefore = r.PresentedFrames;
                    w.Resize(new Size(cw, ch));                // native resize callback → Resize + synchronous Draw (A's live-resize path)
                    Assert.Equal(presentedBefore + 1, r.PresentedFrames, $"{cw}x{ch}: exactly one frame presented inside the resize call");
                    var img = r.LastPresentedImage ?? throw new AssertionException("no presented-frame readback");
                    float sc = w.ScaleFactor;
                    int dw = (int)(cw * sc), dh = (int)(ch * sc);
                    Assert.Equal(dw, img.Width, $"{cw}x{ch}: presented width");
                    Assert.Equal(dh, img.Height, $"{cw}x{ch}: presented height");
                    Color(img, dw - 1, dh / 2, 255, 0, 255, what: $"{cw}x{ch}: right edge");
                    Color(img, dw / 2, dh - 1, 255, 0, 255, what: $"{cw}x{ch}: bottom edge");
                    Color(img, 0, dh / 2, 255, 0, 255, what: $"{cw}x{ch}: left edge");
                    Color(img, dw / 2, dh / 2, 0, 0, 255, what: $"{cw}x{ch}: centered quad");
                    Color(img, (int)(10 * sc), (int)(10 * sc), 255, 255, 255, what: $"{cw}x{ch}: interior");
                    waits.Add(r.LastSyncPresentWaitMs);
                }
                Assert.Equal(syncBefore + sizes.Length, r.SyncResizePresents, "every size change was presented synchronously");
                Console.WriteLine($"    {sizes.Length} resize steps, sync present wait ms: {string.Join(", ", waits.Select(x => x.ToString("F2")))}");
                r.ReadBackPresentedFrames = false;
                // Same cycle without the readback hook: the synchronous wait itself (GPU done before Draw returns to the resize handler).
                var plainWaits = new List<double>();
                foreach (var (cw, ch) in sizes)
                {
                    long sync0 = r.SyncResizePresents, pres0 = r.PresentedFrames;
                    w.Resize(new Size(cw + 10, ch + 6));
                    Assert.Equal(pres0 + 1, r.PresentedFrames, "presented inside the resize call");
                    Assert.Equal(sync0 + 1, r.SyncResizePresents, "presented synchronously");
                    plainWaits.Add(r.LastSyncPresentWaitMs);
                }
                Console.WriteLine($"    without readback, sync present wait ms: {string.Join(", ", plainWaits.Select(x => x.ToString("F2")))}");
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { w.Close(); w.Dispose(); }
        });

        t.MacOnly("window resize reconfigures the surface", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu resize", Bounds = new Bounds(100, 100, 160, 100), Renderer = RendererPreference.Wgpu });
            try
            {
                w.OnRequestFrame = _ => w.Draw(SceneFor(w, w.SpriteAtlas, Rgba.White, Rgba.Black));
                w.Resize(new Size(240, 150));
                var img = w.CaptureFrame() ?? throw new AssertionException("capture failed");
                Assert.Equal((int)(240 * w.ScaleFactor), img.Width);
                Assert.Equal((int)(150 * w.ScaleFactor), img.Height);
                Color(img, (int)(30 * w.ScaleFactor), (int)(30 * w.ScaleFactor), 0, 0, 0, what: "quad after resize");
                Color(img, (int)(230 * w.ScaleFactor), (int)(140 * w.ScaleFactor), 255, 255, 255, what: "new area cleared");
            }
            finally { w.Dispose(); }
        });

        t.MacOnly("gate: a closed precondition skips frames and resizes without configuring; reopening reconfigures once and presents at the new size", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu gate", Bounds = new Bounds(180, 180, 200, 120), Renderer = RendererPreference.Wgpu });
            var r = (WgpuRenderer)w.ExternalRenderer!;
            try
            {
                w.OnRequestFrame = _ => w.Draw(SceneFor(w, w.SpriteAtlas, new Rgba(0.1f, 0.2f, 0.6f, 1), Red));
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && wait.ElapsedMilliseconds < 1500) { w.RequestFrame(); P.PumpEvents(0.03); }
                Assert.True(r.PresentedFrames >= 1, $"window presented (skipped {r.SkippedFrames}: {r.LastSkipReason})");
                long configures = r.ConfigureCount, presented = r.PresentedFrames, blocked0 = r.BlockedFrames;
                string? block = "test: desktop unavailable";
                var reasons = new List<string>();
                IPresentGatedRenderer gated = r;
                gated.PresentPrecondition = () => block;
                gated.FallbackRequested += reasons.Add;
                // No timed fallback here: on FallbackRequested the macOS window swaps this renderer for built-in Metal (next test),
                // and this test checks that the same wgpu renderer recovers.
                r.FallbackAfter = null;
                for (int i = 0; i < 6; i++) { w.RequestFrame(); P.PumpEvents(0.03); }
                w.Resize(new Size(260, 160));     // native resize callback: Resize + synchronous Draw, both while blocked
                for (int i = 0; i < 6; i++) { w.RequestFrame(); P.PumpEvents(0.03); }
                Assert.Equal(configures, r.ConfigureCount, "no wgpuSurfaceConfigure while blocked (resize included)");
                Assert.Equal(presented, r.PresentedFrames, "nothing presented while blocked");
                Assert.True(r.BlockedFrames > blocked0, "frames were skipped as blocked");
                Assert.Equal("test: desktop unavailable", gated.PresentBlockedReason);
                Assert.Equal(0, reasons.Count, "no fallback requested while FallbackAfter is off");
                r.ReadBackPresentedFrames = true;
                block = null;
                wait.Restart();
                while (r.PresentedFrames == presented && wait.ElapsedMilliseconds < 2000) { w.RequestFrame(); P.PumpEvents(0.03); }
                Console.WriteLine($"    blocked frames {r.BlockedFrames - blocked0}, recovered after {wait.ElapsedMilliseconds} ms, configures {configures} -> {r.ConfigureCount}, deferred presents {r.DeferredPresents}");
                Assert.True(r.PresentedFrames > presented, "presents again once the precondition clears");
                Assert.Equal(configures + 1, r.ConfigureCount, "exactly one reconfigure on recovery");
                Assert.Null(gated.PresentBlockedReason);
                Assert.True(r.Recoveries >= 1);
                var img = r.LastPresentedImage ?? throw new AssertionException("no presented-frame readback");
                float sc = w.ScaleFactor;
                Assert.Equal((int)(260 * sc), img.Width, "presented at the size set while blocked");
                Assert.Equal((int)(160 * sc), img.Height);
                Color(img, (int)(50 * sc), (int)(40 * sc), 255, 0, 0, what: "quad after recovery");
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { r.PresentPrecondition = null; r.ReadBackPresentedFrames = false; w.Close(); w.Dispose(); }
        });

        t.MacOnly("gate: a block that lasts FallbackAfter requests fallback once; the window swaps to built-in Metal and keeps drawing", NeedsMacWindow, () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu gate fallback", Bounds = new Bounds(200, 200, 200, 120), Renderer = RendererPreference.Wgpu });
            var r = (WgpuRenderer)w.ExternalRenderer!;
            try
            {
                int frames = 0;
                w.OnRequestFrame = _ => { frames++; w.Draw(SceneFor(w, w.SpriteAtlas, new Rgba(0.1f, 0.2f, 0.6f, 1), Red)); };
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && wait.ElapsedMilliseconds < 1500) { w.RequestFrame(); P.PumpEvents(0.03); }
                Assert.True(r.PresentedFrames >= 1, $"window presented (skipped {r.SkippedFrames}: {r.LastSkipReason})");
                var reasons = new List<string>();
                IPresentGatedRenderer gated = r;
                gated.PresentPrecondition = () => "test: desktop unavailable";
                gated.FallbackRequested += reasons.Add;
                r.FallbackAfter = TimeSpan.FromMilliseconds(150);
                wait.Restart();
                while (w.ExternalRenderer is not null && wait.ElapsedMilliseconds < 2000) { w.RequestFrame(); P.PumpEvents(0.03); }
                Console.WriteLine($"    fallback after {wait.ElapsedMilliseconds} ms: renderer {w.RendererName}, blocked frames {r.BlockedFrames}, fallback requests {r.FallbackRequests}");
                Assert.Equal(1, reasons.Count, "fallback requested once after FallbackAfter");
                Assert.Equal(1, r.FallbackRequests);
                Assert.Null(w.ExternalRenderer, "the window dropped the wgpu renderer");
                Assert.True(r.IsDisposed, "the replaced wgpu renderer was disposed");
                Assert.Equal("metal", w.RendererName);
                Assert.Equal("test: desktop unavailable", w.FallbackReason);
                int before = frames;
                wait.Restart();
                while (frames == before && wait.ElapsedMilliseconds < 1500) { w.RequestFrame(); P.PumpEvents(0.03); }
                Assert.True(frames > before, "the window keeps requesting frames after the swap");
                var img = w.CaptureFrame() ?? throw new AssertionException("capture failed after the swap");
                float sc = w.ScaleFactor;
                Color(img, (int)(50 * sc), (int)(40 * sc), 255, 0, 0, what: "quad drawn by built-in Metal");
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { w.Close(); w.Dispose(); }
        });

        t.MacOnly("occlusion: a window covered by another of ours and uncovered again presents without reconfigure, block or wgpu error", NeedsMacWindow, () =>
        {
            var a = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu occluded", Bounds = new Bounds(220, 220, 200, 120), Renderer = RendererPreference.Wgpu });
            try
            {
                var r = (WgpuRenderer)a.ExternalRenderer!;
                a.OnRequestFrame = _ => a.Draw(SceneFor(a, a.SpriteAtlas, new Rgba(0.3f, 0.1f, 0.1f, 1), Green));
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (r.PresentedFrames == 0 && wait.ElapsedMilliseconds < 1500) { a.RequestFrame(); P.PumpEvents(0.03); }
                Assert.True(r.PresentedFrames >= 1, $"window presented (skipped {r.SkippedFrames}: {r.LastSkipReason})");
                long configures = r.ConfigureCount, skipped0 = r.SkippedFrames;
                bool occluded = false;
                var b = (MacWindow)P.OpenWindow(new WindowOptions { Title = "wgpu cover", Bounds = new Bounds(190, 180, 270, 200), Renderer = RendererPreference.Wgpu });
                try
                {
                    b.OnRequestFrame = _ => b.Draw(SceneFor(b, b.SpriteAtlas, Rgba.White, Blue));
                    wait.Restart();
                    while (!occluded && wait.ElapsedMilliseconds < 2000)
                    {
                        b.RequestFrame(); a.RequestFrame(); P.PumpEvents(0.03);
                        occluded = r.SkippedFrames > skipped0 && r.LastSkipReason == "Occluded";
                    }
                }
                finally { b.Close(); b.Dispose(); }
                long presentedCovered = r.PresentedFrames;
                wait.Restart();
                while (r.PresentedFrames == presentedCovered && wait.ElapsedMilliseconds < 2000) { a.RequestFrame(); P.PumpEvents(0.03); }
                Console.WriteLine($"    occlusion observed: {occluded} (skipped {r.SkippedFrames - skipped0}, last {r.LastSkipReason ?? "-"}); presented again after {wait.ElapsedMilliseconds} ms; deferred {r.DeferredPresents}");
                Assert.True(r.PresentedFrames > presentedCovered, "presents again after the cover closed");
                Assert.Equal(configures, r.ConfigureCount, "occlusion needs no reconfigure");
                Assert.Null(r.PresentBlockedReason, "occlusion is a skip, not a block");
                Assert.Equal(0, WgpuContext.DrainErrors().Length);
            }
            finally { a.Close(); a.Dispose(); }
        });

        t.MacOnly("closing windows releases the wgpu surfaces (10 open/close cycles)", NeedsMacWindow, () =>
        {
            int refsBefore = WgpuContext.References;
            for (int i = 0; i < 10; i++)
            {
                var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "cycle", Bounds = new Bounds(60 + i * 4, 60, 120, 80), Renderer = RendererPreference.Wgpu });
                w.Draw(SceneFor(w, w.SpriteAtlas, Rgba.White, Red));
                Assert.Equal(refsBefore + 1, WgpuContext.References);
                w.Close(); w.Dispose();
                P.PumpEvents(0.01);
            }
            Assert.Equal(refsBefore, WgpuContext.References);
            var r = WgpuContext.Current?.Report();
            if (r is { } rep) Console.WriteLine($"    surfaces allocated after cycles: {rep.Surfaces.NumAllocated}");
        });
    });
}
