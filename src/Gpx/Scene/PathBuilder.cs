// Path geometry for filled paths (GPUI: Path in scene.rs + window.paint_path; PathBuilder in path_builder.rs).
// Fill: each contour is triangulated as a fan from its first point (non-zero winding comes from triangle orientation) plus one
// Loop-Blinn triangle per quadratic curve. Stroke: polylines and flattened curves become quads (two triangles per segment) plus
// join wedges (miter / miter-clip / bevel / round) and caps (butt / square / round), all oriented the same way so overlaps stay
// filled under non-zero winding; dash patterns split the polyline first. Written fresh from the GPUI/SVG behavior, not GPUI's code.
namespace Gpx;

/// <summary>Shape of the ends of open stroked lines and dashes (GPUI/SVG: LineCap).</summary>
public enum LineCap { /** <summary>Ends exactly at the end point.</summary> */ Butt, /** <summary>Extends half the width past the end, square.</summary> */ Square, /** <summary>Half-disk around the end point.</summary> */ Round }

/// <summary>Shape of the corner where two stroked segments meet (GPUI/SVG: LineJoin).</summary>
public enum LineJoin
{
    /** <summary>Sharp corner; falls back to Bevel when longer than MiterLimit.</summary> */ Miter,
    /** <summary>Sharp corner cut off at MiterLimit × half the width.</summary> */ MiterClip,
    /** <summary>Circular arc around the corner.</summary> */ Round,
    /** <summary>Straight cut across the corner.</summary> */ Bevel,
}

/// <summary>Stroke parameters (GPUI: StrokeOptions + PathBuilder::dash_array). Lengths in logical px.</summary>
public sealed record StrokeOptions
{
    /// <summary>Line width.</summary>
    public float Width { get; init; } = 1;
    /// <summary>End shape of open lines and dashes (default Butt, like GPUI).</summary>
    public LineCap Cap { get; init; } = LineCap.Butt;
    /// <summary>Corner shape (default Miter, like GPUI).</summary>
    public LineJoin Join { get; init; } = LineJoin.Miter;
    /// <summary>Maximum miter length as a multiple of the line width (SVG stroke-miterlimit; default 4).</summary>
    public float MiterLimit { get; init; } = 4;
    /// <summary>Alternating dash and gap lengths (SVG stroke-dasharray). An odd count is repeated to make it even; an empty array,
    /// negative values or an all-zero array stroke solid (as in SVG).</summary>
    public float[]? DashArray { get; init; }

    internal float[]? EffectiveDashArray
    {
        get
        {
            if (DashArray is not { Length: > 0 } d) return null;
            float sum = 0;
            foreach (var v in d) { if (v < 0 || float.IsNaN(v)) return null; sum += v; }
            if (sum <= 0) return null;
            return d.Length % 2 == 0 ? d : [.. d, .. d];
        }
    }
}

/// <summary>
/// Builds a path to fill or stroke with <see cref="Window.PaintPath(PathBuilder, Background)"/> (GPUI: Path / PathBuilder).
/// Coordinates are logical px in window space, like PaintQuad bounds. Fill rule: non-zero winding.
/// <code>
/// var star = new PathBuilder(new Point(50, 0)).LineTo(new(61, 35)).LineTo(new(98, 35)) /* ... */ .Close();
/// window.PaintPath(star, Rgba.FromRgb(0xF5B400));
/// window.PaintPath(PathBuilder.Stroke([new(0, 0), new(40, 20), new(80, 0)], width: 2), Rgba.Black);
/// </code>
/// </summary>
public sealed class PathBuilder
{
    static readonly Point Solid = new(0, 1);
    readonly List<PathVertex> _vertices = new();
    Point _start, _current;
    bool _contourOpen;

    /// <summary>Starts a path whose first contour begins at start (GPUI: Path::new(start)).</summary>
    /// <param name="start">The first point of the first contour.</param>
    public PathBuilder(Point start) { _start = _current = start; _contourOpen = true; }
    PathBuilder() { }

    /// <summary>Triangles in logical px (3 vertices each).</summary>
    public IReadOnlyList<PathVertex> Vertices => _vertices;

