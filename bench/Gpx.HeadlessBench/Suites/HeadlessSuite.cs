using Gpx.Headless;
using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// The headless platform's own work on a 1280x720 app-like frame (sidebar, toolbar, 60 cards with borders, shadows and
/// text): presenting a frame, rasterizing the presented scene to pixels, and PNG encode and decode of that picture.
/// </summary>
static class HeadlessSuite
{
    static readonly Size WindowSize = new(1280, 720);
    static readonly string[] Nav = Sample.Labels("Section ", 24);
    static readonly string[] Titles = Sample.Labels("Card ", 60);

    public static IEnumerable<Scenario> Scenarios()
    {
        yield return new Scenario("headless", "present-dashboard-full-frame", () =>
        {
            var stage = OpenDashboard();
            return stage.Run(stage.Refresh);
        });

        yield return new Scenario("headless", "present-dashboard-paint", () =>
        {
            var stage = OpenDashboard();
            return stage.Run(stage.RefreshPaint);
        });

        // The software raster of the last presented scene, as a screenshot test calls it.
        yield return new Scenario("headless", "capture-dashboard-1280x720", () =>
        {
            var stage = OpenDashboard();
            var cx = stage.Cx;
            var window = stage.Window;
            RgbaImage? last = null;
            return new ScenarioRun
            {
                Step = () => last = cx.Capture(window),
                CanonicalSteps = 1,
                Checksum = stage.Checksum,
                Detail = stage.Detail,
                Picture = () => last,
                Cleanup = () => { GC.KeepAlive(last); stage.Dispose(); },
            };
        }, divisor: 5);

        yield return new Scenario("headless", "png-encode-1280x720", () =>
        {
            var image = DashboardImage();
            byte[]? png = null;
            return new ScenarioRun
            {
                Step = () => png = HeadlessPng.Encode(image),
                CanonicalSteps = 1,
                // Encoded bytes may change with the compressor; the pixels a decode gives back may not.
                Checksum = () => RoundTrip(image, png!),
                Detail = () => $"png_bytes={png!.Length}",
            };
        });

        yield return new Scenario("headless", "png-decode-1280x720", () =>
        {
            var image = DashboardImage();
            byte[] png = HeadlessPng.Encode(image);
            DecodedImage? decoded = null;
            return new ScenarioRun
            {
                Step = () => decoded = HeadlessPng.Decode(png),
                CanonicalSteps = 1,
                Checksum = () => RoundTrip(image, png),
                Detail = () => $"png_bytes={png.Length} frames={decoded!.Frames.Count}",
            };
        });

        // What a screenshot test pays per picture: full frame, raster, PNG.
        yield return new Scenario("headless", "frame-capture-png-1280x720", () =>
        {
            var stage = OpenDashboard();
            var cx = stage.Cx;
            var window = stage.Window;
            byte[]? png = null;
            return stage.Run(() =>
            {
                stage.Refresh();
                png = HeadlessPng.Encode(cx.Capture(window) ?? throw new InvalidOperationException("no frame to capture"));
            }, canonicalSteps: 1, detail: () => $"png_bytes={png!.Length}", extra: () => PixelHash(Decode(png!)));
        }, divisor: 5);
    }

    static ulong PixelHash(RgbaImage image)
    {
        var h = Fnv64.New();
        h.Add(image.Width); h.Add(image.Height);
        h.Add(image.Pixels);
        return h.Value;
    }

    static RgbaImage Decode(byte[] png) => HeadlessPng.Decode(png)?.First ?? throw new ScenarioShapeException("the PNG did not decode");

    static ulong RoundTrip(RgbaImage image, byte[] png)
    {
        var back = Decode(png);
        if (back.Width != image.Width || back.Height != image.Height || !back.Pixels.AsSpan().SequenceEqual(image.Pixels))
            throw new ScenarioShapeException("PNG decode did not give back the encoded pixels");
        return PixelHash(back);
    }

    static RgbaImage DashboardImage()
    {
        using var stage = OpenDashboard();
        return stage.Cx.Capture(stage.Window) ?? throw new InvalidOperationException("no frame to capture");
    }

    static Stage OpenDashboard()
    {
        var stage = Stage.Open(WindowSize, static (_, _, _) => Dashboard());
        Expect.AtLeast(stage.Scene.Quads.Count, 60, "dashboard quads");
        Expect.AtLeast(stage.Scene.Shadows.Count, 60, "card shadows");
        Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 1000, "dashboard glyphs");
        return stage;
    }

    static IIntoElement Dashboard()
    {
        var sidebar = Div().Flex().FlexCol().W(200).HFull().P(8).Gap(2).Bg(Rgba.FromRgb(0x1f2430)).TextColor(Rgba.FromRgb(0xd8dee9)).TextSize(13);
        for (int i = 0; i < Nav.Length; i++)
        {
            var item = Div().H(24).Px(8).Flex().ItemsCenter().Rounded(4).Child(Nav[i]);
            if (i == 3) item.Bg(Rgba.FromRgb(0x3b4252));
            sidebar.Child(item);
        }

        var toolbar = Div().Flex().ItemsCenter().JustifyBetween().H(44).Px(12).BorderB(1).BorderColor(Rgba.FromRgb(0xd0d4dc)).Bg(Rgba.White)
            .Child(Div().TextSize(16).FontWeight(FontWeight.Bold).Child("Headless bench dashboard"))
            .Child(Div().Flex().Gap(6)
                .Child(Div().Px(10).H(26).Flex().ItemsCenter().Rounded(6).Bg(Rgba.FromRgb(0x2f6feb)).TextColor(Rgba.White).Child("Run"))
                .Child(Div().Px(10).H(26).Flex().ItemsCenter().Rounded(6).Border(1).BorderColor(Rgba.FromRgb(0xb0b6c0)).Child("Compare")));

        var grid = Div().Flex().FlexWrap().Gap(8).P(12);
        for (int i = 0; i < Titles.Length; i++)
            grid.Child(Div().Flex().FlexCol().W(110).H(70).P(6).Gap(3).Rounded(8).Border(1).BorderColor(Rgba.FromRgb(0xd0d4dc)).Bg(Rgba.White).ShadowMd()
                .Child(Div().Flex().ItemsCenter().JustifyBetween()
                    .Child(Div().FontWeight(FontWeight.Bold).Child(Titles[i]))
                    .Child(Div().Size(10).RoundedFull().Bg(Sample.Color(i))))
                .Child(Div().TextColor(Rgba.FromRgb(0x5c6370)).Child(Sample.Latin(i + 60_000, 14)))
                .Child(Div().H(6).WFull().Rounded(3).Bg(Rgba.FromRgb(0xe5e9f0)).Child(Div().H(6).W(8 + i * 3 / 2).Rounded(3).Bg(Sample.Color(i + 7, 0.8f)))));

        return Div().Flex().SizeFull().Bg(Rgba.FromRgb(0xf5f6f8)).TextSize(12)
            .Child(sidebar)
            .Child(Div().Flex().FlexCol().FlexGrow().HFull().OverflowHidden().Child(toolbar).Child(grid));
    }
}
