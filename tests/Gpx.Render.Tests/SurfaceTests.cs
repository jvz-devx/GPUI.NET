using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>DX13 app surfaces on the built-in lanes: ISurfaceHost uploads drawn by SurfaceSprites (Metal pipeline and CoreGraphics
/// replay), clipping, rounded corners, z-order, opacity, generations, unknown ids, resize, create/destroy cycles, and the window path.</summary>
static class SurfaceTests
{
    // 2x2 straight RGBA: TL red, TR blue, BL green, BR white.
    static readonly byte[] Quadrants = [255, 0, 0, 255, 0, 0, 255, 255, 0, 255, 0, 255, 255, 255, 255, 255];
    static byte[] Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = r; px[i * 4 + 1] = g; px[i * 4 + 2] = b; px[i * 4 + 3] = a; }
        return px;
    }
    static SurfaceSprite Sprite(ulong id, Bounds b, float radius = 0, float opacity = 1, Bounds? mask = null, ulong gen = 1) => new()
    {
        Bounds = b, ContentMask = mask ?? H.Everything, CornerRadii = Corners.All(radius), Opacity = opacity, SurfaceId = new SurfaceId(id), Generation = gen,
    };

    // Surface 0..40 at (10,10) radius 10; content mask cuts x >= 45; a black quad painted after it covers (40..60, 40..60).
    static Scene Composite(ulong id)
    {
        var s = H.NewScene(64, 64, new Rgba(1, 1, 1, 0));
        s.Insert(Sprite(id, new Bounds(10, 10, 40, 40), radius: 10, mask: new Bounds(0, 0, 45, 64)));
        s.Insert(H.Quad(new Bounds(40, 40, 20, 20), new Rgba(0, 0, 0, 1)));
        return s;
    }

    // Quadrant probes sit near (not exactly on) the stretched texel centres, so linear filtering blends a few percent: tol 20.
    static void CheckComposite(RgbaImage img, string lane)
    {
        H.Color(img, 20, 20, 255, 0, 0, tol: 20, what: lane + " TL quadrant red");
        H.Color(img, 40, 20, 0, 0, 255, tol: 20, what: lane + " TR quadrant blue");
        H.Color(img, 20, 40, 0, 255, 0, tol: 20, what: lane + " BL quadrant green");
        Assert.True(H.Px(img, 11, 11).A < 40, $"{lane}: rounded corner clipped (alpha {H.Px(img, 11, 11).A})");
        Assert.True(H.Px(img, 47, 20).A == 0, $"{lane}: content mask clips x >= 45");
        H.Color(img, 42, 42, 0, 0, 0, tol: 2, what: lane + " quad painted later is on top");
        Assert.True(H.Px(img, 5, 5).A == 0, lane + ": outside stays clear");
    }

    public static void Register(TestRegistry t) => t.Group("surface", t =>
    {
        t.Test("cpu pixels drawn stretched, clipped, rounded, in paint order (metal)", () =>
        {
            var r = H.Renderer; r.Surfaces.UploadSurface(new SurfaceId(101), 1, new IntSize(2, 2), Quadrants);
            var before = MacTestDiagnostics.Counters();
            var img = H.Metal(Composite(101), "surface-composite");
            CheckComposite(img, "metal");
            Assert.Equal(before.SurfaceSpritesDrawn + 1, MacTestDiagnostics.Counters().SurfaceSpritesDrawn, "one surface draw");
        });

        t.Test("coregraphics lane draws the same surface", () =>
        {
            H.Renderer.Surfaces.UploadSurface(new SurfaceId(102), 1, new IntSize(2, 2), Quadrants);
            var cg = H.Cg(Composite(102), "surface-composite");
            CheckComposite(cg, "coregraphics");
            var (mean, _) = H.Diff(H.Metal(Composite(102)), cg, 24);
            Assert.True(mean < 6, $"metal vs cg mean diff {mean:F2}");
        });

        t.Test("newest generation wins, stale uploads ignored, opacity multiplies", () =>
        {
            var host = H.Renderer.Surfaces; var id = new SurfaceId(103);
            host.UploadSurface(id, 1, new IntSize(4, 4), Solid(4, 4, 255, 0, 0));
            host.UploadSurface(id, 2, new IntSize(4, 4), Solid(4, 4, 0, 255, 0));
            host.UploadSurface(id, 1, new IntSize(4, 4), Solid(4, 4, 0, 0, 255));   // stale: ignored
            var s = H.NewScene(32, 32, new Rgba(0, 0, 0, 0));
            s.Insert(Sprite(103, new Bounds(0, 0, 16, 32)));
            s.Insert(Sprite(103, new Bounds(16, 0, 16, 32), opacity: 0.5f));
            var img = H.Metal(s, "surface-generation");
            H.Color(img, 8, 16, 0, 255, 0, tol: 2, what: "generation 2");
            var half = H.Px(img, 24, 16);
            Assert.True(Math.Abs(half.A - 128) <= 3 && half.G > 245, $"opacity 0.5 → {half}");
        });

        t.Test("unknown surface id draws nothing and is counted", () =>
        {
            var before = MacTestDiagnostics.Counters();
            var s = H.NewScene(16, 16, new Rgba(0, 0, 0, 0));
            s.Insert(Sprite(999_999, new Bounds(0, 0, 16, 16)));
            var img = H.Metal(s); var cg = H.Cg(s);
            Assert.True(H.Px(img, 8, 8).A == 0 && H.Px(cg, 8, 8).A == 0, "nothing drawn");
            Assert.Equal(before.SurfaceSpritesSkipped + 2, MacTestDiagnostics.Counters().SurfaceSpritesSkipped, "skips counted (metal + cg)");
        });

        t.Test("resize and 200 create/destroy cycles release every texture", () =>
        {
            var host = new MetalSurfaceHost(MetalContext.Shared);
            var start = MacTestDiagnostics.Counters().SurfacesLive;
            for (int i = 0; i < 200; i++)
            {
                var id = new SurfaceId((ulong)(5000 + i % 7));
                host.UploadSurface(id, (ulong)i + 1, new IntSize(2 + i % 5, 3), Solid(2 + i % 5, 3, 10, 20, 30));
                if (i % 3 == 2) host.DestroySurface(id);
            }
            Assert.True(host.Count > 0 && MacTestDiagnostics.Counters().SurfacesLive == start + host.Count, "live count tracks the host");
            Assert.Throws<ArgumentException>(() => host.UploadSurface(new SurfaceId(1), 1, new IntSize(4, 4), new byte[8]));
            host.Dispose();
            Assert.Equal(start, MacTestDiagnostics.Counters().SurfacesLive, "all released on dispose");
            Assert.Throws<ObjectDisposedException>(() => host.UploadSurface(new SurfaceId(1), 1, new IntSize(1, 1), new byte[4]));
        });

        t.Test("IRenderer offscreen adapter is an ISurfaceHost", () =>
        {
            using var r = new NativeRendererFactory().CreateOffscreen(new IntSize(64, 64), 1);
            var host = r as ISurfaceHost ?? throw new AssertionException("NativeOffscreenRenderer must implement ISurfaceHost");
            host.UploadSurface(new SurfaceId(104), 1, new IntSize(2, 2), Quadrants);
            r.Draw(Composite(104));
            CheckComposite(r.Capture()!, "IRenderer(metal)");
        });

        // ---- DX13 phase 2 (A2): GPU producers render into a renderer-owned MTLTexture on the renderer's queue, then Present.
        t.Test("GPU target: producer clears on the renderer queue, Present shows it; generations shared with uploads", () =>
        {
            var host = H.Renderer.Surfaces; var id = new SurfaceId(201);
            var before = MacTestDiagnostics.Counters();
            using var target = (host as INativeSurfaceHost).CreateNativeTarget(id, new IntSize(4, 4)) as MetalSurfaceTarget
                ?? throw new AssertionException("metal host must create a MetalSurfaceTarget");
            Assert.True(target.IsValid && target.Backend == "metal" && target.Size == new IntSize(4, 4), "target state");
            Assert.True(target.Device != 0 && target.Queue != 0 && target.Texture != 0 && target.PixelFormat == 70 && target.Premultiplied, "handles");
            var s = H.NewScene(32, 32, new Rgba(0, 0, 0, 0));
            s.Insert(Sprite(201, new Bounds(0, 0, 32, 32), gen: 10));
            Assert.True(H.Px(H.Metal(s), 16, 16).A == 0, "nothing before the first present");

            Assert.True(target.DebugClear(new Rgba(1, 0, 0, 1)), "producer committed");   // no wait: queue order must carry it
            Assert.True(target.Present(1), "present 1");
            H.Color(H.Metal(s, "surface-gpu-red"), 16, 16, 255, 0, 0, tol: 1, what: "GPU frame 1 (red) sampled");
            Assert.True(!target.Present(1), "same generation refused");
            host.UploadSurface(id, 1, new IntSize(1, 1), [0, 0, 255, 255]);   // stale CPU upload: ignored
            H.Color(H.Metal(s), 16, 16, 255, 0, 0, tol: 1, what: "stale upload ignored");
            host.UploadSurface(id, 2, new IntSize(1, 1), [0, 255, 0, 255]);
            H.Color(H.Metal(s), 16, 16, 0, 255, 0, tol: 1, what: "newer CPU upload wins");
            Assert.True(!target.Present(2), "present not newer than the upload: refused");
            target.DebugClear(new Rgba(0, 0, 0.5f, 0.5f));   // premultiplied half-transparent blue
            Assert.True(target.Present(3), "present 3");
            var px = H.Px(H.Metal(s, "surface-gpu-premul"), 16, 16);
            Assert.True(Math.Abs(px.A - 128) <= 2 && px.B >= 250 && px.R <= 2 && px.G <= 2, "premultiplied content composited once: " + px);
            var after = MacTestDiagnostics.Counters();
            Assert.Equal(before.NativeTargetsCreated + 1, after.NativeTargetsCreated);
            Assert.Equal(before.NativePresents + 2, after.NativePresents, "two successful presents counted");
            Assert.True(H.Px(H.Cg(s), 16, 16).A == 0, "CoreGraphics replay does not read GPU targets back (skipped, counted)");
        });

        t.Test("GPU target: stretched, clipped and rounded like CPU surfaces (metal)", () =>
        {
            using var target = H.Renderer.Surfaces.CreateMetalTarget(new SurfaceId(202), new IntSize(8, 8))!;
            target.DebugClear(new Rgba(0, 1, 0, 1)); target.Present(1);
            var s = H.NewScene(64, 64, new Rgba(1, 1, 1, 0));
            s.Insert(Sprite(202, new Bounds(10, 10, 40, 40), radius: 10, mask: new Bounds(0, 0, 45, 64)));
            s.Insert(H.Quad(new Bounds(40, 40, 20, 20), new Rgba(0, 0, 0, 1)));
            var img = H.Metal(s, "surface-gpu-composite");
            H.Color(img, 25, 25, 0, 255, 0, tol: 1, what: "8x8 target stretched to 40x40");
            Assert.True(H.Px(img, 11, 11).A < 40, "rounded corner clipped");
            Assert.True(H.Px(img, 47, 20).A == 0, "content mask clips x >= 45");
            H.Color(img, 42, 42, 0, 0, 0, tol: 2, what: "quad painted later is on top");
        });

        t.Test("GPU target lifetime: replacement, DestroySurface, Dispose and host disposal invalidate; no dangling handles", () =>
        {
            var start = MacTestDiagnostics.Counters().SurfacesLive;
            var host = new MetalSurfaceHost(MetalContext.Shared);
            var id = new SurfaceId(203);
            var a = host.CreateMetalTarget(id, new IntSize(2, 2))!;
            var b = host.CreateMetalTarget(id, new IntSize(2, 2))!;
            Assert.True(!a.IsValid && !a.Present(1), "replaced target is invalid");
            Assert.True(b.IsValid && b.Present(1), "newest target presents");
            host.DestroySurface(id);
            Assert.True(!b.IsValid && !b.Present(2), "DestroySurface invalidates");
            Assert.True(b.DebugClear(new Rgba(1, 1, 1, 1), waitUntilCompleted: true), "handles stay usable (retained) until Dispose");
            a.Dispose(); b.Dispose();
            Assert.True(!b.DebugClear(new Rgba(1, 1, 1, 1)) && !b.Present(3), "after Dispose: inert, no exception");
            var c = host.CreateMetalTarget(new SurfaceId(204), new IntSize(3, 3))!;
            Assert.True(c.Present(5), "present on a fresh id");
            Assert.True(host.CreateMetalTarget(new SurfaceId(205), new IntSize(0, 3)) is null, "size 0 → null");
            host.Dispose();
            Assert.True(!c.IsValid && !c.Present(6), "host disposal invalidates");
            Assert.True(host.CreateNativeTarget(new SurfaceId(206), new IntSize(2, 2)) is null, "disposed host → null");
            c.Dispose();
            Assert.Equal(start, MacTestDiagnostics.Counters().SurfacesLive, "entries released");
            using var cgHost = new MetalSurfaceHost(null);
            Assert.True(!cgHost.SupportsNativeTargets && cgHost.CreateNativeTarget(new SurfaceId(207), new IntSize(2, 2)) is null,
                "CoreGraphics lane: no native targets (core reports the reason)");
            using var cgR = new NativeRendererFactory(coreGraphics: true).CreateOffscreen(new IntSize(8, 8), 1);
            Assert.True(((INativeSurfaceHost)cgR).CreateNativeTarget(new SurfaceId(208), new IntSize(2, 2)) is null, "CG offscreen adapter: null");
        });

        t.Test("GPU target: producer thread presents while the main thread renders", () =>
        {
            var id = new SurfaceId(209);
            using var target = H.Renderer.Surfaces.CreateMetalTarget(id, new IntSize(16, 16))!;
            var s = H.NewScene(16, 16, new Rgba(0, 0, 0, 0));
            s.Insert(Sprite(209, new Bounds(0, 0, 16, 16), gen: ulong.MaxValue));
            int presented = 0, refused = 0; Exception? err = null;
            var producer = new Thread(() =>
            {
                try
                {
                    for (ulong g = 1; g <= 60; g++)
                    {
                        float v = g % 2 == 0 ? 1 : 0;
                        target.DebugClear(new Rgba(v, 1 - v, 0, 1));
                        if (target.Present(g)) presented++; else refused++;
                    }
                    target.DebugClear(new Rgba(0, 0, 1, 1));
                    if (target.Present(61)) presented++;
                }
                catch (Exception e) { err = e; }
            }) { IsBackground = true };
            producer.Start();
            int renders = 0;
            while (producer.IsAlive) { var img = H.Metal(s); var p = H.Px(img, 8, 8); if (p.A != 0) Assert.True(p.A == 255, "frames are opaque: " + p); renders++; }
            producer.Join();
            Assert.True(err is null, "producer threw: " + err);
            Assert.True(presented == 61 && refused == 0, $"all presents accepted ({presented}, refused {refused})");
            H.Color(H.Metal(s), 8, 8, 0, 0, 255, tol: 1, what: "last present (blue) shown");
            Assert.True(renders > 0, "main thread rendered during production");
        });

        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("window", "GPX_SKIP_WINDOW=1"); return; }

        t.Test("window: SurfaceHost uploads appear in the presented frame", () =>
        {
            var P = WindowTests.P;
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "surface", Bounds = new Bounds(320, 160, 80, 60) });
            try
            {
                var host = ((IPlatformWindow)w).SurfaceHost ?? throw new AssertionException("metal window must expose SurfaceHost");
                host.UploadSurface(new SurfaceId(7), 1, new IntSize(2, 2), Quadrants);
                float sc = w.ScaleFactor;
                var s = new Scene { ScaleFactor = sc, ViewportSize = new IntSize((int)(80 * sc), (int)(60 * sc)), ClearColor = new Rgba(1, 1, 1, 1) };
                s.Insert(Sprite(7, new Bounds(10, 10, 40, 40).Scale(sc)));
                w.Draw(s);
                var img = w.CaptureFrame() ?? throw new AssertionException("capture");
                H.Color(img, (int)(20 * sc), (int)(20 * sc), 255, 0, 0, tol: 20, what: "TL red in window");
                H.Color(img, (int)(40 * sc), (int)(40 * sc), 255, 255, 255, tol: 20, what: "BR white in window");
                host.UploadSurface(new SurfaceId(7), 2, new IntSize(1, 1), [0, 0, 255, 255]);
                w.Draw(s);
                H.Color(w.CaptureFrame()!, (int)(20 * sc), (int)(20 * sc), 0, 0, 255, tol: 3, what: "new generation (resized 1x1) shown");
                host.DestroySurface(new SurfaceId(7));
                w.Draw(s);
                H.Color(w.CaptureFrame()!, (int)(20 * sc), (int)(20 * sc), 255, 255, 255, tol: 2, what: "destroyed surface no longer drawn");
            }
            finally { w.Dispose(); }
        });
    });
}