    /// <summary>Starts a new contour at p (GPUI: move_to). The current contour stays closed implicitly (fill).</summary>
    public PathBuilder MoveTo(Point p) { _start = _current = p; _contourOpen = true; return this; }

    /// <summary>Straight edge from the current point to p (GPUI: line_to).</summary>
    /// <param name="p">The end of the edge; it becomes the current point.</param>
    /// <returns>This builder, for chaining.</returns>
    public PathBuilder LineTo(Point p)
    {
        if (!_contourOpen) MoveTo(_current);
        Tri(_start, _current, p, Solid, Solid, Solid);
        _current = p;
        return this;
    }

    /// <summary>Quadratic Bézier edge from the current point to <paramref name="to"/> bent toward <paramref name="control"/> (GPUI: curve_to).</summary>
    public PathBuilder CurveTo(Point to, Point control)
    {
        if (!_contourOpen) MoveTo(_current);
        Tri(_start, _current, to, Solid, Solid, Solid);                          // chord, as for a line
        Tri(_current, control, to, new Point(0, 0), new Point(0.5f, 0), new Point(1, 1)); // area between chord and curve
        _current = to;
        return this;
    }

    /// <summary>Cubic Bézier edge, approximated by quadratic segments (enough for UI icons and charts).</summary>
    public PathBuilder CubicTo(Point to, Point control1, Point control2, int segments = 4)
    {
        var p0 = _current;
        for (int i = 1; i <= segments; i++)
        {
            float t0 = (i - 1f) / segments, t1 = (float)i / segments, tm = (t0 + t1) / 2;
            var a = Cubic(p0, control1, control2, to, t0); var b = Cubic(p0, control1, control2, to, t1); var m = Cubic(p0, control1, control2, to, tm);
            // Quadratic through a, m, b: control = 2m − (a + b)/2.
            CurveTo(b, new Point(2 * m.X - (a.X + b.X) / 2, 2 * m.Y - (a.Y + b.Y) / 2));
        }
        return this;
    }

    /// <summary>Closes the current contour (a fill closes contours implicitly; Close only makes it explicit).</summary>
    /// <returns>This builder, for chaining. A later edge starts a new contour at the closed contour's start point.</returns>
    public PathBuilder Close() { _current = _start; _contourOpen = false; return this; }

    /// <summary>
    /// A stroke along a polyline with miter joins and butt caps (GPUI: PathBuilder::stroke(width) with default StrokeOptions).
    /// Width in logical px.
    /// </summary>
    public static PathBuilder Stroke(IReadOnlyList<Point> points, float width) => Stroke(points, new StrokeOptions { Width = width });

    /// <summary>
    /// A stroke along a polyline with joins, caps and an optional dash pattern (GPUI: PathBuilder::stroke + StrokeOptions + dash_array).
    /// The stroke is the polyline widened by Width/2 on each side; joins and caps follow SVG semantics. closed adds the segment back to
    /// the first point and joins it (no caps), like a closed subpath.
    /// </summary>
    public static PathBuilder Stroke(IReadOnlyList<Point> points, StrokeOptions options, bool closed = false)
    {
        var b = new PathBuilder();
        if (options.Width <= 0 || points.Count == 0) return b;
        var pts = new List<Point>(points.Count + 1);
        foreach (var p in points) if (pts.Count == 0 || p != pts[^1]) pts.Add(p);
        if (closed && pts.Count > 2 && pts[0] != pts[^1]) pts.Add(pts[0]);
        closed &= pts.Count > 3;
        var dashes = options.EffectiveDashArray;
        if (dashes is null) { b.StrokePolyline(pts, options, closed); return b; }
        foreach (var dash in Dash(pts, dashes)) b.StrokePolyline(dash, options, false);
        return b;
    }

    /// <summary>A stroke along a quadratic curve, flattened into segments (miter joins, butt caps).</summary>
    public static PathBuilder StrokeCurve(Point from, Point control, Point to, float width, int segments = 16)
        => StrokeCurve(from, control, to, new StrokeOptions { Width = width }, segments);

