using System.Runtime.CompilerServices;
using Gpx.Headless;

namespace Gpx.Testing.Tests;

/// <summary>HeadlessWindow keeps one copy of the presented scene and refills it in place until a test reads LastScene.</summary>
static class HeadlessSceneCopyTests
{
    public static void Register(TestRegistry tests) => tests.Group("headless scene copy", tests =>
    {
        tests.Test("a LastScene a test holds keeps its frame while later frames are drawn", HeldCopyKeepsItsFrame);
        tests.Test("frames nobody reads refill one copy and allocate nothing", UnreadFramesAllocateNothing);
        tests.Test("a copy follows the scene through growing, shrinking and emptying", CopyFollowsEveryList);
        tests.Test("CaptureFrame draws the last frame without taking the copy", CaptureIsNotARead);
        tests.Test("the copy keeps more glyph tiles alive than the atlas does, through a collection inside the next frame", CopyKeepsTiles);
        tests.Test("a frame with fewer glyphs lets go of the tiles only the last copy held", SmallerFrameDropsTiles);
        tests.Test("a closed window drops its copy and the tiles the copy held", ClosedWindowDropsItsCopy);
        tests.Test("a closed window, its atlas and the copies it handed out can be collected", ClosedWindowIsCollected);
    });

    sealed class Painted(Func<IIntoElement> body) : IRender<Painted>
    {
        public IIntoElement Render(Window window, Context<Painted> cx) => body();
    }

    static Window Open(TestAppContext cx, Func<IIntoElement> body) => cx.OpenWindow(() => new Painted(body)).Window;

    static IIntoElement QuadAndText(float width) =>
        Ui.Div().SizeFull().Child(Ui.Div().W(Length.Px(width)).H(Length.Px(10)).Bg(Rgba.Black)).Child("ab");

    static void HeldCopyKeepsItsFrame()
    {
        using var cx = TestAppContext.New(new Size(200, 100));
        float width = 10;
        var window = Open(cx, () => QuadAndText(width));
        var platform = cx.PlatformWindow(window);
        void Frame(float next) { width = next; window.Refresh(); cx.RunUntilParked(); }

        var first = platform.LastScene!;
        var firstFrame = Frozen.Of(first);
        Assert.True(ReferenceEquals(first, platform.LastScene), "reading again returns the same copy");
        Assert.Equal(10f, first.Quads[0].Bounds.Width);
        Assert.Equal(2, first.MonochromeSprites.Count);

        Frame(20);
        var second = platform.LastScene!;
        var secondFrame = Frozen.Of(second);
        Assert.False(ReferenceEquals(first, second), "the frame after a read gets its own copy");
        Assert.Equal(20f, second.Quads[0].Bounds.Width);
        firstFrame.AssertSame(first, "first copy after one frame");

        Frame(30); Frame(40); Frame(50);   // nobody reads these three
        var last = platform.LastScene!;
        Assert.False(ReferenceEquals(second, last));
        Assert.Equal(50f, last.Quads[0].Bounds.Width);
        Frozen.Of(window.Scene).AssertSame(last, "copy of the last frame");
        firstFrame.AssertSame(first, "first copy after four frames");
        secondFrame.AssertSame(second, "second copy after three frames");
    }

