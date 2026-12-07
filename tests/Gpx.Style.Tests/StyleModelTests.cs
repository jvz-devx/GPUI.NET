using Gpx.Headless;
#if !GPX_MANAGED_TESTS
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;
#endif
using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// S-B-style-model #7 (inset shadows) and #8 (pattern fills, gradient color space), added by B 2026-12-06 after the lead's
/// pre-approval. Model and snapshot tests run on the headless platform; the CPU SoftwareRaster checks the pixel semantics.
/// The Metal (A) and wgpu (W2) pixel checks are known gaps until their renderers draw the new primitive / background kinds
/// (coord/issues/B-style-7-8-12.md); they turn into PASS once implemented.
/// </summary>
static class StyleModelTests
{
    static string X(int i) => Snapshot.Hex(C(i));
    static readonly Rgba White = Rgba.White, Red = Rgba.FromRgb(0xFF0000), Blue = Rgba.FromRgb(0x0000FF);
    static Rgba P(RgbaImage img, int x, int y) => img.GetPixel(x, y);

    static RgbaImage Cpu(Func<IIntoElement> root, float w = 200, float h = 120, float scale = 1)
    {
        var (cx, _) = Open((v, win, c) => Ui.Div().SizeFull().Bg(White).Child(root()), w, h, scale);
        var img = cx.Capture() ?? throw new AssertionException("headless capture returned null");
        cx.Dispose();
        return img;
    }

    // Element at (10,10) 100x60, red background, one inset shadow.
    static IIntoElement InsetBox(BoxShadow s) => Ui.Div().P(10).Child(Ui.Div().W(100).H(60).Bg(Red).Shadow(s));

