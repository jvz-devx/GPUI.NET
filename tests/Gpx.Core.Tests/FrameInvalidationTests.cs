using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Core.Tests;

static class FrameInvalidationTests
{
    static readonly Rgba Red = Rgba.FromRgb(0xff0000), Blue = Rgba.FromRgb(0x0000ff), Green = Rgba.FromRgb(0x00ff00);

    public static void Register(TestRegistry tests) => tests.Group("frame invalidation", tests =>
    {
        tests.Test("tracked scroll replays a stable sibling and updates scrolled and notified content", CachedScroll);
        tests.Test("cached render tracks a scroll offset before its container attaches", ReadScrollOffset);
        tests.Test("rem changes before tracked scrolling match a redraw without replay", () => RemChange(scrollFrame: true));
        tests.Test("rem changes before root notify match a redraw without replay", () => RemChange(scrollFrame: false));
        tests.Test("list scroll invalidates a cached render that reads logical scroll top", () => ReadListScrollState(followingTail: false));
        tests.Test("list scroll invalidates a cached render that reads tail following", () => ReadListScrollState(followingTail: true));
        tests.Test("surface submission uploads the new pixels and replays a stable cached sibling", SurfacePresent);
        tests.Test("mutable div refinement is applied on subsequent paint-only frames", MutableStyle);
        tests.Test("nested stack scopes unwind on throw and restore borrowed element state", ScopeUnwind);
    });