    /// <summary>A stroke along a quadratic curve, flattened into segments, with stroke options (caps, dashes).</summary>
    public static PathBuilder StrokeCurve(Point from, Point control, Point to, StrokeOptions options, int segments = 16)
    {
        var pts = new Point[segments + 1];
        for (int i = 0; i <= segments; i++)
        {
            float t = (float)i / segments, u = 1 - t;
            pts[i] = new Point(u * u * from.X + 2 * u * t * control.X + t * t * to.X, u * u * from.Y + 2 * u * t * control.Y + t * t * to.Y);
        }
        return Stroke(pts, options);
    }

    // One open or closed polyline (no repeated points). Segments are quads; joins add the outer wedge; caps extend open ends.
    void StrokePolyline(List<Point> raw, StrokeOptions o, bool closed)
    {
        float hw = o.Width / 2;
        var pts = new List<Point>(raw.Count);
        foreach (var p in raw) if (pts.Count == 0 || MathF.Abs(p.X - pts[^1].X) + MathF.Abs(p.Y - pts[^1].Y) > 1e-4f) pts.Add(p);
        if (pts.Count == 1)
        {
            // Zero-length piece (e.g. a 0-length dash): round caps draw a dot, square caps a square, butt nothing.
            if (o.Cap == LineCap.Round) Disk(pts[0], hw);
            else if (o.Cap == LineCap.Square) Quad(new(pts[0].X - hw, pts[0].Y - hw), new(pts[0].X + hw, pts[0].Y - hw), new(pts[0].X + hw, pts[0].Y + hw), new(pts[0].X - hw, pts[0].Y + hw));
            return;
        }
        for (int i = 1; i < pts.Count; i++)
        {
            var p = pts[i - 1]; var q = pts[i];
            var n = Normal(p, q, hw);
            Quad(new(p.X + n.X, p.Y + n.Y), new(q.X + n.X, q.Y + n.Y), new(q.X - n.X, q.Y - n.Y), new(p.X - n.X, p.Y - n.Y));
            if (i < pts.Count - 1) Join(p, q, pts[i + 1], hw, o);
        }
        if (closed) { Join(pts[^2], pts[0], pts[1], hw, o); return; }
        Cap(pts[1], pts[0], hw, o.Cap);
        Cap(pts[^2], pts[^1], hw, o.Cap);
    }

    void Join(Point p, Point q, Point r, float hw, StrokeOptions o)
    {
        var n1 = Normal(p, q, hw); var n2 = Normal(q, r, hw);
        float dx2 = r.X - q.X, dy2 = r.Y - q.Y;
        // The outer side is the one whose offset point of the first segment points against the second segment's direction.
        float s = n1.X * dx2 + n1.Y * dy2 > 0 ? -1 : 1;
        var a = new Point(q.X + s * n1.X, q.Y + s * n1.Y); var c = new Point(q.X + s * n2.X, q.Y + s * n2.Y);
        if (MathF.Abs(Cross(q, a, c)) < 1e-6f) return; // straight continuation
        switch (o.Join)
        {
            case LineJoin.Round: Disk(q, hw); return;
            case LineJoin.Bevel: TriPositive(q, a, c); return;
        }
        // Miter tip along the bisector at hw / cos(half turn); SVG miter-limit ratio = 1 / cos(half turn).
        float bx = n1.X + n2.X, by = n1.Y + n2.Y, bl = MathF.Sqrt(bx * bx + by * by);
        float cosHalf = bl / (2 * hw);
        if (bl < 1e-6f || cosHalf < 1e-6f) { TriPositive(q, a, c); return; }
        var dir = new Point(s * bx / bl, s * by / bl);
        float tipDist = hw / cosHalf;
        if (1 / cosHalf <= o.MiterLimit) { var tip = new Point(q.X + dir.X * tipDist, q.Y + dir.Y * tipDist); TriPositive(q, a, tip); TriPositive(q, tip, c); return; }
        if (o.Join == LineJoin.Miter) { TriPositive(q, a, c); return; }
        // MiterClip: cut the miter with a line perpendicular to the bisector at MiterLimit × hw from the join point.
        float clip = o.MiterLimit * hw, near = hw * cosHalf;
        if (clip <= near) { TriPositive(q, a, c); return; }
        float t = (clip - near) / (tipDist - near);
        var tip2 = new Point(q.X + dir.X * tipDist, q.Y + dir.Y * tipDist);
        var c1 = new Point(a.X + t * (tip2.X - a.X), a.Y + t * (tip2.Y - a.Y));
        var c2 = new Point(c.X + t * (tip2.X - c.X), c.Y + t * (tip2.Y - c.Y));
        TriPositive(q, a, c1); TriPositive(q, c1, c2); TriPositive(q, c2, c);
    }

