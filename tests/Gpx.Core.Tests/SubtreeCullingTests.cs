using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// A clipping div skips the prepaint and paint of child subtrees that can't show inside its content mask (Div.CanCull). Each
// test runs the same app twice, culling on and off, and after every step checks that both drew the same scene (primitive
// bytes, paint order included) and pixels, route input the same way, and keep the same element states, layout nodes and
// scroll item bounds.
static class SubtreeCullingTests
{
    static readonly Rgba[] Palette =
    [
        Rgba.FromRgb(0x1f77b4), Rgba.FromRgb(0xff7f0e), Rgba.FromRgb(0x2ca02c), Rgba.FromRgb(0xd62728), Rgba.FromRgb(0x9467bd),
        Rgba.FromRgb(0x8c564b), Rgba.FromRgb(0xe377c2), Rgba.FromRgb(0x7f7f7f), Rgba.FromRgb(0xbcbd22), Rgba.FromRgb(0x17becf),
    ];

    static Rgba Color(int i) => Palette[(i % Palette.Length + Palette.Length) % Palette.Length];

    // A plain row: background, a rounded child and a bordered child.
    static Div Row(int i) => Ui.Div().H(10).FlexNone().FlexRow().Bg(Color(i))
        .Child(Ui.Div().W(20).H(6).Mt(2).Ml(2).Bg(Color(i + 3)).Rounded(2))
        .Child(Ui.Div().W(30).H(6).Mt(2).Ml(4).Border(1).BorderColor(Color(i + 5)));

    static IEnumerable<Div> Rows(int from, int count, int idEvery = 0) =>
        Enumerable.Range(from, count).Select(i => idEvery > 0 && i % idEvery == 0 ? Row(i).Id($"row{i}") : Row(i));

    static void RefreshPaint(TestAppContext cx, Window window)
    {
        cx.Update(_ => window.RefreshPaint());
        cx.RunUntilParked();
    }

    static void Notify(TestAppContext cx, Side side)
    {
        side.Root!.RootView.Notify(cx.App);
        cx.RunUntilParked();
    }

    static void Scroll(TestAppContext cx, Window window, Point at, Point by) => cx.SimulateScroll(at, by, default, window);

    public static void Register(TestRegistry tests) => tests.Group("subtree culling", tests =>
    {
        tests.Test("a clipped column culls rows below its mask and draws the same on full and paint-only frames", () =>
        {
            using var twin = new Twin(new Size(160, 120), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().P(8).Child(Ui.Div().Id("list").W(120).H(90).FlexCol().OverflowHidden().Bg(Color(7))
                    .Border(2).BorderColor(Color(1)).Children(Rows(0, 60, idEvery: 7))))));
            Assert.True(twin.LastCulled > 40, $"the first frame culls the rows below the mask (culled {twin.LastCulled})");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            Assert.True(twin.LastCulled > 40, "a paint-only frame culls them too");
            twin.Step("full frame", (cx, _, side) => Notify(cx, side));
            Assert.True(twin.LastCulled > 40, "a full frame culls them too");
            twin.Step("mouse over the list", (cx, window, _) => cx.SimulateMouseMove(new Point(30, 30), window: window));
        });

