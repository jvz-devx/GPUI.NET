using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Render.Tests;

/// <summary>DX13 phase 2 end to end on the real core (A2): a Ui.Surface in a Gpx window on MacPlatform (Metal lane),
/// SurfaceSource.TryCreateNativeTarget → MetalSurfaceTarget, a producer renders on the renderer's queue, PresentNative schedules a
/// paint-only frame and the presented pixels appear in the window's frame. Not in the Standalone harness (needs the core).</summary>
static class SurfaceCoreTests
{
    sealed class View(SurfaceSource src) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) =>
            Div().Id("root").W(120).H(80).Bg(Rgba.White).Child(Surface(src).Id("surface").W(40).H(40));
    }

    public static void Register(TestRegistry t) => t.Group("surface-core", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        var P = WindowTests.P;

        t.Test("GPU producer through SurfaceSource on a Metal window: PresentNative shows the texture (paint-only frame)", () =>
        {
            var app = Gpx.Application.New(P).App;
            SurfaceSource? src = null;
            app.OpenWindow(new WindowOptions { Title = "surface-core", Bounds = new Bounds(340, 200, 120, 80), Renderer = RendererPreference.Metal },
                (w, cx) => { src = SurfaceSource.Create(cx); return cx.New<View>(_ => new View(src)); });
            var mw = P.Windows[^1];
            try
            {
                for (int i = 0; i < 200 && src!.Size.Width == 0; i++) P.PumpEvents(0.01);
                float sc = mw.ScaleFactor;
                Assert.True(src!.Size == new IntSize((int)MathF.Round(40 * sc), (int)MathF.Round(40 * sc)), "surface painted at 40x40 logical: " + src.Size);
                var target = src.TryCreateNativeTarget(out var reason) as MetalSurfaceTarget
                    ?? throw new AssertionException("no MetalSurfaceTarget: " + reason);
                Assert.True(target.Size == src.Size && ReferenceEquals(src.NativeTarget, target), "target at the surface size");

                int c = (int)(20 * sc);
                void Show(Rgba color, byte r, byte g, byte b, string what)
                {
                    Assert.True(target.DebugClear(color), "producer committed");
                    Assert.True(src.PresentNative(target), "PresentNative");
                    RgbaImage? img = null;
                    for (int i = 0; i < 100; i++)
                    {
                        P.PumpEvents(0.01);
                        img = mw.CaptureFrame();
                        if (img is not null && Math.Abs(H.Px(img, c, c).R - r) <= 2 && Math.Abs(H.Px(img, c, c).G - g) <= 2) break;
                    }
                    H.Color(img ?? throw new AssertionException("capture"), c, c, r, g, b, tol: 2, what: what);
                    H.Color(img, (int)(80 * sc), c, 255, 255, 255, tol: 2, what: "outside the surface stays white");
                }
                Show(new Rgba(1, 0, 0, 1), 255, 0, 0, "first GPU frame (red)");
                Show(new Rgba(0, 1, 0, 1), 0, 255, 0, "second GPU frame (green)");
                Assert.True(src.NativePresentedGeneration >= 2 && src.Status == SurfaceStatus.Active, $"gen {src.NativePresentedGeneration}, {src.Status}");
                Assert.True(MacTestDiagnostics.Counters().SurfaceSpritesDrawn > 0, "drawn by the Metal surface pipeline");
            }
            finally { mw.Dispose(); P.PumpEvents(0.02); }
        });
    });
}