    public static void Register(TestRegistry t) => t.Group("style-model", t =>
    {
        // ---------------------------------------------------------------- #7 inset shadows
        t.Test("inset shadow: painted after the background, before children and border; hole = bounds + offset − spread", () =>
        {
            var black50 = new Rgba(0, 0, 0, 0.5f);
            var s = Scene(() => Ui.Div().Flex().P(10).Child(
                Ui.Div().W(100).H(50).Bg(Red).Border2().BorderColor(Blue).RoundedMd()
                    .Shadow(new BoxShadow(black50, new Point(0, 4), 6, 1), new BoxShadow(black50, new Point(2, 3), 4, 1, Inset: true))
                    .Child(Box(1, 10, 10))));
            Snapshot.Assert(s, $"""
                shadow [9,13 102x52] blur=6 r=6/6/6/6 #00000080
                quad [10,10 100x50] r=6/6/6/6 bg=#FF0000FF
                inset [10,10 100x50] r=6/6/6/6 hole=[13,14 98x48] hole r=5/5/5/5 blur=4 #00000080
                quad [12,12 10x10] bg={X(1)}
                quad [10,10 100x50] r=6/6/6/6 b=2/2/2/2 #0000FFFF
                """);
        });
        t.Test("inset shadow: hole radii never go below 0, AsInset() keeps the other fields, scale 2 scales every length", () =>
        {
            var sh = new BoxShadow(Blue, new Point(1, 0), 2, 8).AsInset();
            Assert.True(sh.Inset); Assert.Equal(8f, sh.SpreadRadius); Assert.Equal(2f, sh.BlurRadius);
            var s = Scene(() => Ui.Div().W(40).H(20).Bg(Red).RoundedMd().Shadow(sh), 100, 50, 2);
            Snapshot.Assert(s, """
                quad [0,0 80x40] r=12/12/12/12 bg=#FF0000FF
                inset [0,0 80x40] r=12/12/12/12 hole=[18,16 48x8] blur=4 #0000FFFF
                """);
        });
        t.Test("inset shadow: drop-shadow presets and transparent inset shadows emit no inset primitive", () =>
        {
            var s = Scene(() => Ui.Div().W(40).H(20).ShadowMd().Child(Ui.Div().W(10).H(10).Shadow(new BoxShadow(Rgba.Transparent, default, 3, 0, true))));
            Assert.Equal(0, s.InsetShadows.Count);
            Assert.Equal(2, s.Shadows.Count);
        });
        t.Test("headless raster: inset shadow covers the element outside the hole only", () =>
        {
            // spread 10, no blur: hole = element shrunk by 10 on every side.
            var img = Cpu(() => InsetBox(new BoxShadow(Blue, default, 0, 10, Inset: true)));
            ColorNear(Red, P(img, 60, 40), msg: "hole center shows the background");
            ColorNear(Blue, P(img, 14, 40), msg: "left band inside the element");
            ColorNear(Blue, P(img, 60, 66), msg: "bottom band inside the element");
            ColorNear(White, P(img, 5, 40), msg: "nothing outside the element");
            ColorNear(White, P(img, 60, 75), msg: "nothing below the element");
            // offset 10 to the right, no spread: hole shifted right, only a 10px band on the left is shadowed.
            var img2 = Cpu(() => InsetBox(new BoxShadow(Blue, new Point(10, 0), 0, 0, Inset: true)));
            ColorNear(Blue, P(img2, 14, 40), msg: "left band (offset)");
            ColorNear(Red, P(img2, 105, 40), msg: "right edge stays unshadowed");
        });
        t.Test("headless raster: inset blur ramps the hole edge (half alpha at the edge, full color deep in the band)", () =>
        {
            var img = Cpu(() => InsetBox(new BoxShadow(Blue, default, 4, 20, Inset: true)));
            var edge = P(img, 30, 40);   // hole edge at x = 10 + 20 = 30 (pixel center 30.5 → 0.5px into the hole)
            Assert.True(edge.B > 0.3f && edge.B < 0.7f && edge.R > 0.3f, $"edge is a blend, got {Snapshot.Hex(edge)}");
            ColorNear(Blue, P(img, 15, 40), msg: "deep in the band");
            ColorNear(Red, P(img, 60, 40), msg: "deep in the hole");
        });

        // ---------------------------------------------------------------- #8 patterns + color space
        t.Test("pattern and color-space constructors reuse the Background fields (no layout change)", () =>
        {
            var sl = Backgrounds.PatternSlash(Red, 2, 6);
            Assert.Equal(BackgroundKind.PatternSlash, sl.Kind); Assert.Equal(2f, sl.Stop0); Assert.Equal(6f, sl.Stop1); Assert.Equal(Red, sl.Color0);
            Assert.True(sl.IsPattern && !sl.IsGradient && !sl.IsTransparent);
            var ck = Backgrounds.Checkerboard(Blue, 5);
            Assert.Equal(BackgroundKind.Checkerboard, ck.Kind); Assert.Equal(5f, ck.Stop0);
            var g = Backgrounds.LinearGradient(90, Backgrounds.LinearColorStop(Red, 0), Backgrounds.LinearColorStop(Blue, 1));
            Assert.Equal(ColorSpace.Srgb, g.ColorSpace);
            var ok = g.WithColorSpace(ColorSpace.Oklab);
            Assert.Equal(BackgroundKind.LinearGradientOklab, ok.Kind); Assert.Equal(ColorSpace.Oklab, ok.ColorSpace); Assert.True(ok.IsGradient);
            Assert.Equal(g, ok.WithColorSpace(ColorSpace.Srgb));
            Assert.Equal(sl, sl.WithColorSpace(ColorSpace.Oklab));   // non-gradients unchanged
            Assert.True(Backgrounds.Checkerboard(Rgba.Transparent, 4).IsTransparent);
            Assert.False(Background.LinearGradient(0, Rgba.Transparent, Red).IsTransparent);
            // ABI the renderers upload stays as it was (Mac CheckLayouts: Quad 136, Shadow 72 bytes).
            Assert.Equal(136, System.Runtime.CompilerServices.Unsafe.SizeOf<Quad>());
            Assert.Equal(72, System.Runtime.CompilerServices.Unsafe.SizeOf<Shadow>());
        });
        t.Test("pattern sizes are scaled to device px; opacity fades the pattern color", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Ui.Div().W(20).H(10).Bg(Backgrounds.Checkerboard(Red, 4)))
                .Child(Ui.Div().W(20).H(10).Opacity(0.5f).Bg(Backgrounds.PatternSlash(Blue, 1, 3)))
                .Child(Ui.Div().W(20).H(10).Bg(Background.LinearGradient(90, Red, Blue).WithColorSpace(ColorSpace.Oklab))), 100, 50, 2);
            Snapshot.Assert(s, """
                quad [0,0 40x20] bg=checker(#FF0000FF,8)
                quad [40,0 40x20] bg=slash(#0000FF80,2,6)
                quad [80,0 40x20] bg=grad-oklab(90,#FF0000FF@0,#0000FFFF@1)
                """);
        });
        t.Test("headless raster: checkerboard cells alternate from the element origin (odd cells painted)", () =>
        {
            var img = Cpu(() => Ui.Div().P(10).Child(Ui.Div().W(40).H(40).Bg(Backgrounds.Checkerboard(Blue, 10))));
            ColorNear(White, P(img, 15, 15), msg: "cell (0,0)");
            ColorNear(Blue, P(img, 25, 15), msg: "cell (1,0)");
            ColorNear(Blue, P(img, 15, 25), msg: "cell (0,1)");
            ColorNear(White, P(img, 25, 25), msg: "cell (1,1)");
            ColorNear(White, P(img, 55, 15), msg: "outside the element");
        });
        t.Test("headless raster: slash pattern draws '/' stripes (constant x + y), width and gap along x", () =>
        {
            var img = Cpu(() => Ui.Div().P(10).Child(Ui.Div().W(40).H(40).Bg(Backgrounds.PatternSlash(Blue, 4, 4))));
            ColorNear(Blue, P(img, 10, 10), msg: "stripe through the origin");
            ColorNear(White, P(img, 14, 10), msg: "gap half a period along x");
            ColorNear(Blue, P(img, 18, 10), msg: "next stripe one period along x");
            ColorNear(Blue, P(img, 10, 18), msg: "same stripe as (18,10): x + y equal");
            ColorNear(White, P(img, 18, 14), msg: "a '\\' step from the stripe is in the gap");
        });
        t.Test("headless raster: Oklab gradient black → white is darker at the middle than sRGB (L 0.5 → sRGB 0.39)", () =>
        {
            var g = Background.LinearGradient(90, Rgba.Black, Rgba.White);
            var img = Cpu(() => Ui.Div().Flex().FlexCol().Child(Ui.Div().W(200).H(20).Bg(g)).Child(Ui.Div().W(200).H(20).Bg(g.WithColorSpace(ColorSpace.Oklab))));
            var srgb = P(img, 100, 10); var ok = P(img, 100, 30);
            Assert.True(MathF.Abs(srgb.R - 0.5f) < 0.02f, $"sRGB mid {Snapshot.Hex(srgb)}");
            Assert.True(MathF.Abs(ok.R - 0.39f) < 0.02f && MathF.Abs(ok.R - ok.B) < 0.01f, $"Oklab mid {Snapshot.Hex(ok)} (expected about #636363)");
            ColorNear(Rgba.Black, P(img, 0, 30), 0.03f, "Oklab start");
            ColorNear(Rgba.White, P(img, 199, 30), 0.03f, "Oklab end");
        });
    });

    // Fonts laid out by the headless text system while rendering root (KnownFamilies simulates installed fonts when given).
    static List<Font> LaidOut(Func<IIntoElement> root, params string[] knownFamilies)
    {
        var cx = TestAppContext.New(new Size(300, 100));
        var hts = (HeadlessTextSystem)cx.Platform.TextSystem;
        if (knownFamilies.Length > 0) hts.KnownFamilies = new HashSet<string>(knownFamilies, StringComparer.OrdinalIgnoreCase);
        cx.OpenWindow((win, app) => app.New<FnView>(_ => new FnView((_, _, _) => root())));
        var fonts = hts.LaidOutFonts.Select(hts.FontFor).ToList();
        cx.Dispose();
        return fonts;
    }

    /// <summary>S #12 font features and fallbacks (model, cache key, style inheritance, headless resolution).</summary>
    public static void RegisterFonts(TestRegistry t) => t.Group("style-model-fonts", t =>
    {
        t.Test("FontFeatures: canonical order, last value wins, value equality, tag validation", () =>
        {
            var a = new FontFeatures(("ss01", 1), ("calt", 0));
            var b = new FontFeatures(("calt", 0), ("ss01", 1));
            Assert.Equal(a, b); Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.Equal("calt=0,ss01=1", a.ToString());
            Assert.Equal(false, a.IsEnabled("calt")); Assert.Equal(true, a.IsEnabled("ss01")); Assert.Equal(null, a.IsEnabled("liga"));
            Assert.Equal(0u, new FontFeatures(("calt", 1), ("calt", 0)).ValueOf("calt"));
            Assert.Equal(new FontFeatures(("calt", 0), ("ss01", 1), ("tnum", 1)), a.With("tnum", 1));
            Assert.True(FontFeatures.Empty.IsEmpty && !a.IsEmpty);
            Assert.Throws<ArgumentException>(() => new FontFeatures(("toolong", 1)));
            Assert.Throws<ArgumentException>(() => new FontFeatures(("ab", 1)));
        });
        t.Test("Font identity includes features and fallbacks (core font cache key and platform FontId)", () =>
        {
            var f1 = new Font("Inter") { Features = new FontFeatures(("calt", 0)) };
            var f2 = new Font("Inter") { Features = new FontFeatures(("calt", 0)) };
            var plain = new Font("Inter");
            var fb = new Font("Inter") { Fallbacks = FontFallbacks.FromFonts("Noto Sans", "Apple Color Emoji") };
            Assert.Equal(f1, f2); Assert.Equal(f1.GetHashCode(), f2.GetHashCode());
            Assert.False(f1.Equals(plain)); Assert.False(fb.Equals(plain));
            Assert.Equal(fb, new Font("Inter") { Fallbacks = new FontFallbacks("Noto Sans", "Apple Color Emoji") });
            Assert.False(fb.Equals(new Font("Inter") { Fallbacks = new FontFallbacks("Apple Color Emoji", "Noto Sans") }), "fallback order matters");
            var ts = new TextSystem(new HeadlessTextSystem());
            Assert.Equal(ts.ResolveFont(f1), ts.ResolveFont(f2));
            Assert.True(ts.ResolveFont(f1) != ts.ResolveFont(plain), "features give a distinct FontId");
            Assert.True(ts.ResolveFont(fb) != ts.ResolveFont(plain), "fallbacks give a distinct FontId");
        });
        t.Test("text style: features and fallbacks inherit to text, a nearer div overrides, highlights keep them", () =>
        {
            var tnum = new FontFeatures(("tnum", 1));
            var fonts = LaidOut(() => Ui.Div().FontFeatures(("tnum", 1)).FontFallbacks("Noto Sans")
                .Child(Ui.Div().Child("12"))
                .Child(Ui.Div().FontFeatures(("calt", 0)).Child("ab")));
            Assert.True(fonts.Any(f => f.Features.Equals(tnum) && f.Fallbacks is { } x && x.Families.SequenceEqual(["Noto Sans"])), "inherited: " + string.Join(" | ", fonts));
            Assert.True(fonts.Any(f => f.Features.Equals(new FontFeatures(("calt", 0))) && f.Fallbacks is not null), "override keeps fallbacks: " + string.Join(" | ", fonts));
            var hl = LaidOut(() => Ui.Div().FontFeatures(("ss02", 1)).Child(new StyledText("abcd").WithHighlights([(1, 3, new HighlightStyle(FontWeight: FontWeight.Bold))])));
            Assert.True(hl.Count >= 2 && hl.All(f => f.Features.Equals(new FontFeatures(("ss02", 1)))), "highlighted run keeps features: " + string.Join(" | ", hl));
            Assert.True(hl.Any(f => f.EffectiveWeight == FontWeight.Bold), "bold highlight run");
        });
        t.Test("Styled.Font(font) sets features and fallbacks too (upstream font())", () =>
        {
            var f = new Font("Menlo", FontWeight.Medium) { Features = new FontFeatures(("liga", 0)), Fallbacks = new FontFallbacks("Monaco") };
            var fonts = LaidOut(() => Ui.Div().Font(f).Child("x"));
            Assert.Equal(1, fonts.Count);
            Assert.Equal("Menlo", fonts[0].Family); Assert.Equal(f.Features, fonts[0].Features); Assert.Equal(f.Fallbacks, fonts[0].Fallbacks);
        });
        t.Test("headless fallback simulation: a missing family resolves to its first installed fallback, else the UI font", () =>
        {
            var fonts = LaidOut(() => Ui.Div().Flex()
                .Child(Ui.Div().FontFamily("Missing").FontFallbacks("AlsoMissing", "Known").Child("a"))
                .Child(Ui.Div().FontFamily("Missing").Child("b")), "Known");
            Assert.True(fonts.Any(f => f.Family == "Known"), string.Join(" | ", fonts));
            Assert.True(fonts.Any(f => f.Family == Font.SystemUi), string.Join(" | ", fonts));
            Assert.False(fonts.Any(f => f.Family == "Missing"), string.Join(" | ", fonts));
        });
    });

