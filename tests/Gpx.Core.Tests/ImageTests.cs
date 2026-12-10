using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.13 (B part): Img / Svg elements, image cache, object-fit, animated frames, assets. Headless decodes PNG with its own
// small decoder; SVG rasterization is faked (headless has no SVG renderer), so these test core behavior, not platform decoding.
static class ImageTests
{
    sealed class FakeHttp(byte[] body) : IHttpClient
    {
        public readonly List<string> Requests = [];
        public Task<byte[]> GetBytesAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            lock (Requests) Requests.Add(uri.AbsoluteUri);
            return uri.AbsolutePath.EndsWith("missing.png") ? Task.FromException<byte[]>(new HttpRequestException("404 (Not Found)")) : Task.FromResult(body);
        }
    }

    static readonly Rgba Red = Rgba.FromRgb(0xff0000), Blue = Rgba.FromRgb(0x0000ff), Green = Rgba.FromRgb(0x00ff00);
    static bool Is(Rgba c, Rgba want) => MathF.Abs(c.R - want.R) < 0.03f && MathF.Abs(c.G - want.G) < 0.03f && MathF.Abs(c.B - want.B) < 0.03f;

    /// <summary>w×h image: left half red, right half blue.</summary>
    static RgbaImage Halves(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int i = (y * w + x) * 4; bool left = x < w / 2;
            px[i] = (byte)(left ? 255 : 0); px[i + 2] = (byte)(left ? 0 : 255); px[i + 3] = 255;
        }
        return new RgbaImage(w, h, px);
    }
    static RgbaImage SolidImg(int w, int h, Rgba c)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = (byte)(c.R * 255); px[i + 1] = (byte)(c.G * 255); px[i + 2] = (byte)(c.B * 255); px[i + 3] = 255; }
        return new RgbaImage(w, h, px);
    }

    public static void Register(TestRegistry t) => t.Group("image", t =>
    {
        t.Test("img: http(s) URLs load through App.HttpClient (string converts to Uri); no client → failed with a fix; errors become the image error", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var png = HeadlessPng.Encode(SolidImg(8, 4, Red));
            var client = new FakeHttp(png);
            var src = (ImageSource)"https://example.test/a.png";
            Assert.Equal("uri:https://example.test/a.png", src.ToString(), "a URL string becomes a Uri source");
            Assert.Equal("path:icons/a.png", ((ImageSource)"icons/a.png").ToString(), "anything else stays a path");
#pragma warning disable GPX0103 // the test checks the runtime rejection
            Assert.Throws<ArgumentException>(() => ImageSource.Uri("ftp://example.test/a.png"));
#pragma warning restore GPX0103
            // No client configured: the load fails with a message that names the fix.
            cx.App.PreloadImage(src); cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Failed, cx.App.ImageState(src));
            Assert.True(cx.App.ImageError(src)!.Contains("HttpClient"), cx.App.ImageError(src)!);
            cx.App.DropImage(src);
            cx.App.HttpClient = client;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(100).Bg(Rgba.White).Child(Ui.Img(src))));
            cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(src));
            Assert.SequenceEqual(new[] { "https://example.test/a.png" }, client.Requests);
            var img = cx.Capture(h.Window)!;
            Assert.True(Is(img.GetPixel(2, 2), Red) && Is(img.GetPixel(10, 2), Rgba.White), "8x4 image at its natural size");
            // A second element with the same URL does not fetch again; a failing fetch reports the client's message.
            cx.App.PreloadImage("https://example.test/a.png"); cx.RunUntilParked();
            Assert.Equal(1, client.Requests.Count, "cached by URL");
            var bad = ImageSource.Uri("https://example.test/missing.png");
            cx.App.PreloadImage(bad); cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Failed, cx.App.ImageState(bad));
            Assert.True(cx.App.ImageError(bad)!.Contains("404"), cx.App.ImageError(bad)!);
        });

        t.Test("img: decodes in the background, shows loading content first, then the image at its natural size; one load per source", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            int decodes = 0;
            cx.Platform.ImageDecoder = bytes => { Interlocked.Increment(ref decodes); return HeadlessPng.Decode(bytes); };
            var png = HeadlessPng.Encode(Halves(20, 10));
            Assert.Equal(20, HeadlessPng.Decode(png)!.First.Width, "PNG round trip");
            var src = ImageSource.Bytes("halves", png);
            var states = new List<ImageLoadState>();
            var h = cx.OpenWindow(() => new FnView((v, w, c) =>
            {
                states.Add(c.ImageState(src));
                return Ui.Div().Size(100).Bg(Rgba.White).Flex().FlexCol()
                    .Child(Ui.Img(src).WithLoading(() => Ui.Div().Size(10).Bg(Green)))
                    .Child(Ui.Img(src));
            }));
            Assert.Equal(ImageLoadState.None, states[0], "first render requests the image");
            Assert.Equal(ImageLoadState.Loaded, states[^1]);
            Assert.True(states.Count >= 2, "re-rendered when the image arrived");
            Assert.Equal(1, decodes, "two Img elements, one decode");
            Assert.Equal(1, cx.App.CachedImageCount);
            var img = cx.Capture(h.Window)!;
            Assert.True(Is(img.GetPixel(5, 5), Red) && Is(img.GetPixel(15, 5), Blue), "natural size 20x10, left red / right blue");
            Assert.True(Is(img.GetPixel(25, 5), Rgba.White), "nothing past the natural width");
            Assert.True(Is(img.GetPixel(15, 15), Blue), "second Img stacked below (10 px tall)");
        });

        t.Test("object-fit geometry; width-only sizing keeps the aspect ratio; cover clips; grayscale; rounded corners", () =>
        {
            var b = new Bounds(Point.Zero, new Size(100, 50));
            var img = new Size(20, 20);
            Assert.Equal(new Bounds(new Point(25, 0), new Size(50, 50)), ObjectFit.Contain.Fit(b, img));
            Assert.Equal(new Bounds(new Point(0, -25), new Size(100, 100)), ObjectFit.Cover.Fit(b, img));
            Assert.Equal(b, ObjectFit.Fill.Fit(b, img));
            Assert.Equal(new Bounds(new Point(40, 15), new Size(20, 20)), ObjectFit.ScaleDown.Fit(b, img));
            Assert.Equal(new Bounds(new Point(40, 15), new Size(20, 20)), ObjectFit.None.Fit(b, img));
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var src = ImageSource.Image(Halves(20, 10), "halves");
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(100).Bg(Rgba.White).Flex().FlexCol().ItemsStart()
                .Child(Ui.Img(src).W(Units.Px(40)))                                              // 40x20 by aspect ratio
                .Child(Ui.Img(src).Size(20).ObjectFit(ObjectFit.Cover))                          // 40x20 scaled, clipped to 20x20
                .Child(Ui.Img(src).W(Units.Px(20)).H(Units.Px(10)).Grayscale())
                .Child(Ui.Img(ImageSource.Image(SolidImg(20, 20, Red), "red")).Size(20).Rounded(Units.Px(10)))));
            var cap = cx.Capture(h.Window)!;
            Assert.True(Is(cap.GetPixel(10, 15), Red) && Is(cap.GetPixel(30, 15), Blue), "40 wide, 20 tall");
            Assert.True(Is(cap.GetPixel(5, 30), Red) && Is(cap.GetPixel(15, 30), Blue), "cover: red/blue split at the middle of the 20 px box");
            Assert.True(Is(cap.GetPixel(25, 30), Rgba.White), "cover is clipped to the element");
            var gray = cap.GetPixel(5, 45);
            Assert.True(MathF.Abs(gray.R - gray.G) < 0.02f && MathF.Abs(gray.G - gray.B) < 0.02f && gray.R < 0.9f, "grayscale " + gray);
            Assert.True(Is(cap.GetPixel(10, 60), Red), "rounded image center");
            Assert.True(Is(cap.GetPixel(1, 51), Rgba.White), "rounded corner cut");
        });

        t.Test("failed load shows the fallback and reports why; Path reads App.AssetSource; DropImage loads again", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var assets = new MemoryAssetSource().Add("icons/logo.png", HeadlessPng.Encode(SolidImg(10, 10, Blue)));
            cx.App.AssetSource = assets;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(100).Bg(Rgba.White).Flex()
                .Child(Ui.Img("icons/missing.png").Size(20).WithFallback(() => Ui.Div().Size(20).Bg(Green)))
                .Child(Ui.Img("icons/logo.png"))));
            var cap = cx.Capture(h.Window)!;
            Assert.True(Is(cap.GetPixel(10, 10), Green), "fallback");
            Assert.True(Is(cap.GetPixel(25, 5), Blue), "asset image");
            Assert.Equal(ImageLoadState.Failed, cx.App.ImageState("icons/missing.png"));
            Assert.True(cx.App.ImageError("icons/missing.png")!.Contains("no data"), cx.App.ImageError("icons/missing.png"));
            assets.Add("icons/missing.png", HeadlessPng.Encode(SolidImg(20, 20, Red)));
            Assert.True(cx.App.DropImage("icons/missing.png"));
            h.Window.Refresh();
            cx.RunUntilParked();
            Assert.True(Is(cx.Capture(h.Window)!.GetPixel(10, 10), Red), "reloaded after DropImage");
        });

        t.Test("animated frames follow the app clock; frames are requested only for animated images", () =>
        {
            using var cx = TestAppContext.New(new Size(50, 50), 1);
            var anim = new DecodedImage([new ImageFrame(SolidImg(10, 10, Red), TimeSpan.FromMilliseconds(100)), new ImageFrame(SolidImg(10, 10, Blue), TimeSpan.FromMilliseconds(100))]);
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(50).Child(Ui.Img(ImageSource.Image(anim, "anim")).Size(20))));
            Assert.True(Is(cx.Capture(h.Window)!.GetPixel(5, 5), Red), "frame 0");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(120));
            Assert.True(Is(cx.Capture(h.Window)!.GetPixel(5, 5), Blue), "frame 1 after 100 ms");
            cx.AdvanceClock(TimeSpan.FromMilliseconds(100));
            Assert.True(Is(cx.Capture(h.Window)!.GetPixel(5, 5), Red), "loops");
            using var still = TestAppContext.New(new Size(50, 50), 1);
            var h2 = still.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(50).Child(Ui.Img(ImageSource.Image(SolidImg(10, 10, Red), "still")).Size(20))));
            int frames = still.PlatformWindow(h2.Window).RequestFrameCount;
            still.AdvanceClock(TimeSpan.FromSeconds(1));
            Assert.Equal(frames, still.PlatformWindow(h2.Window).RequestFrameCount, "a still image requests no frames");
        });

        t.Test("svg: rasterized at device size, tinted with the text color, cached per size; no rasterizer draws nothing", () =>
        {
            using var cx = TestAppContext.New(new Size(60, 60), 2);
            var sizes = new List<IntSize>();
            // Fake rasterizer: opaque left half, transparent right half.
            cx.Platform.SvgRasterizer = (svg, size) =>
            {
                sizes.Add(size);
                var px = new byte[size.Width * size.Height * 4];
                for (int y = 0; y < size.Height; y++) for (int x = 0; x < size.Width / 2; x++) px[(y * size.Width + x) * 4 + 3] = 255;
                return new RgbaImage(size.Width, size.Height, px);
            };
            cx.App.AssetSource = new MemoryAssetSource().Add("icons/x.svg", "<svg/>");
            int ticks = 0;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(60).Bg(Rgba.White).Child(Ui.Svg().Path("icons/x.svg").Size(20).TextColor(Red).Id("t" + ticks))));
            var cap = cx.Capture(h.Window)!;
            Assert.SequenceEqual(new[] { new IntSize(40, 40) }, sizes, "rasterized once at device size (scale 2)");
            Assert.True(Is(cap.GetPixel(10, 20), Red), "left half tinted with the text color");
            Assert.True(Is(cap.GetPixel(30, 20), Rgba.White), "transparent half");
            ticks++; h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(1, sizes.Count, "cached in the atlas across frames");
            cx.Platform.SvgRasterizer = null;
            using var cx2 = TestAppContext.New(new Size(60, 60), 1);
            var h2 = cx2.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(60).Bg(Rgba.White).Child(Ui.Svg().Source("x", [1, 2, 3]).Size(20))));
            Assert.Equal(0, cx2.Scene(h2.Window)!.MonochromeSprites.Count, "no rasterizer: nothing drawn");
        });

        t.Test("svg: WithTransformation rotates, moves, scales and fades around the bounds center (default software path)", () =>
        {
            var sizes = new List<IntSize>();
            RgbaImage LeftHalf(byte[] svg, IntSize size)
            {
                sizes.Add(size);
                var px = new byte[size.Width * size.Height * 4];
                for (int y = 0; y < size.Height; y++) for (int x = 0; x < size.Width / 2; x++) px[(y * size.Width + x) * 4 + 3] = 255;
                return new RgbaImage(size.Width, size.Height, px);
            }
            RgbaImage Draw(Transformation tr, out Scene scene)
            {
                using var cx = TestAppContext.New(new Size(60, 60), 1);
                cx.Platform.SvgRasterizer = LeftHalf;
                var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(60).Bg(Rgba.White)
                    .Child(Ui.Svg().Source("half", [1]).Size(20).Mt(20).Ml(20).TextColor(Red).WithTransformation(tr))));
                scene = cx.Scene(h.Window)!;
                return cx.Capture(h.Window)!;
            }
            var plain = Draw(Transformation.None, out _);
            Assert.True(Is(plain.GetPixel(25, 30), Red) && Is(plain.GetPixel(35, 30), Rgba.White), "identity: left half drawn");
            var rot = Draw(Transformation.Rotated(MathF.PI / 2), out var rs);
            Assert.True(Is(rot.GetPixel(25, 25), Red) && Is(rot.GetPixel(35, 25), Red), "90° clockwise: the left half is now the top half");
            Assert.True(Is(rot.GetPixel(25, 35), Rgba.White) && Is(rot.GetPixel(35, 35), Rgba.White), "bottom half empty");
            Assert.Equal(new Bounds(20, 20, 20, 20), rs.MonochromeSprites[0].Bounds, "a quarter turn keeps the tile box");
            var moved = Draw(Transformation.Translated(new Point(-15, 5)), out _);
            Assert.True(Is(moved.GetPixel(8, 35), Red) && Is(moved.GetPixel(25, 30), Rgba.White), "translated by (-15, 5)");
            sizes.Clear();
            var big = Draw(Transformation.Scaled(2), out var bs);
            Assert.Equal(new Bounds(10, 10, 40, 40), bs.MonochromeSprites[0].Bounds, "2x around the center grows the tile to 40x40");
            Assert.SequenceEqual(new[] { new IntSize(40, 40) }, sizes, "rasterized at the scaled size, so it stays sharp");
            Assert.True(Is(big.GetPixel(12, 45), Red) && Is(big.GetPixel(45, 12), Rgba.White), "scaled left half");
            var faded = Draw(Transformation.Faded(0.5f), out _).GetPixel(25, 30);
            Assert.True(faded.R > 0.9f && faded.G is > 0.4f and < 0.6f, $"alpha 0.5 mixes red over white, got {faded}");
            sizes.Clear();
            using (var cx3 = TestAppContext.New(new Size(60, 60), 1))
            {
                cx3.Platform.SvgRasterizer = LeftHalf;
                float angle = 0;
                var h3 = cx3.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(60).Child(Ui.Svg().Source("spin", [1]).Size(20).WithTransformation(Transformation.Rotated(angle)))));
                for (int k = 0; k < 100; k++) { angle = k * MathF.Tau / 100; h3.Window.Refresh(); cx3.RunUntilParked(); }
                int firstLoop = sizes.Count;
                // A second loop at angles off by float noise (as a time-driven animation produces) reuses the first loop's tiles.
                for (int k = 0; k < 100; k++) { angle = k * MathF.Tau / 100 + 1e-4f; h3.Window.Refresh(); cx3.RunUntilParked(); }
                Assert.True(sizes.Count - firstLoop <= 10, $"poses repeat instead of adding tiles: loop 1 rasterized {firstLoop}, loop 2 {sizes.Count - firstLoop}");
            }
            // Timed: a spin follows the app clock; reduce motion draws the start pose and requests no frames.
            using (var cx4 = TestAppContext.New(new Size(60, 60), 1))
            {
                cx4.Platform.SvgRasterizer = LeftHalf;
                var spin = TimedTransformation.Rotation(TimeSpan.FromSeconds(1), Transformation.None);
                var h4 = cx4.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Size(60).Bg(Rgba.White)
                    .Child(Ui.Svg().Source("half", [1]).Size(20).Mt(20).Ml(20).TextColor(Red).WithTimedTransformation(spin))));
                cx4.AdvanceClock(TimeSpan.FromMilliseconds(250)); cx4.RunUntilParked();
                var quarter = cx4.Capture(h4.Window)!;
                Assert.True(Is(quarter.GetPixel(25, 25), Red) && Is(quarter.GetPixel(25, 35), Rgba.White), "after 250 ms of a 1 s spin: a quarter turn (left half now on top)");
                cx4.AdvanceClock(TimeSpan.FromMilliseconds(250)); cx4.RunUntilParked();
                var half = cx4.Capture(h4.Window)!;
                Assert.True(Is(half.GetPixel(35, 30), Red) && Is(half.GetPixel(25, 30), Rgba.White), "after 500 ms: half a turn (left half now on the right)");
                Assert.Equal(new Transformation(new Size(1, 1), new Point(0, 0), MathF.PI, 1), spin.At(TimeSpan.FromMilliseconds(1500)), "At wraps by period");
                var pulse = new TimedTransformation(TimeSpan.FromSeconds(1)) { To = Transformation.Faded(0) }.WithAlternate();
                Assert.True(MathF.Abs(pulse.At(TimeSpan.FromMilliseconds(500)).Alpha) < 1e-4f && MathF.Abs(pulse.At(TimeSpan.FromMilliseconds(1000)).Alpha - 1) < 1e-4f, "alternate goes there and back");
                cx4.App.ReduceMotion = true; cx4.RunUntilParked();
                cx4.AdvanceClock(TimeSpan.FromMilliseconds(100)); cx4.RunUntilParked(); // lets an animation frame requested before the switch run out
                int frames = cx4.PlatformWindow(h4.Window).RequestFrameCount;
                var still = cx4.Capture(h4.Window)!;
                Assert.True(Is(still.GetPixel(25, 30), Red) && Is(still.GetPixel(35, 30), Rgba.White), "reduce motion: drawn at From");
                cx4.AdvanceClock(TimeSpan.FromSeconds(1)); cx4.RunUntilParked();
                Assert.Equal(frames, cx4.PlatformWindow(h4.Window).RequestFrameCount, "reduce motion: no frames requested");
            }
            var m = TransformationMatrix.Rotation(0.3f).Then(TransformationMatrix.Translation(4, -2)).Then(TransformationMatrix.Scaling(2, 3));
            var back = m.Inverse()!.Value.Apply(m.Apply(new Point(5, 7)));
            Assert.True(MathF.Abs(back.X - 5) < 1e-4f && MathF.Abs(back.Y - 7) < 1e-4f, "matrix inverse round-trips");
        });
    });
}
