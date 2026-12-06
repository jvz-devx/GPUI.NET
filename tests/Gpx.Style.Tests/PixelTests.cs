using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// Pixel checks of representative style combinations. Scenes come from the real frame loop (headless platform); they are
/// rasterized by agent A's Metal offscreen renderer (real GPU pipelines) and by the headless SoftwareRaster (CPU
/// approximation, used only for flat fills/borders/clips). Clear color white, scale 1.
/// </summary>
static class PixelTests
{
    static OffscreenRenderer? _metal;
    static string? _metalError;
    static OffscreenRenderer Metal()
    {
        if (_metal is not null) return _metal;
        if (_metalError is not null) throw new AssertionException("Metal unavailable: " + _metalError);
        try { return _metal = new OffscreenRenderer(); }
        catch (Exception e) { _metalError = e.Message; throw new AssertionException("Metal unavailable: " + e.Message); }
    }

    static WgpuRenderer? _wgpu;
    static string? _wgpuError;
    static WgpuRenderer Wgpu()
    {
        if (_wgpu is not null) return _wgpu;
        if (_wgpuError is not null) throw new AssertionException("wgpu unavailable: " + _wgpuError);
        try { return _wgpu = WgpuRenderer.CreateOffscreen(new IntSize(200, 120), 1); }
        catch (Exception e) { _wgpuError = e.Message; throw new AssertionException("wgpu unavailable: " + e.Message); }
    }

    /// <summary>Renders root on a white full-size background with the given GPU backend (A's Metal or W's wgpu offscreen).</summary>
    static RgbaImage GpuImage(string gpu, Func<IIntoElement> root, float w = 200, float h = 120)
    {
        var scene = Scene(() => Ui.Div().SizeFull().Bg(Rgba.White).Child(root()), w, h);
        return gpu == "metal" ? Metal().RenderMetal(scene) : Wgpu().Render(scene);
    }
    static Rgba P(RgbaImage img, int x, int y) => img.GetPixel(x, y);
    static readonly Rgba White = Rgba.White, Red = Rgba.FromRgb(0xFF0000), Blue = Rgba.FromRgb(0x0000FF);

