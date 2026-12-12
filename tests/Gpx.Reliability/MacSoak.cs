using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;

namespace Gpx.Reliability;

/// <summary>macOS Metal lane soaks: surface texture upload/destroy churn, offscreen renderer create/draw/dispose, and real NSWindow
/// open/draw/close cycles (background windows, never activated). Native counters (MacDiagnostics) must return to their start
/// values and memory must stay bounded.</summary>
static class MacSoak
{
    static MacPlatform? s_platform;
    static MacPlatform P => s_platform ??= new MacPlatform(new MacPlatformOptions { Background = true, ActivationPolicy = MacActivationPolicy.Accessory, InstallDefaultMenus = false });

    public static void Register(TestRegistry t) => t.Group("metal", t =>
    {
        if (!OperatingSystem.IsMacOS()) { t.Skip("surface churn", "macOS only"); return; }

        t.Test("surface churn: upload/resize/destroy cycles over many hosts release every texture", () =>
        {
            int rounds = Mem.Scaled(40), perRound = 150;
            var start = MacTestDiagnostics.Counters().SurfacesLive;
            var series = new Series("metal-surface-churn");
            for (int r = 0; r < rounds; r++)
            {
                var host = new MetalSurfaceHost(MetalContext.Shared);
                for (int i = 0; i < perRound; i++)
                {
                    int w = 16 + (i * 37 + r) % 240, h = 16 + (i * 53) % 200;
                    var id = new SurfaceId((ulong)(7000 + i % 9));
                    host.UploadSurface(id, (ulong)i + 1, new IntSize(w, h), Scenes.Solid(w, h, (byte)i, 40, 90));
                    if (i % 4 == 3) host.DestroySurface(id);
                }
                Assert.Equal(start + host.Count, MacTestDiagnostics.Counters().SurfacesLive, "live surfaces track the host");
                host.Dispose();
                Assert.Equal(start, MacTestDiagnostics.Counters().SurfacesLive, $"round {r}: all released on dispose");
                if (r % Math.Max(1, rounds / 32) == 0) series.Sample(r * perRound);
            }
            series.Sample(rounds * perRound);
            series.AssertBounded(footprintLimitMiB: 24, managedLimitMiB: 4);
        });

        t.Test("offscreen metal renderers: create/draw/capture/dispose cycles keep native counters and memory bounded", () =>
        {
            int cycles = Mem.Scaled(200);
            var f = new NativeRendererFactory();
            var c0 = MacTestDiagnostics.Counters();
            var series = new Series("metal-offscreen-cycles");
            for (int i = 0; i < cycles; i++)
            {
                using (var r = f.CreateOffscreen(new IntSize(256, 192), 2))
                {
                    r.Draw(Scenes.Make(256, 192, i, 2));
                    var img = r.Capture() ?? throw new AssertionException("no capture");
                    Assert.Equal(256, img.Width);
                    if (r is ISurfaceHost sh) { sh.UploadSurface(new SurfaceId(9), 1, new IntSize(32, 32), Scenes.Solid(32, 32, 1, 2, 3)); sh.DestroySurface(new SurfaceId(9)); }
                }
                if (i % Math.Max(1, cycles / 32) == 0) series.Sample(i);
            }
            series.Sample(cycles);
            var c1 = MacTestDiagnostics.Counters();
            Console.WriteLine($"    counters before: gpu {c0.GpuContextsLive} atlas {c0.AtlasTexturesLive} surfaces {c0.SurfacesLive}; after: gpu {c1.GpuContextsLive} atlas {c1.AtlasTexturesLive} surfaces {c1.SurfacesLive}");
            Assert.Equal(c0.SurfacesLive, c1.SurfacesLive, "surfaces back to start");
            Assert.True(c1.GpuContextsLive <= c0.GpuContextsLive + 1, $"GPU contexts {c0.GpuContextsLive} -> {c1.GpuContextsLive}");
            series.AssertBounded(footprintLimitMiB: 24, managedLimitMiB: 4);
        });

        t.Test("NSWindow cycles: open/draw/close background windows release native windows, views and layers", () =>
        {
            if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1")
                throw new TestSkippedException("GPX_SKIP_WINDOW=1 disables native window tests");
            int cycles = Mem.Scaled(120);
            var p = P;
            p.PumpEvents(0.05);
            var c0 = MacTestDiagnostics.Counters();
            var series = new Series("metal-nswindow-cycles");
            for (int i = 0; i < cycles; i++)
            {
                var w = (MacWindow)p.OpenWindow(new WindowOptions { Title = "qa-cycle", Bounds = new Bounds(240 + i % 5 * 4, 240, 160, 120) });
                float s = w.ScaleFactor; var size = w.ContentSize;
                var scene = Scenes.Make((int)(size.Width * s), (int)(size.Height * s), i, s);
                w.OnRequestFrame = _ => w.Draw(scene);
                w.Draw(scene);
                w.Close(); w.Dispose();
                if (i % 10 == 9) p.PumpEvents(0.01);
                if (i % Math.Max(1, cycles / 32) == 0) series.Sample(i);
            }
            p.PumpEvents(0.1);
            series.Sample(cycles);
            var c1 = MacTestDiagnostics.Counters();
            Console.WriteLine($"    windows created {c1.WindowsCreated - c0.WindowsCreated}, destroyed {c1.WindowsDestroyed - c0.WindowsDestroyed}; live windows {c0.WindowsLive}->{c1.WindowsLive}, views {c0.ViewsLive}->{c1.ViewsLive}, layers {c0.MetalLayersLive}->{c1.MetalLayersLive}, handles {c0.ManagedHandles}->{c1.ManagedHandles}");
            Assert.Equal(0, p.Windows.Count, "platform windows");
            Assert.Equal(c0.WindowsLive, c1.WindowsLive, "native windows back to start");
            Assert.Equal(c0.ViewsLive, c1.ViewsLive, "native views back to start");
            Assert.Equal(c0.MetalLayersLive, c1.MetalLayersLive, "CAMetalLayers back to start");
            Assert.Equal(c0.ManagedHandles, c1.ManagedHandles, "managed GCHandles back to start");
            // NSWindow churn: footprint swings by tens of MiB with window-server/IOSurface buffers (seen: peak +65 MiB with the tail
            // below the base, results/Q/repeat-20261206T084835Z/jit/iter-10); growth of the tail is the leak criterion, peak only
            // guards against runaway spikes.
            series.AssertBounded(footprintLimitMiB: 32, managedLimitMiB: 4, peakLimitMiB: 160);
        });
    });
}
