using Gpx.Platform.Mac;
using static Gpx.TestShared.H;

namespace Gpx.TestShared;

/// <summary>Shared window and offscreen probes. Each backend retains its own render, error and image-dump path.</summary>
static class NativePixelChecks
{
    public static byte[] Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++) { px[i * 4] = r; px[i * 4 + 1] = g; px[i * 4 + 2] = b; px[i * 4 + 3] = a; }
        return px;
    }

    public static Scene WindowScene(MacWindow w, Rgba bg, Rgba fg)
    {
        var scale = w.ScaleFactor; var size = w.ContentSize;
        var s = new Scene { ScaleFactor = scale, ViewportSize = new IntSize((int)(size.Width * scale), (int)(size.Height * scale)), ClearColor = bg };
        s.Insert(Quad(new Bounds(20, 20, 60, 40).Scale(scale), fg, radius: 6 * scale));
        return s;
    }

    public static void CheckWindow(RgbaImage img, float sc, string renderer)
    {
        Assert.Equal((int)(200 * sc), img.Width);
        Dump(img, "window-capture", renderer);
        Color(img, (int)(50 * sc), (int)(40 * sc), 255, 128, 0, tol: 2, what: "quad in window");
        Color(img, (int)(5 * sc), (int)(5 * sc), 0, 0, 128, tol: 2, what: "clear color");
    }

    public static void Register(TestRegistry t, Func<Scene, string?, RgbaImage> render, string alphaTestName)
    {
        t.Test("clear color", () =>
        {
            var img = render(NewScene(16, 8, new Rgba(0.2f, 0.4f, 0.6f, 1)), "clear");
            Assert.Equal(16, img.Width); Assert.Equal(8, img.Height);
            Color(img, 0, 0, 51, 102, 153); Color(img, 15, 7, 51, 102, 153);
        });

        t.Test("quad fill exact pixel edges", () =>
        {
            var s = NewScene(40, 40);
            s.Insert(Quad(new Bounds(10, 10, 20, 20), Red));
            var img = render(s, "quad-fill");
            Color(img, 10, 10, 255, 0, 0); Color(img, 29, 29, 255, 0, 0); Color(img, 20, 20, 255, 0, 0);
            Color(img, 9, 10, 255, 255, 255); Color(img, 30, 29, 255, 255, 255); Color(img, 10, 30, 255, 255, 255);
        });

        t.Test("translucent blending is premultiplied over", () =>
        {
            var s = NewScene(20, 20, Rgba.White);
            s.Insert(Quad(new Bounds(0, 0, 20, 20), new Rgba(0, 0, 1, 0.5f)));
            var img = render(s, null);
            Color(img, 10, 10, 127, 127, 255, 255, 2);
        });

        t.Test(alphaTestName, () =>
        {
            var s = NewScene(10, 10, Rgba.Transparent);
            s.Insert(Quad(new Bounds(0, 0, 10, 10), new Rgba(1, 0, 0, 0.5f)));
            var img = render(s, null);
            Color(img, 5, 5, 255, 0, 0, 128, 2);
        });

        t.Test("rounded corner antialiasing", () =>
        {
            var s = NewScene(60, 60);
            s.Insert(Quad(new Bounds(10, 10, 40, 40), Blue, radius: 12));
            var img = render(s, "rounded");
            Color(img, 10, 10, 255, 255, 255, what: "corner outside radius");
            Color(img, 30, 10, 0, 0, 255, what: "top edge middle");
            Color(img, 30, 30, 0, 0, 255, what: "center");
            // On the 45° diagonal the arc crosses at 12 - 12/√2 ≈ 3.5 px from the corner: pixel (13,13) is cut by the edge.
            var p = Px(img, 13, 13);
            Assert.True(p.R > 10 && p.R < 245, $"expected partial coverage at the arc, got {p}");
            Color(img, 16, 16, 0, 0, 255, tol: 3, what: "inside arc");
        });

        t.Test("borders: ring over background, inner fill", () =>
        {
            var s = NewScene(40, 40);
            s.Insert(Quad(new Bounds(5, 5, 30, 30), Blue, border: 4, borderColor: Red));
            var img = render(s, "border");
            Color(img, 6, 20, 255, 0, 0, what: "left border");
            Color(img, 20, 33, 255, 0, 0, what: "bottom border");
            Color(img, 20, 20, 0, 0, 255, what: "inside");
            Color(img, 9, 20, 0, 0, 255, what: "first inner pixel");
        });

        t.Test("per-side border widths", () =>
        {
            var s = NewScene(40, 40);
            var q = Quad(new Bounds(0, 0, 40, 40), Rgba.White, borderColor: Green);
            q.BorderWidths = new Edges(Top: 0, Right: 10, Bottom: 0, Left: 2);
            s.Insert(q);
            var img = render(s, null);
            Color(img, 1, 20, 0, 255, 0); Color(img, 2, 20, 255, 255, 255);
            Color(img, 31, 20, 0, 255, 0); Color(img, 29, 20, 255, 255, 255); Color(img, 20, 0, 255, 255, 255);
        });
    }
}
