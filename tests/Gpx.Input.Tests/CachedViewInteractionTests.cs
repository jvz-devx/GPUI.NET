namespace Gpx.Input.Tests;

sealed class CachedTestView(Func<IIntoElement> render) : IRender<CachedTestView>
{
    public IIntoElement Render(Window window, Context<CachedTestView> cx) => render();
}

static class CachedViewInteractionTests
{
    static readonly Rgba HoverColor = Rgba.FromRgb(0x1080de);
    static readonly Rgba ActiveColor = Rgba.FromRgb(0x12aa48);

    static bool HasColor(TestAppContext cx, Rgba color) => cx.Scene()!.Quads.AsSpan().ToArray().Any(quad => quad.Background.Color0 == color);

    public static void Register(TestRegistry tests) => tests.Group("cached view interaction", tests =>
    {
        tests.Test("plain click and mouse moves do not render or miss replay caches", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            int clicks = 0;
            var button = cx.New(() => new CachedTestView(() => Ui.Div().Size(20).Id("button").OnClick((_, _, _) => clicks++)));
            var window = cx.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Child(button.ToAnyView().Cached(s => s.Size(20))))).Window;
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
            var button = cx.New(() => new CachedTestView(() => Ui.Div().Size(30).Id("button").Bg(Rgba.White)
                .Hover(s => s.Bg(HoverColor)).Active(s => s.Bg(ActiveColor))));
            var sibling = cx.New(() => new CachedTestView(() => Ui.Div().Size(30)));
            var window = cx.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().FlexRow()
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
            var button = cx.New(() => new CachedTestView(() => Ui.Div().W(20).H(20).Id("button").Bg(Rgba.White).Hover(s => s.W(40))));
            var window = cx.OpenWindow(() => new CachedTestView(() => button.ToAnyView().Cached(s => s.Size(60)))).Window;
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
            var button = cx.New(() => new CachedTestView(() =>
            {
                buttonRenders++;
                return Ui.Div().Size(20).Id("button").Bg(Rgba.Black).Child("row")
                    .Hover(style => style.Bg(HoverColor)).Active(style => style.Bg(ActiveColor)).OnClick((_, _, _) => clicks++);
            }));
            var pane = cx.New(() => new CachedTestView(() =>
            {
                paneRenders++;
                return Ui.Div().Size(60).Child(button.ToAnyView().Cached(style => style.Size(20)));
            }));
            var window = cx.OpenWindow(() => new CachedTestView(() => Ui.Div().Id("scroll").Size(60).FlexCol().OverflowYScroll()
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
                var pane = cx.New(() => new CachedTestView(() => Ui.Div().Size(30).Id("row").Bg(Rgba.White)
                    .Hover(style => style.Bg(HoverColor).TextColor(Rgba.White)).OnClick((_, _, _) => clicks++).Child("row")));
                bool hidden = false;
                var root = cx.New(() => new CachedTestView(() =>
                {
                    var wrapper = Ui.Div().Size(30).Child(pane.ToAnyView().Cached(style => style.Size(30)));
                    return Ui.Div().SizeFull().Child(hidden ? wrapper.Invisible() : wrapper);
                }));
                var window = cx.OpenWindow(() => new CachedTestView(() => root.ToAnyView())).Window;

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

        foreach (var scenario in new[] { "hover-wrapper", "active-wrapper", "group-hover-wrapper", "hover-wrapper-cached-parent",
            "pane-notify-then-leave", "parent-opacity", "parent-opacity/list", "parent-opacity/uniform-list", "parent-opacity/image-fallback" })
            tests.Test($"cached opacity/{scenario} matches uncached pixels", () => AssertCachedOpacity(scenario));
    });

    static void AssertCachedOpacity(string scenario)
    {
        var uncached = Frames(cached: false);
        var cached = Frames(cached: true);
        Assert.Equal(uncached.Count, cached.Count);
        for (int index = 0; index < uncached.Count; index++)
        {
            Assert.Equal(uncached[index].Step, cached[index].Step);
            Assert.True(uncached[index].Pixels.AsSpan().SequenceEqual(cached[index].Pixels), $"cached opacity differs after {cached[index].Step}");
        }

        List<(string Step, byte[] Pixels)> Frames(bool cached)
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var snapshots = new List<(string, byte[])>();
            var inside = new Point(10, 10);
            var groupOnly = new Point(55, 10);
            var outside = new Point(95, 95);
            var fade = 0.4f;
            bool half = false;
            int paneVersion = 0, rootVersion = 0, clicks = 0;
            var list = new ListState(1);
            var image = ImageSource.Bytes("frame-opacity-fallback", []);
            if (scenario == "parent-opacity/image-fallback")
            {
                cx.Platform.ImageDecoder = _ => null;
                cx.Update(app => app.PreloadImage(image));
                cx.RunUntilParked();
                Assert.Equal(ImageLoadState.Failed, cx.App.ImageState(image));
            }
            var pane = cx.New(() => new CachedTestView(() => Ui.Div().Id("pane").Size(30).FlexNone()
                .Bg(paneVersion == 0 ? HoverColor : ActiveColor).Child("pane").OnClick((_, _, _) => clicks++)));
            var parent = cx.New(() => new CachedTestView(Wrapper));
            var handle = cx.OpenWindow(() => new CachedTestView(() => Ui.Div().SizeFull().Bg(Rgba.White)
                .Child(Ui.Div().Id("group").Group("opacity").W(80).H(40).FlexRow()
                    .Child(scenario == "hover-wrapper-cached-parent" ? Embed(parent, 40) : Wrapper())
                    .Child(Ui.Div().Size(40).Bg(rootVersion == 0 ? Rgba.Black : Rgba.White)))));
            var window = handle.Window;

            IIntoElement Embed(Entity<CachedTestView> entity, float size) => cached
                ? entity.ToAnyView().Cached(style => style.Size(size).FlexNone())
                : entity.ToAnyView();

            IIntoElement Wrapper()
            {
                float opacity = half ? 0.5f : 1f;
                if (scenario == "parent-opacity/list")
                    return Ui.List(list, (_, _, _) => Embed(pane, 30)).Id("wrapper").Size(40).FlexNone().Opacity(opacity);
                if (scenario == "parent-opacity/uniform-list")
                    return Ui.UniformList("wrapper", 1, (range, _, _) => range.Select(_ => Embed(pane, 30))).Size(40).FlexNone().Opacity(opacity);
                if (scenario == "parent-opacity/image-fallback")
                    return Ui.Img(image).Id("wrapper").Size(40).FlexNone().Opacity(opacity).WithFallback(() => Embed(pane, 30));
                var wrapper = Ui.Div().Id("wrapper").Size(40).FlexNone().Bg(Rgba.Black);
                return (scenario switch
                {
                    "active-wrapper" => wrapper.Active(style => style.Opacity(fade)),
                    "group-hover-wrapper" => wrapper.GroupHover("opacity", style => style.Opacity(fade)),
                    "parent-opacity" => wrapper.Opacity(opacity),
                    _ => wrapper.Hover(style => style.Opacity(fade))
                }).Child(Embed(pane, 30));
            }

            void Save(string step, float expectedOpacity)
            {
                if (!cached)
                {
                    var paneColor = (paneVersion == 0 ? HoverColor : ActiveColor) with { A = expectedOpacity };
                    Assert.True(HasColor(cx, paneColor), $"uncached pane opacity after {step}");
                }
                snapshots.Add((step, cx.Capture()!.Pixels));
            }

            void Notify(Entity<CachedTestView> entity)
            {
                cx.Update(entity.Notify);
                cx.RunUntilParked();
            }

            cx.SimulateMouseMove(outside);
            rootVersion++;
            var replays = window.CachedViewReplays;
            var root = handle.RootView;
            Notify(root);
            if (cached) Assert.True(window.CachedViewReplays > replays, "the unchanged pane replays before the opacity changes");
            Save("initial root notify", 1f);

            if (scenario.StartsWith("parent-opacity", StringComparison.Ordinal))
            {
                half = true;
                Notify(root);
                Save("parent sets opacity", 0.5f);
                half = false;
                Notify(root);
                Save("parent restores opacity", 1f);
                return snapshots;
            }

            var press = scenario == "active-wrapper";
            var point = scenario == "group-hover-wrapper" ? groupOnly : inside;
            if (press) cx.SimulateMouseMove(inside);
            var paintOnly = window.Diagnostics.PaintOnlyFrames;
            if (press) cx.SimulateMouseDown(inside);
            else cx.SimulateMouseMove(point);
            Assert.True(window.Diagnostics.PaintOnlyFrames > paintOnly, "interaction opacity uses paint-only invalidation");

            if (scenario != "pane-notify-then-leave")
            {
                Save("enter or press", fade);
                cx.SimulateMouseMove(point + new Point(1, 1), pressed: press ? MouseButton.Left : null);
                Save("stay", fade);
                rootVersion++;
                Notify(root);
                Save("root notify while faded", fade);
            }

            paneVersion++;
            Notify(pane);
            Save("pane notify while faded", fade);
            if (press) cx.SimulateMouseUp(inside);
            else cx.SimulateMouseMove(outside);
            Save("leave or release after pane notify", 1f);

            cx.SimulateClick(inside);
            Save("click", press ? 1f : fade);
            Assert.Equal(press ? 2 : 1, clicks);
            cx.SimulateMouseMove(outside);
            Save("leave after click", 1f);
            return snapshots;
        }
    }
}
