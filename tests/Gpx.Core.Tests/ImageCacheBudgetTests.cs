namespace Gpx.Core.Tests;

static class ImageCacheBudgetTests
{
    const int FixtureBytes = 256 * 256 * 4;
    const int Budget = 8 * 1024 * 1024;

    public static void Register(TestRegistry tests) => tests.Group("decoded image budget", group =>
    {
        group.AppTest("preload deduplicates loads and evicts old decoded images", seed: 1, cx =>
        {
            int decodes = 0;
            cx.Platform.ImageDecoder = _ =>
            {
                decodes++;
                return new DecodedImage([new ImageFrame(new RgbaImage(256, 256, new byte[FixtureBytes]), TimeSpan.Zero)]);
            };
            var first = ImageSource.Bytes("fixture-0", [0]);
            int peak = 0;
            for (int index = 0; index < 1024; index++)
            {
                var source = ImageSource.Bytes($"fixture-{index}", [0]);
                cx.App.PreloadImage(source);
                cx.App.PreloadImage(source);
                cx.RunUntilParked();
                Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(source));
                peak = Math.Max(peak, cx.App.CachedImageCount * FixtureBytes);
            }
            Assert.Equal(1024, decodes);
            Assert.True(peak <= Budget, $"retained {peak} decoded bytes; expected at most {Budget}");
            Assert.Equal((long)Budget, cx.App.Core.Images.DecodedBytes);
            Assert.Equal(ImageLoadState.None, cx.App.ImageState(first));
            cx.App.PreloadImage(first);
            cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(first));
            Assert.Equal(1025, decodes);
        });

        group.AppTest("zero cache budget still renders a deduplicated background load", seed: 2, cx =>
        {
            cx.App.DecodedImageCacheBudget = 0;
            int decodes = 0;
            cx.Platform.ImageDecoder = _ =>
            {
                decodes++;
                return new DecodedImage([new ImageFrame(new RgbaImage(1, 1, [255, 0, 0, 255]), TimeSpan.Zero)]);
            };
            var source = ImageSource.Bytes("oversize", [0]);
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Child(Ui.Img(source)).Child(Ui.Img(source))));
            Assert.Equal(1, decodes);
            Assert.Equal(0L, cx.App.Core.Images.DecodedBytes);
            Assert.Equal(2, cx.Scene()!.PolychromeSprites.Count);
        });

        group.AppTest("evicted deliveries live until DropImage or the next full frame", seed: 2, cx =>
        {
            cx.App.DecodedImageCacheBudget = 0;
            cx.Platform.ImageDecoder = _ => new DecodedImage([new ImageFrame(new RgbaImage(1, 1, new byte[4]), TimeSpan.Zero)]);
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Empty())).Window;
            var dropped = ImageSource.Bytes("drop-before-layout", [1]);
            var unused = ImageSource.Bytes("unused-at-layout", [2]);

            // Register the window without leaving an Img in the tree to hold either entry alive.
            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference Request(App app, Window window, ImageSource source) =>
                new(app.Core.Images.Get(source, window, app.Core));

            var first = Request(cx.App, window, dropped);
            var second = Request(cx.App, window, unused);
            cx.Platform.RunUntilParked(cx.App.BackgroundExecutor, processFrames: false);
            GC.Collect();
            Assert.Equal(0, cx.App.CachedImageCount);
            Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(dropped));
            Assert.True(cx.App.DropImage(dropped));
            GC.Collect();
            Assert.False(first.IsAlive, "drop releases the pending delivery before layout");
            Assert.True(second.IsAlive, "the next frame can still consume the other delivery");
            cx.RunUntilParked();
            GC.Collect();
            Assert.False(second.IsAlive, "the frame did not use this delivery");
        });

        group.AppTest("visible images over budget settle across refresh and can be dropped", seed: 2, cx =>
        {
            int decodes = 0;
            cx.Platform.ImageDecoder = bytes =>
            {
                decodes++;
                int side = decodes < 12 ? 1152 : 1;
                byte[] pixels = new byte[side * side * 4];
                pixels[0] = bytes[0];
                return new DecodedImage([new ImageFrame(new RgbaImage(side, side, pixels), TimeSpan.Zero)]);
            };
            var first = ImageSource.Bytes("visible-first", [1]);
            var second = ImageSource.Bytes("visible-second", [2]);
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div()
                .Child(Ui.Img(first).W(24).H(24)).Child(Ui.Img(second).W(24).H(24))));
            long frames = handle.Window.FrameCount;
            cx.RefreshAndDrain(handle.Window);
            Assert.Equal(2, cx.Scene()!.PolychromeSprites.Count);
            Assert.Equal(2, decodes);
            Assert.Equal(frames + 1, handle.Window.FrameCount);

            Assert.True(cx.App.DropImage(first));
            Assert.True(cx.App.DropImage(second));
            cx.RefreshAndDrain(handle.Window);
            Assert.Equal(2, cx.Scene()!.PolychromeSprites.Count);
            Assert.Equal(4, decodes);
        });

        group.AppTest("explicit retain-all survives pressure until the caller drops it", cx =>
        {
            cx.App.DecodedImageCacheBudget = null;
            var first = ImageSource.Image(new RgbaImage(256, 256, new byte[FixtureBytes]), "first");
            cx.App.PreloadImage(first);
            for (int index = 0; index < 40; index++)
                cx.App.PreloadImage(ImageSource.Image(new RgbaImage(256, 256, new byte[FixtureBytes]), $"later-{index}"));
            Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(first));
            Assert.Equal(41L * FixtureBytes, cx.App.Core.Images.DecodedBytes);
            Assert.True(cx.App.DropImage(first));
            Assert.Equal(ImageLoadState.None, cx.App.ImageState(first));
            cx.App.DecodedImageCacheBudget = 0;
            Assert.Equal(0, cx.App.CachedImageCount);
            Assert.Equal(0L, cx.App.Core.Images.DecodedBytes);
        });
    });
}
