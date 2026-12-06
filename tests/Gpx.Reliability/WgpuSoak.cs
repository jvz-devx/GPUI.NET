using Gpx.Renderer.Wgpu;
using Gpx.Testing;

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

        t.Test("surface churn on one wgpu renderer: upload/resize/draw/destroy cycles stay bounded", () =>
        {
            int cycles = Mem.Scaled(3000);
            using var r = WgpuRenderer.CreateOffscreen(new IntSize(128, 128), 1);
            var host = r as ISurfaceHost ?? throw new AssertionException("WgpuRenderer must implement ISurfaceHost");
            WgpuContext.DrainErrors();
            var series = new Series("wgpu-surface-churn");
            for (int i = 0; i < cycles; i++)
            {
                int w = 16 + (i * 37) % 240, h = 16 + (i * 53) % 200;
                var id = new SurfaceId((ulong)(9000 + i % 9));
                host.UploadSurface(id, (ulong)i + 1, new IntSize(w, h), Scenes.Solid(w, h, (byte)i, 40, 90));
                if (i % 4 == 3) host.DestroySurface(id);
                if (i % 50 == 0) r.Draw(Scenes.Make(128, 128, i));
                if (i % Math.Max(1, cycles / 32) == 0) { r.Context.WaitIdle(); series.Sample(i); }
            }
            for (ulong k = 0; k < 9; k++) host.DestroySurface(new SurfaceId(9000 + k));
            r.Context.WaitIdle();
            series.Sample(cycles);
            var errors = WgpuContext.DrainErrors();
            Assert.Equal(0, errors.Length, "wgpu errors: " + string.Join(" | ", errors));
            series.AssertBounded(footprintLimitMiB: 32, managedLimitMiB: 4);
        });
    });
}