    static void UnreadFramesAllocateNothing()
    {
        using var cx = TestAppContext.New(new Size(1200, 800));
        var window = Open(cx, () =>
        {
            var root = Ui.Div().Flex().FlexWrap().SizeFull();
            for (int index = 0; index < 4000; index++) root.Child(Ui.Div().W(Length.Px(12)).H(Length.Px(10)).Bg(Rgba.Black));
            return root;
        });
        var platform = cx.PlatformWindow(window);
        var presented = window.Scene;   // still holds the frame the window presented
        Assert.Equal(4000, presented.Quads.Count);
        platform.Draw(presented);
        int draws = platform.DrawCount;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int frame = 0; frame < 100; frame++) platform.Draw(presented);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(draws + 100, platform.DrawCount);
        Assert.Equal(0L, allocated, "bytes allocated by 100 unread frames of 4,000 quads");
        Frozen.Of(presented).AssertSame(platform.LastScene!, "copy after the unread frames");
    }

    static void CopyFollowsEveryList()
    {
        using var cx = TestAppContext.New(new Size(100, 100));
        var platform = cx.PlatformWindow(Open(cx, () => Ui.Empty()));
        var mask = new Bounds(Point.Zero, new Size(1000, 1000));
        var scene = new Scene { ScaleFactor = 2, ViewportSize = new IntSize(100, 100), ClearColor = Rgba.Black };
        void Fill(int count)
        {
            scene.Clear();
            for (int index = 0; index < count; index++)
            {
                var bounds = new Bounds(new Point(index, index), new Size(4, 4));
                scene.Insert(new Quad { Bounds = bounds, ContentMask = mask });
                scene.Insert(new Shadow { Bounds = bounds, ContentMask = mask, BlurRadius = 1 });
                scene.Insert(new InsetShadow { Bounds = bounds, ContentMask = mask, Color = Rgba.Black });
                scene.Insert(new Underline { Bounds = bounds, ContentMask = mask });
                scene.Insert(new MonochromeSprite { Bounds = bounds, ContentMask = mask });
                scene.Insert(new PolychromeSprite { Bounds = bounds, ContentMask = mask });
                scene.Insert(new SurfaceSprite { Bounds = bounds, ContentMask = mask });
                scene.Insert(new PathPrimitive { ContentMask = mask },
                    [new(new(index, 0), default), new(new(index + 4, 0), default), new(new(index, 4), default)]);
            }
        }

        // 200 → 3 → 0 → 70 covers a first fill past the lists' starting capacity, shrinking, emptying and growing again.
        foreach (int count in new[] { 200, 3, 0, 70, 70 })
        {
            Fill(count);
            scene.ScaleFactor = count + 1;
            platform.Draw(scene);
            platform.Draw(scene);   // the second draw refills the copy the first one made
            Assert.Equal(count * 8, scene.PrimitiveCount);
            Assert.Equal(count * 3, scene.PathVertices.Count);
        }
        var copy = platform.LastScene!;
        Frozen.Of(scene).AssertSame(copy, "copy after 70 of each primitive");
        Assert.Equal(71f, copy.ScaleFactor);
        Assert.Equal(new IntSize(100, 100), copy.ViewportSize);
        Assert.Equal(Rgba.Black, copy.ClearColor);

        Fill(1);
        platform.Draw(scene);
        Assert.Equal(70 * 8, copy.PrimitiveCount, "the copy a test read keeps 70 of each");
        Frozen.Of(scene).AssertSame(platform.LastScene!, "next copy");
    }

    static void CaptureIsNotARead()
    {
        using var cx = TestAppContext.New(new Size(64, 64));
        var color = new Rgba(1, 0, 0, 1);
        var window = Open(cx, () => Ui.Div().Size(20).Bg(color));
        var platform = cx.PlatformWindow(window);
        platform.Draw(window.Scene);
        Assert.Equal(new Rgba(1, 0, 0, 1), platform.CaptureFrame()!.GetPixel(10, 10));

        long before = GC.GetAllocatedBytesForCurrentThread();
        platform.Draw(window.Scene);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "bytes allocated by the frame after a capture");

        color = new Rgba(0, 0, 1, 1);
        window.Refresh();
        cx.RunUntilParked();
        Assert.Equal(new Rgba(0, 0, 1, 1), cx.Capture(window)!.GetPixel(10, 10));
    }

    // Labels of four glyphs each, every glyph different.
    static string[] Labels(int count)
    {
        var labels = new string[count];
        for (int index = 0; index < labels.Length; index++)
            labels[index] = string.Create(4, index, static (chars, label) =>
            {
                for (int glyph = 0; glyph < chars.Length; glyph++) chars[glyph] = (char)(0x4E00 + label * 4 + glyph);
            });
        return labels;
    }

    static IIntoElement Wrapped(string[] labels, int count)
    {
        var root = Ui.Div().Flex().FlexWrap().SizeFull().TextSize(Length.Px(10));
        for (int index = 0; index < count; index++) root.Child(Ui.Div().W(Length.Px(40)).H(Length.Px(12)).Child(labels[index]));
        return root;
    }

    static void CopyKeepsTiles()
    {
        // 1,500 distinct glyphs: the atlas keeps 1,024 tiles warm by itself, the presented frame has to hold the rest.
        var labels = Labels(375);
        using var cx = TestAppContext.New(new Size(2000, 600));
        bool collect = false;
        var window = Open(cx, () =>
        {
            if (collect) Collect();   // the window has emptied its own scene for this frame; only the copy holds the last one
            return Wrapped(labels, labels.Length);
        });
        var atlas = cx.PlatformWindow(window).Atlas;
        int builds = atlas.BuildCount, tiles = atlas.TileCount;
        Assert.Equal(1500, window.Scene.MonochromeSprites.Count);
        Assert.Equal(1500, tiles, "glyph tiles");

        collect = true;
        for (int frame = 0; frame < 3; frame++) { window.Refresh(); cx.RunUntilParked(); }

        Assert.Equal(builds, atlas.BuildCount, "tile builds after three frames with a collection in each");
        Assert.Equal(tiles, atlas.TileCount, "glyph tiles after three frames");
    }

    static void SmallerFrameDropsTiles()
    {
        // 1,500 glyphs, then frames with the first four. The copy is refilled in place, so its sprite list has to drop the 1,496
        // leases it no longer shows: the atlas then keeps 1,024 tiles warm and the rest can go.
        var labels = Labels(375);
        using var cx = TestAppContext.New(new Size(2000, 600));
        int shown = labels.Length;
        var window = Open(cx, () => Wrapped(labels, shown));
        var platform = cx.PlatformWindow(window);
        window.Refresh();
        cx.RunUntilParked();   // a frame nobody read: the next one refills this copy
        Assert.Equal(1500, platform.Atlas.TileCount, "glyph tiles of the large frame");

        shown = 1;
        for (int frame = 0; frame < 2; frame++) { window.Refresh(); cx.RunUntilParked(); }
        Assert.Equal(4, window.Scene.MonochromeSprites.Count);
        Collect();
        Assert.True(Drained(() => platform.Atlas.TileCount <= 1024), $"glyph tiles after two small frames: {platform.Atlas.TileCount}");
        Assert.Equal(4, platform.LastScene!.MonochromeSprites.Count);
    }

    static void ClosedWindowDropsItsCopy()
    {
        using var cx = TestAppContext.New(new Size(200, 100));
        var platform = DrawUnreadAndClose(cx);
        Assert.True(platform.IsDisposed);
        Assert.Null(platform.LastScene);
        Assert.Null(platform.CaptureFrame());
        Collect();
        Assert.True(Drained(() => platform.Atlas.TileCount == 0), $"tiles alive after the window closed: {platform.Atlas.TileCount}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static HeadlessWindow DrawUnreadAndClose(TestAppContext cx)
    {
        var window = Open(cx, () => QuadAndText(10));
        var platform = cx.PlatformWindow(window);
        window.Refresh();
        cx.RunUntilParked();
        Assert.Equal(2, platform.Atlas.TileCount, "glyph tiles of the presented frame");
        window.Close();
        cx.RunUntilParked();
        return platform;
    }

    static void ClosedWindowIsCollected()
    {
        using var cx = TestAppContext.New(new Size(200, 100));
        var closed = ReadDrawAndClose(cx);
        Open(cx, () => Ui.Div().Size(10).Bg(Rgba.Black));   // TestAppContext.Window now names this window
        Collect();
        Assert.False(closed.Window.IsAlive, "window");
        Assert.False(closed.Platform.IsAlive, "platform window");
        Assert.False(closed.Atlas.IsAlive, "atlas");
        Assert.False(closed.Read.IsAlive, "copy a test read");
        Assert.Equal(1, cx.Platform.OpenWindows.Count);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Window, WeakReference Platform, WeakReference Atlas, WeakReference Read) ReadDrawAndClose(TestAppContext cx)
    {
        var window = Open(cx, () => QuadAndText(10));
        var platform = cx.PlatformWindow(window);
        var read = platform.LastScene!;
        window.Refresh();   // one more frame, which the window keeps to itself
        cx.RunUntilParked();
        window.Close();
        cx.RunUntilParked();
        return (new(window), new(platform), new(platform.Atlas), new(read));
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    // A collected lease hands its tile back on a pool thread, so the count drops a moment after Collect returns.
    static bool Drained(Func<bool> done) => SpinWait.SpinUntil(done, TimeSpan.FromSeconds(5));

    /// <summary>The contents of a scene at one moment, to compare with the scene (or another one) later.</summary>
    sealed record Frozen(float ScaleFactor, IntSize ViewportSize, Rgba ClearColor, Shadow[] Shadows, Quad[] Quads, Underline[] Underlines,
        MonochromeSprite[] MonochromeSprites, PolychromeSprite[] PolychromeSprites, SurfaceSprite[] Surfaces, PathPrimitive[] Paths,
        PathVertex[] PathVertices, InsetShadow[] InsetShadows)
    {
        public static Frozen Of(Scene scene) => new(scene.ScaleFactor, scene.ViewportSize, scene.ClearColor, scene.Shadows.AsSpan().ToArray(),
            scene.Quads.AsSpan().ToArray(), scene.Underlines.AsSpan().ToArray(), scene.MonochromeSprites.AsSpan().ToArray(),
            scene.PolychromeSprites.AsSpan().ToArray(), scene.Surfaces.AsSpan().ToArray(), scene.Paths.AsSpan().ToArray(),
            scene.PathVertices.AsSpan().ToArray(), scene.InsetShadows.AsSpan().ToArray());

        public void AssertSame(Scene scene, string what)
        {
            Assert.Equal(ScaleFactor, scene.ScaleFactor, what + ": scale factor");
            Assert.Equal(ViewportSize, scene.ViewportSize, what + ": viewport");
            Assert.Equal(ClearColor, scene.ClearColor, what + ": clear color");
            Same(Shadows, scene.Shadows, what + ": shadows");
            Same(Quads, scene.Quads, what + ": quads");
            Same(Underlines, scene.Underlines, what + ": underlines");
            Same(MonochromeSprites, scene.MonochromeSprites, what + ": monochrome sprites");
            Same(PolychromeSprites, scene.PolychromeSprites, what + ": polychrome sprites");
            Same(Surfaces, scene.Surfaces, what + ": surfaces");
            Same(Paths, scene.Paths, what + ": paths");
            Same(PathVertices, scene.PathVertices, what + ": path vertices");
            Same(InsetShadows, scene.InsetShadows, what + ": inset shadows");
        }

        static void Same<T>(T[] expected, PrimitiveList<T> actual, string what) where T : struct
        {
            Assert.Equal(expected.Length, actual.Count, what);
            for (int index = 0; index < expected.Length; index++)
                Assert.True(expected[index].Equals(actual[index]), $"{what}[{index}]");
        }
    }
}