        tests.Test("a scroll view culls offscreen rows and reports the same item bounds while scrolling and after ScrollToItem", () =>
        {
            using var twin = new Twin(new Size(140, 110), 1.5f, (cx, side) =>
            {
                var scroll = new ScrollHandle();
                side.Scroll.Add(scroll);
                return cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().P(10).Child(Ui.Div().Id("scroll").W(100).H(80)
                    .FlexCol().OverflowYScroll().TrackScroll(scroll).Children(Rows(0, 300, idEvery: 5)))));
            });
            Assert.True(twin.LastCulled > 250, "rows below the viewport are culled");
            for (int step = 0; step < 3; step++)
                twin.Step($"scroll {step}", (cx, window, _) => Scroll(cx, window, new Point(50, 50), new Point(0, -37.5f)));
            Assert.True(twin.LastCulled > 250, "rows above and below the viewport are culled");
            twin.Step("ScrollToItem", (cx, _, side) => { cx.Update(_ => side.Scroll[0].ScrollToItem(250)); cx.RunUntilParked(); });
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            twin.Step("ScrollToItem back", (cx, _, side) => { cx.Update(_ => side.Scroll[0].ScrollToItem(3)); cx.RunUntilParked(); });
            twin.Step("scroll past the top", (cx, window, _) => Scroll(cx, window, new Point(50, 50), new Point(0, 1000)));
            twin.Step("full frame", (cx, _, side) => Notify(cx, side));
        });

        tests.Test("shadows, negative margins and absolute children that reach into the mask keep their rows painted", () =>
        {
            var black = Rgba.FromRgb(0x000000);
            using var twin = new Twin(new Size(140, 140), 1.25f, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().P(10).Child(side.List = Ui.Div().Id("list").W(100).H(60).FlexCol().OverflowHidden()
                    .Children(Rows(0, 6))                                                                 // 10..70, visible
                    .Children(Rows(6, 3))                                                                 // 70..100, the first within the margin
                    .Child(Row(9).Shadow(new BoxShadow(black, new Point(0, -40), 2)))                     // 100..110: offset into the mask
                    .Child(Row(10).Shadow(new BoxShadow(black, new Point(0, 0), 0, 45)))                  // 110..120: spread
                    .Child(Row(11).Shadow(new BoxShadow(black, new Point(0, 0), 30)))                     // 120..130: blur
                    .Child(Ui.Div().H(10).FlexNone().FlexCol().Child(Ui.Div().W(40).H(8).Mt(-80).Bg(Color(2))))  // 130..140: margin
                    .Child(Ui.Div().H(10).FlexNone().Relative().Child(Ui.Div().Absolute().Top(-100).W(30).H(8).Bg(Color(3)))) // absolute
                    .Child(Row(12).Shadow(new BoxShadow(black, new Point(0, -40), 2, 0, Inset: true)))    // 150..160: inset, culled
                    .Children(Rows(13, 20))                                                               // 160..360, culled
                    .Child(Row(33).Shadow(new BoxShadow(black, new Point(0, 0), 150)))))));               // 360..370: wide blur
            // Two spacer rows, the inset-shadow row and the twenty plain rows.
            int[] culled = [7, 8, 14, .. Enumerable.Range(15, 20)];
            Assert.SequenceEqual(culled, twin.CulledRows(36), "only rows that paint nothing inside the mask are culled");
            Assert.True(twin.Scene(off: true).Shadows.Count >= 4, "the reaching shadows are in the scene");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            Assert.SequenceEqual(culled, twin.CulledRows(36), "paint-only frames cull the same rows");
        });

        tests.Test("a subtree under nested clips that miss each other draws the same primitives as without culling", () =>
        {
            // The list masks 10..110. The clipped row below it gives its children the intersection of the two clips, an empty
            // box at y = 120, which a child spanning y = 120 still meets: the scene keeps that child's quad, so the row is kept.
            using var twin = new Twin(new Size(140, 160), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().P(10).Child(Ui.Div().Id("list").W(100).H(100).FlexCol().OverflowHidden()
                    .Child(Ui.Div().H(100).FlexNone().Bg(Color(0)))
                    .Child(Ui.Div().H(10).FlexNone().Bg(Color(1)))
                    .Child(Ui.Div().H(20).FlexNone().Relative().OverflowHidden().Bg(Color(2))
                        .Child(Ui.Div().Absolute().Top(-7).W(60).H(17).Bg(Color(3)))
                        .Child(Ui.Div().Absolute().Top(40).W(60).H(10).Bg(Color(4))))
                    .Child(Ui.Div().H(20).FlexNone().Relative().OverflowHidden().Bg(Color(5))
                        .Child(Ui.Div().Absolute().Top(40).W(60).H(10).Bg(Color(6)))
                        .Child(Ui.Div().Absolute().Top(-80).W(60).H(10).Bg(Color(8))))
                    .Children(Rows(0, 10))))));
            Assert.True(twin.Scene(off: true).Quads.AsSpan().ToArray().Any(quad => quad.ContentMask.Height == 0 && quad.Bounds.Height > 0),
                "the reference scene keeps a quad under the empty intersection");
            Assert.True(twin.LastCulled > 0, "something is culled");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
        });

        tests.Test("rows with input, focus, text, views, deferred or cached content are never culled", () =>
        {
            int[] plain = [1, 2, 3, 6, 7, 8, 15, 16, 17, 23, 24, 25];
            using var twin = new Twin(new Size(140, 140), 1, (cx, side) =>
            {
                var focus = cx.Update(app => app.FocusHandle().TabStop(true));
                var deep = cx.Update(app => app.FocusHandle().TabStop(true));
                side.Focus.Add(focus);
                side.Focus.Add(deep);
                var view = cx.New(() => new FnView((_, _, _) => Ui.Div().W(30).H(10).Bg(Color(4))));
                var cached = cx.New(() => new FnView((_, _, _) => Ui.Div().W(30).H(10).Bg(Color(5))));
                var tracked = new ScrollHandle();
                var trackedScroll = new ScrollHandle();
                side.Scroll.Add(tracked);
                side.Scroll.Add(trackedScroll);
                var root = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().P(10).Child(side.List = Ui.Div().Id("list").W(100).H(100)
                    .FlexCol().OverflowHidden()
                    .Child(Ui.Div().H(110).FlexNone().Bg(Color(0)))
                    .Children(Rows(0, 3, idEvery: 2))
                    .Child(Ui.Div().Id("click").H(10).FlexNone().Bg(Color(1)).OnClick((_, _, _) => side.Log.Add("click")))
                    .Child(Ui.Div().Id("focus").H(10).FlexNone().Bg(Color(2)).TrackFocus(focus))
                    .Children(Rows(3, 3, idEvery: 2))
                    .Child(Ui.Div().H(10).FlexNone().Child(Ui.Div().Child(Ui.Div().Id("deep").W(20).H(5).TrackFocus(deep))))
                    .Child(Ui.Div().H(12).FlexNone().Child(Ui.Text("offscreen")))
                    .Child(Ui.Div().H(10).FlexNone().Child(view.ToAnyView()))
                    .Child(Ui.Div().H(10).FlexNone().Child(cached.ToAnyView().Cached(s => s.W(30).H(10))))
                    .Child(Ui.Div().H(10).FlexNone().Child(Ui.Deferred(Ui.Div().W(30).H(10).Bg(Color(6)))))
                    .Child(Ui.Div().H(10).FlexNone().KeyContext("Offscreen"))
                    .Children(Rows(6, 3, idEvery: 2))
                    .Child(Ui.Div().Id("hover").H(10).FlexNone().Hover(s => s.Bg(Color(7))))
                    .Child(Ui.Div().Id("inner").H(10).FlexNone().OverflowYScroll().Child(Ui.Div().H(30).Bg(Color(8))))
                    .Child(Ui.Div().H(10).FlexNone().OverflowHidden().TrackScroll(tracked)
                        .Child(Ui.Div().H(6).FlexNone().Bg(Color(1))).Child(Ui.Div().H(6).FlexNone().Bg(Color(2))))
                    .Child(Ui.Div().Id("tracked").H(10).FlexNone().FlexCol().OverflowYScroll().TrackScroll(trackedScroll)
                        .Child(Ui.Div().H(8).FlexNone().Bg(Color(3))).Child(Ui.Div().H(8).FlexNone().Bg(Color(4))))
                    .Child(Ui.Div().H(10).FlexNone().Child(Ui.Canvas((_, _, _) => 0, (bounds, _, window, _) =>
                        window.PaintQuad(Ui.Fill(bounds, Color(9)))).Size(10)))
                    .Children(Rows(9, 3, idEvery: 2)))));
                return root;
            });
            Assert.SequenceEqual(plain, twin.CulledRows(26), "only the plain rows are culled");
            twin.Step("scroll a tracked offscreen row", (cx, _, side) => { cx.Update(_ => side.Scroll[1].ScrollBy(new Point(0, -5))); cx.RunUntilParked(); });
            twin.Step("focus next", (cx, window, _) => { cx.Update(app => window.DispatchAction(new WindowActions.FocusNext(), app)); cx.RunUntilParked(); });
            twin.Step("focus the deep row", (cx, window, _) => { cx.Update(app => window.DispatchAction(new WindowActions.FocusNext(), app)); cx.RunUntilParked(); });
            Assert.SequenceEqual(plain, twin.CulledRows(26), "focus does not change what is culled");
            twin.Step("full frame", (cx, _, side) => Notify(cx, side));
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            Assert.SequenceEqual(plain, twin.CulledRows(26), "paint-only frames cull the same rows");
        });

        tests.Test("keystrokes reach the same listeners with nothing focused when culling leaves a single painted child", () =>
        {
            // With nothing focused, keys go to the end of the chain of only children from the root (DispatchTree.UnfocusedTarget).
            // The list keeps two dispatch children, so the target stays the list and the row's listener stays out of the path.
            using var twin = new Twin(new Size(120, 120), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().KeyContext("Root").OnKeyDown((_, _, _) => side.Log.Add("root")).FlexCol()
                    .Child(Ui.Div().Id("one").W(100).H(17).FlexCol().OverflowHidden()
                        .Child(Ui.Div().H(20).FlexNone().KeyContext("Row").OnKeyDown((_, _, _) => side.Log.Add("row")))
                        .Children(Rows(0, 6))))));
            Assert.Equal(6L, twin.LastCulled, "all rows but the first are culled");
            twin.Step("keystroke", (cx, window, _) => cx.SimulateKeystrokes("a", window));
            twin.Step("keystroke on a paint-only frame", (cx, window, _) => { RefreshPaint(cx, window); cx.SimulateKeystrokes("b", window); });

            using var all = new Twin(new Size(120, 120), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().KeyContext("Root").OnKeyDown((_, _, _) => side.Log.Add("root"))
                    .Child(Ui.Div().Id("none").W(100).H(20).Mt(-80).FlexCol().OverflowHidden().Children(Rows(0, 4))))));
            Assert.Equal(4L, all.LastCulled, "every row is culled");
            all.Step("keystroke", (cx, window, _) => cx.SimulateKeystrokes("a", window));
        });

        tests.Test("random clipped trees draw the same with and without culling at fractional scales and offsets", () =>
        {
            long culled = 0;
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
                for (int seed = 0; seed < 6; seed++)
                {
                    string at = $"scale {scale} seed {seed}";
                    using var twin = new Twin(new Size(160, 160), scale, (cx, side) =>
                        cx.OpenWindow(() => new FnView((_, _, _) => RandomTree(new Random(seed * 7919 + (int)(scale * 100))))), at);
                    var r = new Random(seed);
                    for (int step = 0; step < 3; step++)
                    {
                        var point = new Point(r.Next(4, 156) + 0.5f, r.Next(4, 156) + 0.25f);
                        var delta = new Point(r.Next(-30, 30) + 0.25f, r.Next(-60, 60) + 0.5f);
                        twin.Step($"{at}: scroll {step}", (cx, window, _) => Scroll(cx, window, point, delta));
                    }
                    twin.Step($"{at}: paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
                    twin.Step($"{at}: full frame", (cx, _, side) => Notify(cx, side));
                    culled += twin.Culled;
                }
            Assert.True(culled > 1000, $"the random trees exercise culling (culled {culled})");
        });

        tests.Test("a child with an infinite width or height inside the mask is painted as without culling at scales 1 and 1.5", () =>
        {
            foreach (float scale in new[] { 1f, 1.5f })
                foreach (bool wide in new[] { true, false })
                    HugeChild(scale, wide, float.PositiveInfinity);
        });

        tests.Test("a child whose float.MaxValue width or height rounds to infinity at scale 2 is painted as without culling", () =>
        {
            foreach (bool wide in new[] { true, false })
                HugeChild(2, wide, float.MaxValue);
        });

        tests.Test("a row with a negative layout width and a blurred shadow that reaches into the mask is painted", () =>
        {
            // MinW(-200) lets the negative width and padding through layout: the row's box ends 100px left of its origin, outside
            // the mask, while Window.PaintShadows clamps the shadow box to width 0 at the origin, so the blur shows in the mask.
            var black = Rgba.FromRgb(0x000000);
            using var twin = new Twin(new Size(140, 100), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().P(8).Child(side.List = Ui.Div().Id("list").W(100).H(60).FlexCol().OverflowHidden()
                    .Child(Row(0))
                    .Child(Ui.Div().H(10).FlexNone().MinW(-200).W(-100).Px(-60).Shadow(new BoxShadow(black, new Point(0, 0), 5)))
                    .Children(Rows(2, 10))))));
            var row = twin.List(off: true).ChildElements[1].Bounds;
            Assert.True(row.Width < 0, $"the row is laid out with a negative width ({row})");
            Assert.True(twin.LastCulled > 0, $"rows past the mask are culled (culled {twin.LastCulled})");
            Assert.False(twin.CulledRows(12).Contains(1), "the negative-width row is not culled");
            Assert.True(twin.Scene(off: true).Shadows.Count >= 1, "the reference scene keeps the shadow");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            Assert.False(twin.CulledRows(12).Contains(1), "a paint-only frame keeps the row too");
        });

        tests.Test("a clipped list in a cached view records, replays and refreshes paint the same", () =>
        {
            using var twin = new Twin(new Size(140, 100), 1.25f, (cx, side) =>
            {
                var scroll = new ScrollHandle();
                side.Scroll.Add(scroll);
                var list = cx.New(() => new FnView((view, _, _) => Ui.Div().Id("list").W(100).H(60).FlexCol().OverflowYScroll()
                    .TrackScroll(scroll).Children(Rows(view.Value, 80, idEvery: 3))));
                side.Views.Add(list);
                return cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().P(5).FlexRow()
                    .Child(list.ToAnyView().Cached(s => s.W(100).H(60)))
                    .Child(Ui.Div().W(20).H(20).Bg(Color(3)))));
            });
            Assert.True(twin.LastCulled > 50, "the list culls");
            for (int tick = 0; tick < 2; tick++) twin.Step($"root frame {tick}", (cx, _, side) => Notify(cx, side));
            Assert.True(twin.Window(off: false).CachedViewReplays > 0, "the list replays");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            twin.Step("scroll the list", (cx, window, _) => Scroll(cx, window, new Point(30, 30), new Point(0, -25.5f)));
            for (int tick = 0; tick < 2; tick++) twin.Step($"root frame after scrolling {tick}", (cx, _, side) => Notify(cx, side));
            twin.Step("list renders", (cx, _, side) =>
            {
                cx.Update(app => side.Views[0].Update(app, (view, c) => { view.Value++; c.Notify(); }));
                cx.RunUntilParked();
            });
            twin.Step("paint-only frame after the list renders", (cx, window, _) => RefreshPaint(cx, window));
        });

        tests.Test("a culled row whose new shadow or listener needs painting paints again", () =>
        {
            var black = Rgba.FromRgb(0x000000);
            using var twin = new Twin(new Size(120, 80), 1.5f, (cx, side) =>
            {
                side.Rows.AddRange(Rows(0, 30, idEvery: 4));
                return cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().P(5)
                    .Child(side.List = Ui.Div().Id("list").W(100).H(50).FlexCol().OverflowHidden().Children(side.Rows))));
            });
            int[] culled = twin.CulledRows(30);
            Assert.True(culled.Length > 20 && culled.Contains(20), "rows below the mask are culled");
            twin.Step("shadow added before a paint-only frame", (cx, window, side) =>
            {
                side.Rows[20].Shadow(new BoxShadow(black, new Point(0, -170), 2));
                RefreshPaint(cx, window);
            });
            Assert.SequenceEqual(culled.Where(row => row != 20), twin.CulledRows(30), "the row with the reaching shadow is painted");
            twin.Step("full frame", (cx, _, side) => Notify(cx, side));
            Assert.SequenceEqual(culled.Where(row => row != 20), twin.CulledRows(30), "and stays painted");
            twin.Step("background changed on a culled row", (cx, window, side) =>
            {
                side.Rows[25].Bg(Color(9));
                RefreshPaint(cx, window);
            });
            twin.Step("shadow removed", (cx, window, side) =>
            {
                side.Rows[20].Style.BoxShadows = null;
                RefreshPaint(cx, window);
                Notify(cx, side);
            });
            Assert.SequenceEqual(culled, twin.CulledRows(30), "the row is culled again");
            // Layout found row 24 inert; a listener added before a paint-only frame must still keep it from being culled.
            twin.Step("click listener added to a culled row", (cx, window, side) =>
            {
                side.Rows[24].OnClick((_, _, _) => side.Log.Add("late click"));
                RefreshPaint(cx, window);
            });
            Assert.SequenceEqual(culled.Where(row => row != 24), twin.CulledRows(30), "the row with a listener is painted");
        });

        tests.Test("the inspector, diagnostics and input node collection turn culling off", () =>
        {
            using var cx = TestAppContext.New(new Size(120, 80));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull()
                .Child(Ui.Div().Id("list").W(100).H(50).FlexCol().OverflowHidden().Children(Rows(0, 30))))).Window;
            long Culled(Action frame)
            {
                long before = Div.CulledChildren;
                frame();
                return Div.CulledChildren - before;
            }
            Assert.True(Culled(() => RefreshPaint(cx, window)) > 20, "culling is on by default");
            cx.Update(_ => window.Diagnostics.Enabled = true);
            Assert.Equal(0L, Culled(() => RefreshPaint(cx, window)), "diagnostics");
            cx.Update(_ => window.Diagnostics.Enabled = false);
            Assert.True(Culled(() => RefreshPaint(cx, window)) > 20, "culling is back on");
            cx.Update(_ => window.CollectInputNodes = true);
            Assert.Equal(0L, Culled(() => RefreshPaint(cx, window)), "input node collection");
            cx.Update(_ => window.CollectInputNodes = false);
            Assert.True(Culled(() => RefreshPaint(cx, window)) > 20, "culling is back on");
        });

        tests.Test("a pressed row scrolled out of view gets the same release as without culling", () =>
        {
            using var twin = new Twin(new Size(120, 100), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().Child(Ui.Div().Id("scroll").W(100).H(60).FlexCol().OverflowYScroll()
                    .Children(Enumerable.Range(0, 60).Select(i => i % 4 == 0
                        ? Ui.Div().Id($"press{i}").H(10).FlexNone().Bg(Color(i)).Active(s => s.Bg(Color(i + 1)))
                            .OnClick((_, _, _) => side.Log.Add($"click{i}"))
                        : Row(i)))))));
            twin.Step("press", (cx, window, _) => cx.SimulateMouseDown(new Point(20, 5), window: window));
            twin.Step("scroll the pressed row out", (cx, window, _) => Scroll(cx, window, new Point(20, 5), new Point(0, -200)));
            twin.Step("release", (cx, window, _) => cx.SimulateMouseUp(new Point(20, 5), window: window));
            twin.Step("scroll back", (cx, window, _) => Scroll(cx, window, new Point(20, 5), new Point(0, 200)));
            twin.Step("click", (cx, window, _) => cx.SimulateClick(new Point(20, 5), window: window));
            Assert.True(twin.LastCulled > 20, "plain rows are culled");
        });

        tests.Test("a cached view moved by its scroll parent culls and replays the same as without culling", () =>
        {
            using var twin = new Twin(new Size(120, 110), 1.5f, (cx, side) =>
            {
                var scroll = new ScrollHandle();
                side.Scroll.Add(scroll);
                var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().W(100).FlexCol().Children(Rows(0, 40, idEvery: 6))));
                side.Views.Add(pane);
                return cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().P(5).Child(Ui.Div().Id("scroll").W(100).H(80)
                    .FlexCol().OverflowYScroll().TrackScroll(scroll)
                    .Child(Ui.Div().W(100).H(20).FlexNone().Bg(Color(2)))
                    .Child(pane.ToAnyView().Cached(s => s.W(100).H(400).FlexNone()))
                    .Child(Ui.Div().W(100).H(20).FlexNone().Bg(Color(4))))));
            });
            Assert.True(twin.LastCulled > 30, $"rows of the cached view are culled (culled {twin.LastCulled})");
            for (int step = 0; step < 3; step++)
                twin.Step($"scroll {step}", (cx, window, _) => Scroll(cx, window, new Point(40, 40), new Point(0, -15.5f)));
            for (int tick = 0; tick < 2; tick++) twin.Step($"root frame {tick}", (cx, _, side) => Notify(cx, side));
            Assert.True(twin.Window(off: false).CachedViewReplays > 0, "the moved view replays once it rests");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            twin.Step("scroll back", (cx, window, _) => Scroll(cx, window, new Point(40, 40), new Point(0, 46.5f)));
            twin.Step("root frame after scrolling back", (cx, _, side) => Notify(cx, side));
            twin.Step("scroll far", (cx, window, _) => Scroll(cx, window, new Point(40, 40), new Point(0, -200.25f)));
            twin.Step("root frame after scrolling far", (cx, _, side) => Notify(cx, side));
        });

        tests.Test("offscreen rows with accessibility nodes are kept and the tree matches", () =>
        {
            using var twin = new Twin(new Size(120, 80), 1, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
                Ui.Div().SizeFull().P(5).Child(side.List = Ui.Div().Id("list").W(100).H(50).FlexCol().OverflowHidden()
                    .Role(AccessibilityRole.List).AriaLabel("Items")
                    .Children(Enumerable.Range(0, 40).Select(i => i % 4 == 0 ? Row(i).Id($"item{i}").Role(AccessibilityRole.ListItem).AriaLabel($"Item {i}") : Row(i)))))));
            twin.Step("accessibility on", (cx, window, _) => { cx.Update(_ => window.AccessibilityActive = true); cx.RunUntilParked(); });
            int[] culled = twin.CulledRows(40);
            Assert.True(culled.Length > 25 && culled.All(row => row % 4 != 0), $"plain rows are culled, rows with nodes are not ({string.Join(",", culled)})");
            Assert.Equal(11, twin.Window(off: false).AccessibilityTree.Nodes.Count, "the list and its ten items");
            twin.Step("paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
            twin.Step("full frame", (cx, _, side) => Notify(cx, side));
        });

        tests.Test("rows wrapped in a non-clipping div inside a scroll view are culled", () =>
        {
            using var twin = new Twin(new Size(120, 100), 1, (cx, side) =>
            {
                var scroll = new ScrollHandle();
                side.Scroll.Add(scroll);
                return cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull().Child(Ui.Div().Id("scroll").W(100).H(80)
                    .OverflowYScroll().TrackScroll(scroll).Child(Ui.Div().FlexCol().Children(Rows(0, 200))))));
            });
            Assert.True(twin.LastCulled > 180, $"the wrapper's rows are culled (culled {twin.LastCulled})");
            twin.Step("scroll", (cx, window, _) => Scroll(cx, window, new Point(50, 50), new Point(0, -555.5f)));
            Assert.True(twin.LastCulled > 180, "rows on both sides of the viewport are culled");
        });
    });

    // A clipping column (wide) or row whose second child has the given width (or height) and starts inside the mask, followed
    // by children past the mask. Layout bounds of size infinity, or of float.MaxValue once LayoutEngine.Round scales them,
    // reach the culling test as infinite, and the reference scene keeps the child's quad because it crosses the mask.
    static void HugeChild(float scale, bool wide, float size)
    {
        string at = $"{(wide ? "width" : "height")} {size} at scale {scale}:";
        using var twin = new Twin(new Size(140, 100), scale, (cx, side) => cx.OpenWindow(() => new FnView((_, _, _) =>
        {
            var list = side.List = Ui.Div().Id("list").W(100).H(60).OverflowHidden().Bg(Color(7));
            if (wide)
                list.FlexCol().Child(Ui.Div().H(10).FlexNone().Bg(Color(2))).Child(Ui.Div().H(10).W(size).FlexNone().Bg(Color(3)))
                    .Children(Rows(0, 12).Select(row => row.W(100)));
            else
                list.FlexRow().Child(Ui.Div().W(10).H(10).FlexNone().Bg(Color(2))).Child(Ui.Div().W(10).H(size).FlexNone().Bg(Color(3)))
                    .Children(Enumerable.Range(0, 20).Select(i => Ui.Div().W(10).H(10).FlexNone().Bg(Color(i))));
            return Ui.Div().SizeFull().P(8).Child(list);
        })), at);
        Assert.True(twin.LastCulled > 0, $"{at} children past the mask are culled (culled {twin.LastCulled})");
        Assert.False(twin.CulledRows(2).Contains(1), $"{at} the huge child is not culled");
        Assert.True(twin.Scene(off: true).Quads.AsSpan().ToArray().Any(quad =>
            float.IsPositiveInfinity(wide ? quad.Bounds.Width : quad.Bounds.Height)), $"{at} the reference scene keeps the infinite quad");
        twin.Step($"{at} paint-only frame", (cx, window, _) => RefreshPaint(cx, window));
        twin.Step($"{at} full frame", (cx, _, side) => Notify(cx, side));
    }

    // A random tree of divs under a few clipping containers: fractional sizes, negative margins, absolute children, shadows,
    // borders and nested clips and scroll views.
    static Div RandomTree(Random r)
    {
        int ids = 0;
        var root = Ui.Div().SizeFull().FlexCol().P(4).Gap(3);
        int containers = r.Next(1, 4);
        for (int c = 0; c < containers; c++)
        {
            var container = Ui.Div().Id($"c{c}").W(Len(r, 60, 150)).H(Len(r, 30, 90)).FlexNone().Bg(Color(r.Next(10)));
            Clip(r, container, ref ids, scrollable: true);
            if (r.Next(2) == 0) container.FlexCol(); else container.FlexRow();
            int count = r.Next(8, 30);
            for (int i = 0; i < count; i++) container.Child(RandomNode(r, 2, ref ids));
            root.Child(container);
        }
        return root;
    }

    static Div RandomNode(Random r, int depth, ref int ids)
    {
        var div = Ui.Div().FlexNone().W(Len(r, 4, 70)).H(Len(r, 3, 40));
        if (r.Next(3) != 0) div.Bg(Color(r.Next(10)));
        if (r.Next(4) == 0) div.Border(r.Next(1, 3)).BorderColor(Color(r.Next(10)));
        if (r.Next(5) == 0) div.Rounded(r.Next(1, 6));
        if (r.Next(5) == 0)
            div.Shadow(new BoxShadow(Color(r.Next(10)), new Point(r.Next(-30, 31), r.Next(-30, 31)), r.Next(0, 12), r.Next(-4, 8), Inset: r.Next(6) == 0));
        if (r.Next(5) == 0) div.Mt(-Len(r, 0, 30));
        if (r.Next(6) == 0) div.Ml(-Len(r, 0, 30));
        if (r.Next(7) == 0) div.Absolute().Top(Len(r, -60, 120)).Left(Len(r, -40, 100));
        if (r.Next(8) == 0) div.Id($"n{ids++}");
        if (depth > 0 && r.Next(3) != 0)
        {
            Clip(r, div, ref ids, scrollable: r.Next(3) == 0);
            if (r.Next(2) == 0) div.FlexCol(); else div.FlexRow();
            if (r.Next(4) == 0) div.Relative();
            int count = r.Next(1, 8);
            for (int i = 0; i < count; i++) div.Child(RandomNode(r, depth - 1, ref ids));
        }
        return div;
    }

    static void Clip(Random r, Div div, ref int ids, bool scrollable)
    {
        switch (r.Next(scrollable ? 6 : 4))
        {
            case 0: div.OverflowHidden(); break;
            case 1: div.OverflowXHidden(); break;
            case 2: div.OverflowYHidden(); break;
            case 3: break;
            case 4: div.Id($"s{ids++}").OverflowYScroll(); break;
            default: div.Id($"s{ids++}").OverflowScroll(); break;
        }
    }

    static float Len(Random r, int min, int max) => r.Next(min, max) + r.Next(4) * 0.25f;

    // What a test app keeps per side: focus handles (focus ids differ between the two apps), scroll handles, a listener log,
    // retained rows and views.
    sealed class Side
    {
        public WindowHandle<FnView>? Root;
        public Div? List;
        public readonly List<FocusHandle> Focus = new();
        public readonly List<ScrollHandle> Scroll = new();
        public readonly List<string> Log = new();
        public readonly List<Div> Rows = new();
        public readonly List<Entity<FnView>> Views = new();
    }

    // The same app twice: side 0 culls, side 1 (the reference) doesn't. Steps run on both and every step is checked.
    sealed class Twin : IDisposable
    {
        readonly TestAppContext[] _cx = new TestAppContext[2];
        readonly Side[] _side = [new(), new()];
        readonly string _name;

        /// <summary>Children the culling side culled in the last step and in all steps.</summary>
        public long LastCulled { get; private set; }
        public long Culled { get; private set; }

        public Twin(Size size, float scale, Func<TestAppContext, Side, WindowHandle<FnView>> open, string name = "")
        {
            _name = name;
            for (int side = 0; side < 2; side++) _cx[side] = TestAppContext.New(size, scale);
            Step("first frame", (cx, _, side) => side.Root = open(cx, side), opening: true);
        }

        public Window Window(bool off) => _side[off ? 1 : 0].Root!.Window;

        /// <summary>The children of the culling side's list (Side.List) its last prepaint culled.</summary>
        public int[] CulledRows(int count) => Enumerable.Range(0, count).Where(Assert.NotNull(_side[0].List).ChildCulled).ToArray();
        public Div List(bool off) => Assert.NotNull(_side[off ? 1 : 0].List);
        public Scene Scene(bool off) => Assert.NotNull(_cx[off ? 1 : 0].Scene(Window(off)));

        public void Step(string when, Action<TestAppContext, Window, Side> step) => Step(when, step, opening: false);

        void Step(string when, Action<TestAppContext, Window, Side> step, bool opening)
        {
            for (int side = 0; side < 2; side++)
            {
                long before = Div.CulledChildren;
                On(side, () => step(_cx[side], opening ? null! : _side[side].Root!.Window, _side[side]));
                long culled = Div.CulledChildren - before;
                if (side == 0) { LastCulled = culled; Culled += culled; }
                else Assert.Equal(0L, culled, $"{_name} {when}: the reference app culls nothing");
            }
            Check(when);
        }

        static void On(int side, Action action)
        {
            bool was = Div.CullOffscreenChildren;
            Div.CullOffscreenChildren = side == 0;
            try { action(); }
            finally { Div.CullOffscreenChildren = was; }
        }

        void Check(string when)
        {
            when = $"{_name} {when}".Trim();
            Scene? culling = null, reference = null;
            RgbaImage? culled = null, painted = null;
            string? culledInput = null, paintedInput = null;
            On(0, () => { culling = _cx[0].Scene(Window(false)); culled = _cx[0].Capture(Window(false)); culledInput = Describe(0); });
            On(1, () => { reference = _cx[1].Scene(Window(true)); painted = _cx[1].Capture(Window(true)); paintedInput = Describe(1); });
            SameScene(Assert.NotNull(reference), Assert.NotNull(culling), when);
            var a = Assert.NotNull(painted);
            var b = Assert.NotNull(culled);
            Assert.True(a.Width == b.Width && a.Height == b.Height && a.Pixels.AsSpan().SequenceEqual(b.Pixels), $"{when}: pixels differ");
            Assert.Equal(paintedInput, culledInput, $"{when}: input, state and scroll differ");
        }

        string Describe(int index)
        {
            var side = _side[index];
            var window = side.Root!.Window;
            var input = window.InputSnapshot();
            var text = new StringBuilder();
            text.Append($"path={Ids(input.DispatchPath)} keys={window.KeyContextPath()} focused={FocusIndex(input.Focused)} rendered={input.FocusRendered} ");
            text.Append($"tab=[{string.Join(",", input.TabOrder.Select(id => FocusIndex(id)))}] hovered=[{string.Join(",", input.HoveredHitboxes)}] ");
            text.Append($"captured={input.CapturedHitbox} cursor={input.Cursor} drag={input.Dragging} tooltip={input.Tooltip} nodes={input.Nodes.Count} ");
            var diagnostics = window.Diagnostics;
            text.Append($"states={diagnostics.ElementStates} layoutNodes={diagnostics.LayoutNodes} frames={diagnostics.Frames} ");
            text.Append($"layouts={diagnostics.LayoutPasses} paintOnly={diagnostics.PaintOnlyFrames} replays={window.CachedViewReplays} ");
            text.Append($"log=[{string.Join(",", side.Log)}]");
            if (window.AccessibilityActive) text.Append($"\naccessibility {string.Join("\n", window.AccessibilityTree.Nodes)}");
            foreach (var scroll in side.Scroll)
            {
                text.Append($"\nscroll offset={scroll.Offset} bounds={scroll.Bounds} content={scroll.ContentSize} items={scroll.ChildrenCount}");
                if (scroll.ChildrenCount > 0) text.Append($" top={scroll.TopItem} bottom={scroll.BottomItem}");
                for (int item = 0; item < scroll.ChildrenCount; item++) text.Append($" {scroll.BoundsForItem(item)}");
            }
            return text.ToString();

            string FocusIndex(FocusId? id) => id is { } focus ? $"f{side.Focus.FindIndex(handle => handle.Id == focus)}" : "none";
            string Ids(string path) => Regex.Replace(path, @"#(\d+)", match =>
                $"#f{side.Focus.FindIndex(handle => handle.Id.Value.ToString() == match.Groups[1].Value)}");
        }

        public void Dispose()
        {
            foreach (var cx in _cx) cx?.Dispose();
        }
    }

    static void SameScene(Scene reference, Scene culling, string when)
    {
        Same("shadows", reference.Shadows, culling.Shadows, when);
        Same("quads", reference.Quads, culling.Quads, when);
        Same("underlines", reference.Underlines, culling.Underlines, when);
        Same("monochrome sprites", reference.MonochromeSprites, culling.MonochromeSprites, when);
        Same("polychrome sprites", reference.PolychromeSprites, culling.PolychromeSprites, when);
        Same("surfaces", reference.Surfaces, culling.Surfaces, when);
        Same("paths", reference.Paths, culling.Paths, when);
        Same("path vertices", reference.PathVertices, culling.PathVertices, when);
        Same("inset shadows", reference.InsetShadows, culling.InsetShadows, when);
    }

    static void Same<T>(string name, PrimitiveList<T> reference, PrimitiveList<T> culling, string when) where T : struct
    {
        Assert.Equal(reference.Count, culling.Count, $"{when}: {name} count");
        var a = reference.AsSpan();
        var b = culling.AsSpan();
        for (int i = 0; i < a.Length; i++)
        {
            bool same = RuntimeHelpers.IsReferenceOrContainsReferences<T>()
                ? EqualityComparer<T>.Default.Equals(a[i], b[i])
                : MemoryMarshal.AsBytes(a.Slice(i, 1)).SequenceEqual(MemoryMarshal.AsBytes(b.Slice(i, 1)));
            Assert.True(same, $"{when}: {name}[{i}] differs");
        }
    }
}
