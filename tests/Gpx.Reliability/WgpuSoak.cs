using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using Gpx.Wgpu.Tests;

namespace Gpx.Reliability;

/// <summary>wgpu lane soaks (offscreen; on macOS wgpu-native runs on its Metal backend): renderer create/draw/resize/dispose cycles
/// and surface upload/destroy churn on one renderer. The shared context must survive with one reference, no validation errors,
/// and memory must stay bounded.</summary>
static class WgpuSoak
{
    public static void Register(TestRegistry t) => t.Group("wgpu", t =>
    {
        if (!WgpuContext.IsLibraryAvailable) { t.Skip("renderer cycles", "wgpu-native not available"); return; }

        t.Test("renderer cycles: create/draw/capture/resize/dispose keep one context, no errors, bounded memory", () =>
        {
            int cycles = Mem.Scaled(150);
            using var keep = WgpuRenderer.CreateOffscreen(new IntSize(32, 32), 1);
            int refs0 = WgpuContext.References;
            WgpuContext.DrainErrors();
            var series = new Series("wgpu-renderer-cycles");
            for (int i = 0; i < cycles; i++)
            {
                using (var r = WgpuRenderer.CreateOffscreen(new IntSize(256, 192), 2))
                {
                    var img = r.Render(Scenes.Make(256, 192, i, 2));
                    Assert.Equal(256, img.Width);
                    r.Resize(new IntSize(128, 96), 1);
                    r.Draw(Scenes.Make(128, 96, i + 1));
                }
                if (i % Math.Max(1, cycles / 32) == 0) { keep.Context.WaitIdle(); series.Sample(i); }
            }
            keep.Context.WaitIdle();
            series.Sample(cycles);
            Assert.Equal(refs0, WgpuContext.References, "context references back to start");
            var errors = WgpuContext.DrainErrors();
            Assert.Equal(0, errors.Length, "wgpu errors: " + string.Join(" | ", errors));
            series.AssertBounded(footprintLimitMiB: 32, managedLimitMiB: 4);
        });

        t.Test("occluded uploads stay bounded and the recovered surface shows the latest frame", () =>
        {
            // Only acquisition is simulated. The native queue still stages 32 KiB of texture data per
            // frame. Don't capture, wait for idle or draw a visible frame until after the last sample.
            int cycles = Mem.Scaled(8192);
            var surface = new FakeSurface();
            var size = new IntSize(128, 64);
            using var r = WgpuRenderer.CreateWithBackend(surface, size, 1);
            r.FallbackAfter = null;
            WgpuContext.DrainErrors();
            var series = new Series("wgpu-occluded-uploads");
            var id = new SurfaceId(1);
            var pixels = Scenes.Solid(size.Width, size.Height, 0, 0, 0);
            for (int i = 0; i < cycles; i++)
            {
                ulong generation = (ulong)i + 1;
                pixels[0] = (byte)i;
                pixels[1] = (byte)(i >> 8);
                r.UploadSurface(id, generation, size, pixels);
                var scene = Scenes.Make(size.Width, size.Height, i);
                scene.Insert(new SurfaceSprite { Bounds = new Bounds(0, 0, size.Width, size.Height),
                    ContentMask = Scenes.Everything, SurfaceId = id, Generation = generation, Opacity = 1 });
                surface.NextStatuses.Enqueue(WGPUSurfaceGetCurrentTextureStatus.Occluded);
                r.Draw(scene);
                if (i % Math.Max(1, cycles / 32) == 0) series.Sample(i);
            }
            series.Sample(cycles);
            Assert.Equal((long)cycles, r.SkippedFrames);
            Assert.Equal(cycles, surface.Acquires);
            Assert.Equal(0, surface.Presents);
            series.AssertBounded(footprintLimitMiB: 32, managedLimitMiB: 4);

            var recovered = r.Capture() ?? throw new AssertionException("no frame after occlusion");
            Assert.Equal(1, surface.Presents);
            Assert.Equal(new Rgba(pixels[0] / 255f, pixels[1] / 255f, 0, 1), recovered.GetPixel(0, 0));
            surface.AssertClean("occluded uploads");
            Assert.Equal(0, WgpuContext.DrainErrors().Length);
        });

        t.Test("surface churn on one wgpu renderer: upload/resize/draw/destroy cycles stay bounded", () =>
        {
            int cycles = Mem.Scaled(3000);
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(128, 128), 1);
            WgpuContext.DrainErrors();
            var series = new Series("wgpu-surface-churn");
            var bounds = new Bounds(0, 0, 128, 128);
            for (int i = 0; i < cycles; i++)
            {
                int w = 16 + (i * 37) % 240, h = 16 + (i * 53) % 200;
                var id = new SurfaceId((ulong)(9000 + i % 9));
                ulong generation = (ulong)i + 1;
                r.UploadSurface(id, generation, new IntSize(w, h), Scenes.Solid(w, h, (byte)i, 40, 90));
                // Submit draws before destroying or replacing textures still in flight. Read back only
                // occasionally so we also exercise multiple queued frames without a CPU/GPU sync.
                if (i % 5 == 0)
                {
                    var scene = Scenes.Make(128, 128, i);
                    scene.Insert(new SurfaceSprite { Bounds = bounds, ContentMask = bounds, SurfaceId = id, Generation = generation, Opacity = 1 });
                    if (i % 50 == 0)
                    {
                        var pixel = r.Render(scene).GetPixel(64, 64);
                        Assert.Equal(new Rgba((byte)i / 255f, 40 / 255f, 90 / 255f, 1), pixel, $"surface {id} at generation {generation}");
                    }
                    else r.Draw(scene);
                }
                if (i % 4 == 3) r.DestroySurface(id);
                if (i % Math.Max(1, cycles / 32) == 0) { r.Context.WaitIdle(); series.Sample(i); }
            }
            for (ulong k = 0; k < 9; k++) r.DestroySurface(new SurfaceId(9000 + k));
            r.Context.WaitIdle();
            Assert.Equal(0, r.SurfaceCount, "all uploaded surfaces released");
            series.Sample(cycles);
            var errors = WgpuContext.DrainErrors();
            Assert.Equal(0, errors.Length, "wgpu errors: " + string.Join(" | ", errors));
            series.AssertBounded(footprintLimitMiB: 32, managedLimitMiB: 4);
        });
    });
}
