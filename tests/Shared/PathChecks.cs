using System.Runtime.InteropServices;
using static Gpx.TestShared.H;

namespace Gpx.TestShared;

/// <summary>Probe the same shapes on each lane. Only wgpu also renders the triangle and curve against Metal.</summary>
sealed class PathChecks(Func<Scene, string, IEnumerable<(string Lane, RgbaImage Px)>> lanes,
    Action<Scene, string>? compare = null)
{
    internal sealed class Tris
    {
        public readonly List<PathVertex> V = new();
        static readonly Point Solid = new(0, 1);
        public Tris Contour(params (float X, float Y)[] pts)
        {
            for (int i = 1; i + 1 < pts.Length; i++)
            {
                V.Add(new(new(pts[0].X, pts[0].Y), Solid));
                V.Add(new(new(pts[i].X, pts[i].Y), Solid));
                V.Add(new(new(pts[i + 1].X, pts[i + 1].Y), Solid));
            }
            return this;
        }
        public Tris Curve((float X, float Y) from, (float X, float Y) control, (float X, float Y) to)
        {
            V.Add(new(new(from.X, from.Y), new(0, 0)));
            V.Add(new(new(control.X, control.Y), new(0.5f, 0)));
            V.Add(new(new(to.X, to.Y), new(1, 1)));
            return this;
        }
    }

    internal static void Fill(Scene s, Tris t, Background bg, Bounds? mask = null)
        => s.Insert(new PathPrimitive { ContentMask = mask ?? Everything, Color = bg }, CollectionsMarshal.AsSpan(t.V));

    internal static void Is(RgbaImage img, int x, int y, Rgba c, string what, int tol = 3)
    {
        var p = Px(img, x, y);
        if (Math.Abs(p.R - c.R * 255) > tol || Math.Abs(p.G - c.G * 255) > tol || Math.Abs(p.B - c.B * 255) > tol || Math.Abs(p.A - c.A * 255) > tol)
            Assert.Fail($"{what} at ({x},{y}): expected {c} got {p}");
    }

    internal static void Clear(RgbaImage img, int x, int y, string what)
    {
        if (Px(img, x, y).A != 0) Assert.Fail($"{what} at ({x},{y}): expected transparent got {Px(img, x, y)}");
    }

    static Scene CurveScene()
    {
        // Chord (10,50)→(90,50) bulging up to y=30 through control (50,10), plus a body below the chord.
        var s = NewScene(100, 100, Rgba.Transparent);
        Fill(s, new Tris().Curve((10, 50), (50, 10), (90, 50)).Contour((10, 50), (90, 50), (90, 90), (10, 90)), Background.Solid(Red));
        return s;
    }

    public void Winding()
    {
        var tri = NewScene(100, 100, Rgba.Transparent);
        Fill(tri, new Tris().Contour((10, 10), (90, 10), (10, 90)), Background.Solid(Red));
        var ring = NewScene(100, 100, Rgba.Transparent);
        Fill(ring, new Tris().Contour((10, 10), (90, 10), (90, 90), (10, 90)).Contour((30, 30), (30, 70), (70, 70), (70, 30)), Background.Solid(Blue));
        var twice = NewScene(100, 100, Rgba.Transparent);
        Fill(twice, new Tris().Contour((10, 10), (90, 10), (90, 90), (10, 90)).Contour((30, 30), (70, 30), (70, 70), (30, 70)), Background.Solid(Blue));
        foreach (var (lane, px) in lanes(tri, "path-triangle"))
        {
            Is(px, 20, 20, Red, lane + " inside the triangle");
            Clear(px, 80, 80, lane + " other half of the square");
            Clear(px, 5, 5, lane + " outside the bounds");
        }
        compare?.Invoke(tri, "path-triangle");
        foreach (var (lane, px) in lanes(ring, "path-ring"))
        {
            Is(px, 15, 50, Blue, lane + " ring");
            Clear(px, 50, 50, lane + " hole from the opposite winding");
        }
        foreach (var (lane, px) in lanes(twice, "path-twice")) Is(px, 50, 50, Blue, lane + " non-zero, not even-odd");
    }

    public void Curve()
    {
        var scene = CurveScene();
        foreach (var (lane, px) in lanes(scene, "path-curve"))
        {
            Is(px, 50, 35, Red, lane + " between chord and apex");
            Clear(px, 50, 25, lane + " above the apex (y=30)");
            Clear(px, 15, 35, lane + " outside the curve near its end");
            Is(px, 50, 70, Red, lane + " body");
            // Across pixel (20,40) the curve falls from y≈41.25 to y≈40.5: one of its four samples is inside.
            var edge = Px(px, 20, 40);
            Assert.True(edge.A > 20 && edge.A < 235, $"{lane} curve edge pixel is antialiased, got {edge}");
        }
        compare?.Invoke(scene, "path-curve");
    }

    public void PaintOrder()
    {
        var s = NewScene(100, 100, Rgba.Transparent);
        s.Insert(Quad(new Bounds(20, 20, 10, 10), Green));                                         // below the first path
        Fill(s, new Tris().Contour((10, 10), (60, 10), (60, 60), (10, 60)), Background.Solid(Red));      // +1
        Fill(s, new Tris().Contour((40, 40), (40, 90), (90, 90), (90, 40)), Background.Solid(Blue));     // −1, overlaps the first
        s.Insert(Quad(new Bounds(75, 75, 10, 10), Green));                                         // above the second path
        foreach (var (lane, px) in lanes(s, "path-order"))
        {
            Is(px, 25, 25, Red, lane + " quad painted before the path is covered");
            Is(px, 50, 50, Blue, lane + " overlap: later path on top, windings not mixed");
            Is(px, 20, 50, Red, lane + " first path");
            Is(px, 70, 60, Blue, lane + " second path");
            Is(px, 80, 80, Green, lane + " quad painted after the path is on top");
        }
    }

    public void Gradient()
    {
        var s = NewScene(100, 100, Rgba.Transparent);
        Fill(s, new Tris().Contour((0, 0), (100, 0), (100, 100), (0, 100)), Background.LinearGradient(90, Red, Blue), mask: new Bounds(0, 0, 50, 100));
        foreach (var (lane, px) in lanes(s, "path-gradient-mask"))
        {
            var l = Px(px, 10, 50);
            var m = Px(px, 45, 50);
            Assert.True(l.R > 200 && l.B < 60 && l.A == 255, $"{lane} left is red {l}");
            Assert.True(m.R > 100 && m.R < 180 && m.B > 80 && m.B < 160, $"{lane} x=45 is mid-gradient {m}");
            Clear(px, 60, 50, lane + " clipped by the content mask");
        }
    }

    internal static Scene Star()
    {
        var s = NewScene(128, 128, Rgba.White);
        // Five-point star as one self-intersecting contour: its centre has winding 2 (non-zero → filled).
        var star = new List<(float, float)>();
        for (int i = 0; i < 5; i++)
        {
            double a = -Math.PI / 2 + i * 4 * Math.PI / 5;
            star.Add(((float)(64 + 50 * Math.Cos(a)), (float)(64 + 50 * Math.Sin(a))));
        }
        Fill(s, new Tris().Contour(star.ToArray()), Background.Solid(new Rgba(0.9f, 0.6f, 0.1f, 1)));
        Fill(s, new Tris().Curve((10, 120), (64, 80), (118, 120)), Background.Solid(new Rgba(0.2f, 0.3f, 0.8f, 0.7f)));
        return s;
    }

    internal static Scene Many()
    {
        var many = NewScene(256, 256, Rgba.Transparent);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                Fill(many, new Tris().Contour((x * 16 + 2, y * 16 + 2), (x * 16 + 14, y * 16 + 2), (x * 16 + 2, y * 16 + 14)), Background.Solid(Red));
        Assert.Equal(256, many.Paths.Count);
        return many;
    }

    internal static void CheckGrid(RgbaImage mp)
    {
        for (int y = 0; y < 16; y += 5)
            for (int x = 0; x < 16; x += 5)
            {
                Is(mp, x * 16 + 5, y * 16 + 5, Red, $"path {x},{y}");
                Clear(mp, x * 16 + 12, y * 16 + 12, $"path {x},{y} outside");
            }
    }
}
