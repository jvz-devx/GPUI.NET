using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.13 paths: PathBuilder geometry, Window.PaintPath → Scene.Paths, headless raster (non-zero winding, curves).
static class PathTests
{
    static readonly Rgba Red = Rgba.FromRgb(0xff0000), Blue = Rgba.FromRgb(0x0000ff);
    static bool Is(Rgba c, Rgba want) => MathF.Abs(c.R - want.R) < 0.02f && MathF.Abs(c.G - want.G) < 0.02f && MathF.Abs(c.B - want.B) < 0.02f && MathF.Abs(c.A - want.A) < 0.02f;

    static RgbaImage Draw(Action<Bounds, Window> paint, float scale = 1, int size = 100)
    {
        var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(size).Bg(Rgba.White).Child(Ui.Canvas((b, w2, c2) => 0, (b, s, w2, c2) => paint(b, w2)).SizeFull()), size, size);
        using var _ = cx;
        if (scale != 1) { cx.PlatformWindow(h.Window).SimulateResize(new Size(size, size), scale); cx.RunUntilParked(); }
        return cx.Capture(h.Window)!;
    }

    public static void Register(TestRegistry t) => t.Group("path", t =>
    {
        t.Test("fill: triangle covers its interior only; a reversed inner contour cuts a hole (non-zero winding)", () =>
        {
            var tri = Draw((b, w) => w.PaintPath(new PathBuilder(new Point(10, 10)).LineTo(new(90, 10)).LineTo(new(10, 90)).Close(), Red));
            Assert.True(Is(tri.GetPixel(20, 20), Red), "inside the triangle");
            Assert.True(Is(tri.GetPixel(80, 80), Rgba.White), "outside (other half of the square)");
            var ring = Draw((b, w) => w.PaintPath(new PathBuilder(new Point(10, 10)).LineTo(new(90, 10)).LineTo(new(90, 90)).LineTo(new(10, 90)).Close()
                .MoveTo(new(30, 30)).LineTo(new(30, 70)).LineTo(new(70, 70)).LineTo(new(70, 30)).Close(), Blue));
            Assert.True(Is(ring.GetPixel(15, 50), Blue), "ring");
            Assert.True(Is(ring.GetPixel(50, 50), Rgba.White), "hole from the opposite winding");
            var twice = Draw((b, w) => w.PaintPath(new PathBuilder(new Point(10, 10)).LineTo(new(90, 10)).LineTo(new(90, 90)).LineTo(new(10, 90)).Close()
                .MoveTo(new(30, 30)).LineTo(new(70, 30)).LineTo(new(70, 70)).LineTo(new(30, 70)).Close(), Blue));
            Assert.True(Is(twice.GetPixel(50, 50), Blue), "same winding twice stays filled (non-zero, not even-odd)");
        });

        t.Test("fill: a quadratic curve bulges past its chord; cubic approximation passes near its midpoint", () =>
        {
            // Chord from (10,50) to (90,50), control (50,10): the curve peaks at y = 30.
            var img = Draw((b, w) => w.PaintPath(new PathBuilder(new Point(10, 50)).CurveTo(new(90, 50), new(50, 10)).LineTo(new(90, 90)).LineTo(new(10, 90)).Close(), Red));
            Assert.True(Is(img.GetPixel(50, 35), Red), "between chord and curve apex");
            Assert.True(Is(img.GetPixel(50, 25), Rgba.White), "above the apex");
            Assert.True(Is(img.GetPixel(15, 35), Rgba.White), "outside the curve near its end");
            Assert.True(Is(img.GetPixel(50, 70), Red), "body");
            // Cubic (10,90) → (90,90) with controls at y=10: midpoint y = 30.
            var cub = Draw((b, w) => w.PaintPath(new PathBuilder(new Point(10, 90)).CubicTo(new(90, 90), new(10, 10), new(90, 10)).Close(), Blue));
            Assert.True(Is(cub.GetPixel(50, 34), Blue), "just below the cubic's midpoint");
            Assert.True(Is(cub.GetPixel(50, 26), Rgba.White), "just above it");
        });

        t.Test("stroke joins: miter fills the outer corner, bevel cuts it, round rounds it; miter limit falls back to bevel or clips", () =>
        {
            // Right then up, width 10: outer corner around (65,65).
            Point[] corner = [new(20, 60), new(60, 60), new(60, 20)];
            RgbaImage J(LineJoin j, float limit = 4) => Draw((b, w) => w.PaintPath(PathBuilder.Stroke(corner, new StrokeOptions { Width = 10, Join = j, MiterLimit = limit }), Red));
            var miter = J(LineJoin.Miter); var bevel = J(LineJoin.Bevel); var round = J(LineJoin.Round);
            foreach (var img in new[] { miter, bevel, round }) Assert.True(Is(img.GetPixel(61, 61), Red) && Is(img.GetPixel(40, 60), Red) && Is(img.GetPixel(60, 40), Red), "segments + inner corner");
            Assert.True(Is(miter.GetPixel(64, 64), Red), "miter corner");
            Assert.True(Is(bevel.GetPixel(64, 64), Rgba.White) && Is(bevel.GetPixel(62, 62), Red), "bevel cuts along x + y = 125");
            Assert.True(Is(round.GetPixel(62, 62), Red) && Is(round.GetPixel(64, 64), Rgba.White), "round: inside radius 5 only (pixel centers 3.5 and 6.4 px away)");
            Assert.True(Is(miter.GetPixel(55, 66), Rgba.White), "inner side has no wedge");
            // A 30° turn: miter ratio 1/sin(15°) ≈ 3.86 ≤ 4 → sharp tip; with limit 2 → bevel (Miter) or clipped at 2 × 5 px (MiterClip).
            Point[] sharp = [new(10, 50), new(80, 50), new(80 - 70 * MathF.Cos(MathF.PI / 6), 50 - 70 * MathF.Sin(MathF.PI / 6))];
            RgbaImage S(LineJoin j, float limit) => Draw((b, w) => w.PaintPath(PathBuilder.Stroke(sharp, new StrokeOptions { Width = 10, Join = j, MiterLimit = limit }), Red));
            // Tip direction from (80,50): bisector pointing right-down, tip at 5 / sin(15°) ≈ 19.3 px; sample at 15 px and at 8 px.
            float bxx = MathF.Cos(-MathF.PI / 12), byy = -MathF.Sin(-MathF.PI / 12);
            (int, int) At(float d) => ((int)(80 + bxx * d), (int)(50 + byy * d));
            var (x15, y15) = At(15); var (x8, y8) = At(8);
            Assert.True(Is(S(LineJoin.Miter, 4).GetPixel(x15, y15), Red), "sharp miter tip within limit 4");
            Assert.True(Is(S(LineJoin.Miter, 2).GetPixel(x15, y15), Rgba.White), "limit 2 → bevel");
            var clip = S(LineJoin.MiterClip, 2);
            Assert.True(Is(clip.GetPixel(x8, y8), Red) && Is(clip.GetPixel(x15, y15), Rgba.White), "MiterClip keeps the miter up to 2 × 5 px");
        });

        t.Test("stroke caps (butt, square, round), dash arrays (odd repeated, invalid → solid, round dots) and closed outlines", () =>
        {
            Point[] line = [new(20, 50), new(80, 50)];
            RgbaImage C(LineCap cap, float[]? dash = null) => Draw((b, w) => w.PaintPath(PathBuilder.Stroke(line, new StrokeOptions { Width = 10, Cap = cap, DashArray = dash }), Red));
            var butt = C(LineCap.Butt); var square = C(LineCap.Square); var round = C(LineCap.Round);
            Assert.True(Is(butt.GetPixel(17, 50), Rgba.White) && Is(butt.GetPixel(20, 50), Red), "butt ends at the point");
            Assert.True(Is(square.GetPixel(16, 46), Red), "square extends 5 px, full width");
            Assert.True(Is(round.GetPixel(16, 50), Red) && Is(round.GetPixel(16, 46), Rgba.White), "round: half disk");
            var dashed = C(LineCap.Butt, [10, 10]);
            Assert.True(Is(dashed.GetPixel(25, 50), Red) && Is(dashed.GetPixel(35, 50), Rgba.White) && Is(dashed.GetPixel(45, 50), Red) && Is(dashed.GetPixel(75, 50), Rgba.White), "10 on / 10 off");
            var odd = C(LineCap.Butt, [10]);
            Assert.True(Is(odd.GetPixel(25, 50), Red) && Is(odd.GetPixel(35, 50), Rgba.White), "[10] = [10, 10]");
            var invalid = C(LineCap.Butt, [-1, 4]);
            Assert.True(Is(invalid.GetPixel(35, 50), Red), "negative entry → solid");
            var dots = C(LineCap.Round, [0, 20]);
            Assert.True(Is(dots.GetPixel(20, 50), Red) && Is(dots.GetPixel(40, 50), Red) && Is(dots.GetPixel(30, 50), Rgba.White), "zero-length dashes with round caps are dots");
            Point[] box = [new(20, 20), new(80, 20), new(80, 80), new(20, 80)];
            var open = Draw((b, w) => w.PaintPath(PathBuilder.Stroke(box, new StrokeOptions { Width = 10 }), Red));
            var closed = Draw((b, w) => w.PaintPath(PathBuilder.Stroke(box, new StrokeOptions { Width = 10 }, closed: true), Red));
            Assert.True(Is(open.GetPixel(20, 50), Rgba.White), "open: no closing edge");
            Assert.True(Is(closed.GetPixel(20, 50), Red) && Is(closed.GetPixel(16, 16), Red), "closed: closing edge + mitered first corner");
            Assert.True(Is(open.GetPixel(16, 21), Rgba.White), "open: butt start, no corner");
        });

        t.Test("stroke covers the line and its joint; opacity, content mask and scale factor apply; z-order with quads", () =>
        {
            var img = Draw((b, w) => w.PaintPath(PathBuilder.Stroke([new(10, 10), new(50, 10), new(50, 50)], 4), Red));
            Assert.True(Is(img.GetPixel(30, 10), Red), "horizontal segment");
            Assert.True(Is(img.GetPixel(50, 30), Red), "vertical segment");
            Assert.True(Is(img.GetPixel(51, 11), Red), "joint");
            Assert.True(Is(img.GetPixel(30, 20), Rgba.White), "off the line");
            var curve = Draw((b, w) => w.PaintPath(PathBuilder.StrokeCurve(new(10, 50), new(50, 10), new(90, 50), 3), Red));
            Assert.True(Is(curve.GetPixel(50, 30), Red), "curve apex at y=30");
            Assert.True(Is(curve.GetPixel(50, 45), Rgba.White), "curve stroke is not filled");
            var faded = Draw((b, w) => w.WithElementOpacity(0.5f, () => w.PaintPath(new PathBuilder(new Point(0, 0)).LineTo(new(100, 0)).LineTo(new(0, 100)).Close(), Rgba.Black)));
            Assert.Near(0.5f, faded.GetPixel(10, 10).R, 0.03f, "50% black over white");
            var clipped = Draw((b, w) => w.WithContentMask(new Bounds(Point.Zero, new Size(40, 100)), () => w.PaintPath(new PathBuilder(new Point(0, 0)).LineTo(new(100, 0)).LineTo(new(100, 100)).LineTo(new(0, 100)).Close(), Red)));
            Assert.True(Is(clipped.GetPixel(30, 50), Red) && Is(clipped.GetPixel(60, 50), Rgba.White), "content mask");
            var hi = Draw((b, w) => w.PaintPath(new PathBuilder(new Point(10, 10)).LineTo(new(40, 10)).LineTo(new(10, 40)).Close(), Red), scale: 2);
            Assert.Equal(200, hi.Width);
            Assert.True(Is(hi.GetPixel(30, 30), Red) && Is(hi.GetPixel(70, 70), Rgba.White), "device px = logical * 2");
            var order = Draw((b, w) =>
            {
                w.PaintPath(new PathBuilder(new Point(0, 0)).LineTo(new(100, 0)).LineTo(new(100, 100)).LineTo(new(0, 100)).Close(), Red);
                w.PaintQuad(new PaintQuad { Bounds = new Bounds(new Point(40, 40), new Size(20, 20)), Background = Blue });
            });
            Assert.True(Is(order.GetPixel(50, 50), Blue) && Is(order.GetPixel(10, 10), Red), "quad painted after the path is on top");
        });

        t.Test("scene: Insert computes bounds, Batches interleave paths with quads in paint order, Clone keeps vertices, bad counts throw", () =>
        {
            var s = new Scene();
            var mask = new Bounds(Point.Zero, new Size(1000, 1000));
            s.Insert(new Quad { Bounds = new Bounds(Point.Zero, new Size(5, 5)), ContentMask = mask });
            ReadOnlySpan<PathVertex> tri = [new(new(10, 20), new(0, 1)), new(new(30, 20), new(0, 1)), new(new(10, 50), new(0, 1))];
            s.Insert(new PathPrimitive { ContentMask = mask }, tri);
            s.Insert(new PathPrimitive { ContentMask = mask }, tri);
            s.Insert(new Quad { Bounds = new Bounds(Point.Zero, new Size(5, 5)), ContentMask = mask });
            s.Insert(new PathPrimitive { ContentMask = new Bounds(new Point(500, 500), new Size(1, 1)) }, tri); // clipped away
            Assert.Equal(new Bounds(new Point(10, 20), new Size(20, 30)), s.Paths[0].Bounds);
            Assert.Equal(3, s.Paths[1].VertexStart);
            Assert.Equal(2, s.Paths.Count);
            Assert.Equal(4, s.PrimitiveCount);
            var kinds = s.Batches().Select(b => (b.Kind, b.Count)).ToArray();
            Assert.SequenceEqual(new[] { (PrimitiveKind.Quad, 1), (PrimitiveKind.Path, 2), (PrimitiveKind.Quad, 1) }, kinds);
            var c = s.Clone();
            Assert.Equal(6, c.PathVertices.Count);
            s.Clear();
            Assert.Equal(0, s.PathVertices.Count);
            Assert.Throws<ArgumentException>(() => new Scene().Insert(new PathPrimitive { ContentMask = mask }, [new(new(0, 0), default), new(new(1, 0), default), new(new(0, 1), default), new(new(1, 1), default)]));
        });
    });
}