    public static void Register(TestRegistry t) => t.Group("pixels", t =>
    {
        t.Test("headless raster: fill, border and clip", () =>
        {
            var (cx, _) = Open((v, w, c) => Ui.Div().Flex().P(10).Child(Ui.Div().W(50).H(30).Bg(Red).Border2().BorderColor(Blue).OverflowHidden()
                .Child(Ui.Div().W(200).H(200).Bg(Rgba.Black).Mt(10).Ml(10))), 120, 80);
            var img = cx.Capture()!; cx.Dispose();
            ColorNear(Blue, P(img, 10, 20), msg: "left border");
            ColorNear(Red, P(img, 13, 13), msg: "fill inside border");
            ColorNear(Rgba.Black, P(img, 30, 30), msg: "child");
            ColorNear(White, P(img, 70, 30), msg: "child clipped at the parent's right edge");
        });
        foreach (var gpu in new[] { "metal", "wgpu" })
        {
            // The metal lane renders through A's OffscreenRenderer (Metal via gpx_native), which exists only on macOS; elsewhere those
            // tests are reported as SKIP with the reason. The wgpu lane runs on every host with wgpu-native.
            void Gpu(string name, Action body)
            {
                if (gpu == "metal" && !OperatingSystem.IsMacOS()) t.Skip(name, "macOS only: the metal lane is A's Metal OffscreenRenderer (gpx_native); the wgpu lane runs the same check here");
                else t.Test(name, body);
            }
            Gpu($"{gpu}: solid fill, per-side border, rounded corner leaves the clear color", () =>
            {
                var img = GpuImage(gpu, () => Ui.Div().Flex().P(10).Child(Ui.Div().W(100).H(60).Bg(Red).BorderL4().BorderColor(Blue).RoundedLg()));
                ColorNear(Red, P(img, 60, 40), msg: "fill");
                ColorNear(Blue, P(img, 11, 40), msg: "left border");
                ColorNear(Red, P(img, 60, 11), msg: "no top border");
                ColorNear(White, P(img, 10, 10), msg: "outside the 8px corner arc");
            });
            Gpu($"{gpu}: linear gradient 90° runs left → right with stops", () =>
            {
                var img = GpuImage(gpu, () => Ui.Div().W(200).H(20).Bg(Backgrounds.LinearGradient(90, Backgrounds.LinearColorStop(Rgba.Black, 0.25f), Backgrounds.LinearColorStop(Rgba.White, 0.75f))));
                ColorNear(Rgba.Black, P(img, 10, 10), 0.03f, "before the first stop: from color");
                ColorNear(Rgba.White, P(img, 190, 10), 0.03f, "after the last stop: to color");
                var mid = P(img, 100, 10);
                Assert.True(mid.R is > 0.25f and < 0.75f, $"midpoint is a blend, got {Snapshot.Hex(mid)}");
            });
            Gpu($"{gpu}: gradient 180° runs top → bottom", () =>
            {
                var img = GpuImage(gpu, () => Ui.Div().W(20).H(100).Bg(Backgrounds.LinearGradient(180, Backgrounds.LinearColorStop(Red, 0), Backgrounds.LinearColorStop(Blue, 1))), 40, 120);
                Assert.True(P(img, 10, 2).R > 0.9f && P(img, 10, 97).B > 0.9f, $"top {Snapshot.Hex(P(img, 10, 2))} bottom {Snapshot.Hex(P(img, 10, 97))}");
            });
            Gpu($"{gpu}: opacity 0.5 blends with the background", () =>
            {
                var img = GpuImage(gpu, () => Ui.Div().Flex().Child(Ui.Div().W(50).H(50).Bg(Red).Opacity(0.5f)));
                ColorNear(new Rgba(1, 0.5f, 0.5f, 1), P(img, 25, 25), 0.03f);
            });
            Gpu($"{gpu}: drop shadow darkens below the box, not far away", () =>
            {
                var img = GpuImage(gpu, () => Ui.Div().Flex().P(20).Child(Ui.Div().W(60).H(40).Bg(White).ShadowLg()), 200, 140);
                var under = P(img, 50, 66);
                Assert.True(under.R < 0.99f, $"pixel just below the box should be shaded, got {Snapshot.Hex(under)}");
                ColorNear(White, P(img, 190, 130), msg: "far corner untouched");
            });
            Gpu($"{gpu}: dashed border has gaps along the edge", () =>
            {
                var img = GpuImage(gpu, () => Ui.Div().Flex().P(10).Child(Ui.Div().W(150).H(40).Border2().BorderColor(Rgba.Black).BorderDashed()));
                int dark = 0, light = 0;
                for (int x = 20; x < 150; x++) { var p = P(img, x, 10); if (p.R < 0.3f) dark++; else if (p.R > 0.7f) light++; }
                Assert.True(dark > 20 && light > 20, $"expected dashes and gaps on the top edge, dark={dark} light={light}");
            });
            Gpu($"{gpu}: nested clip (overflow hidden inside a scrolled container)", () =>
            {
                var handle = new ScrollHandle(); handle.Offset = new Point(0, -20);
                var img = GpuImage(gpu, () => Ui.Div().Flex().P(10).Child(
                    Ui.Div().W(100).H(60).OverflowYScroll().TrackScroll(handle).Bg(Blue)
                        .Child(Ui.Div().W(50).H(200).OverflowHidden().Child(Ui.Div().W(300).H(300).Bg(Red)))));
                ColorNear(Red, P(img, 30, 30), msg: "inside both clips");
                ColorNear(Blue, P(img, 80, 30), msg: "clipped by the inner overflow_hidden (x ≥ 60)");
                ColorNear(White, P(img, 30, 75), msg: "clipped by the scroll container (y ≥ 70)");
            });
        }
    });
}
