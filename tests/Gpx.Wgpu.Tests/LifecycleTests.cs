using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using static Gpx.Wgpu.Tests.H;

namespace Gpx.Wgpu.Tests;

/// <summary>Resource cleanup: create/draw/capture/dispose cycles return wgpu's object registries to baseline; the shared context
/// is destroyed with its last renderer and can be recreated.</summary>
static class LifecycleTests
{
    static string Counts(WGPUGlobalReport r) =>
        $"buffers {r.Hub.Buffers.NumAllocated}, textures {r.Hub.Textures.NumAllocated}, views {r.Hub.TextureViews.NumAllocated}, " +
        $"bindgroups {r.Hub.BindGroups.NumAllocated}, pipelines {r.Hub.RenderPipelines.NumAllocated}, cmdbufs {r.Hub.CommandBuffers.NumAllocated}";

    static (nuint, nuint, nuint, nuint, nuint) Key(WGPUGlobalReport r) =>
        (r.Hub.Buffers.NumAllocated, r.Hub.Textures.NumAllocated, r.Hub.TextureViews.NumAllocated, r.Hub.BindGroups.NumAllocated, r.Hub.CommandBuffers.NumAllocated);

    static Scene SpriteScene(IPlatformAtlas atlas, int i)
    {
        var s = NewScene(64, 48);
        s.Insert(Quad(new Bounds(4, 4, 30, 20), new Rgba(i % 3 / 2f, 0.4f, 0.8f, 1), radius: 4, border: 1, borderColor: Rgba.Black));
        s.Insert(new Shadow { Bounds = new Bounds(36, 4, 20, 20), BlurRadius = 4, ContentMask = Everything, Color = new Rgba(0, 0, 0, 0.5f) });
        if (IsMac) InsertText(s, atlas, "Ag😀", 4, 40, 10, 1, Rgba.Black);   // CoreText (gpx_native)
        else InsertSyntheticSprites(s, atlas, i, 4, 32);                    // elsewhere: synthetic mono + poly tiles through the atlas
        return s;
    }

    public static void Register(TestRegistry t) => t.Group("lifecycle", t =>
    {
        t.Test("20 create/draw/capture/dispose cycles leave no wgpu objects behind", () =>
        {
            var keep = WR;   // keeps the shared context alive so its registries can be compared
            keep.Context.WaitIdle();
            var baseline = keep.Context.Report();
            for (int i = 0; i < 20; i++)
            {
                using var r = WgpuRenderer.CreateOffscreen(new IntSize(64, 48), 1);
                var img = r.Render(SpriteScene(r.Atlas, i));
                Assert.Equal(64, img.Width);
                r.Resize(new IntSize(32, 32), 1);
                r.Draw(NewScene(32, 32, Rgba.Black));
            }
            keep.Context.WaitIdle();
            var after = keep.Context.Report();
            Console.WriteLine($"    baseline: {Counts(baseline)}");
            Console.WriteLine($"    after   : {Counts(after)}");
            Assert.Equal(Key(baseline), Key(after), "registry counts after 20 cycles");
            Assert.Equal(1, WgpuContext.References);
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("last renderer destroys the context; a new one recreates it (3 rounds)", () =>
        {
            ResetWgpu();
            Assert.Equal(0, WgpuContext.References);
            Assert.Null(WgpuContext.Current);
            for (int round = 0; round < 3; round++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var a = WgpuRenderer.CreateOffscreen(new IntSize(20, 20), 1);
                var b = WgpuRenderer.CreateOffscreen(new IntSize(20, 20), 1);
                Assert.True(ReferenceEquals(a.Context, b.Context), "renderers share one context");
                Assert.Equal(2, WgpuContext.References);
                var img = a.Render(NewScene(20, 20, Red));
                Color(img, 10, 10, 255, 0, 0);
                Console.WriteLine($"    round {round}: context + 2 renderers + first frame in {sw.Elapsed.TotalMilliseconds:F1} ms (context {a.Context.StartupMs:F1} ms)");
                a.Dispose(); b.Dispose();
                b.Dispose();   // idempotent
                Assert.Equal(0, WgpuContext.References);
                Assert.Null(WgpuContext.Current);
            }
        });

        t.Test("disposed renderer rejects use", () =>
        {
            var r = WgpuRenderer.CreateOffscreen(new IntSize(4, 4), 1);
            r.Dispose();
            Assert.Throws<ObjectDisposedException>(() => r.Draw(NewScene(4, 4)));
        });
    });
}