    static void CachedScroll()
    {
        using var cx = TestAppContext.New(new Size(140, 80));
        var scroll = new ScrollHandle();
        var scroller = cx.New(() => new FnView((_, _, _) => Div().W(60).H(40).OverflowYScroll().TrackScroll(scroll)
            .Child(Div().H(30).Bg(Red)).Child(Div().H(30).Bg(Blue)).Child(Div().H(30).Bg(Green))));
        var pane = cx.New(() => new FnView((view, _, _) => Div().SizeFull().Bg(view.Value == 0 ? Red : Blue)));
        var stable = cx.New(() => new FnView((_, _, _) => Div().SizeFull().Bg(Green)));
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Div().SizeFull().Flex().FlexRow()
            .Child(scroller.ToAnyView().Cached(s => s.W(60).H(40)))
            .Child(pane.ToAnyView().Cached(s => s.W(40).H(40)))
            .Child(stable.ToAnyView().Cached(s => s.W(40).H(40))))).Window;

        Assert.Equal(Red, cx.Capture(window)!.GetPixel(10, 10));
        int replayed = window.CachedViewReplays;
        long paintOnly = window.Diagnostics.PaintOnlyFrames;
        cx.SimulateScroll(new Point(10, 10), new Point(0, -30));
        cx.RunUntilParked();
        Assert.True(window.Diagnostics.PaintOnlyFrames > paintOnly);
        Assert.True(window.CachedViewReplays >= replayed + 2, "unscrolled cached siblings must replay");
        Assert.Equal(Blue, cx.Capture(window)!.GetPixel(10, 10));

        replayed = window.CachedViewReplays;
        cx.Update(app =>
        {
            scroll.ScrollToItem(2);
            pane.Update(app, (view, context) => { view.Value++; context.Notify(); });
        });
        cx.RunUntilParked();
        var image = cx.Capture(window)!;
        Assert.True(window.CachedViewReplays > replayed, "notify and ScrollToItem must not block stable siblings");
        Assert.Equal(Green, image.GetPixel(10, 30));
        Assert.Equal(Blue, image.GetPixel(70, 10));
        Assert.Equal(Green, image.GetPixel(110, 10));
    }

    static void MutableStyle()
    {
        using var cx = TestAppContext.New(new Size(80, 40));
        var first = Div().W(40).H(40).Bg(Red);
        var second = Div().W(40).H(40).Bg(Red);
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Div().SizeFull().Flex().Child(first).Child(second))).Window;
        Assert.Equal(Red, cx.Capture(window)!.GetPixel(10, 10));
        first.Style.Background = Background.Solid(Blue);
        window.RefreshPaint();
        cx.RunUntilParked();
        var image = cx.Capture(window)!;
        Assert.Equal(Blue, image.GetPixel(10, 10));
        Assert.Equal(Red, image.GetPixel(50, 10));
    }

    static void ReadScrollOffset()
    {
        using var cx = TestAppContext.New(new Size(100, 40));
        var scroll = new ScrollHandle();
        var readout = cx.New(() => new FnView((_, _, _) => Div().SizeFull().Bg(scroll.Offset.Y == 0 ? Red : Blue)));
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Div().SizeFull().Flex()
            .Child(readout.ToAnyView().Cached(s => s.W(40).H(40)))
            .Child(Div().W(60).H(40).OverflowYScroll().TrackScroll(scroll).Child(Div().H(80))))).Window;
        Assert.Equal(Red, cx.Capture(window)!.GetPixel(10, 10));
        scroll.Offset = new Point(0, -20);
        cx.RunUntilParked();
        Assert.Equal(Blue, cx.Capture(window)!.GetPixel(10, 10));
    }

    static void RemChange(bool scrollFrame)
    {
        RgbaImage Capture(bool replay)
        {
            using var cx = TestAppContext.New(new Size(120, 80));
            var scroll = new ScrollHandle();
            var pane = cx.New(() => new FnView((_, _, _) => Div().SizeFull().Bg(Red)
                .Child(Div().W(40).H(Length.Rems(1)).Bg(Green))));
            var root = cx.OpenWindow(() => new FnView((_, _, _) => Div().SizeFull().Flex().FlexRow()
                .Child(Div().W(60).H(40).OverflowYScroll().TrackScroll(scroll)
                    .Child(Div().H(30).Bg(Red)).Child(Div().H(30).Bg(Blue)).Child(Div().H(30).Bg(Green)))
                .Child(pane.ToAnyView().Cached(s => s.Size(40)))));
            var window = root.Window;
            window.CachedViewReplay = replay;
            Assert.Equal(Red, cx.Capture(window)!.GetPixel(70, 20));

            window.RemSize = 24;
            if (scrollFrame) scroll.Offset = new Point(0, -30);
            else cx.Update(app => root.RootView.Update(app, (_, context) => context.Notify()));
            cx.RunUntilParked();

            var image = cx.Capture(window)!;
            Assert.Equal(scrollFrame ? Blue : Red, image.GetPixel(10, 10));
            return image;
        }

        var redraw = Capture(replay: false);
        var cached = Capture(replay: true);
        Assert.Equal(Green, redraw.GetPixel(70, 20));
        Assert.True(redraw.Pixels.AsSpan().SequenceEqual(cached.Pixels), "cached pixels must match the redraw at the new rem size");
    }

    static void ReadListScrollState(bool followingTail)
    {
        using var cx = TestAppContext.New(new Size(120, 80));
        var state = new ListState(20, followingTail ? ListAlignment.Bottom : ListAlignment.Top);
        bool HasScrolled() => followingTail ? !state.IsFollowingTail : state.LogicalScrollTop.ItemIndex != 0;
        var readout = cx.New(() => new FnView((_, _, _) => Div().SizeFull().Bg(HasScrolled() ? Blue : Red)));
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Div().SizeFull().Flex().FlexRow()
            .Child(List(state, (_, _, _) => Div().H(20)).W(60).H(40))
            .Child(readout.ToAnyView().Cached(s => s.Size(40))))).Window;

        Assert.Equal(Red, cx.Capture(window)!.GetPixel(70, 10));
        state.ScrollTo(new ListOffset(4, 0));
        cx.RunUntilParked();
        Assert.Equal(Blue, cx.Capture(window)!.GetPixel(70, 10));
    }

    static void SurfacePresent()
    {
        using var cx = TestAppContext.New(new Size(80, 40));
        using var source = SurfaceSource.Create(cx.App);
        var surface = cx.New(() => new FnView((_, _, _) => Surface(source).Size(40)));
        var stable = cx.New(() => new FnView((_, _, _) => Div().SizeFull().Bg(Green)));
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Div().SizeFull().Flex()
            .Child(surface.ToAnyView().Cached(s => s.Size(40))).Child(stable.ToAnyView().Cached(s => s.Size(40))))).Window;
        int replayed = window.CachedViewReplays;
        var platform = cx.PlatformWindow(window);
        var uploads = platform.SurfaceUploads;
        var frame = source.TryBeginFrame()!;
        frame.Pixels.Fill(42);
        Assert.True(frame.Submit());
        cx.RunUntilParked();
        Assert.Equal(uploads + 1, platform.SurfaceUploads);
        Assert.True(window.CachedViewReplays > replayed, "surface presents must not block stable siblings");
        Assert.Equal(Green, cx.Capture(window)!.GetPixel(50, 10));
    }

    sealed class State;

    static void ScopeUnwind()
    {
        using var cx = TestAppContext.New(new Size(100, 100));
        var window = cx.OpenWindow(() => new FnView((_, _, _) => Div())).Window;
        var id = new GlobalElementId(new ElementId("prepaint-scope"));
        var prior = new State();
        var error = new InvalidOperationException("scope failure");
        var initialMask = window.ContentMask;
        var initialText = window.TextStyle();
        window.WithElementState<State, bool>(id, (_, _) => (true, prior));

        using (window.PushElementOffsetScope(new Point(3, 5)))
        using (window.PushContentMaskScope(new Bounds(Point.Zero, new Size(80, 80))))
        using (window.PushTextStyleScope(new TextStyleRefinement { Color = Red }))
        using (window.PushElementOpacityScope(.5f))
        {
            var outerMask = window.ContentMask;
            var thrown = Assert.Throws<InvalidOperationException>(() => window.WithElementState<State, InvalidOperationException, bool>(id, error,
                static (state, current, failure) =>
                {
                    Assert.True(state is not null);
                    using var offset = current.PushElementOffsetScope(new Point(7, 11));
                    using var mask = current.PushContentMaskScope(new Bounds(new Point(20, 20), new Size(70, 60)));
                    using var text = current.PushTextStyleScope(new TextStyleRefinement { Color = Blue });
                    using var opacity = current.PushElementOpacityScope(.25f);
                    Assert.Equal(new Point(10, 16), current.ElementOffset);
                    Assert.Equal(new Bounds(new Point(20, 20), new Size(60, 60)), current.ContentMask);
                    Assert.Equal(Blue, current.TextStyle().Color);
                    Assert.Equal(.125f, current.ElementOpacity);
                    throw failure;
                }));
            Assert.True(ReferenceEquals(error, thrown));
            Assert.Equal(new Point(3, 5), window.ElementOffset);
            Assert.Equal(outerMask, window.ContentMask);
            Assert.Equal(Red, window.TextStyle().Color);
            Assert.Equal(.5f, window.ElementOpacity);
            Assert.True(ReferenceEquals(prior, window.WithElementState<State, State>(id, (state, _) => (state!, state!))));
        }

        Assert.Equal(Point.Zero, window.ElementOffset);
        Assert.Equal(initialMask, window.ContentMask);
        Assert.Equal(initialText, window.TextStyle());
        Assert.Equal(1f, window.ElementOpacity);
    }
}
