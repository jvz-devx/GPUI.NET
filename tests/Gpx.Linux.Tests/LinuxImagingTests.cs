using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Imaging;
using Gpx.Platform.Linux.Text;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class LinuxImagingTests
{
    // Generated red/blue halves (16x8) with one yellow detail at (4,4).
    // The interlaced PNG makes that detail transparent. The GIF is the same fixture as WIC's test.
    internal static readonly byte[] Indexed = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAABAAAAAIAgMAAAH6H6eSAAAACVBMVEX//wD/AAAAAP8loacsAAAAAXRSTlMAQObYZgAAABlJREFUCNdjSGBIYPBiiALC0FUYKHQVOgEARKgPsX/QHF8AAAAASUVORK5CYII=");
    internal static readonly byte[] Baseline = Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAEBAQEBAQEBAQEBAQECAgMCAgICAgQDAwIDBQQFBQUEBAQFBgcGBQUHBgQEBgkGBwgICAgIBQYJCgkICgcICAj/2wBDAQEBAQICAgQCAgQIBQQFCAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAj/wAARCAAIABADAREAAhEBAxEB/8QAFAABAAAAAAAAAAAAAAAAAAAACf/EABoQAAMBAQEBAAAAAAAAAAAAAAECAwQFAAb/xAAWAQEBAQAAAAAAAAAAAAAAAAALCQr/xAAbEQEBAQACAwAAAAAAAAAAAAABAhIDEQAEE//aAAwDAQACEQMRAD8AHKUuMeNvvff05/QLpgmXKmRGz2zlKm1KXNAyUVlzBZibhxShLzM1WsnLvn+8zMny6rt06K7nITlERpqmhlJCa0sb6+Tk9k9mJmJeFmtVpKKGcBGUqaG2qbllmQm9rA6eVb8Ns8//2Q==");
    internal static readonly byte[] Progressive = Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAEBAQEBAQEBAQEBAQECAgMCAgICAgQDAwIDBQQFBQUEBAQFBgcGBQUHBgQEBgkGBwgICAgIBQYJCgkICgcICAj/2wBDAQEBAQICAgQCAgQIBQQFCAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAj/wgARCAAIABADAREAAhEBAxEB/8QAFAABAAAAAAAAAAAAAAAAAAAACP/EABYBAQEBAAAAAAAAAAAAAAAAAAoICf/aAAwDAQACEAMQAAABHEm76jpVxtv/xAAXEAEAAwAAAAAAAAAAAAAAAAABAAMT/9oACAEBAAEFAgpxn//EABsRAAMAAgMAAAAAAAAAAAAAAAERIQACAxIT/9oACAEDAQE/AdtuT0AAHRFl1xRUGssJCFzP/8QAHBEAAwABBQAAAAAAAAAAAAAAAREhAAISIkFx/9oACAECAQE/ASde8ADje64ovWXJC5n/xAAfEAABAwMFAAAAAAAAAAAAAAABAhESACExAwQiMkH/2gAIAQEABj8CWSvUG4kIpjxKbuSXz1s3pw16/8QAFxABAQEBAAAAAAAAAAAAAAAAARExEP/aAAgBAQABPyGB8EyxakBIpdIHH//aAAwDAQACAAMAAAAQ4//EABcRAQEBAQAAAAAAAAAAAAAAAAERECH/2gAIAQMBAT8QC5LoABiWALRkBW5//8QAFxEBAQEBAAAAAAAAAAAAAAAAAREQIf/aAAgBAgEBPxCeHNNRUCgiKQKAUOf/xAAVEAEBAAAAAAAAAAAAAAAAAAABEP/aAAgBAQABPxB7+OcHRAhASi0H/9k=");
    internal static readonly byte[] StaticWebP = Convert.FromBase64String("UklGRi4AAABXRUJQVlA4TCEAAAAvD8ABABcw//MvICjyf7T5D24CAgHCJP83FiL6PwgKo2sA");
    internal static readonly byte[] AnimatedWebP = Convert.FromBase64String("UklGRpYAAABXRUJQVlA4WAoAAAACAAAADwAABwAAQU5JTQYAAAD/////AABBTk1GOgAAAAAAAAAAAA8AAAcAAEYAAAJWUDhMIQAAAC8PwAEAFzD/8y8gKPJ/tPkPbgICAcIk/zcWIvo/CAqjawBBTk1GKAAAAAAAAAAAAA8AAAcAAL4AAABWUDhMDwAAAC8PwAEAB1DAiP4HIqL/AQA=");
    internal static readonly byte[] Gif = Convert.FromBase64String("R0lGODlhAgACAPEAAP8AAAD/AAAA/////yH/C05FVFNDQVBFMi4wAwEAAAAh+QQFCgADACwAAAAAAgACAAACBARDcQUAIfkEBBQAAAAsAQABAAEAAQAAAgJcAQA7");
    internal static readonly byte[] Svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 16 8'><g opacity='.5'><path d='M0 0h8v8H0z' fill='#ff0080'/></g></svg>"u8.ToArray();
    const string PlatformId = "imaging/platform/PNG JPEG GIF and WebP through IPlatform";
    const string ImgId = "imaging/window/img renders asynchronously decoded pixels";
    const string SvgId = "imaging/window/svg applies tint to the alpha mask";
    const string FontIdName = "text/fallback/app list wins over fontconfig";

    public static void Register(TestRegistry t)
    {
        t.Test("imaging/headless/img paints the Linux decoder output", () => CheckHeadless(svg: false));
        t.Test("imaging/decode/indexed Adam7 PNG with transparency", () => CheckIndexed(Assert.NotNull(LinuxImages.Decode(Indexed)).First));
        t.Test("imaging/decode/baseline and progressive JPEG preserve the colour detail", () =>
        {
            foreach (var bytes in new[] { Baseline, Progressive })
            {
                var image = Assert.NotNull(LinuxImages.Decode(bytes)).First;
                CheckHalves(image, 12);
                Pixel(image, 4, 4, 255, 255, 0, 255, 12);
            }
        });
        t.Test("imaging/decode/JPEG applies EXIF orientation", () =>
        {
            // APP1 with little-endian TIFF orientation 6 (90 degrees clockwise).
            byte[] app1 = Convert.FromHexString("FFE1002245786966000049492A0008000000010012010300010000000600000000000000");
            byte[] oriented = [.. Baseline.AsSpan(0, 2), .. app1, .. Baseline.AsSpan(2)];
            var image = Assert.NotNull(LinuxImages.Decode(oriented)).First;
            Assert.Equal(8, image.Width); Assert.Equal(16, image.Height);
            Pixel(image, 3, 4, 255, 255, 0, 255, 12);
            Pixel(image, 1, 13, 0, 0, 255, 255, 12);
        });
        // Found by the zero-screen property: codes completed inside the final data byte were dropped.
        t.Test("regress/gif-lzw: every code before the end code decodes, including codes left in the last byte", () =>
            Prop.ForAll(g => { int min = g.Int(2, 8); return (Min: min, Indices: g.List(0, 40, s => s.Int(0, (1 << min) - 1))); }, c =>
                Assert.SequenceEqual(c.Indices.Select(i => (byte)i), GifDecoder.Lzw(Lzw(c.Min, c.Indices), c.Min, c.Indices.Count))));
        // GifDecoder comment: a 0x0 logical screen (seen in the wild) takes the first frame's extent.
        t.Test("regress/gif: a zero logical screen dimension grows the canvas to hold the whole first frame", () =>
            Prop.ForAll(g => (W: g.Pick(0, g.Int(0, 6)), H: g.Pick(0, g.Int(0, 6)), X: g.Int(0, 4), Y: g.Int(0, 4),
                Pixels: g.List(1, 6, s => s.List(1, 6, r => r.Int(0, 3)))), c =>
            {
                int fw = c.Pixels.Max(row => row.Count), fh = c.Pixels.Count;
                int At(int x, int y) => x < c.Pixels[y].Count ? c.Pixels[y][x] : 0;
                byte[] palette = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120];
                var image = Assert.NotNull(LinuxImages.Decode(OneFrameGif(c.W, c.H, c.X, c.Y, fw, fh, At, palette))).First;
                bool grow = c.W == 0 || c.H == 0;
                Assert.Equal((grow ? Math.Max(c.W, c.X + fw) : c.W, grow ? Math.Max(c.H, c.Y + fh) : c.H), (image.Width, image.Height));
                for (int y = 0; y < fh && grow; y++)
                    for (int x = 0; x < fw; x++)
                        Pixel(image, c.X + x, c.Y + y, palette[At(x, y) * 3], palette[At(x, y) * 3 + 1], palette[At(x, y) * 3 + 2], 255);
            }));
        t.Test("imaging/decode/GIF composites partial frames and keeps delays", () => CheckGif(Assert.NotNull(LinuxImages.Decode(Gif))));
        t.Test("imaging/decode/GIF restores the previous canvas and clears only the disposed rectangle", () =>
        {
            // Three green pixels; temporary red in the middle; blue on the right, disposed to clear; red on the left.
            var gif = Convert.FromBase64String("R0lGODlhAwABAIEAAAAAAAD/AP8AAAAA/yH5BAQBAAAALAAAAAADAAEAAAIDDMMUACH5BAwBAAAALAEAAAABAAEAAAICVAEAIfkECAEAAAAsAgAAAAEAAQAAAgJcAQAh+QQEAQAAACwAAAAAAQABAAACAlQBADs=");
            var frames = Assert.NotNull(LinuxImages.Decode(gif)).Frames;
            Assert.Equal(4, frames.Count);
            Pixel(frames[1].Image, 1, 0, 255, 0, 0, 255);
            Pixel(frames[2].Image, 1, 0, 0, 255, 0, 255);
            Pixel(frames[2].Image, 2, 0, 0, 0, 255, 255);
            Pixel(frames[3].Image, 0, 0, 255, 0, 0, 255);
            Pixel(frames[3].Image, 1, 0, 0, 255, 0, 255);
            Pixel(frames[3].Image, 2, 0, 0, 0, 0, 0);
        });
        // R12-ARCH: PngDecoder and HeadlessPng share the row unfilter and CRC; the two decoders must agree with the source pixels
        // on every filter, colour type and bytes-per-pixel they both read.
        t.Test("imaging/decode/PNG decoder agrees with HeadlessPng on random filtered 8-bit images", () =>
            Prop.ForAll(g => (W: g.Int(1, 24), H: g.Int(1, 12), ColorType: g.Pick(0, 2, 4, 6), Filter: g.Int(0, 5), Seed: g.Int(0, int.MaxValue)), c =>
            {
                int channels = c.ColorType switch { 0 => 1, 2 => 3, 4 => 2, _ => 4 };
                var samples = new byte[c.W * c.H * channels];
                new Random(c.Seed).NextBytes(samples);
                var png = FilteredPng(c.W, c.H, c.ColorType, channels, samples, y => c.Filter == 5 ? (y + c.Seed) % 5 : c.Filter);
                var linux = Assert.NotNull(PngDecoder.Decode(png), "PngDecoder");
                var headless = Assert.NotNull(HeadlessPng.Decode(png), "HeadlessPng").First;
                Assert.Equal((c.W, c.H), (linux.Width, linux.Height));
                Assert.SequenceEqual(headless.Pixels, linux.Pixels, "the two decoders");
                for (int i = 0, o = 0; i < samples.Length; i += channels, o += 4)
                {
                    bool gray = c.ColorType is 0 or 4;
                    Assert.Equal(samples[i], linux.Pixels[o]);
                    Assert.Equal(samples[gray ? i : i + 2], linux.Pixels[o + 2]);
                    Assert.Equal(c.ColorType switch { 4 => samples[i + 1], 6 => samples[i + 3], _ => (byte)255 }, linux.Pixels[o + 3]);
                }
            }, cases: 120));

        t.Test("imaging/decode/empty malformed and oversized inputs return null", () =>
        {
            Assert.Null(LinuxImages.Decode([]));
            Assert.Null(LinuxImages.Decode("GIF89a"u8));
            Assert.Null(LinuxImages.Decode(Baseline.AsSpan(0, Baseline.Length / 2)));
            Assert.Null(LinuxImages.Decode(Indexed.AsSpan(0, Indexed.Length - 12)));
            byte[] badCrc = (byte[])Indexed.Clone();
            badCrc[29] ^= 1;
            Assert.Null(LinuxImages.Decode(badCrc));
            byte[] large = (byte[])Gif.Clone();
            large.AsSpan(6, 4).Fill(255);
            Assert.Null(LinuxImages.Decode(large));
            byte[] badFrame = (byte[])Gif.Clone();
            badFrame.AsSpan(Array.IndexOf(badFrame, (byte)0x2c) + 5, 4).Fill(255);
            Assert.Null(LinuxImages.Decode(badFrame));
        });

        t.Test("text/fallback/primary ordered and continuing grapheme spans", () =>
        {
            static bool Covers(int font, int cp) => font switch
            {
                0 => cp == 'é', 1 => cp == '中', 2 => cp is '中' or '日', _ => false,
            };
            int Select(char cp, int active = -1) => AppFontCascade.Select(0, active, cp, [1, 2], Covers);
            Assert.Equal(1, Select('中'));
            Assert.Equal(2, Select('日'));
            Assert.Equal(2, Select('中', 2));
            Assert.Equal(-1, Select('é', 2));
            Assert.Equal(-1, Select('A', 2));
            Assert.Equal(-1, Select('界', 2));
        });

        const string webp = "imaging/native/WebP static and animated canvases and timestamps";
        const string svg = "imaging/native/SVG viewBox and affine transform preserve straight RGBA";
        const string missing = "imaging/optional/missing WebP and SVG libraries return null";
        if (Environment.GetEnvironmentVariable("GPX_TEST_MISSING_IMAGE_LIBS") == "1")
            t.Test(missing, () =>
            {
                Assert.Null(LinuxImages.Decode(StaticWebP));
                Assert.Null(LinuxImages.Decode(AnimatedWebP));
                Assert.Null(LinuxSvg.Render(Svg, new IntSize(16, 8), TransformationMatrix.Scaling(16, 8)));
                CheckIndexed(Assert.NotNull(LinuxImages.Decode(Indexed)).First);
            });
        else t.Skip(missing, "run in an isolated process with the two library overrides pointing to absent files");

        if (OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("GPX_WEBPDEMUX_LIB") is not null)
            t.Test(webp, () => CheckWebP(LinuxImages.Decode(StaticWebP), LinuxImages.Decode(AnimatedWebP)));
        else t.Skip(webp, "Linux libwebp and libwebpdemux, or explicit local ABI test libraries");
        if (OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("GPX_RSVG_LIB") is not null)
        {
            t.Test(svg, CheckSvg);
            t.Test("imaging/headless/svg paints the librsvg mask with the element tint", () => CheckHeadless(svg: true));
        }
        else
        {
            const string why = "Linux librsvg and Cairo, or an explicit local ABI test library";
            t.Skip(svg, why);
            t.Skip("imaging/headless/svg paints the librsvg mask with the element tint", why);
        }

        if (OperatingSystem.IsLinux())
        {
            t.Test(FontIdName, CheckFonts);
            t.DesktopTest(PlatformId, CheckPlatform);
            t.DesktopTest(ImgId, CheckImageWindow);
            t.DesktopTest(SvgId, CheckSvgWindow);
        }
        else
        {
            t.Skip(FontIdName, "Linux fontconfig and FreeType");
            foreach (string name in new[] { PlatformId, ImgId, SvgId }) t.Skip(name, "requires a Linux desktop");
        }
    }

    static void CheckIndexed(RgbaImage image)
    {
        CheckHalves(image, 0);
        Assert.Equal(0f, image.GetPixel(4, 4).A);
    }

    static void CheckHalves(RgbaImage image, int tolerance)
    {
        Assert.Equal(16, image.Width); Assert.Equal(8, image.Height);
        Pixel(image, 1, 2, 255, 0, 0, 255, tolerance);
        Pixel(image, 13, 6, 0, 0, 255, 255, tolerance);
    }

    static void Pixel(RgbaImage image, int x, int y, byte red, byte green, byte blue, byte alpha, int tolerance = 0)
    {
        byte[] expected = [red, green, blue, alpha];
        var pixel = image.Pixels.AsSpan((y * image.Width + x) * 4, 4);
        for (int i = 0; i < 4; i++)
            Assert.Near(expected[i], pixel[i], tolerance, $"({x},{y}), channel {i}");
    }

    // One frame with a four-colour global table.
    static byte[] OneFrameGif(int w, int h, int x, int y, int fw, int fh, Func<int, int, int> index, byte[] palette)
    {
        var bytes = new List<byte>("GIF89a"u8.ToArray()) { (byte)w, (byte)(w >> 8), (byte)h, (byte)(h >> 8), 0x81, 0, 0 };
        bytes.AddRange(palette);
        bytes.AddRange([0x2C, (byte)x, 0, (byte)y, 0, (byte)fw, 0, (byte)fh, 0, 0, 2]);
        var data = Lzw(2, Enumerable.Range(0, fw * fh).Select(i => index(i % fw, i / fw)));
        foreach (var block in data.Chunk(255)) { bytes.Add((byte)block.Length); bytes.AddRange(block); }
        bytes.AddRange([0, 0x3B]);
        return [.. bytes];
    }

    // GIF LZW with a clear code before every index, so every code is minCode + 1 bits wide; ends with the end code.
    static byte[] Lzw(int minCode, IEnumerable<int> indices)
    {
        int clear = 1 << minCode, width = minCode + 1;
        int[] codes = [.. indices.SelectMany(index => new[] { clear, index }), clear + 1];
        var data = new byte[(codes.Length * width + 7) / 8];
        for (int i = 0; i < codes.Length * width; i++)
            if ((codes[i / width] >> (i % width) & 1) != 0) data[i / 8] |= (byte)(1 << (i % 8));
        return data;
    }

    static void CheckGif(DecodedImage image)
    {
        Assert.Equal(2, image.Frames.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(100), image.Frames[0].Delay);
        Assert.Equal(TimeSpan.FromMilliseconds(200), image.Frames[1].Delay);
        Pixel(image.First, 1, 1, 0, 0, 0, 0);
        Pixel(image.Frames[1].Image, 0, 1, 0, 0, 255, 255);
        Pixel(image.Frames[1].Image, 1, 1, 255, 255, 255, 255);
    }

    static void CheckWebP(DecodedImage? still, DecodedImage? animated)
    {
        CheckHalves(Assert.NotNull(still, "libwebp static decode").First, 0);
        var frames = Assert.NotNull(animated, "libwebpdemux animation decode").Frames;
        Assert.Equal(2, frames.Count);
        CheckHalves(frames[0].Image, 0);
        Pixel(frames[1].Image, 1, 1, 0, 128, 0, 255);
        Assert.Equal(TimeSpan.FromMilliseconds(70), frames[0].Delay);
        Assert.Equal(TimeSpan.FromMilliseconds(190), frames[1].Delay);
    }

    static void CheckSvg()
    {
        var size = new IntSize(24, 16);
        var image = Assert.NotNull(LinuxSvg.Render(Svg, size, TransformationMatrix.Scaling(24, 16)), "librsvg raster");
        Pixel(image, 2, 14, 255, 0, 128, 128, 2);
        Pixel(image, 18, 8, 0, 0, 0, 0);
        var turn = Assert.NotNull(LinuxSvg.Render(Svg, size, new TransformationMatrix(0, -12, 12, 0, 18, 2)));
        Pixel(turn, 9, 4, 255, 0, 128, 128, 2);
        Pixel(turn, 9, 12, 0, 0, 0, 0);
        Assert.Null(LinuxSvg.Render("bad"u8, size, TransformationMatrix.Identity));
        Assert.Null(LinuxSvg.Render(Svg, new IntSize(0, 5), TransformationMatrix.Identity));
    }

    [SupportedOSPlatform("linux")]
    static void CheckPlatform()
    {
        using var platform = new LinuxPlatform();
        IPlatformBackend decoder = platform;
        CheckIndexed(Assert.NotNull(decoder.DecodeImage(Indexed)).First);
        CheckHalves(Assert.NotNull(decoder.DecodeImage(Progressive)).First, 12);
        CheckGif(Assert.NotNull(decoder.DecodeImage(Gif)));
        CheckWebP(decoder.DecodeImage(StaticWebP), decoder.DecodeImage(AnimatedWebP));
        Assert.Null(decoder.DecodeImage("unknown"u8));
    }

    [SupportedOSPlatform("linux")]
    static void CheckFonts()
    {
        using var ts = new LinuxTextSystem();
        const string han = "中";
        var primary = new Font("DejaVu Sans");
        var plain = ts.ResolveFont(primary);
        Assert.Null(ts.GlyphForChar(plain, han[0]));
        FontId Shape(FontId id, string text) => ts.LayoutLine(text, 16, [new FontRun(text.Length, id)]).Runs.Single().FontId;
        var system = Shape(plain, han);
        var candidates = ts.AllFontNames().Where(n => n.Contains("CJK", StringComparison.OrdinalIgnoreCase))
            .Select(n => (Name: n, Id: ts.ResolveFont(new Font(n))))
            .Where(f => f.Id != system && ts.GlyphForChar(f.Id, han[0]) is not null)
            .DistinctBy(f => f.Id).Take(2).ToArray();
        Assert.Equal(2, candidates.Length, "two distinct installed CJK families besides the default");
        var a = candidates[0]; var b = candidates[1];
        FontId Variant(params string[] list) => ts.ResolveFont(primary with { Fallbacks = new FontFallbacks(list) });
        var ab = Variant("GPX missing family", a.Name, b.Name);
        var ba = Variant(b.Name, a.Name);
        Assert.NotEqual(ab, ba); Assert.NotEqual(plain, ab);
        Assert.Equal(ab, Variant("GPX missing family", a.Name, b.Name));
        Assert.Equal(a.Id, Shape(ab, han)); Assert.Equal(b.Id, Shape(ba, han));
        Assert.Equal(ab, Shape(ab, "A"));
        Assert.Equal(system, Shape(Variant("GPX missing family"), han));
        Assert.Equal(system, Shape(plain, han), "a separately resolved list cannot change the plain font");
        Console.WriteLine($"fontconfig {ts.Describe(system).Family}; ordered cascades {a.Name}, {b.Name}");
    }

    sealed class Sample(bool svg) : IRender<Sample>
    {
        readonly ImageSource _image = ImageSource.Bytes("L5-indexed", Indexed);
        public IIntoElement Render(Window window, Context<Sample> cx) => Ui.Div().Size(64).Bg(Rgba.Black)
            .Child(svg ? (IIntoElement)Ui.Svg().Source("L5-mask", Svg).Size(32).TextColor(Rgba.FromRgb(0x00ff00))
                       : Ui.Img(_image).W(Units.Px(32)).H(Units.Px(16)));
    }

    static void CheckHeadless(bool svg)
    {
        // A compositor may give the 64 x 64 fixture a larger viewport.
        using var cx = TestAppContext.New(new Size(128, 96), 1);
        cx.Platform.ImageDecoder = bytes => LinuxImages.Decode(bytes);
        cx.Platform.SvgRasterizer = (bytes, size) => LinuxSvg.Render(bytes, size, TransformationMatrix.Scaling(size.Width, size.Height));
        var window = cx.OpenWindow(() => new Sample(svg));
        cx.RunUntilParked();
        CheckSamples(Assert.NotNull(cx.Capture(window.Window)), svg, 1);
    }

    static void CheckSamples(RgbaImage image, bool svg, float scale)
    {
        int S(int p) => (int)(p * scale);
        if (svg)
        {
            Pixel(image, S(3), S(10), 0, 128, 0, 255, 3);
            Pixel(image, S(25), S(10), 0, 0, 0, 255);
        }
        else
        {
            Pixel(image, S(3), S(3), 255, 0, 0, 255, 2);
            Pixel(image, S(26), S(6), 0, 0, 255, 255, 2);
        }
    }

    [SupportedOSPlatform("linux")]
    static void CheckImageWindow() => CheckWindow(svg: false);

    [SupportedOSPlatform("linux")]
    static void CheckSvgWindow() => CheckWindow(svg: true);

    [SupportedOSPlatform("linux")]
    static void CheckWindow(bool svg)
    {
        int handles = WaylandDispatch.ActiveHandleCount;
        var previousContext = SynchronizationContext.Current;
        bool passed = false;
        string? failure = null;
        try
        {
            using var platform = new LinuxPlatform();
            Application.New(platform).Run(cx =>
            {
                cx.OpenWindow(new WindowOptions
                {
                    Focus = false,
                    Show = platform.Name == "linux-wayland", // The initial commit requests the Wayland configure.
                    Bounds = new Bounds(0, 0, 64, 64),
                    Renderer = RendererPreference.CoreGraphics, // Selects the Linux software renderer.
                }, (w, c) => c.New<Sample>(_ => new Sample(svg)));
                var window = platform.LastOpenedPlatformWindow ?? throw new InvalidOperationException("no Linux window opened");
                var clock = Stopwatch.StartNew();
                void Inspect()
                {
                    try
                    {
                        var img = window switch
                        {
                            WaylandWindow wl => wl.CaptureFrame(),
                            X11Window x11 => x11.CaptureFrame(),
                            _ => throw new InvalidOperationException($"Unexpected Linux window type {window.GetType().Name}"),
                        };
                        if (img is not null)
                        {
                            CheckSamples(img, svg, window.ScaleFactor);
                            passed = true;
                        }
                    }
                    catch (AssertionException e) { failure = e.Message; }
                    catch (Exception e) { failure = e.ToString(); cx.Quit(); return; }
                    if (passed || clock.Elapsed.TotalSeconds > 5) cx.Quit();
                    else platform.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(25), Inspect);
                }
                platform.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(25), Inspect);
            });
            Assert.Equal(0, platform.OpenX11Windows.Count);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
        Assert.Equal(handles, WaylandDispatch.ActiveHandleCount);
        Assert.True(passed, failure ?? "no rendered frame within 5 seconds");
    }
    // A PNG with the given filter per row and bitwise CRCs, written straight from the PNG specification.
    static byte[] FilteredPng(int w, int h, int colorType, int channels, byte[] samples, Func<int, int> filterForRow)
    {
        int stride = w * channels;
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var hdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(hdr, w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(hdr.AsSpan(4), h);
        hdr[8] = 8; hdr[9] = (byte)colorType;
        Chunk(ms, "IHDR"u8, hdr);
        using var raw = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(raw, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            var line = new byte[stride + 1];
            for (int y = 0; y < h; y++)
            {
                int f = filterForRow(y);
                line[0] = (byte)f;
                for (int i = 0; i < stride; i++)
                {
                    int a = i >= channels ? samples[y * stride + i - channels] : 0, b = y > 0 ? samples[(y - 1) * stride + i] : 0,
                        c = i >= channels && y > 0 ? samples[(y - 1) * stride + i - channels] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    int predicted = f switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => pa <= pb && pa <= pc ? a : pb <= pc ? b : c, _ => 0 };
                    line[i + 1] = (byte)(samples[y * stride + i] - predicted);
                }
                z.Write(line);
            }
        }
        Chunk(ms, "IDAT"u8, raw.ToArray());
        Chunk(ms, "IEND"u8, []);
        return ms.ToArray();

        static void Chunk(Stream s, ReadOnlySpan<byte> type, byte[] body)
        {
            var typed = new byte[4 + body.Length];
            type.CopyTo(typed); body.CopyTo(typed, 4);
            uint crc = 0xFFFFFFFF;
            foreach (byte x in typed) { crc ^= x; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1; }
            Span<byte> word = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(word, body.Length);
            s.Write(word); s.Write(typed);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
            s.Write(word);
        }
    }
}
