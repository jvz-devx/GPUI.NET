using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class ImageCacheBudgetTests
{
    const int FixtureBytes = 256 * 256 * 4;
    const int Budget = 8 * 1024 * 1024;

    public static void Register(TestRegistry tests) => tests.Group("decoded image budget", group =>
    {
        group.Test("preload deduplicates loads and evicts old decoded images", () =>
        {
            using var cx = TestAppContext.New(seed: 1);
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

        group.Test("zero cache budget still renders a deduplicated background load", () =>
        {
            using var cx = TestAppContext.New(seed: 2);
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

        group.Test("visible images over budget settle across refresh and can be dropped", () =>
        {
            using var cx = TestAppContext.New(seed: 2);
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
            handle.Window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(2, cx.Scene()!.PolychromeSprites.Count);
            Assert.Equal(2, decodes);
            Assert.Equal(frames + 1, handle.Window.FrameCount);

            Assert.True(cx.App.DropImage(first));
            Assert.True(cx.App.DropImage(second));
            handle.Window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(2, cx.Scene()!.PolychromeSprites.Count);
            Assert.Equal(4, decodes);
        });

        group.Test("explicit retain-all survives pressure until the caller drops it", () =>
        {
            using var cx = TestAppContext.New();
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
