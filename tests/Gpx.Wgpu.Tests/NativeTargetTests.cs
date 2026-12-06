using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using static Gpx.Renderer.Wgpu.Native.Wgpu;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>
/// DX13 phase 2 on wgpu (agent W2): B's INativeSurfaceHost / INativeSurfaceTarget contract (src/Gpx/Platform/Surface.cs) as core's
/// SurfaceSource uses it: CreateNativeTarget replaces earlier targets, Present returns false instead of throwing, one generation
/// counter per id across CPU uploads and GPU presents (the newest wins), invalidation on destroy/dispose/device loss.
/// </summary>
static unsafe class NativeTargetTests
{
    static ulong s_next = 50_000;
    static SurfaceId NewId() => new(s_next++);

    static void Clear(WgpuSurfaceTarget t, double r, double g, double b, double a)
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
        wgpuQueueSubmit(t.Queue, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(enc);
    }

    static Scene SpriteScene(SurfaceId id, ulong generation)
    {
        var s = NewScene(24, 24, Rgba.White);
        s.Insert(new SurfaceSprite { Bounds = new Bounds(2, 2, 20, 20), ContentMask = Everything, SurfaceId = id, Opacity = 1, Generation = generation });
        return s;
    }

    static byte[] Solid(int w, int h, byte r, byte g, byte b)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = r; px[i * 4 + 1] = g; px[i * 4 + 2] = b; px[i * 4 + 3] = 255; }
        return px;
    }

    public static void Register(TestRegistry t) => t.Group("native-target", t =>
    {
        t.Test("INativeSurfaceHost.CreateNativeTarget gives a WgpuSurfaceTarget (Backend wgpu); Present through the interface draws it", () =>
        {
            INativeSurfaceHost host = WR;
            var id = NewId();
            var nt = host.CreateNativeTarget(id, new IntSize(16, 16)) ?? throw new AssertionException("no target");
            try
            {
                Assert.Equal("wgpu", nt.Backend);
                Assert.Equal(id, nt.Id);
                Assert.Equal(new IntSize(16, 16), nt.Size);
                Assert.True(nt.IsValid);
                var wt = nt as WgpuSurfaceTarget ?? throw new AssertionException("not a WgpuSurfaceTarget");
                Assert.Equal(WR.Context.Device, wt.Device);
                Clear(wt, 0, 0, 1, 1);
                Assert.True(nt.Present(1), "present 1");
                Color(W(SpriteScene(id, 1), "native-target-iface"), 12, 12, 0, 0, 255, what: "presented target content");
                Assert.False(nt.Present(1), "same generation again → false, no exception");
                Assert.False(nt.Present(0), "older generation → false");
                Assert.Null(host.CreateNativeTarget(NewId(), new IntSize(0, 4)), "empty size → null");
            }
            finally { nt.Dispose(); }
            Assert.False(nt.IsValid);
            Assert.False(nt.Present(5), "disposed → false");
        });

        t.Test("a newer CreateNativeTarget for the same id replaces and invalidates the earlier one", () =>
        {
            INativeSurfaceHost host = WR;
            var id = NewId();
            var a = (WgpuSurfaceTarget)host.CreateNativeTarget(id, new IntSize(8, 8))!;
            Clear(a, 1, 0, 0, 1); Assert.True(((INativeSurfaceTarget)a).Present(1));
            var b = (WgpuSurfaceTarget)host.CreateNativeTarget(id, new IntSize(12, 12))!;
            Assert.False(a.IsValid, "old target invalid after replacement");
            Assert.False(((INativeSurfaceTarget)a).Present(2), "old target cannot present");
            Assert.Throws<ObjectDisposedException>(() => _ = a.Texture);
            Assert.True(b.IsValid);
            Assert.Equal(new IntSize(12, 12), b.Size);
            Color(W(SpriteScene(id, 2)), 12, 12, 255, 255, 255, what: "new target has no content before its first Present");
            Clear(b, 0, 1, 0, 1); Assert.True(((INativeSurfaceTarget)b).Present(2));
            Color(W(SpriteScene(id, 2)), 12, 12, 0, 255, 0, what: "new target content");
            a.Dispose();                                   // disposing the replaced target must not destroy the new one
            Assert.True(b.IsValid, "replacement survives the old target's Dispose");
            b.Dispose();
        });

        t.Test("one generation counter per id across uploads and presents: the newest content wins, stale ones are ignored", () =>
        {
            INativeSurfaceHost host = WR;
            var id = NewId();
            var nt = host.CreateNativeTarget(id, new IntSize(16, 16))!;
            var wt = (WgpuSurfaceTarget)nt;
            try
            {
                Clear(wt, 0, 1, 0, 1); Assert.True(nt.Present(1));
                Color(W(SpriteScene(id, 1)), 12, 12, 0, 255, 0, what: "gen 1 GPU present");
                WR.UploadSurface(id, 2, new IntSize(8, 8), Solid(8, 8, 255, 0, 0));          // CPU frame newer than the present
                Color(W(SpriteScene(id, 2), "native-target-upload-wins"), 12, 12, 255, 0, 0, what: "gen 2 CPU upload wins");
                Assert.False(nt.Present(2), "present not newer than the upload → false");
                Clear(wt, 0, 0, 1, 1); Assert.True(nt.Present(3));
                Color(W(SpriteScene(id, 3)), 12, 12, 0, 0, 255, what: "gen 3 GPU present wins again");
                WR.UploadSurface(id, 3, new IntSize(8, 8), Solid(8, 8, 255, 255, 0));        // stale (equal) upload: ignored
                Color(W(SpriteScene(id, 3)), 12, 12, 0, 0, 255, what: "stale upload ignored");
                Assert.True(wt.IsValid, "uploads never invalidate the producer's target");
            }
            finally { nt.Dispose(); }
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("DestroySurface, renderer dispose and device loss invalidate targets; Present returns false (never throws)", () =>
        {
            int refs = WgpuContext.References;
            var r = WgpuRenderer.CreateOffscreen(new IntSize(16, 16), 1);
            INativeSurfaceHost host = r;
            var a = host.CreateNativeTarget(new SurfaceId(1), new IntSize(4, 4))!;
            var b = host.CreateNativeTarget(new SurfaceId(2), new IntSize(4, 4))!;
            r.DestroySurface(new SurfaceId(1));
            Assert.False(a.IsValid); Assert.False(a.Present(1));
            r.Dispose();
            Assert.False(b.IsValid); Assert.False(b.Present(1));
            Assert.Null(host.CreateNativeTarget(new SurfaceId(3), new IntSize(4, 4)), "disposed renderer → null");
            a.Dispose(); b.Dispose();
            Assert.Equal(refs, WgpuContext.References, "targets released their context references");

            ResetWgpu();
            var r2 = WgpuRenderer.CreateOffscreen(new IntSize(8, 8), 1);
            INativeSurfaceHost h2 = r2;
            var c = h2.CreateNativeTarget(new SurfaceId(4), new IntSize(4, 4))!;
            r2.Context.SimulateDeviceLost();
            Assert.False(c.IsValid); Assert.False(c.Present(1));
            Assert.Null(h2.CreateNativeTarget(new SurfaceId(5), new IntSize(4, 4)), "device lost → null");
            c.Dispose(); r2.Dispose();
            Assert.Equal(0, WgpuContext.References);
        });
    });
}
