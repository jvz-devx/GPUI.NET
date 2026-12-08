using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Input.Tests;

static class R6FrameInteractionTests
{
    static readonly Rgba HoverColor = Rgba.FromRgb(0x1080de);
    static readonly Rgba ActiveColor = Rgba.FromRgb(0x12aa48);

    sealed class View(Func<IIntoElement> render) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => render();
    }

    static bool HasColor(TestAppContext cx, Rgba color) => cx.Scene()!.Quads.AsSpan().ToArray().Any(quad => quad.Background.Color0 == color);

    public static void Register(TestRegistry tests) => tests.Group("r6-frame", tests =>
    {
        tests.Test("plain click and mouse moves do not render or miss replay caches", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            int clicks = 0;
            var button = cx.New(() => new View(() => Ui.Div().Size(20).Id("button").OnClick((_, _, _) => clicks++)));
            var window = cx.OpenWindow(() => new View(() => Ui.Div().SizeFull().Child(button.ToAnyView().Cached(s => s.Size(20))))).Window;
            var (frames, renders, misses) = (window.Diagnostics.Frames, window.Diagnostics.RenderPasses, window.CachedViewMisses);
            cx.SimulateMouseMove(new Point(80, 80));
            cx.SimulateClick(new Point(10, 10));
            Assert.Equal(1, clicks);
            Assert.Equal(renders, window.Diagnostics.RenderPasses);
            Assert.Equal(misses, window.CachedViewMisses);
            Assert.True(window.Diagnostics.Frames - frames <= 1);
        });

        tests.Test("hover enter, leave and active styles repaint only the affected cache", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var button = cx.New(() => new View(() => Ui.Div().Size(30).Id("button").Bg(Rgba.White)
                .Hover(s => s.Bg(HoverColor)).Active(s => s.Bg(ActiveColor))));
            var sibling = cx.New(() => new View(() => Ui.Div().Size(30)));
            var window = cx.OpenWindow(() => new View(() => Ui.Div().SizeFull().FlexRow()
                .Child(button.ToAnyView().Cached(s => s.Size(30))).Child(sibling.ToAnyView().Cached(s => s.Size(30))))).Window;
            cx.SimulateMouseMove(new Point(90, 90));
            Assert.False(HasColor(cx, HoverColor));
            var (renders, misses, replays, paint) = (window.Diagnostics.RenderPasses, window.CachedViewMisses,
                window.CachedViewReplays, window.Diagnostics.PaintOnlyFrames);
            var inside = new Point(10, 10);
            cx.SimulateMouseMove(inside);
            Assert.True(HasColor(cx, HoverColor));
            cx.SimulateMouseDown(inside);
            Assert.True(HasColor(cx, ActiveColor));
            cx.SimulateMouseUp(inside);
            Assert.True(HasColor(cx, HoverColor));
            Assert.False(HasColor(cx, ActiveColor));
            cx.PlatformWindow().SimulateInput(new MouseExitEvent(inside, null, default));
            cx.RunUntilParked();
            Assert.False(HasColor(cx, HoverColor));
            Assert.Equal(renders, window.Diagnostics.RenderPasses);
            Assert.Equal(misses, window.CachedViewMisses);
            Assert.Equal(replays + 4, window.CachedViewReplays, "the unaffected sibling replays each time");
            Assert.Equal(paint + 4, window.Diagnostics.PaintOnlyFrames);
        });

        tests.Test("a layout-changing hover updates cached geometry without rendering the cache", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var button = cx.New(() => new View(() => Ui.Div().W(20).H(20).Id("button").Bg(Rgba.White).Hover(s => s.W(40))));
            var window = cx.OpenWindow(() => new View(() => button.ToAnyView().Cached(s => s.Size(60)))).Window;
            cx.SimulateMouseMove(new Point(90, 90));
            var misses = window.CachedViewMisses;
            cx.SimulateMouseMove(new Point(10, 10));
            Assert.Equal(40f, cx.Scene()!.Quads.AsSpan()[0].Bounds.Width);
            cx.SimulateMouseMove(new Point(90, 90));
            Assert.Equal(20f, cx.Scene()!.Quads.AsSpan()[0].Bounds.Width);
            Assert.Equal(misses, window.CachedViewMisses);
        });

        tests.Test("nested cached hover and press targets move with their scrolled pane", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            int buttonRenders = 0, paneRenders = 0, clicks = 0;
            var button = cx.New(() => new View(() =>
            {
                buttonRenders++;
                return Ui.Div().Size(20).Id("button").Bg(Rgba.Black).Child("row")
                    .Hover(style => style.Bg(HoverColor)).Active(style => style.Bg(ActiveColor)).OnClick((_, _, _) => clicks++);
            }));
            var pane = cx.New(() => new View(() =>
            {
                paneRenders++;
                return Ui.Div().Size(60).Child(button.ToAnyView().Cached(style => style.Size(20)));
            }));
            var window = cx.OpenWindow(() => new View(() => Ui.Div().Id("scroll").Size(60).FlexCol().OverflowYScroll()
                .Child(Ui.Div().W(60).H(40).FlexNone()).Child(pane.ToAnyView().Cached(style => style.Size(60).FlexNone())))).Window;
            Assert.Equal(40f, cx.Scene()!.Quads.AsSpan()[0].Bounds.Top);

            var moved = new Point(5, 15);
            cx.SimulateScroll(new Point(5, 5), new Point(0, -30), default, window);
            Assert.Equal(10f, cx.Scene()!.Quads.AsSpan()[0].Bounds.Top);
            cx.SimulateMouseMove(new Point(5, 45));
            Assert.False(HasColor(cx, HoverColor));
            cx.SimulateClick(new Point(5, 45));
            Assert.Equal(0, clicks);
            cx.SimulateMouseMove(moved);
            Assert.True(HasColor(cx, HoverColor));
            cx.SimulateMouseDown(moved);
            Assert.True(HasColor(cx, ActiveColor));
            cx.SimulateMouseUp(moved);
            Assert.True(HasColor(cx, HoverColor));
            Assert.Equal(1, clicks);
            Assert.Equal(1, paneRenders);
            Assert.Equal(1, buttonRenders);
        });

        foreach (bool entering in new[] { true, false })
            tests.Test($"cached hover after {(entering ? "entering" : "leaving")} a hidden pane agrees with fresh paint", () =>
            {
                using var cx = TestAppContext.New(new Size(100, 100));
                var inside = new Point(10, 10);
                var outside = new Point(90, 90);
                int clicks = 0;
                var pane = cx.New(() => new View(() => Ui.Div().Size(30).Id("row").Bg(Rgba.White)
                    .Hover(style => style.Bg(HoverColor).TextColor(Rgba.White)).OnClick((_, _, _) => clicks++).Child("row")));
                bool hidden = false;
                var root = cx.New(() => new View(() =>
                {
                    var wrapper = Ui.Div().Size(30).Child(pane.ToAnyView().Cached(style => style.Size(30)));
                    return Ui.Div().SizeFull().Child(hidden ? wrapper.Invisible() : wrapper);
                }));
                var window = cx.OpenWindow(() => new View(() => root.ToAnyView())).Window;

                void SetHidden(bool value)
                {
                    hidden = value;
                    cx.Update(root.Notify);
                    cx.RunUntilParked();
                }

                cx.SimulateMouseMove(entering ? outside : inside);
                Assert.Equal(!entering, HasColor(cx, HoverColor));
                SetHidden(true);
                Assert.Equal(0, cx.Scene()!.Quads.Count);
                cx.SimulateMouseMove(entering ? inside : outside);
                long frames = window.Diagnostics.Frames;
                SetHidden(false);
                Assert.Equal(frames + 1, window.Diagnostics.Frames);
                var shown = cx.Capture()!.Pixels;

                cx.Update(_ => window.Refresh());
                cx.RunUntilParked();
                var fresh = cx.Scene()!.Quads.AsSpan()[0].Background.Color0;
                Assert.Equal(entering ? HoverColor : Rgba.White, fresh);
                Assert.True(shown.AsSpan().SequenceEqual(cx.Capture()!.Pixels), "show replays stale hover pixels");
                cx.SimulateClick(inside);
                Assert.Equal(1, clicks);
            });
    });
}
