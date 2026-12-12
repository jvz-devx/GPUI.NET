namespace Gpx.HeadlessBench;

/// <summary>
/// 64-bit FNV-1a, one byte at a time. Numbers go in little-endian and -0 is folded into +0, so a checksum is the same on every
/// host and on both runtimes whenever the hashed values are.
/// </summary>
struct Fnv64
{
    const ulong OffsetBasis = 14695981039346656037UL, Prime = 1099511628211UL;
    ulong _hash;

    public static Fnv64 New() => new() { _hash = OffsetBasis };
    public readonly ulong Value => _hash;

    public static ulong Of(ReadOnlySpan<byte> bytes)
    {
        var h = New();
        h.Add(bytes);
        return h.Value;
    }

    public static ulong Of(RgbaImage image)
    {
        var h = New();
        h.Add(image.Width);
        h.Add(image.Height);
        h.Add(image.Pixels);
        return h.Value;
    }

    public void Add(ReadOnlySpan<byte> bytes)
    {
        ulong h = _hash;
        foreach (byte b in bytes) h = (h ^ b) * Prime;
        _hash = h;
    }

    public void Add(uint v)
    {
        ulong h = _hash;
        h = (h ^ (byte)v) * Prime;
        h = (h ^ (byte)(v >> 8)) * Prime;
        h = (h ^ (byte)(v >> 16)) * Prime;
        h = (h ^ (byte)(v >> 24)) * Prime;
        _hash = h;
    }

    public void Add(int v) => Add((uint)v);
    public void Add(ulong v) { Add((uint)v); Add((uint)(v >> 32)); }
    public void Add(long v) => Add((ulong)v);
    public void Add(bool v) => Add(v ? 1u : 0u);
    public void Add(float v) => Add(BitConverter.SingleToUInt32Bits(v == 0 ? 0f : v));
    public void Add(string s) { Add(s.Length); foreach (char c in s) Add((uint)c); }
    public void Add(Point p) { Add(p.X); Add(p.Y); }
    public void Add(Size s) { Add(s.Width); Add(s.Height); }
    public void Add(Bounds b) { Add(b.Origin); Add(b.Size); }
    public void Add(Rgba c) { Add(c.R); Add(c.G); Add(c.B); Add(c.A); }
    public void Add(Hsla c) { Add(c.H); Add(c.S); Add(c.L); Add(c.A); }
    public void Add(Corners c) { Add(c.TopLeft); Add(c.TopRight); Add(c.BottomRight); Add(c.BottomLeft); }
    public void Add(Edges e) { Add(e.Top); Add(e.Right); Add(e.Bottom); Add(e.Left); }
    public void Add(Background b) { Add((uint)b.Kind); Add(b.Angle); Add(b.Color0); Add(b.Stop0); Add(b.Color1); Add(b.Stop1); }
}

/// <summary>
/// Checksum of what a scene draws: per primitive kind, the count and the sum of each primitive's hash over geometry, clip and
/// colour. The sum makes it independent of list order, and it leaves out Order values, atlas tile ids and atlas positions, which
/// a later tree may change without changing the picture. Draw order is covered by the pixel checksum the frame scenarios add.
/// </summary>
static class SceneHash
{
    public static ulong Of(Scene scene)
    {
        var h = Fnv64.New();
        h.Add(scene.ViewportSize.Width); h.Add(scene.ViewportSize.Height); h.Add(scene.ScaleFactor); h.Add(scene.ClearColor);

        ulong sum = 0;
        foreach (ref readonly var p in scene.Quads.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.Background); e.Add(p.BorderColor); e.Add(p.CornerRadii); e.Add(p.BorderWidths); e.Add((uint)p.BorderStyle);
            sum += e.Value;
        }
        h.Add(scene.Quads.Count); h.Add(sum);

        sum = 0;
        foreach (ref readonly var p in scene.Shadows.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.CornerRadii); e.Add(p.Color); e.Add(p.BlurRadius);
            sum += e.Value;
        }
        h.Add(scene.Shadows.Count); h.Add(sum);

        sum = 0;
        foreach (ref readonly var p in scene.InsetShadows.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.HoleBounds); e.Add(p.CornerRadii); e.Add(p.HoleCornerRadii); e.Add(p.Color); e.Add(p.BlurRadius);
            sum += e.Value;
        }
        h.Add(scene.InsetShadows.Count); h.Add(sum);

        sum = 0;
        foreach (ref readonly var p in scene.Underlines.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.Color); e.Add(p.Thickness); e.Add(p.Wavy);
            sum += e.Value;
        }
        h.Add(scene.Underlines.Count); h.Add(sum);

        sum = 0;
        foreach (ref readonly var p in scene.MonochromeSprites.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.Color); e.Add(p.Tile.Bounds.Width); e.Add(p.Tile.Bounds.Height);
            sum += e.Value;
        }
        h.Add(scene.MonochromeSprites.Count); h.Add(sum);

        sum = 0;
        foreach (ref readonly var p in scene.PolychromeSprites.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.CornerRadii); e.Add(p.Opacity); e.Add(p.Grayscale); e.Add(p.Tile.Bounds.Width); e.Add(p.Tile.Bounds.Height);
            sum += e.Value;
        }
        h.Add(scene.PolychromeSprites.Count); h.Add(sum);

        sum = 0;
        foreach (ref readonly var p in scene.Paths.AsSpan())
        {
            var e = Fnv64.New();
            e.Add(p.Bounds); e.Add(p.ContentMask); e.Add(p.Color); e.Add(p.VertexCount);
            sum += e.Value;
        }
        h.Add(scene.Paths.Count); h.Add(sum);

        h.Add(scene.Surfaces.Count);
        return h.Value;
    }

    /// <summary>Short per-kind counts for the detail column.</summary>
    public static string Counts(Scene scene) =>
        $"quads={scene.Quads.Count} shadows={scene.Shadows.Count + scene.InsetShadows.Count} underlines={scene.Underlines.Count} " +
        $"mono={scene.MonochromeSprites.Count} poly={scene.PolychromeSprites.Count} paths={scene.Paths.Count}";
}
