using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Gpx extension (coord/issues/S-B-layout-cache.md): a full frame whose layout tree equals the previous frame's reuses the layout.
static class LayoutReuseTests
{
    sealed class Themed : IRender<Themed>
    {
        public bool Dark;
        public string Label = "hello world, a label that wraps";
        public bool WithList;
        public IIntoElement Render(Window window, Context<Themed> cx)
        {
            var fg = Dark ? Rgba.White : Rgba.Black;
            var root = Ui.Div().SizeFull().Flex().FlexCol().Gap(Units.Px(4)).Bg(Dark ? Rgba.Black : Rgba.White).TextColor(fg).Children(
                Ui.Div().Id("title").W(Units.Px(120)).Child(Label),
                Ui.Div().Flex().Gap(Units.Px(8)).Children(Ui.Div().W(Units.Px(40)).H(Units.Px(20)).Bg(fg), Ui.Div().FlexGrow().H(Units.Px(20))));
            if (WithList) root = root.Child(Ui.UniformList("rows", 100, (r, w, a) => r.Select(i => (IIntoElement)Ui.Div().H(Units.Px(10)).Child("row " + i))).H(Units.Px(50)));
            return root;
        }
    }

    sealed class Rows : IRender<Rows>
    {
        public int Tick;
        public IIntoElement Render(Window window, Context<Rows> cx) =>
            Ui.Div().SizeFull().Flex().FlexCol().Gap2().P4().TextSize(Units.Px(13.3f)).Children(Enumerable.Range(0, 20).Select(i =>
                (IIntoElement)Ui.Div().Flex().Gap2().Child(Ui.Text($"row {i}")).Child(Ui.Text(new string('x', i % 17 + 3))))
                .ToArray());
    }

    static List<Bounds> Geometry(Scene s) => H.Quads(s).Select(q => q.Bounds).Concat(s.MonochromeSprites.AsSpan().ToArray().Select(g => g.Bounds)).ToList();

    public static void Register(TestRegistry t) => t.Group("layout-reuse", t =>
    {
        t.Test("theme switch re-renders but reuses layout: identical geometry, new colors; text change or resize lays out again", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 200));
            var h = cx.OpenWindow(() => new Themed());
            var d = h.Window.Diagnostics;
            var before = Geometry(cx.Scene()!);
            long renders = d.RenderPasses, layouts = d.LayoutPasses, reuses = d.LayoutReuses;
            cx.Update(app => h.RootView.Update(app, (v, c) => { v.Dark = true; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(renders + 1, d.RenderPasses, "theme switch re-renders");
            Assert.Equal(layouts, d.LayoutPasses, "no layout pass");
            Assert.Equal(reuses + 1, d.LayoutReuses);
            var after = Geometry(cx.Scene()!);
            Assert.SequenceEqual(before, after, "same geometry (quads and glyphs)");
            Assert.True(H.Quads(cx.Scene()!).Any(q => q.Background.Color0 == Rgba.Black), "dark background painted");
            Assert.True(cx.Scene()!.MonochromeSprites.AsSpan().ToArray().All(g => g.Color == Rgba.White), "text recolored");

            cx.Update(app => h.RootView.Update(app, (v, c) => { v.Label = "short"; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(layouts + 1, d.LayoutPasses, "text change lays out");
            h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(layouts + 1, d.LayoutPasses, "refresh with nothing changed reuses");
            cx.PlatformWindow(h.Window).SimulateResize(new Size(320, 200), 1); cx.RunUntilParked();
            Assert.Equal(layouts + 2, d.LayoutPasses, "resize lays out");
        });

        t.Test("content-sized text in flex rows keeps one line when layout is reused (pixel-snapped widths, scale 1 and 2; E-B-text-wrap-regression)", () =>
        {
            foreach (float scale in new[] { 1f, 2f })
            {
                using var cx = TestAppContext.New(new Size(500, 700));
                var h = cx.OpenWindow(() => new Rows());
                cx.PlatformWindow(h.Window).SimulateResize(new Size(500, 700), scale); cx.RunUntilParked();
                var d = h.Window.Diagnostics;
                var before = Geometry(cx.Scene()!);
                long reuses = d.LayoutReuses;
                cx.Update(app => h.RootView.Update(app, (v, c) => { v.Tick++; c.Notify(); }));
                cx.RunUntilParked();
                Assert.Equal(reuses + 1, d.LayoutReuses, $"scale {scale}: layout reused");
                var after = Geometry(cx.Scene()!);
                Assert.SequenceEqual(before, after, $"scale {scale}: same glyph positions as the measured frame (no text wrapped in prepaint)");
            }
        });

        t.Test("a measured element without a reuse key (uniform list) always lays out", () =>
        {
            using var cx = TestAppContext.New(new Size(300, 200));
            var h = cx.OpenWindow(() => new Themed { WithList = true });
            var d = h.Window.Diagnostics;
            long layouts = d.LayoutPasses;
            cx.Update(app => h.RootView.Update(app, (v, c) => { v.Dark = true; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(layouts + 1, d.LayoutPasses);
            Assert.Equal(0L, d.LayoutReuses);
        });
    });
}
