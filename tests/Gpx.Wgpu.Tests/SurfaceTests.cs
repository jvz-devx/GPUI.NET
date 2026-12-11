using Gpx.Headless;
using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using static Gpx.Renderer.Wgpu.Native.Wgpu;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// DX13 surfaces on wgpu: ISurfaceHost CPU uploads into host-owned textures, SurfaceSprite drawing (stretch, clip, rounded corners,
/// opacity, paint order), parity with A's Metal lane and the headless SoftwareRaster reference, resize, cleanup cycles,
/// dispose/device-loss safety, and GPU producers rendering into a WgpuSurfaceTarget on the renderer's device.
/// </summary>
static unsafe class SurfaceTests
{
    static ulong s_nextId = 10_000;
    static SurfaceId NewId() => new(s_nextId++);

    static byte[] Image(int w, int h, Func<int, int, (byte R, byte G, byte B, byte A)> f)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            var c = f(x, y); int i = (y * w + x) * 4;
            px[i] = c.R; px[i + 1] = c.G; px[i + 2] = c.B; px[i + 3] = c.A;
        }
        return px;
    }

    /// <summary>16x16: left half red, right half blue, bottom-right quadrant green at alpha 128 (straight).</summary>
    static byte[] Quadrants() => Image(16, 16, (x, y) => x >= 8 && y >= 8 ? ((byte)0, (byte)255, (byte)0, (byte)128) : x < 8 ? ((byte)255, (byte)0, (byte)0, (byte)255) : ((byte)0, (byte)0, (byte)255, (byte)255));

    static byte[] Checker(int w, int h, int cell) => Image(w, h, (x, y) => ((x / cell + y / cell) & 1) == 0 ? ((byte)20, (byte)120, (byte)220, (byte)255) : ((byte)250, (byte)200, (byte)40, (byte)255));

    static SurfaceSprite Sprite(SurfaceId id, Bounds b, float radius = 0, Bounds? mask = null, float opacity = 1, ulong generation = 1)
        => new() { Bounds = b, ContentMask = mask ?? Everything, CornerRadii = Corners.All(radius), SurfaceId = id, Opacity = opacity, Generation = generation };

    static WGPUGlobalReport Report(WgpuRenderer r) { r.Context.WaitIdle(); return r.Context.Report(); }
    static (nuint, nuint, nuint, nuint) Key(WGPUGlobalReport r) =>
        (r.Hub.Buffers.NumAllocated, r.Hub.Textures.NumAllocated, r.Hub.TextureViews.NumAllocated, r.Hub.BindGroups.NumAllocated);

    /// <summary>Clears the target's texture to a premultiplied color with a render pass on the renderer's device and queue.</summary>
    static void ClearTarget(WgpuSurfaceTarget t, double r, double g, double b, double a)
    {
        var enc = wgpuDeviceCreateCommandEncoder(t.Device, null);
        var color = new WGPURenderPassColorAttachment
        {
            View = t.TextureView, DepthSlice = Sentinel.DepthSliceUndefined, LoadOp = WGPULoadOp.Clear, StoreOp = WGPUStoreOp.Store,
            ClearValue = new WGPUColor { R = r, G = g, B = b, A = a },
        };
        var rp = new WGPURenderPassDescriptor { Label = WGPUStringView.Null, ColorAttachmentCount = 1, ColorAttachments = &color };
        var pass = wgpuCommandEncoderBeginRenderPass(enc, &rp);
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
        var cmd = wgpuCommandEncoderFinish(enc, null);
        var q = t.Queue;
        wgpuQueueSubmit(q, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(enc);
    }

    public static void Register(TestRegistry t) => t.Group("surface", t =>
    {
        t.Test("render-readback: CPU upload drawn 1:1 into the right pixels (straight alpha blended)", () =>
        {
            var id = NewId();
            WR.UploadSurface(id, 1, new IntSize(16, 16), Quadrants());
            var s = NewScene(32, 32, Rgba.White);
            s.Insert(Sprite(id, new Bounds(8, 8, 16, 16)));
            var img = W(s, "surface-readback");
            Color(img, 10, 10, 255, 0, 0, what: "red quadrant");
            Color(img, 20, 10, 0, 0, 255, what: "blue quadrant");
            Color(img, 10, 20, 255, 0, 0, what: "red bottom-left");
            Color(img, 20, 20, 127, 255, 127, what: "green a=128 over white");
            Color(img, 4, 4, 255, 255, 255, what: "outside the sprite");
            Color(img, 26, 26, 255, 255, 255, what: "outside the sprite");
            WR.DestroySurface(id);
        });

        t.Test("clip, rounded corners, opacity and stretch", () =>
        {
            var red = NewId(); var check = NewId();
            WR.UploadSurface(red, 1, new IntSize(2, 2), Image(2, 2, (_, _) => (255, 0, 0, 255)));
            WR.UploadSurface(check, 1, new IntSize(4, 4), Checker(4, 4, 2));
            var s = NewScene(64, 32, Rgba.White);
            s.Insert(Sprite(red, new Bounds(0, 0, 32, 32), radius: 10, mask: new Bounds(0, 0, 24, 32)));   // stretched 2x2 → 32x32
            s.Insert(Sprite(red, new Bounds(36, 4, 12, 12), opacity: 0.5f));
            s.Insert(Sprite(check, new Bounds(48, 16, 16, 16)));                                         // 4x4 → 16x16 (linear)
            var img = W(s, "surface-clip-radii-opacity");
            Color(img, 12, 16, 255, 0, 0, what: "stretched interior");
            Color(img, 0, 0, 255, 255, 255, what: "rounded top-left corner cut");
            Color(img, 1, 31, 255, 255, 255, what: "rounded bottom-left corner cut");
            Color(img, 26, 16, 255, 255, 255, what: "clipped by content mask");
            Color(img, 42, 10, 255, 128, 128, what: "opacity 0.5 over white");
            Color(img, 49, 17, 20, 120, 220, tol: 3, what: "checker cell (0,0) far from the filter edge");
            Color(img, 62, 17, 250, 200, 40, tol: 3, what: "checker cell (1,0)");
            WR.DestroySurface(red); WR.DestroySurface(check);
        });

        t.Test("paint order: quad, surface, quad", () =>
        {
            var id = NewId();
            WR.UploadSurface(id, 1, new IntSize(1, 1), [0, 0, 255, 255]);
            var s = NewScene(40, 20, Rgba.White);
            s.Insert(Quad(new Bounds(0, 0, 20, 20), Red));
            s.Insert(Sprite(id, new Bounds(10, 0, 20, 20)));
            s.Insert(Quad(new Bounds(25, 0, 15, 20), Green));
            var img = W(s, "surface-order");
            Color(img, 5, 10, 255, 0, 0, what: "quad below");
            Color(img, 15, 10, 0, 0, 255, what: "surface over the first quad");
            Color(img, 27, 10, 0, 255, 0, what: "second quad over the surface");
            WR.DestroySurface(id);
        });

        t.MacOnly("parity with the Metal lane (stretch, radii, mask, opacity, overlap)", NeedsMetalLane, () =>
        {
            var a = NewId(); var b = NewId();
            var imgA = Checker(10, 6, 2); var imgB = Quadrants();
            WR.UploadSurface(a, 1, new IntSize(10, 6), imgA); WR.UploadSurface(b, 1, new IntSize(16, 16), imgB);
            MR.Surfaces.UploadSurface(a, 1, new IntSize(10, 6), imgA); MR.Surfaces.UploadSurface(b, 1, new IntSize(16, 16), imgB);
            Scene Build()
            {
                var s = NewScene(120, 80, new Rgba(0.95f, 0.95f, 0.97f, 1), scale: 2);
                s.Insert(Quad(new Bounds(4, 4, 112, 72), new Rgba(0.2f, 0.3f, 0.4f, 1), radius: 8));
                s.Insert(Sprite(a, new Bounds(10, 10, 70, 42), radius: 9));
                s.Insert(Sprite(b, new Bounds(50, 30, 61, 41), radius: 4, mask: new Bounds(0, 0, 100, 66), opacity: 0.7f));
                s.Insert(Quad(new Bounds(20, 56, 30, 14), new Rgba(1, 1, 1, 0.6f), radius: 3));
                return s;
            }
            var w = W(Build(), "surface-parity");
            var m = M(Build(), "surface-parity");
            var d = Diff(w, m, 3);
            Console.WriteLine($"    wgpu vs Metal: max {d.Max}, mean {d.Mean:F3}, over 3: {d.FractionOver:P3}");
            Assert.True(d.FractionOver <= 0.005 && d.Mean <= 0.5, $"surface parity: max {d.Max}, mean {d.Mean:F3}, over {d.FractionOver:P3}");
            WR.DestroySurface(a); WR.DestroySurface(b); MR.Surfaces.DestroySurface(a); MR.Surfaces.DestroySurface(b);
        });

        t.Test("parity with the headless SoftwareRaster reference (1:1 interior samples)", () =>
        {
            var id = NewId();
            var px = Quadrants();
            WR.UploadSurface(id, 1, new IntSize(16, 16), px);
            Scene Build()
            {
                var s = NewScene(48, 40, Rgba.White);
                s.Insert(Quad(new Bounds(0, 0, 48, 12), Green));
                s.Insert(Sprite(id, new Bounds(8, 4, 16, 16), radius: 4, opacity: 0.8f));
                s.Insert(Sprite(id, new Bounds(28, 20, 16, 16), mask: new Bounds(0, 0, 40, 40)));
                return s;
            }
            var w = W(Build(), "surface-soft");
            var sw = SoftwareRaster.Render(Build(), new HeadlessAtlas(), new Dictionary<SurfaceId, SoftwareRaster.SurfaceImage> { [id] = new(1, new IntSize(16, 16), px) });
            Dump(sw, "surface-soft", "software");
            int compared = 0;
            // Pixel centres at least 1 px away from every edge (the software raster has no anti-aliasing) and outside corner arcs.
            foreach (var (x0, y0) in new[] { (8, 4), (28, 20) })
                for (int y = y0 + 4; y < y0 + 12; y++) for (int x = x0 + 4; x < x0 + 12; x++)
                {
                    if (x0 == 28 && x >= 40) continue;   // clipped column: compared below
                    var p = Px(sw, x, y);
                    Color(w, x, y, p.R, p.G, p.B, p.A, tol: 2, what: "vs SoftwareRaster");
                    compared++;
                }
            Color(w, 41, 25, 255, 255, 255, what: "content mask cut (wgpu)");
            var sp = Px(sw, 41, 25);
            Assert.Equal((255, 255, 255, 255), sp, "content mask cut (software)");
            Console.WriteLine($"    {compared} interior pixels equal within 2/255");
            WR.DestroySurface(id);
        });

        t.Test("resize: a new size recreates the texture; stale generations are ignored", () =>
        {
            var id = NewId();
            int before = WR.SurfaceCount;
            WR.UploadSurface(id, 1, new IntSize(4, 4), Image(4, 4, (_, _) => (255, 0, 0, 255)));
            var s = NewScene(20, 20, Rgba.White);
            s.Insert(Sprite(id, new Bounds(0, 0, 20, 20)));
            Color(W(s), 10, 10, 255, 0, 0, what: "first upload");
            WR.UploadSurface(id, 2, new IntSize(9, 5), Image(9, 5, (_, _) => (0, 0, 255, 255)));
            Color(W(s), 10, 10, 0, 0, 255, what: "after resize upload");
            WR.UploadSurface(id, 2, new IntSize(9, 5), Image(9, 5, (_, _) => (0, 255, 0, 255)));   // same generation: ignored
            WR.UploadSurface(id, 1, new IntSize(3, 3), Image(3, 3, (_, _) => (0, 255, 0, 255)));   // older: ignored
            Color(W(s), 10, 10, 0, 0, 255, what: "stale uploads ignored");
            WR.UploadSurface(id, 3, new IntSize(9, 5), Image(9, 5, (_, _) => (0, 255, 0, 255)));   // same size: texture reused
            Color(W(s), 10, 10, 0, 255, 0, what: "same-size upload");
            Assert.Equal(before + 1, WR.SurfaceCount);
            WR.DestroySurface(id);
            Assert.Equal(before, WR.SurfaceCount);
            Color(W(s), 10, 10, 255, 255, 255, what: "destroyed surface draws nothing");
        });

        t.Test("unknown ids and empty uploads draw nothing and never crash", () =>
        {
            var before = WR.SurfaceStats;
            var s = NewScene(16, 16, Rgba.White);
            s.Insert(Sprite(new SurfaceId(987_654_321), new Bounds(0, 0, 16, 16)));
            Color(W(s), 8, 8, 255, 255, 255);
            Assert.True(WR.SurfaceStats.Skipped > before.Skipped, "skipped counter");
            WR.UploadSurface(NewId(), 1, new IntSize(0, 5), []);   // zero size: ignored
            WR.DestroySurface(new SurfaceId(123_456_789));          // unknown: ignored
            Assert.Throws<ArgumentException>(() => WR.UploadSurface(NewId(), 1, new IntSize(4, 4), new byte[10]));
        });

        t.Test("cleanup cycles: 60 upload/resize/draw/destroy cycles + 5 renderers disposed with live surfaces leave no wgpu objects", () =>
        {
            var keep = WR;
            // Atlas leases that earlier tests dropped return their pages when the GC finalizes them and the next frame collects them
            // (AtlasResidency). Finalize them now, so the warm-up frame below collects them before the baseline, not during the cycles.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            { // warm up the surface instance buffer of the shared renderer so it is part of the baseline
                var warm = NewId();
                keep.UploadSurface(warm, 1, new IntSize(2, 2), new byte[16]);
                var s0 = NewScene(8, 8); s0.Insert(Sprite(warm, new Bounds(0, 0, 8, 8))); keep.Render(s0);
                keep.DestroySurface(warm);
            }
            var baseline = Report(keep);
            int baseCount = keep.SurfaceCount;
            for (int i = 0; i < 60; i++)
            {
                var id = NewId();
                keep.UploadSurface(id, 1, new IntSize(8 + i % 5, 8 + i % 3), Checker(8 + i % 5, 8 + i % 3, 2));
                var s = NewScene(32, 32); s.Insert(Sprite(id, new Bounds(2, 2, 28, 28), radius: 4));
                keep.Render(s);
                keep.UploadSurface(id, 2, new IntSize(20, 12), Checker(20, 12, 3));
                keep.Draw(s);
                if (i % 10 == 0) { using var target = keep.CreateSurfaceTarget(NewId(), new IntSize(16, 16)); ClearTarget(target, 0, 0, 1, 1); target.PresentOrThrow(1); }
                keep.DestroySurface(id);
            }
            int refs = WgpuContext.References;
            for (int i = 0; i < 5; i++)
            {
                WgpuSurfaceTarget target;
                using (var r = WgpuRenderer.CreateOffscreen(new IntSize(16, 16), 1))
                {
                    for (int k = 0; k < 3; k++) r.UploadSurface(new SurfaceId((ulong)k), 1, new IntSize(4, 4), Checker(4, 4, 1));
                    target = r.CreateSurfaceTarget(new SurfaceId(99), new IntSize(8, 8));
                    var s = NewScene(16, 16); s.Insert(Sprite(new SurfaceId(1), new Bounds(0, 0, 16, 16)));
                    r.Render(s);
                    Assert.Equal(4, r.SurfaceCount);
                    Assert.Equal(refs + 2, WgpuContext.References, "renderer + target each hold a context reference");
                }
                Assert.False(target.IsValid, "renderer disposed with a live target");
                Assert.Equal(refs + 1, WgpuContext.References, "the target keeps the device alive until disposed");
                target.Dispose();
                Assert.Equal(refs, WgpuContext.References);
            }
            var after = Report(keep);
            Console.WriteLine($"    baseline: buffers {baseline.Hub.Buffers.NumAllocated}, textures {baseline.Hub.Textures.NumAllocated}, views {baseline.Hub.TextureViews.NumAllocated}, bindgroups {baseline.Hub.BindGroups.NumAllocated}");
            Console.WriteLine($"    after   : buffers {after.Hub.Buffers.NumAllocated}, textures {after.Hub.Textures.NumAllocated}, views {after.Hub.TextureViews.NumAllocated}, bindgroups {after.Hub.BindGroups.NumAllocated}");
            Assert.Equal(Key(baseline), Key(after), "registry counts after surface cycles");
            Assert.Equal(baseCount, keep.SurfaceCount);
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("dispose safety: destroyed or disposed surfaces and renderers reject or ignore calls, never crash", () =>
        {
            int refs = WgpuContext.References;
            var r = WgpuRenderer.CreateOffscreen(new IntSize(16, 16), 1);
            var target = r.CreateSurfaceTarget(new SurfaceId(1), new IntSize(8, 8));
            Assert.True(target.IsValid);
            r.UploadSurface(new SurfaceId(1), 1, new IntSize(8, 8), new byte[256]);   // target-backed id: a newer CPU frame is accepted (B phase 2)
            Assert.Throws<InvalidOperationException>(() => r.CreateSurfaceTarget(new SurfaceId(1), new IntSize(8, 8)));
            r.DestroySurface(new SurfaceId(1));                       // host destroys the id → the app's handle becomes invalid
            Assert.False(target.IsValid);
            Assert.Throws<ObjectDisposedException>(() => _ = target.Texture);
            Assert.Throws<ObjectDisposedException>(() => target.PresentOrThrow(1));
            target.Dispose();                                         // idempotent
            var t2 = r.CreateSurfaceTarget(new SurfaceId(1), new IntSize(8, 8));   // the id can be reused
            ClearTarget(t2, 1, 0, 0, 1); t2.PresentOrThrow(1);
            Assert.Throws<ArgumentOutOfRangeException>(() => t2.PresentOrThrow(1));      // generations increase strictly
            r.UploadSurface(new SurfaceId(2), 1, new IntSize(2, 2), new byte[16]);
            r.Dispose();
            Assert.False(t2.IsValid);
            Assert.Throws<ObjectDisposedException>(() => _ = t2.Device);
            Assert.Equal(refs + 1, WgpuContext.References, "undisposed target still holds the context");
            t2.Dispose();
            Assert.Equal(refs, WgpuContext.References);
            Assert.Throws<ObjectDisposedException>(() => r.UploadSurface(new SurfaceId(3), 1, new IntSize(2, 2), new byte[16]));
            Assert.Throws<ObjectDisposedException>(() => r.CreateSurfaceTarget(new SurfaceId(4), new IntSize(2, 2)));
            r.DestroySurface(new SurfaceId(2));                       // after dispose: ignored (core may destroy late on window close)
            Assert.Equal(0, r.SurfaceCount);
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("device-loss safety: uploads, draws and destroys become no-ops; a fresh context replaces the lost one", () =>
        {
            ResetWgpu();
            Assert.Equal(0, WgpuContext.References);
            var r = WgpuRenderer.CreateOffscreen(new IntSize(16, 16), 1);
            var target = r.CreateSurfaceTarget(new SurfaceId(7), new IntSize(8, 8));
            r.UploadSurface(new SurfaceId(8), 1, new IntSize(2, 2), new byte[16]);
            r.Context.SimulateDeviceLost();
            r.UploadSurface(new SurfaceId(8), 2, new IntSize(4, 4), new byte[64]);   // no-op
            var s = NewScene(16, 16); s.Insert(Sprite(new SurfaceId(8), new Bounds(0, 0, 16, 16)));
            r.Draw(s);                                                                 // no-op
            Assert.False(target.IsValid);
            Assert.Throws<InvalidOperationException>(() => _ = target.Texture);
            Assert.Throws<InvalidOperationException>(() => r.CreateSurfaceTarget(new SurfaceId(9), new IntSize(8, 8)));
            r.DestroySurface(new SurfaceId(8));
            target.Dispose();
            r.Dispose();
            Assert.Equal(0, WgpuContext.References);
            using var fresh = WgpuRenderer.CreateOffscreen(new IntSize(8, 8), 1);
            Assert.False(fresh.Context.DeviceLost);
            Color(fresh.Render(NewScene(8, 8, Red)), 4, 4, 255, 0, 0, what: "new context renders");
        });

        t.Test("native target: GPU producer renders on the renderer's device; drawn after Present (premultiplied)", () =>
        {
            var id = NewId();
            using var target = WR.CreateSurfaceTarget(id, new IntSize(32, 32));
            Assert.Equal(new IntSize(32, 32), target.Size);
            Assert.Equal(WR.Context.Device, target.Device);
            var s = NewScene(40, 40, Rgba.White);
            s.Insert(Sprite(id, new Bounds(4, 4, 32, 32), radius: 6));
            Color(W(s), 20, 20, 255, 255, 255, what: "nothing before the first Present");
            ClearTarget(target, 0, 0.5, 0, 0.5);   // premultiplied: green at 50 %
            target.PresentOrThrow(1);
            Assert.Equal(1ul, target.PresentedGeneration);
            var img = W(s, "surface-native-target");
            Color(img, 20, 20, 128, 255, 128, tol: 2, what: "premultiplied green over white");
            Color(img, 4, 4, 255, 255, 255, what: "rounded corner");
            ClearTarget(target, 0.8, 0, 0, 0.8);
            target.PresentOrThrow(2);
            Color(W(s), 20, 20, 255, 51, 51, tol: 2, what: "second frame");
        });

        t.Test("native target: producer thread renders and presents while the main thread draws", () =>
        {
            var id = NewId();
            using var target = WR.CreateSurfaceTarget(id, new IntSize(16, 16));
            const int frames = 40;
            var producer = new Thread(() =>
            {
                for (int g = 1; g <= frames; g++)
                {
                    double v = g / (double)frames;
                    ClearTarget(target, 0, 0, v, 1);
                    target.PresentOrThrow((ulong)g);
                    Thread.Sleep(1);
                }
            }) { IsBackground = true, Name = "surface producer" };
            var s = NewScene(16, 16, Rgba.White);
            s.Insert(Sprite(id, new Bounds(0, 0, 16, 16)));
            producer.Start();
            int draws = 0;
            while (producer.IsAlive) { WR.Draw(s); draws++; }
            producer.Join();
            var img = W(s, "surface-producer-thread");
            Console.WriteLine($"    {frames} producer frames, {draws} main-thread draws meanwhile");
            Assert.Equal((ulong)frames, target.PresentedGeneration);
            Color(img, 8, 8, 0, 0, 255, what: "last presented frame");
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });
    });
}