#if !GPX_MANAGED_TESTS
    /// <summary>GPU renderer checks of #7/#8, registered last (an unknown primitive kind can throw inside a renderer).</summary>
    public static void RegisterGpu(TestRegistry t) => t.Group("style-model-gpu", t =>
    {
        foreach (var gpu in new[] { "metal", "wgpu" })
        {
            void Register(string description, Func<IIntoElement> root, Action<RgbaImage> check)
            {
                string name = $"{gpu}: {description}";
                void Body() => Gaps.CheckPixels("B-style-7-8-12", () => Gpu(gpu, root), check);
                if (gpu == "metal" && !OperatingSystem.IsMacOS())
                    t.Skip(name, "macOS only: the metal lane is A's Metal OffscreenRenderer (gpx_native); the wgpu lane runs the same check here");
                else if (gpu == "wgpu") WgpuChecks.Native.Test(t, name, Body);
                else t.Test(name, Body);
            }
            Register("inset shadow paints the band and leaves the hole", () => InsetBox(new BoxShadow(Blue, default, 0, 10, Inset: true)), img =>
            {
                ColorNear(Red, P(img, 60, 40), msg: "hole");
                ColorNear(Blue, P(img, 14, 40), msg: "band");
                ColorNear(White, P(img, 5, 40), msg: "outside");
            });
            Register("checkerboard background", () => Ui.Div().P(10).Child(Ui.Div().W(40).H(40).Bg(Backgrounds.Checkerboard(Blue, 10))), img =>
            {
                ColorNear(White, P(img, 15, 15), msg: "cell (0,0)");
                ColorNear(Blue, P(img, 25, 15), msg: "cell (1,0)");
                ColorNear(White, P(img, 25, 25), msg: "cell (1,1)");
            });
            Register("slash pattern background", () => Ui.Div().P(10).Child(Ui.Div().W(40).H(40).Bg(Backgrounds.PatternSlash(Blue, 4, 4))), img =>
            {
                ColorNear(Blue, P(img, 10, 10), 0.1f, "stripe");
                ColorNear(White, P(img, 14, 10), 0.1f, "gap");
                ColorNear(Blue, P(img, 10, 18), 0.1f, "stripe (x + y equal)");
            });
            Register("Oklab gradient midpoint", () => Ui.Div().W(200).H(20).Bg(Background.LinearGradient(90, Rgba.Black, Rgba.White).WithColorSpace(ColorSpace.Oklab)), img =>
            {
                var mid = P(img, 100, 10);
                Assert.True(MathF.Abs(mid.R - 0.39f) < 0.03f, $"Oklab mid {Snapshot.Hex(mid)} (expected about #636363; sRGB would be #808080)");
            });
        }
    });

    static OffscreenRenderer? _metal; static WgpuRenderer? _wgpu;
    static RgbaImage Gpu(string gpu, Func<IIntoElement> root)
    {
        var scene = Scene(() => Ui.Div().SizeFull().Bg(White).Child(root()), 200, 120);
        if (gpu == "metal") return (_metal ??= new OffscreenRenderer()).RenderMetal(scene);
        return (_wgpu ??= WgpuRenderer.CreateOffscreen(new IntSize(200, 120), 1)).Render(scene);
    }
#endif
}
