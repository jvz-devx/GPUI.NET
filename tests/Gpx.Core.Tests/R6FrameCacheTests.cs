using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class R6FrameCacheTests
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

    public static void Register(TestRegistry tests) => tests.Group("r6-frame", tests =>
    {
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

        tests.Test("rebuilding cached paint does not mutate a public scene copy", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var scroll = new ScrollHandle();
            var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(60).Id("scroll").OverflowYScroll().TrackScroll(scroll)
                .Child(Ui.Div().Size(150).Relative().Child(Ui.Div().Absolute().Top(20).Size(10).Bg(Rgba.White)))));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => pane.ToAnyView().Cached(s => s.Size(60)))).Window;
            var scene = cx.Scene(window)!.Clone();
            var original = scene.Quads.AsSpan().ToArray();
            Quad Marker(Quad[] quads) => quads.Single(quad => quad.Bounds.Size == new Size(10, 10) && quad.Background.Color0 == Rgba.White);
            for (int step = 1; step <= 3; step++)
            {
                cx.Update(_ => scroll.Offset = new Point(0, -step * 5));
                cx.RunUntilParked();
                Assert.Equal(Marker(original).Bounds.Top - step * 5, Marker(cx.Scene(window)!.Quads.AsSpan().ToArray()).Bounds.Top);
                Assert.SequenceEqual(original, scene.Quads.AsSpan().ToArray());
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
}
