using Gpx.Testing;

namespace Gpx.Core.Tests;

// Mutation testing (R11) found the Geometry value types' edges untested: Contains and Intersects at a shared edge, IsEmpty at zero
// size, Intersect and Inset past the edges, Edges and Corners scaling and the named zeros. These properties check them on
// whole-number coordinates (exact in float) that often land on an edge. ExternalPaths.Equals(null) was untested as well.
static class GeometryProperties
{
    static float F(Gen g) => g.Int(-12, 12);
    static Bounds B(Gen g, int minSize = -2) => new(F(g), F(g), g.Int(minSize, 10), g.Int(minSize, 10));
    // A coordinate on, just inside or just outside one of the two edges, or anywhere.
    static float Near(Gen g, float lo, float hi) => g.Pick(lo, hi, lo - 1, hi - 1, F(g));

    public static void Register(TestRegistry t)
    {
        t.Test("regress/geometry: Contains is left and top inclusive, right and bottom exclusive; IsEmpty means no positive area", () =>
            Prop.ForAll(g =>
            {
                var b = B(g);
                return (B: b, P: new Point(Near(g, b.Left, b.Right), Near(g, b.Top, b.Bottom)));
            }, x =>
            {
                var (b, p) = x;
                bool inside = p.X >= b.Origin.X && p.X < b.Origin.X + b.Size.Width && p.Y >= b.Origin.Y && p.Y < b.Origin.Y + b.Size.Height;
                Assert.Equal(inside, b.Contains(p), $"{b} contains {p}");
                Assert.Equal(b.Size.Width <= 0 || b.Size.Height <= 0, b.IsEmpty, $"{b} empty");
                Assert.Equal(new Point(b.Origin.X + b.Size.Width * 0.5f, b.Origin.Y + b.Size.Height * 0.5f), b.Center, $"{b} center");
                Assert.Equal(new Point(-p.X, -p.Y), -p, "negated point");
            }, cases: 500));

        t.Test("regress/geometry: Intersect is the shared area or an empty size, and Intersects means it has positive area", () =>
            Prop.ForAll(g => (A: B(g, 0), B: B(g, 0)), x =>
            {
                var (a, b) = x;
                float l = Math.Max(a.Left, b.Left), top = Math.Max(a.Top, b.Top);
                float r = Math.Min(a.Right, b.Right), bottom = Math.Min(a.Bottom, b.Bottom);
                Assert.Equal(new Bounds(l, top, Math.Max(0, r - l), Math.Max(0, bottom - top)), a.Intersect(b), $"{a} ∩ {b}");
                // Intersects compares edges strictly, so a zero-size box strictly inside another still intersects it.
                if (!a.IsEmpty && !b.IsEmpty) Assert.Equal(l < r && top < bottom, a.Intersects(b), $"{a} intersects {b}");
            }, cases: 500));

        t.Test("regress/geometry: Inset moves the origin and never leaves a negative size; Scale multiplies every edge and corner", () =>
            Prop.ForAll(g => (B: B(g), E: new Edges(F(g), F(g), F(g), F(g)), S: g.Pick(0.5f, 2f, 3f, -1.5f)), x =>
            {
                var (b, e, s) = x;
                Assert.Equal(new Bounds(b.Left + e.Left, b.Top + e.Top, Math.Max(0, b.Width - e.Left - e.Right), Math.Max(0, b.Height - e.Top - e.Bottom)),
                    b.Inset(e), $"{b} inset {e}");
                Assert.Equal(new Edges(e.Top * s, e.Right * s, e.Bottom * s, e.Left * s), e.Scale(s), "edges scale");
                var c = new Corners(e.Top, e.Right, e.Bottom, e.Left);
                Assert.Equal(new Corners(c.TopLeft * s, c.TopRight * s, c.BottomRight * s, c.BottomLeft * s), c.Scale(s), "corners scale");
                Assert.Equal(e.Top == 0 && e.Right == 0 && e.Bottom == 0 && e.Left == 0, e.IsZero, $"{e} is zero");
            }, cases: 500));

        t.Test("regress/external paths: equal when the same paths are in the same order, never equal to null, and equal ones hash alike", () =>
        {
            var a = new ExternalPaths(["/a", "/b"]);
            var same = new ExternalPaths(new List<string> { "/a", "/b" });
            Assert.True(a.Equals(same) && a == same && a.GetHashCode() == same.GetHashCode(), "same paths");
            Assert.False(a.Equals(new ExternalPaths(["/b", "/a"])), "order matters");
            Assert.False(a.Equals((ExternalPaths?)null), "null");
            Assert.False(a == null, "== null");
        });

        t.Test("regress/geometry: the named zeros are all zero", () =>
        {
            Assert.Equal((default(Point), default(Size), default(Edges), default(Corners)), (Point.Zero, Size.Zero, Edges.Zero, Corners.Zero));
            Assert.True(Edges.Zero.IsZero && !new Edges(0, 0, 0, 1).IsZero && !new Edges(1, 0, 0, 0).IsZero);
        });
    }
}
