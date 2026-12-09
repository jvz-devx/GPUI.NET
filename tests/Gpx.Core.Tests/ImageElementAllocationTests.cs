using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Img and Svg run their layout, prepaint and paint callbacks without closures, share the window's base styles in prepaint and
// paint, and keep one atlas tile builder per cached frame. These tests pin what a cached image costs per frame and that sharing
// styles does not leak one image's natural size into another element.
static class ImageElementAllocationTests
{
    static RgbaImage Solid(int width, int height, byte red, byte green, byte blue)
    {
        var pixels = new byte[width * height * 4];
        for (int index = 0; index < pixels.Length; index += 4) { pixels[index] = red; pixels[index + 1] = green; pixels[index + 2] = blue; pixels[index + 3] = 255; }
        return new RgbaImage(width, height, pixels);
    }

    static readonly ImageSource[] Sources = Enumerable.Range(0, 300)
        .Select(index => ImageSource.Image(Solid(8, 8, (byte)index, (byte)(index >> 8), 200), "allocation-" + index)).ToArray();

    public static void Register(TestRegistry tests) => tests.Group("image element allocations", group =>
    {
        group.Test("a cached image or svg repaints for what an interactive div repaints for, and a full frame stays bounded", () =>
        {
            // An Img and an Svg always carry an Interactivity; a div creates one on demand. The fair yardstick is a div that has one.
            var div = PerElement(index => { var element = Ui.Div().W(16).H(16).Bg(Rgba.Black); _ = element.Interactivity; return element; });
            var image = PerElement(index => Ui.Img(Sources[index]).W(16).H(16));
            var natural = PerElement(index => Ui.Img(Sources[index]));
            var styled = PerElement(index => Ui.Img(Sources[index]).W(16).H(16).Rounded(Length.Px(3)).Border(Length.Px(1)).BorderColor(Rgba.Black).Opacity(0.5f));
            var svg = PerElement(index => Ui.Svg().Source("allocation-" + (index % 7), SvgBytes).Size(16), rasterizeSvg: true);
            Console.WriteLine($"image element allocations, B per element and frame (full / paint-only): interactive div {div.Full:F0} / {div.Paint:F1}, " +
                $"image {image.Full:F0} / {image.Paint:F1}, image at its natural size {natural.Full:F0} / {natural.Paint:F1}, " +
                $"image with a border, radius and opacity {styled.Full:F0} / {styled.Paint:F1}, svg {svg.Full:F0} / {svg.Paint:F1}");
            // Repainting allocates what repainting any element with an Interactivity allocates: no closure, no style, no tile builder.
            Assert.True(image.Paint <= div.Paint + PaintSlackBytes, $"a paint-only frame allocated {image.Paint:F1} B per image, {div.Paint:F1} B per div");
            Assert.True(natural.Paint <= div.Paint + PaintSlackBytes, $"a paint-only frame allocated {natural.Paint:F1} B per natural-size image, {div.Paint:F1} B per div");
            Assert.True(styled.Paint <= div.Paint + PaintSlackBytes, $"a paint-only frame allocated {styled.Paint:F1} B per styled image, {div.Paint:F1} B per div");
            Assert.True(svg.Paint <= div.Paint + PaintSlackBytes, $"a paint-only frame allocated {svg.Paint:F1} B per svg, {div.Paint:F1} B per div");
            // A full frame builds the element again. An image adds its own object to what the div allocates; the layout style
            // with the natural size is kept with the cached image. One new style per image and frame would break the bound.
            Assert.True(image.Full <= div.Full + FullExtraBytes, $"a full frame allocated {image.Full:F0} B per image, {div.Full:F0} B per div");
            Assert.True(natural.Full <= div.Full + FullExtraBytes, $"a full frame allocated {natural.Full:F0} B per natural-size image, {div.Full:F0} B per div");
            Assert.True(styled.Full <= div.Full + FullExtraBytes, $"a full frame allocated {styled.Full:F0} B per styled image, {div.Full:F0} B per div");
            Assert.True(svg.Full <= div.Full + FullExtraBytes, $"a full frame allocated {svg.Full:F0} B per svg, {div.Full:F0} B per div");
        });

        group.Test("an image's natural size stays out of the styles it shares with other elements", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var wide = ImageSource.Image(Solid(20, 10, 255, 0, 0), "shared-wide");
            var square = ImageSource.Image(Solid(6, 6, 0, 0, 255), "shared-square");
            var blue = Rgba.FromRgb(0x0000ff);
            // Two images and a div with the same refinement (a background, nothing else): only the images take a natural size.
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(200).Flex().FlexCol().ItemsStart()
                .Child(Ui.Img(wide).Bg(blue))
                .Child(Ui.Div().Bg(blue).Child(Ui.Div().W(3).H(4)))
                .Child(Ui.Img(square).Bg(blue))
                .Child(Ui.Img(wide).Bg(blue))));
            var window = handle.Window;
            void Check(string when)
            {
                var scene = cx.Scene(window)!;
                var sprites = scene.PolychromeSprites.AsSpan().ToArray().Select(sprite => sprite.Bounds).ToArray();
                Assert.SequenceEqual(
                    new[] { new Bounds(0, 0, 20, 10), new Bounds(0, 14, 6, 6), new Bounds(0, 20, 20, 10) }, sprites, when + ": image bounds");
                var quads = H.Quads(scene).Select(quad => quad.Bounds).ToArray();
                Assert.SequenceEqual(
                    new[] { new Bounds(0, 0, 20, 10), new Bounds(0, 10, 3, 4), new Bounds(0, 14, 6, 6), new Bounds(0, 20, 20, 10) }, quads, when + ": backgrounds");
            }
            Check("first frame");
            cx.Update(_ => window.RefreshPaint()); cx.RunUntilParked();
            Check("paint-only frame");
            cx.Update(_ => window.Refresh()); cx.RunUntilParked();
            Check("second full frame");
            cx.Update(_ => window.Refresh()); cx.RunUntilParked();
            Check("third full frame");
        });

        group.Test("one image under several styles keeps each element's own size, also after the styles swap or the image is replaced", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 200));
            var wide = ImageSource.Image(Solid(20, 10, 255, 0, 0), "sized-wide");
            var blue = Rgba.FromRgb(0x0000ff);
            // The natural-size layout style is kept with the cached image; these five elements share one image under four styles.
            Func<Img>[] styles =
            [
                () => Ui.Img(wide).Bg(blue),
                () => Ui.Img(wide).Bg(blue).W(40),
                () => Ui.Img(wide).Bg(blue).H(5),
                () => Ui.Img(wide).Bg(blue).W(8).H(8),
                () => Ui.Img(wide).Bg(blue),
            ];
            Size[] sizes = [new(20, 10), new(40, 20), new(10, 5), new(8, 8), new(20, 10)];
            int[] order = [0, 1, 2, 3, 4];
            var source = wide;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) =>
            {
                var column = Ui.Div().Size(200).Flex().FlexCol().ItemsStart();
                if (!ReferenceEquals(source, wide)) return column.Child(Ui.Img(source).Bg(blue));
                foreach (int index in order) column.Child(styles[index]());
                return column;
            }));
            var window = handle.Window;
            void Check(string when)
            {
                var scene = cx.Scene(window)!;
                var expected = new List<Bounds>();
                float top = 0;
                foreach (int index in order) { expected.Add(new Bounds(0, top, sizes[index].Width, sizes[index].Height)); top += sizes[index].Height; }
                Assert.SequenceEqual(expected.ToArray(), H.Quads(scene).Select(quad => quad.Bounds).ToArray(), when + ": element bounds");
                Assert.Equal(order.Length, scene.PolychromeSprites.Count);
            }
            Check("first frame");
            cx.Update(_ => window.RefreshPaint()); cx.RunUntilParked();
            Check("paint-only frame");
            for (int frame = 0; frame < 3; frame++) { cx.Update(_ => window.Refresh()); cx.RunUntilParked(); Check("full frame " + frame); }
            order = [4, 3, 2, 1, 0];
            cx.Update(_ => window.Refresh()); cx.RunUntilParked();
            Check("reversed");
            order = [1, 1, 0, 3, 3, 2];
            cx.Update(_ => window.Refresh()); cx.RunUntilParked();
            Check("repeated styles");
            cx.Update(_ => window.Refresh()); cx.RunUntilParked();
            Check("repeated styles, second frame");

            // The same key with other pixels after DropImage is another image with another natural size.
            cx.Update(app => { Assert.True(app.DropImage(wide)); source = ImageSource.Image(Solid(30, 6, 0, 255, 0), "sized-wide"); window.Refresh(); });
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { new Bounds(0, 0, 30, 6) }, H.Quads(cx.Scene(window)!).Select(quad => quad.Bounds).ToArray(), "replaced image");
            cx.Update(_ => window.Refresh()); cx.RunUntilParked();
            Assert.SequenceEqual(new[] { new Bounds(0, 0, 30, 6) }, H.Quads(cx.Scene(window)!).Select(quad => quad.Bounds).ToArray(), "replaced image, second frame");
        });

        group.Test("the tile builder of a cached image is reused until the image or the tile size changes", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var image = Solid(4, 4, 9, 9, 9);
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => new Canvas<bool>((_, _, _) => true, (_, _, window, _) =>
            {
                ImageTileBuild? build = null;
                window.PaintImage(new Bounds(0, 0, 4, 4), default, image, 77, false, ref build);
                var first = Assert.NotNull(build);
                Assert.True(ReferenceEquals(image, first.Image));
                window.PaintImage(new Bounds(10, 0, 4, 4), default, image, 77, false, ref build);
                Assert.True(ReferenceEquals(first, build), "same pixels and tile size keep the builder");
                Assert.True(ReferenceEquals(first.Build, first.Build), "the builder hands out one delegate");
                var other = image with { };
                window.PaintImage(new Bounds(20, 0, 4, 4), default, other, 78, false, ref build);
                Assert.False(ReferenceEquals(first, build), "other pixels get their own builder");
                Assert.True(ReferenceEquals(other, build!.Image));
            }).Size(100)));
            Assert.Equal(3, cx.Scene(handle.Window)!.PolychromeSprites.Count);
        });
    });

    // Bounds for the first test; its console line prints the measured values.
    const int PaintSlackBytes = 16, FullExtraBytes = 512;
    static readonly byte[] SvgBytes = "<svg/>"u8.ToArray();

    // Allocated bytes per element in a full frame and in a paint-only frame: the difference between 300 and 100 elements, so
    // the window's fixed cost per frame drops out.
    static (double Full, double Paint) PerElement(Func<int, IIntoElement> element, bool rasterizeSvg = false)
    {
        var few = Measure(100, element, rasterizeSvg);
        var many = Measure(300, element, rasterizeSvg);
        return ((many.Full - few.Full) / 200.0, (many.Paint - few.Paint) / 200.0);
    }

    static (long Full, long Paint) Measure(int count, Func<int, IIntoElement> element, bool rasterizeSvg)
    {
        using var cx = TestAppContext.New(new Size(2000, 2000));
        if (rasterizeSvg) cx.Platform.SvgRasterizer = (_, size) => new RgbaImage(size.Width, size.Height, new byte[size.Width * size.Height * 4]);
        var handle = cx.OpenWindow(() => new FnView((_, _, _) =>
        {
            var root = Ui.Div().Flex().FlexWrap().SizeFull();
            for (int index = 0; index < count; index++) root.Child(element(index));
            return root;
        }));
        var window = handle.Window;
        long PerFrame(Action frame)
        {
            const int frames = 20;
            for (int warmup = 0; warmup < frames; warmup++) { cx.Update(_ => frame()); cx.RunUntilParked(); }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < frames; index++) { cx.Update(_ => frame()); cx.RunUntilParked(); }
            return (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
        }
        long full = PerFrame(window.Refresh);
        long paint = PerFrame(window.RefreshPaint);
        // The headless window clones every drawn scene; that copy is not part of the frame.
        var scene = cx.Scene(window)!;
        long beforeClone = GC.GetAllocatedBytesForCurrentThread();
        scene.Clone();
        long clone = GC.GetAllocatedBytesForCurrentThread() - beforeClone;
        return (full - clone, paint - clone);
    }
}
