using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

sealed class StateProbe : Element<bool, int>
{
    readonly ElementId _id;
    public static List<int> Seen = new();
    public StateProbe(ElementId id) { _id = id; }
    public override ElementId? ElementId => _id;
    public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
        => (window.RequestLayout(new Style { Width = 10, Height = 10 }, [], cx), true);
    public override int Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
        => window.WithElementState<Box, int>(id!, (s, w) => { var b = s ?? new Box(); b.N++; Seen.Add(b.N); return (b.N, b); });
    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref int n, Window window, App cx)
        => window.PaintQuad(Ui.Fill(bounds, Rgba.Black));
    public sealed class Box { public int N; }
}

sealed class Badge(string label) : IRenderOnce
{
    public IIntoElement Render(Window window, App cx) => Ui.Div().P1().Bg(Rgba.FromRgb(0xff0000)).Child(label);
}

static class ElementTests
{
    public static void Register(TestRegistry t) => t.Group("elements", t =>
    {
        t.Test("element state retained across frames, dropped when not painted", () =>
        {
            StateProbe.Seen.Clear();
            bool show = true;
            var (cx, h) = H.Window((v, w, c) => Ui.Div().When(show, d => d.Child(new StateProbe("probe"))));
            using var _ = cx;
            cx.Draw(); cx.Draw();
            Assert.SequenceEqual([1, 2, 3], StateProbe.Seen);
            show = false; cx.Draw();
            show = true; cx.Draw();
            Assert.SequenceEqual([1, 2, 3, 1], StateProbe.Seen, "state dropped after a frame without the element");
        });
        t.Test("paint order: shadow, background, children, border", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().Size(100).Bg(Rgba.White).Border1().BorderColor(Rgba.Black).ShadowSm()
                .Child(Ui.Div().Size(10).Bg(Rgba.FromRgb(0x00ff00))));
            using var _c = cx;
            var s = cx.Scene()!;
            Assert.Equal(2, s.Shadows.Count, "shadow_sm has two layers (upstream)");
            Assert.Equal(3, s.Quads.Count);
            Assert.True(s.Shadows[0].Order < s.Quads[0].Order);
            Assert.Equal(Rgba.White, s.Quads[0].Background.Color0);
            Assert.Equal(Rgba.FromRgb(0x00ff00), s.Quads[1].Background.Color0);
            Assert.Equal(Rgba.Black, s.Quads[2].BorderColor);
            Assert.Equal(1f, s.Quads[2].BorderWidths.Top);
            var kinds = s.Batches().Select(b => b.Kind).ToArray();
            Assert.SequenceEqual([PrimitiveKind.Shadow, PrimitiveKind.Quad], kinds);
        });
        t.Test("overflow hidden clips children via content mask", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().P(10).Child(Ui.Div().Size(50).OverflowHidden().Child(Ui.Div().W(200).H(20).Bg(Rgba.Black))), scale: 2);
            using var _c = cx;
            var q = cx.Scene()!.Quads[0];
            Assert.Equal(new Bounds(20, 20, 400, 40), q.Bounds);
            Assert.Equal(new Bounds(20, 20, 100, 100), q.ContentMask);
        });
        t.Test("fully clipped primitives are culled", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().Size(50).OverflowHidden().Child(Ui.Div().H(60)).Child(Ui.Div().Size(10).Bg(Rgba.Black)));
            using var _c = cx;
            Assert.Equal(0, cx.Scene()!.Quads.Count);
        });
        t.Test("opacity multiplies alpha of descendants", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().Opacity(0.5f).Child(Ui.Div().Size(10).Bg(Rgba.Black).Opacity(0.5f)));
            using var _c = cx;
            Assert.Near(0.25f, cx.Scene()!.Quads[0].Background.Color0.A);
        });
        t.Test("rounded corners and gradient background", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().Size(40).RoundedMd().Bg(Background.LinearGradient(90, Rgba.Black, Rgba.White)), scale: 2);
            using var _c = cx;
            var q = cx.Scene()!.Quads[0];
            Assert.Near(12, q.CornerRadii.TopLeft);
            Assert.Equal(BackgroundKind.LinearGradient, q.Background.Kind);
        });
        t.Test("text paints one sprite per visible glyph with run colors", () =>
        {
            var red = Rgba.FromRgb(0xff0000);
            var (cx, _) = H.Window((v, w, c) => Ui.Div().TextColor(Rgba.Black).Child(new StyledText("ab cd").WithHighlights([(3, 5, new HighlightStyle(Color: red, Underline: new UnderlineStyle(2)))])));
            using var _c = cx;
            var s = cx.Scene()!;
            Assert.Equal(4, s.MonochromeSprites.Count, "space has no sprite");
            Assert.Equal(Rgba.Black, s.MonochromeSprites[0].Color);
            Assert.Equal(red, s.MonochromeSprites[3].Color);
            Assert.Equal(1, s.Underlines.Count);
            Assert.Near(24, s.Underlines[0].Bounds.Left);
            Assert.Near(16, s.Underlines[0].Bounds.Width);
        });
        t.Test("emoji paints polychrome sprite", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().Child("a😀"));
            using var _c = cx;
            Assert.Equal(1, cx.Scene()!.PolychromeSprites.Count);
            Assert.Equal(1, cx.Scene()!.MonochromeSprites.Count);
        });
        t.Test("text style inheritance (size, color)", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().TextSize(32).TextColor(Rgba.White).Child(Ui.Div().Child("x")));
            using var _c = cx;
            var sp = cx.Scene()!.MonochromeSprites[0];
            Assert.Equal(Rgba.White, sp.Color);
            Assert.Near(16, sp.Bounds.Width, msg: "advance 0.5em at 32px");
        });
        t.Test("truncate shows ellipsis", () =>
        {
            StyledText? text = null;
            var (cx, _) = H.Window((v, w, c) => Ui.Div().W(40).TruncateText().Child(text = new StyledText("abcdefghij")));
            using var _c = cx;
            Assert.Equal("abcd…", text!.Layout.Text);
        });
        t.Test("text center alignment", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().W(100).TextCenter().Child("ab"));
            using var _c = cx;
            Assert.Near(42, cx.Scene()!.MonochromeSprites[0].Bounds.Left);
        });
        t.Test("text layout hit testing in window coordinates", () =>
        {
            StyledText? text = null;
            var (cx, _) = H.Window((v, w, c) => Ui.Div().P(10).Child(text = new StyledText("hello")));
            using var _c = cx;
            var l = text!.Layout;
            Assert.Equal(new Point(26, 10), l.PositionForIndex(2));
            Assert.Equal(2, l.IndexForPosition(new Point(27, 15)));
            Assert.Equal(5, l.ClosestIndexForPosition(new Point(200, 15)));
        });
        t.Test("canvas gets its bounds in prepaint and paint", () =>
        {
            Bounds pb = default, qb = default;
            var (cx, _) = H.Window((v, w, c) => Ui.Div().P(5).Child(Ui.Canvas((b, w2, c2) => { pb = b; return 7; }, (b, s, w2, c2) => { qb = b; Assert.Equal(7, s); }).W(30).H(20)));
            using var _c = cx;
            Assert.Equal(new Bounds(5, 5, 30, 20), pb);
            Assert.Equal(pb, qb);
        });
        t.Test("custom element + IRenderOnce component", () =>
        {
            var (cx, _) = H.Window((v, w, c) => Ui.Div().Flex().Child(new StateProbe("p")).Child(new Badge("hi")));
            using var _c = cx;
            var s = cx.Scene()!;
            Assert.Equal(2, s.Quads.Count);
            Assert.Equal(new Bounds(10, 0, 24, 34), s.Quads[1].Bounds);
        });
        t.Test("nested views render as children", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            Entity<FnView>? child = null;
            var h = cx.OpenWindow((w, app) =>
            {
                child = app.New(() => new FnView((v, w2, c) => Ui.Div().Size(10).Bg(Rgba.Black)));
                return app.New(() => new FnView((v, w2, c) => Ui.Div().P(5).Child(child)));
            });
            Assert.Equal(new Bounds(5, 5, 10, 10), cx.Scene()!.Quads[0].Bounds);
            int before = h.Read(cx.App).Renders, childBefore = child!.Read(cx.App).Renders;
            long frames = h.Window.FrameCount;
            cx.Update(app => child!.Update(app, (v, c) => c.Notify()));
            cx.RunUntilParked();
            Assert.Equal(frames + 1, h.Window.FrameCount, "window redraws when a child view notifies");
            Assert.Equal(childBefore + 1, child.Read(cx.App).Renders, "the child renders again");
            // Without view reuse every view renders on every frame; with it, the root keeps its tree.
            Assert.Equal(h.Window.ViewReuse ? before : before + 1, h.Read(cx.App).Renders, "root view renders");
        });
        t.Test("non-view entity as child gives a clear error", () =>
        {
            using var cx = TestAppContext.New();
            var model = cx.New(() => new Counter());
#pragma warning disable GPX1002 // deliberate: the test checks the runtime error that GPX1002 reports earlier
            var ex = Assert.Throws<InvalidOperationException>(() => cx.OpenWindow((w, app) => app.New(() => new FnView((v, w2, c) => Ui.Div().Child(model)))));
#pragma warning restore GPX1002
            Assert.True(ex.Message.Contains("IRender"), ex.Message);
        });
        t.Test("uniform list renders only visible range; scroll to item", () =>
        {
            var handle = new UniformListScrollHandle();
            var rendered = new List<ItemRange>();
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(200).Child(
                Ui.UniformList("list", 10_000, (range, w2, c2) => { rendered.Add(range); return range.Select(i => Ui.Div().H(20).Child("row " + i)); })
                    .TrackScroll(handle).SizeFull()), 200, 200);
            using var _c = cx;
            Assert.Equal(new ItemRange(0, 10), handle.VisibleRange);
            Assert.Near(20, handle.ItemHeight);
            Assert.True(rendered.All(r => r.Count <= 10), "never renders more than the viewport");
            handle.ScrollToItem(500);
            cx.Draw();
            Assert.Equal(new ItemRange(500, 510), handle.VisibleRange);
            Assert.Near(-10000, handle.Offset.Y);
            handle.ScrollToItem(505); // already visible → no scroll
            cx.Draw();
            Assert.Near(-10000, handle.Offset.Y);
            handle.ScrollToItem(600, ScrollStrategy.Center);
            cx.Draw();
            Assert.Near(-(600 * 20 - 90), handle.Offset.Y);
            handle.Offset = new Point(0, -1e9f);
            cx.Draw();
            Assert.Near(-(10_000 * 20 - 200), handle.Offset.Y, msg: "offset clamped to content");
            Assert.Equal(new ItemRange(9990, 10000), handle.VisibleRange);
            var sprites = cx.Scene()!.MonochromeSprites;
            Assert.True(sprites.Count > 0);
            for (int i = 0; i < sprites.Count; i++) Assert.True(sprites[i].Bounds.Top >= 0 && sprites[i].Bounds.Bottom <= 200 + 30);
        });
    });
}
