using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class CachedViewLayoutTests
{
    sealed class LayoutProbe(Action requested, Rgba color) : Element<bool, bool>
    {
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        {
            requested();
            return (window.RequestLayout(new Style { Width = 20, Height = 20 }, [], cx), true);
        }

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx) => true;

        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx)
            => window.PaintQuad(Ui.Fill(bounds, color));
    }

    public static void Register(TestRegistry tests) => tests.Group("cached view layout", tests =>
    {
        tests.Test("invisible ancestor does not replay paint from before a hidden scroll", () => VerifySkippedPaint(static child => child));
        tests.Test("invisible anchored ancestor does not replay paint from before a hidden scroll",
            () => VerifySkippedPaint(static child => Ui.Anchored().Position(Point.Zero).Child(child)));
        tests.Test("invisible deferred ancestor does not replay paint from before a hidden scroll",
            () => VerifySkippedPaint(static child => Ui.Deferred(child)));
        tests.Test("display-none image fallback does not replay paint from before a hidden scroll",
            () => VerifySkippedPaint(static child => child, imageFallback: true));

        tests.Test("scroll inside cached view keeps layout until its entity is notified", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var scroll = new ScrollHandle();
            int requests = 0;
            var color = Rgba.White;
            var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(60).Id("scroll").OverflowYScroll().TrackScroll(scroll)
                .Child(Ui.Div().Size(150).Relative().Child(Ui.Div().Absolute().Top(20).Child(new LayoutProbe(() => requests++, color))))));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => pane.ToAnyView().Cached(s => s.Size(60)))).Window;
            Bounds BoundsFor(Rgba target) => cx.Scene()!.Quads.AsSpan().ToArray().Single(quad => quad.Background.Color0 == target).Bounds;
            var old = BoundsFor(color);
            int replays = window.CachedViewReplays;
            cx.Update(_ => scroll.Offset = new Point(0, -5));
            cx.RunUntilParked();
            Assert.Equal(1, requests, "layout is not requested when paint replay misses on scroll");
            Assert.Equal(replays, window.CachedViewReplays);
            Assert.Equal(old.Top - 5, BoundsFor(color).Top);

            color = Rgba.Black;
            pane.Notify(cx.App);
            cx.RunUntilParked();
            Assert.Equal(2, requests, "notify invalidates the kept layout");
            Assert.Equal(2, cx.Read(pane).Renders);
            Assert.Equal(old.Top - 5, BoundsFor(color).Top);
        });

        tests.Test("an inert hitbox under the pointer does not stop sibling scroll replay", () =>
        {
            using var cx = TestAppContext.New(new Size(120, 100));
            var scroll = new ScrollHandle();
            int clicks = 0;
            var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(50).Id("button").OnClick((_, _, _) => clicks++)));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(pane.ToAnyView().Cached(s => s.Size(50)))
                .Child(Ui.Div().Size(50).Id("scroll").OverflowYScroll().TrackScroll(scroll).Child(Ui.Div().Size(150))))).Window;
            cx.SimulateMouseMove(new Point(10, 10));
            int replays = window.CachedViewReplays;
            cx.Update(_ => scroll.Offset = new Point(0, -5));
            cx.RunUntilParked();
            Assert.Equal(replays + 1, window.CachedViewReplays);
            cx.SimulateClick(new Point(10, 10));
            Assert.Equal(1, clicks);
        });

        tests.Test("scrolling a cached view translates its kept layout and hitboxes without rendering", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var scroll = new ScrollHandle();
            int requests = 0, clicks = 0;
            var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(60).Id("row").OnClick((_, _, _) => clicks++)
                .Child(new LayoutProbe(() => requests++, Rgba.White))));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("scroll").Size(60).FlexCol().OverflowYScroll().TrackScroll(scroll)
                .Child(Ui.Div().W(60).H(40).FlexNone()).Child(pane.ToAnyView().Cached(style => style.Size(60).FlexNone())))).Window;
            var before = cx.Scene()!.Quads.AsSpan()[0];
            long paintFrames = window.Diagnostics.PaintOnlyFrames;

            cx.SimulateScroll(new Point(10, 10), new Point(0, -30), default, window);

            var after = cx.Scene()!.Quads.AsSpan()[0];
            Assert.Equal(before.Bounds.Top - 30, after.Bounds.Top);
            Assert.Equal(before.ContentMask, after.ContentMask);
            Assert.Equal(paintFrames + 1, window.Diagnostics.PaintOnlyFrames);
            Assert.Equal(1, cx.Read(pane).Renders);
            Assert.Equal(1, requests);
            cx.SimulateClick(new Point(10, 15));
            Assert.Equal(1, clicks);
        });

        tests.Test("reusing cached paint storage does not overwrite shared scene and dispatch ranges", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            PaintRecord? parent = null, child = null, standalone = null;
            int frame = 0;
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => true, (bounds, _, window, _) =>
            {
                void PaintMarker(Rgba color, string context)
                {
                    window.PaintQuad(Ui.Fill(bounds, color));
                    window.PushDispatchNode();
                    window.SetKeyContext(new KeyContext(context));
                    window.PopDispatchNode();
                }

                var mark = window.MarkPaint();
                if (frame == 0)
                {
                    var nested = window.MarkPaint();
                    PaintMarker(Rgba.White, "Before");
                    child = window.CapturePaint(nested, null);
                    window.EndPaintCapture(nested);
                    parent = window.CapturePaint(mark, null);
                }
                else
                {
                    PaintMarker(Rgba.Black, $"After{frame}");
                    standalone = window.CapturePaint(mark, standalone ?? child);
                }
                window.EndPaintCapture(mark);
            }).Size(20)));

            Assert.True(ReferenceEquals(parent!.Buffer, child!.Buffer), "nested capture must share its parent's buffer");
            var shared = parent.Buffer;
            var originalQuad = shared.Scene.Quads[0];
            var presented = cx.Scene()!;
            Assert.Equal(Rgba.White, originalQuad.Background.Color0);
            Assert.Equal(Rgba.White, presented.Quads[0].Background.Color0);
            Assert.Equal("Before", shared.DispatchNodes[0].Context!.ToString());

            SceneRange? reusableScene = null;
            DispatchNode[]? reusableDispatch = null;
            for (int step = 1; step <= 3; step++)
            {
                frame = step;
                cx.Draw();
                var reused = standalone!.Buffer;
                Assert.Equal(Rgba.Black, reused.Scene.Quads[0].Background.Color0);
                Assert.Equal($"After{step}", reused.DispatchNodes[0].Context!.ToString());
                bool sceneUnchanged = shared.Scene.Quads[0].Equals(originalQuad);
                bool dispatchUnchanged = shared.DispatchNodes[0].Context!.ToString() == "Before";
                Assert.True(sceneUnchanged && dispatchUnchanged, $"shared scene unchanged: {sceneUnchanged}; shared dispatch unchanged: {dispatchUnchanged}");
                Assert.Equal(Rgba.White, presented.Quads[0].Background.Color0);
                reusableScene ??= reused.Scene;
                reusableDispatch ??= reused.DispatchNodes;
                Assert.True(ReferenceEquals(reusableScene, reused.Scene), "standalone capture should reuse its own scene storage");
                Assert.True(ReferenceEquals(reusableDispatch, reused.DispatchNodes), "standalone capture should reuse its own dispatch storage");
            }
        });

        tests.Test("reusing a dispatch export does not mutate an independent capture", () =>
        {
            var tree = new DispatchTree();
            int from = tree.MarkRange();
            tree.PushNode();
            tree.SetKeyContext(new KeyContext("Before"));
            var retained = tree.CaptureRange(from);
            var storage = tree.CaptureRange(from);
            Assert.False(ReferenceEquals(retained[0], storage[0]));

            for (int step = 1; step <= 3; step++)
            {
                tree.Clear();
                tree.PushNode();
                string current = $"After{step}";
                tree.SetKeyContext(new KeyContext(current));
                Assert.True(ReferenceEquals(storage, tree.CaptureRange(from, storage)));
                Assert.Equal(current, storage[0].Context!.ToString());
                Assert.Equal("Before", retained[0].Context!.ToString());
            }
        });
    });

    static void VerifySkippedPaint(Func<IIntoElement, IIntoElement> place, bool imageFallback = false)
    {
        using var cx = TestAppContext.New(new Size(300, 200));
        var scroll = new ScrollHandle();
        var image = ImageSource.Bytes("cached-view-invalid-image", []);
        if (imageFallback)
        {
            cx.Platform.ImageDecoder = _ => null;
            cx.Update(app => app.PreloadImage(image));
            cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Failed, cx.App.ImageState(image));
        }
        bool hidden = false;
        string? clicked = null;
        var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Id("ivs").W(140).H(120).OverflowYScroll().TrackScroll(scroll)
            .Child(Ui.Div().FlexCol().Children(Enumerable.Range(0, 10).Select(index =>
            {
                string row = $"iv{index}";
                return (IIntoElement)Ui.Div().Id(row).H(30).W(130).Bg(new Rgba(0.1f * index, 0.3f, 0.6f, 1))
                    .OnClick((_, _, _) => clicked = row).Child(row);
            })))));
        var root = cx.New(() => new FnView((_, _, _) =>
        {
            var cached = pane.ToAnyView().Cached(style => style.W(140).H(120));
            if (imageFallback)
            {
                var img = Ui.Img(image).Id("wrap").W(160).H(140).Bg(Rgba.Black)
                    .WithFallback(() => Ui.ContainerQuery((_, _, _) => cached));
                if (hidden) img.Hidden();
                return Ui.Div().SizeFull().Child(place(img));
            }
            var wrap = Ui.Div().Id("wrap").W(160).H(140).Bg(Rgba.Black);
            if (hidden) wrap.Invisible();
            return Ui.Div().SizeFull().Child(place(wrap.Child(cached)));
        }));
        var window = cx.OpenWindow((_, _) => root).Window;
        var initial = cx.Capture(window)!.Pixels;

        hidden = true;
        cx.Update(root.Notify);
        cx.RunUntilParked();
        Assert.False(initial.AsSpan().SequenceEqual(cx.Capture(window)!.Pixels), "hide must paint a different frame");
        cx.Update(_ => scroll.Offset = new Point(0, -45));
        cx.RunUntilParked();
        hidden = false;
        cx.Update(root.Notify);
        cx.RunUntilParked();
        var shown = cx.Capture(window)!.Pixels;
        cx.SimulateClick(new Point(20, 5));

        cx.Update(_ => window.Refresh());
        cx.RunUntilParked();
        var fresh = cx.Capture(window)!.Pixels;
        Assert.False(initial.AsSpan().SequenceEqual(fresh), "fresh render must reflect the hidden scroll");
        bool samePixels = shown.AsSpan().SequenceEqual(fresh);
        Assert.True(samePixels && clicked == "iv1", $"shown pixels match fresh render: {samePixels}; top-row click hit {clicked ?? "no row"}, expected iv1");
    }
}
