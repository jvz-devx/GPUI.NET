namespace Gpx.Renderer.Wgpu;

// Occlusion culling of quads. A quad whose every pixel is later overwritten by an opaque quad (solid fill with alpha 1,
// coverage 1 there, inside its content mask) cannot change the frame: blending One / OneMinusSrcAlpha with source alpha 1
// writes the source, and a border keeps alpha 1 because it is composited over the fill. Such quads are uploaded with empty
// bounds, so they rasterize nothing, and a change to them damages nothing. Later in paint order is a larger Order; the batches
// keep that order between primitives that overlap. GPX_WGPU_CULL=0 turns it off.
internal sealed partial class WgpuRenderer
{
    static readonly bool s_cull = Environment.GetEnvironmentVariable("GPX_WGPU_CULL") != "0";
    /// <summary>Test hook: culling on or off for this renderer (default: on unless GPX_WGPU_CULL=0).</summary>
    internal bool CullOccludedQuads { get; set; } = s_cull;
    /// <summary>Quads the last frame uploaded with empty bounds because a later opaque quad covers them.</summary>
    internal int LastCulledQuads { get; private set; }
    Quad[] _cullScratch = [];
    int[] _culled = [];

    /// <summary>The quads to upload: <paramref name="quads"/> itself, or a copy with the covered quads' bounds emptied.</summary>
    Span<Quad> CullOccluded(Span<Quad> quads)
    {
        LastCulledQuads = 0;
        if (!CullOccludedQuads || quads.Length < 2) return quads;
        if (_culled.Length < quads.Length) _culled = new int[Math.Max(quads.Length, _culled.Length * 2)];
        int count = QuadOcclusion.Find(quads, 0.02f * _size.Width * _size.Height, _culled);
        if (count == 0) return quads;
        if (_cullScratch.Length < quads.Length) _cullScratch = new Quad[Math.Max(quads.Length, _cullScratch.Length * 2)];
        var result = _cullScratch.AsSpan(0, quads.Length);
        quads.CopyTo(result);
        foreach (int i in _culled.AsSpan(0, count)) result[i].Bounds = default;
        LastCulledQuads = count;
        return result;
    }
}

internal static class QuadOcclusion
{
    /// <summary>The largest opaque quads are the occluders; few, so the search stays O(quads).</summary>
    internal const int MaxOccluders = 16;

    struct Occluder { public float X0, Y0, X1, Y1; public uint Order; public readonly float Area => (X1 - X0) * (Y1 - Y0); }

    /// <summary>Writes the indices of the quads a later opaque quad fully covers into <paramref name="occluded"/> (as long as
    /// <paramref name="quads"/>) and returns how many. Only quads covering at least <paramref name="minOccluderArea"/> device
    /// pixels² of opaque pixel centres are occluders.</summary>
    internal static int Find(ReadOnlySpan<Quad> quads, float minOccluderArea, Span<int> occluded)
    {
        Span<Occluder> occluders = stackalloc Occluder[MaxOccluders];
        int n = 0;
        foreach (ref readonly var q in quads)
        {
            if (q.Background.Kind != BackgroundKind.Solid || q.Background.Color0.A < 1f) continue;
            // Pixel centres where the coverage is 1: 0.5 px inside the edges, and past the largest corner radius. The mask is
            // half-open (a centre on its right or bottom edge is clipped), hence the quarter pixel there.
            var r = q.CornerRadii;
            float inset = 0.5f + Math.Max(Math.Max(r.TopLeft, r.TopRight), Math.Max(r.BottomRight, r.BottomLeft));
            var o = new Occluder
            {
                X0 = Math.Max(q.Bounds.Left + inset, q.ContentMask.Left), Y0 = Math.Max(q.Bounds.Top + inset, q.ContentMask.Top),
                X1 = Math.Min(q.Bounds.Right - inset, q.ContentMask.Right - 0.25f), Y1 = Math.Min(q.Bounds.Bottom - inset, q.ContentMask.Bottom - 0.25f),
                Order = q.Order,
            };
            if (o.X1 <= o.X0 || o.Y1 <= o.Y0 || o.Area < minOccluderArea) continue;
            if (n < MaxOccluders) { occluders[n++] = o; continue; }
            int smallest = 0;
            for (int k = 1; k < n; k++) if (occluders[k].Area < occluders[smallest].Area) smallest = k;
            if (o.Area > occluders[smallest].Area) occluders[smallest] = o;
        }
        if (n == 0) return 0;
        int count = 0;
        for (int i = 0; i < quads.Length; i++)
        {
            ref readonly var q = ref quads[i];
            // The pixel centres the quad can touch: the rasterizer covers centres inside its bounds, and the mask keeps centres c
            // with left <= c < right.
            float bx0 = Math.Max(q.Bounds.Left, q.ContentMask.Left), by0 = Math.Max(q.Bounds.Top, q.ContentMask.Top);
            float bx1 = Math.Min(q.Bounds.Right, q.ContentMask.Right), by1 = Math.Min(q.Bounds.Bottom, q.ContentMask.Bottom);
            if (bx1 <= bx0 || by1 <= by0) continue;
            float cx0 = MathF.Ceiling(bx0 - 0.5f) + 0.5f, cy0 = MathF.Ceiling(by0 - 0.5f) + 0.5f;   // first centre at or after the edge
            float cx1 = MathF.Ceiling(bx1 - 0.5f) - 0.5f, cy1 = MathF.Ceiling(by1 - 0.5f) - 0.5f;   // last centre before the edge
            if (cx1 < cx0 || cy1 < cy0) continue;
            foreach (ref readonly var o in occluders[..n])
                if (o.Order > q.Order && cx0 >= o.X0 && cy0 >= o.Y0 && cx1 <= o.X1 && cy1 <= o.Y1) { occluded[count++] = i; break; }
        }
        return count;
    }
}
