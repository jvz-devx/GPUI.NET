using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class FrameTests
{
    public static void Register(TestRegistry t) => t.Group("frames", t =>
    {
        t.Test("first frame drawn on open; idle = no frames", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Child(v.Value.ToString()));
            using var _ = cx;
            var pw = cx.PlatformWindow();
            Assert.Equal(1, pw.DrawCount);
            for (int i = 0; i < 5; i++) cx.RunUntilParked();
            Assert.Equal(1, pw.DrawCount);
            Assert.False(pw.FrameRequested);
        });
        t.Test("next-frame callback that registers another one without other changes gets one frame each", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            int runs = 0;
            void Tick(Window w, App a) { if (++runs < 5) w.OnNextFrame(Tick); }
            cx.Update(app => h.Window.OnNextFrame(Tick));
            cx.RunUntilParked();
            Assert.Equal(5, runs);
            Assert.Equal(6, cx.PlatformWindow().DrawCount);
            Assert.False(cx.PlatformWindow().FrameRequested);
        });
        t.Test("notify of rendered view → exactly one frame", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Child(v.Value.ToString()));
            using var _ = cx;
            var pw = cx.PlatformWindow();
            cx.Update(app => h.Update(app, (v, w, c) => { v.Value = 1; c.Notify(); c.Notify(); }));
            cx.Update(app => h.Update(app, (v, w, c) => { v.Value = 2; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(2, pw.DrawCount);
            Assert.Equal(2, h.Read(cx.App).Renders);
        });
        t.Test("notify of an entity the window never read → no frame", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            var other = cx.New(() => new Counter());
            cx.Update(app => other.Update(app, (o, c) => c.Notify()));
            cx.RunUntilParked();
            Assert.Equal(1, cx.PlatformWindow().DrawCount);
        });
        t.Test("model read during render triggers redraw on notify", () =>
        {
            using var cx = TestAppContext.New();
            var model = cx.New(() => new Counter());
            var h = cx.OpenWindow((w, app) => app.New(() => new FnView((v, w2, c) => Ui.Div().Child(model.Read(c).Count.ToString()))));
            cx.Update(app => model.Update(app, (m, c) => { m.Count = 3; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(2, cx.PlatformWindow().DrawCount);
        });
        t.Test("resize redraws at new viewport; scale factor change scales scene", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().SizeFull().Bg(Rgba.Black), 100, 100);
            using var _ = cx;
            var pw = cx.PlatformWindow();
            pw.SimulateResize(new Size(200, 50), 2);
            cx.RunUntilParked();
            Assert.Equal(2, pw.DrawCount);
            Assert.Equal(new Size(200, 50), h.Window.ViewportSize);
            Assert.Equal(new Bounds(0, 0, 400, 100), cx.Scene()!.Quads[0].Bounds);
            Assert.Equal(new IntSize(400, 100), cx.Scene()!.ViewportSize);
        });
        t.Test("refresh and next-frame callbacks", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            bool ran = false;
            cx.Update(app => h.Window.OnNextFrame((w, a) => ran = true));
            cx.RunUntilParked();
            Assert.True(ran);
            Assert.Equal(2, cx.PlatformWindow().DrawCount);
            h.Window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(3, cx.PlatformWindow().DrawCount);
        });
        t.Test("text layouts reused across frames (cache hits)", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Child("stable text").Child(v.Value.ToString()));
            using var _ = cx;
            var ts = cx.App.TextSystem;
            long misses = ts.CacheMisses;
            cx.Update(app => h.Update(app, (v, w, c) => { v.Value = 1; c.Notify(); }));
            cx.RunUntilParked();
            Assert.Equal(misses + 1, ts.CacheMisses, "only the changed string is shaped again");
        });
        t.Test("window close via user close; veto", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            bool allow = false;
            h.Window.OnShouldClose((w, a) => allow);
            Assert.False(cx.PlatformWindow().SimulateUserClose());
            Assert.True(h.IsOpen);
            allow = true;
            Assert.True(cx.PlatformWindow().SimulateUserClose());
            Assert.False(h.IsOpen);
            Assert.Equal(0, cx.App.Windows.Count);
        });
        t.Test("software raster readback of a quad", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().P(10).Child(Ui.Div().Size(20).Bg(Rgba.FromRgb(0xff0000))), 50, 50);
            using var _ = cx;
            var img = cx.Capture()!;
            Assert.Equal(new Rgba(1, 0, 0, 1), img.GetPixel(15, 15));
            Assert.Equal(Rgba.White, img.GetPixel(5, 5));
        });
        t.Test("paint-only refresh reuses layout (diagnostics counters)", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Flex().FlexCol().Child(Ui.Div().Size(10).Bg(Rgba.Black)).Child("text"));
            using var _ = cx;
            var d = h.Window.Diagnostics;
            Assert.Equal(1L, d.LayoutPasses); Assert.Equal(1L, d.PaintPasses); Assert.Equal(1L, d.RenderPasses);
            var before = cx.Scene()!;
            h.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(1L, d.LayoutPasses, "layout not recomputed");
            Assert.Equal(1L, d.RenderPasses, "view not re-rendered");
            Assert.Equal(2L, d.PaintPasses);
            Assert.Equal(1L, d.PaintOnlyFrames);
            var after = cx.Scene()!;
            Assert.Equal(before.Quads[0].Bounds, after.Quads[0].Bounds);
            Assert.Equal(before.MonochromeSprites.Count, after.MonochromeSprites.Count);
            // full refresh re-renders; the unchanged layout tree is reused (layout-reuse extension, see LayoutReuseTests)
            h.Window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(2L, d.RenderPasses); Assert.Equal(1L, d.LayoutPasses); Assert.Equal(1L, d.LayoutReuses);
        });
        t.Test("paint-only falls back to full frame after resize", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().SizeFull().Bg(Rgba.Black));
            using var _ = cx;
            cx.PlatformWindow().SimulateResize(new Size(300, 100), 1);
            h.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.Equal(2L, h.Window.Diagnostics.LayoutPasses);
            Assert.Equal(new Bounds(0, 0, 300, 100), cx.Scene()!.Quads[0].Bounds);
        });
        t.Test("uniform list scroll is a paint-only frame", () =>
        {
            var handle = new UniformListScrollHandle();
            var (cx, h) = H.Window((v, w, c) => Ui.UniformList("l", 1000, (r, w2, c2) => r.Select(i => Ui.Div().H(20).Child("row " + i))).TrackScroll(handle).SizeFull(), 200, 200);
            using var _ = cx;
            var d = h.Window.Diagnostics;
            handle.ScrollToItem(100);
            cx.RunUntilParked();
            Assert.Equal(new ItemRange(100, 110), handle.VisibleRange);
            Assert.Equal(1L, d.LayoutPasses);
            Assert.Equal(2L, d.PaintPasses);
            handle.Offset = new Point(0, -50 * 20);
            cx.RunUntilParked();
            Assert.Equal(new ItemRange(50, 60), handle.VisibleRange);
            Assert.Equal(1L, d.LayoutPasses);
            Assert.Equal(3L, d.PaintPasses);
            Assert.Equal(3L, d.Frames);
        });
        t.Test("hot reload handler refreshes windows", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            HotReload.UpdateApplication(null);
            cx.RunUntilParked();
            Assert.Equal(2, cx.PlatformWindow().DrawCount);
        });
    });
}