    // Cap at end (from → end is the last segment's direction).
    void Cap(Point from, Point end, float hw, LineCap cap)
    {
        if (cap == LineCap.Butt) return;
        if (cap == LineCap.Round) { Disk(end, hw); return; }
        float dx = end.X - from.X, dy = end.Y - from.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        var e = new Point(dx / len * hw, dy / len * hw); var n = Normal(from, end, hw);
        var f = new Point(end.X + e.X, end.Y + e.Y);
        Quad(new(end.X + n.X, end.Y + n.Y), new(f.X + n.X, f.Y + n.Y), new(f.X - n.X, f.Y - n.Y), new(end.X - n.X, end.Y - n.Y));
    }

    // Filled circle as a triangle fan (chord error ≤ about 0.25 logical px).
    void Disk(Point c, float r)
    {
        int n = r <= 0.25f ? 8 : Math.Clamp((int)MathF.Ceiling(MathF.PI / MathF.Acos(1 - 0.25f / r)), 8, 96);
        var prev = new Point(c.X + r, c.Y);
        for (int i = 1; i <= n; i++)
        {
            float a = 2 * MathF.PI * i / n;
            var cur = new Point(c.X + r * MathF.Cos(a), c.Y + r * MathF.Sin(a));
            TriPositive(c, prev, cur);
            prev = cur;
        }
    }

    static Point Normal(Point p, Point q, float hw)
    {
        float dx = q.X - p.X, dy = q.Y - p.Y, len = MathF.Sqrt(dx * dx + dy * dy);
        return len <= 0 ? Point.Zero : new Point(-dy / len * hw, dx / len * hw);
    }

    // Splits a polyline into its "on" pieces for a dash pattern (even-length, starts with a dash, offset 0).
    static IEnumerable<List<Point>> Dash(List<Point> pts, float[] dashes)
    {
        int di = 0; float left = dashes[0]; bool on = true;
        var cur = new List<Point> { pts[0] };
        for (int i = 1; i < pts.Count; i++)
        {
            var p = pts[i - 1]; var q = pts[i];
            float dx = q.X - p.X, dy = q.Y - p.Y, len = MathF.Sqrt(dx * dx + dy * dy), pos = 0;
            while (len - pos > left)
            {
                pos += left;
                var cut = new Point(p.X + dx * pos / len, p.Y + dy * pos / len);
                if (on) { cur.Add(cut); yield return cur; }
                cur = new List<Point> { cut };
                on = !on; di = (di + 1) % dashes.Length; left = dashes[di];
            }
            left -= len - pos;
            if (on) cur.Add(q); else cur[0] = q;
        }
        if (on) yield return cur;
    }

    void Quad(Point a, Point b, Point c, Point d) { TriPositive(a, b, c); TriPositive(a, c, d); }

    void TriPositive(Point a, Point b, Point c)
    {
        if (Cross(a, b, c) < 0) (b, c) = (c, b);
        Tri(a, b, c, Solid, Solid, Solid);
    }

    void Tri(Point a, Point b, Point c, Point sa, Point sb, Point sc)
    {
        if (Cross(a, b, c) == 0) return; // degenerate: covers nothing
        _vertices.Add(new PathVertex(a, sa)); _vertices.Add(new PathVertex(b, sb)); _vertices.Add(new PathVertex(c, sc));
    }

    static float Cross(Point a, Point b, Point c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    static Point Cubic(Point p0, Point p1, Point p2, Point p3, float t)
    {
        float u = 1 - t;
        float a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
        return new Point(a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
    }
}
