using Gpx.Styling;
using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// Layout vs paint invalidation, measured with B's per-window counters (Window.Diagnostics). Upstream GPUI re-renders
/// and re-lays out every frame of a dirty window; Gpx adds paint-only frames (Window.RefreshPaint, scroll offsets) as a
/// .NET extension. These tests pin both: notify → full frame; paint-only changes → no layout pass.
/// </summary>
static class InvalidationTests
{
    public static void Register(TestRegistry t) => t.Group("invalidation", t =>
    {
        t.Test("entity notify → full frame (render + layout + paint)", () =>
        {
            var (cx, h) = Open((v, w, c) => Ui.Div().Flex().Child(Box(1, 10 + v.State, 10)));
            var d = h.Window.Diagnostics;
            long r0 = d.RenderPasses, l0 = d.LayoutPasses, p0 = d.PaintPasses;
            h.Update(cx.App, (v, w, c) => { v.State = 5; c.Notify(); });
            cx.RunUntilParked();
            Assert.Equal(r0 + 1, d.RenderPasses); Assert.Equal(l0 + 1, d.LayoutPasses); Assert.Equal(p0 + 1, d.PaintPasses);
            Eq(new(0, 0, 15, 10), QuadBounds(cx.Scene()!, 1));
            cx.Dispose();
        });
        t.Test("scroll offset change → paint-only frame: no render, no layout, content moved", () =>
        {
            var handle = new ScrollHandle();
            var (cx, h) = Open((v, w, c) => Ui.Div().W(100).H(50).OverflowYScroll().TrackScroll(handle).Child(Box(1, 100, 200)));
            var d = h.Window.Diagnostics;
            long r0 = d.RenderPasses, l0 = d.LayoutPasses, p0 = d.PaintPasses;
            handle.Offset = new Point(0, -30);
            cx.RunUntilParked();
            Assert.Equal(r0, d.RenderPasses, "render"); Assert.Equal(l0, d.LayoutPasses, "layout"); Assert.Equal(p0 + 1, d.PaintPasses, "paint");
            Eq(new(0, -30, 100, 200), QuadBounds(cx.Scene()!, 1));
            cx.Dispose();
        });
        t.Test("RefreshPaint → paint-only frame", () =>
        {
            var (cx, h) = Open((v, w, c) => Ui.Div().Flex().Child(Box(1, 10, 10)));
            var d = h.Window.Diagnostics;
            long l0 = d.LayoutPasses, p0 = d.PaintPasses, f0 = d.PaintOnlyFrames;
            h.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(l0, d.LayoutPasses); Assert.Equal(p0 + 1, d.PaintPasses); Assert.Equal(f0 + 1, d.PaintOnlyFrames);
            cx.Dispose();
        });
        t.Test("resize → full frame even when a paint-only refresh is pending", () =>
        {
            var (cx, h) = Open((v, w, c) => Ui.Div().SizeFull().Bg(C(1)));
            var d = h.Window.Diagnostics; long l0 = d.LayoutPasses;
            h.Window.RefreshPaint();
            cx.PlatformWindow().SimulateResize(new Size(200, 100), 1);
            cx.RunUntilParked();
            Assert.True(d.LayoutPasses > l0, "layout ran");
            Eq(new(0, 0, 200, 100), QuadBounds(cx.Scene()!, 1));
            cx.Dispose();
        });
        t.Gap("theme switch with unchanged sizes reuses layout (paint-only invalidation for color tokens)", "coord/issues/S-B-layout-cache.md", () =>
        {
            var (cx, h) = Open((v, w, c) => Ui.Div().Flex().P4().Child(Ui.Div().Apply(c.Theme().Card()).W(120).H(40)));
            var d = h.Window.Diagnostics; long l0 = d.LayoutPasses, r0 = d.RenderPasses;
            cx.Update(app => app.SetTheme(Theme.Dark)); cx.RunUntilParked();
            Assert.Equal(r0 + 1, d.RenderPasses, "the view re-renders (it reads the theme)");
            Assert.Equal(l0, d.LayoutPasses, "layout-affecting styles are identical, so the layout pass should be skipped");
            cx.Dispose();
        });
    });
}
