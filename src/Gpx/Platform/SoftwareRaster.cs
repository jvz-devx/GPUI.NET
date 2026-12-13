// CPU rasterizer for desktop fallback and headless readback: solid/gradient quads (rounded corners via coverage test, borders),
// monochrome sprites as tinted coverage, polychrome sprites copied, all clipped to their content mask. Drop shadows and
// underlines are drawn as plain rectangles; inset shadows as the element minus a linearly blurred hole. Backgrounds: solid,
// sRGB/Oklab gradients, slash pattern, checkerboard.
//
// Output is defined per pixel center (fx, fy) = (x + 0.5, y + 0.5): each primitive yields a color, and the pixel's float RGBA p
// becomes c·a + p·(1 − a) with a = clamp(c.A, 0, 1), skipped when c.A ≤ 0 (the alpha lane gets a + p.A·(1 − a)). Every method
// below cites the per-pixel rule it implements and keeps its float operations and their order, so the bytes match that
// definition exactly; tests/Gpx.Core.Tests/SoftwareRasterParityTests.cs keeps it as an oracle and compares byte for byte.
// Speed comes from how pixels are reached: one switch per primitive and no delegates, a pixel as one Vector128<float> blended
// lane-wise (.NET never fuses the multiply and add), constant colors as spans, the corner test only in a corner's own columns,
// path triangles tested only where an error bound says they can pass, and a vectorized float-to-byte pass. The frame is drawn in
// bands of rows about the size of a core's L2 cache: every primitive that reaches a band draws its rows of it, in scene order,
// before the band is converted, so the float pixels never travel to memory and back.
using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Gpx.Rendering;

/// <summary>The last frame a software presenter rasterized, as straight RGBA8. The next frame of the same size is rendered into
/// the same array, so steady frames allocate nothing. Owned by one renderer and used on its thread; a render that throws leaves
/// it unchanged. <see cref="Release"/> drops the pixels.</summary>
internal sealed class SoftwareFrame
{
    byte[] _pixels = [];
    internal int Width { get; private set; }
    internal int Height { get; private set; }
    /// <summary>RGBA bytes, Width × Height × 4 (empty before the first frame and after <see cref="Release"/>).</summary>
    internal ReadOnlySpan<byte> Pixels => _pixels;
    /// <summary>A copy for readback; later frames never change it.</summary>
    internal RgbaImage Snapshot() => new(Width, Height, _pixels.ToArray());
    /// <summary>Drops the pixels (renderer disposed or window closed).</summary>
    internal void Release() { _pixels = []; Width = Height = 0; }

    internal byte[] BufferFor(int width, int height) =>
        width == Width && height == Height ? _pixels : GC.AllocateUninitializedArray<byte>(checked(width * height * 4));
    internal void Commit(int width, int height, byte[] pixels) { _pixels = pixels; Width = width; Height = height; }
}

internal static class SoftwareRaster
{
    // Bound on any color component written while the opaque-store shortcut stays valid (see Raster._maybeNonFinite).
    const float Huge = 18446744073709551616f; // 2^64

    internal static RgbaImage Render(Scene scene, SoftwareAtlas atlas) => Render<object?>(scene, atlas, null, null);

    internal static RgbaImage Render<TSurfaces>(Scene scene, SoftwareAtlas atlas, TSurfaces surfaces,
        Func<TSurfaces, SurfaceId, (IntSize Size, byte[] Pixels)?>? surfacePixels)
    {
        int w = Math.Max(1, scene.ViewportSize.Width), h = Math.Max(1, scene.ViewportSize.Height);
        var bytes = GC.AllocateUninitializedArray<byte>(checked(w * h * 4));
        Rasterize(scene, atlas, surfaces, surfacePixels, w, h, bytes);
        return new RgbaImage(w, h, bytes);
    }

    /// <summary>Rasterizes into a presenter's frame, reusing its pixels while the size stays the same.</summary>
    internal static void Render(Scene scene, SoftwareAtlas atlas, SoftwareFrame frame,
        Func<SurfaceId, (IntSize Size, byte[] Pixels)?>? surfacePixels = null)
    {
        int w = Math.Max(1, scene.ViewportSize.Width), h = Math.Max(1, scene.ViewportSize.Height);
        var bytes = frame.BufferFor(w, h);
        Rasterize(scene, atlas, surfacePixels, surfacePixels == null ? null : static (lookup, id) => lookup!(id), w, h, bytes);
        frame.Commit(w, h, bytes);
    }

    // Float pixels per band: about this many bytes, so a band stays in cache while it is drawn and converted. Smaller bands
    // fit L2 better but split more primitives across band edges; 1 MiB measured best on 720p and 2560×1600 scenes.
    const int BandBytes = 1024 * 1024;

    // A primitive that draws, in scene order: its rows (then its bands), and its resolved image or the offset and count of its
    // triangle regions.
    struct Item
    {
        internal PrimitiveKind Kind;
        internal int Index, First, Last, Extra, Count;
    }

    // Pass 1 walks the scene once, in order: it invokes the surface lookup for every surface sprite and resolves every visible
    // sprite's tile, reads every visible path's vertices and finds each triangle's region, and records the rows each primitive's
    // pixel rectangle reaches. Pass 2 lists the primitives of each band in scene order. Pass 3 draws band by band and converts
    // each band to bytes when it is done.
    //
    // Bad input that can throw while drawing (a path vertex out of range, a tile or surface image smaller than its size says)
    // throws in pass 1, or makes the frame a single band, so the RGBA output is written only after every primitive has drawn.
    // Scratch is pooled for this call and returned even when drawing throws.
    static void Rasterize<TSurfaces>(Scene scene, SoftwareAtlas atlas, TSurfaces surfaces,
        Func<TSurfaces, SurfaceId, (IntSize Size, byte[] Pixels)?>? surfacePixels, int w, int h, Span<byte> rgba)
    {
        int total = Math.Max(1, scene.PrimitiveCount);
        var items = ArrayPool<Item>.Shared.Rent(total);
        var images = ArrayPool<(IntSize Size, byte[] Pixels)?>.Shared.Rent(total);
        int[] regions = [], starts = [], entries = [];
        Vector128<float>[] pixels = [];
        bool[] ready = [];
        Span<float> coverage = stackalloc float[512];
        scoped Raster r = default;
        int nImages = 0;
        try
        {
            int n = 0, nTriangles = 0;
            bool fragile = false;
            foreach (var batch in scene.Batches())
            {
                for (int k = batch.Start, end = batch.Start + batch.Count; k < end; k++)
                {
                    Bounds b, mask;
                    (IntSize Size, byte[] Pixels)? image = null;
                    switch (batch.Kind)
                    {
                        case PrimitiveKind.Quad: { ref readonly var q = ref scene.Quads[k]; b = q.Bounds; mask = q.ContentMask; break; }
                        case PrimitiveKind.Shadow: { ref readonly var q = ref scene.Shadows[k]; b = q.Bounds; mask = q.ContentMask; break; }
                        case PrimitiveKind.InsetShadow: { ref readonly var q = ref scene.InsetShadows[k]; b = q.Bounds; mask = q.ContentMask; break; }
                        case PrimitiveKind.Underline: { ref readonly var q = ref scene.Underlines[k]; b = q.Bounds; mask = q.ContentMask; break; }
                        case PrimitiveKind.Path: { ref readonly var q = ref scene.Paths[k]; b = q.Bounds; mask = q.ContentMask; break; }
                        case PrimitiveKind.MonochromeSprite: { ref readonly var q = ref scene.MonochromeSprites[k]; b = q.Bounds; mask = q.ContentMask; break; }
                        case PrimitiveKind.Surface:
                        {
                            ref readonly var q = ref scene.Surfaces[k];
                            if (surfacePixels?.Invoke(surfaces, q.SurfaceId) is not { } img) continue;
                            b = q.Bounds; mask = q.ContentMask; image = img;
                            fragile |= img.Size.Width <= 0 || img.Size.Height <= 0 || img.Pixels.LongLength < 4L * img.Size.Width * img.Size.Height;
                            break;
                        }
                        default: { ref readonly var q = ref scene.PolychromeSprites[k]; b = q.Bounds; mask = q.ContentMask; break; }
                    }
                    if (!ClipRect(b, mask, w, 0, h, out int x0, out int y0, out int x1, out int y1)) continue;
                    ref var item = ref items[n];
                    item.Kind = batch.Kind; item.Index = k; item.First = y0; item.Last = y1 - 1; item.Extra = -1; item.Count = 0;
                    switch (batch.Kind)
                    {
                        case PrimitiveKind.MonochromeSprite:
                            if (atlas.TilePixels(scene.MonochromeSprites[k].Tile) is { } mono)
                            {
                                image = (mono.Size, mono.Pixels);
                                fragile |= mono.Pixels.LongLength < (long)mono.Size.Width * mono.Size.Height;
                            }
                            break;
                        case PrimitiveKind.PolychromeSprite:
                            if (atlas.TilePixels(scene.PolychromeSprites[k].Tile) is not { } poly) continue;
                            image = (poly.Size, poly.Pixels);
                            fragile |= poly.Pixels.LongLength < 4L * poly.Size.Width * poly.Size.Height;
                            break;
                        case PrimitiveKind.Path:
                            item.Extra = nTriangles;
                            item.Count = Triangles(scene.Paths[k], scene.PathVertices, x0, y0, x1, y1, ref regions, ref nTriangles);
                            break;
                    }
                    if (image is not null) { images[nImages] = image; item.Extra = nImages++; }
                    n++;
                }
            }

            int bandRows = fragile ? h : (int)Math.Clamp(BandBytes / (16L * w), 1, h), bands = (h + bandRows - 1) / bandRows;
            starts = ArrayPool<int>.Shared.Rent(2 * bands + 2);
            var count = starts.AsSpan(0, bands + 1);
            var next = starts.AsSpan(bands + 1, bands + 1);
            count.Clear();
            long listed = 0;
            for (int i = 0; i < n; i++)
            {
                ref var item = ref items[i];
                item.First /= bandRows; item.Last /= bandRows;
                for (int band = item.First; band <= item.Last; band++) count[band + 1]++;
                listed += item.Last - item.First + 1;
            }
            for (int band = 0; band < bands; band++) count[band + 1] += count[band];
            count.CopyTo(next);
            entries = ArrayPool<int>.Shared.Rent(checked((int)Math.Max(1, listed)));
            for (int i = 0; i < n; i++)
                for (int band = items[i].First; band <= items[i].Last; band++) entries[next[band]++] = i;

            pixels = ArrayPool<Vector128<float>>.Shared.Rent(bandRows * w);
            ready = ArrayPool<bool>.Shared.Rent(bandRows);
            r = new Raster(pixels.AsSpan(0, bandRows * w), ready.AsSpan(0, bandRows), coverage, w, scene.ClearColor);
            for (int band = 0; band < bands; band++)
            {
                int top = band * bandRows, bottom = Math.Min(h, top + bandRows);
                r.Begin(top, bottom);
                for (int e = count[band]; e < count[band + 1]; e++)
                {
                    ref readonly var item = ref items[entries[e]];
                    int k = item.Index;
                    switch (item.Kind)
                    {
                        case PrimitiveKind.Quad: r.Quad(in scene.Quads[k]); break;
                        case PrimitiveKind.Path: r.Path(in scene.Paths[k], scene.PathVertices, regions.AsSpan(item.Extra * 4, item.Count * 4)); break;
                        case PrimitiveKind.Surface: r.Surface(in scene.Surfaces[k], images[item.Extra]!.Value); break;
                        case PrimitiveKind.Shadow:
                        {
                            ref readonly var q = ref scene.Shadows[k];
                            r.Fill(q.Bounds, q.ContentMask, q.Color with { A = q.Color.A * 0.5f });
                            break;
                        }
                        case PrimitiveKind.InsetShadow: r.InsetShadow(in scene.InsetShadows[k]); break;
                        case PrimitiveKind.Underline:
                        {
                            ref readonly var q = ref scene.Underlines[k];
                            r.Fill(q.Bounds, q.ContentMask, q.Color);
                            break;
                        }
                        case PrimitiveKind.MonochromeSprite: r.Mono(in scene.MonochromeSprites[k], item.Extra < 0 ? null : images[item.Extra]); break;
                        default: r.Poly(in scene.PolychromeSprites[k], images[item.Extra]!.Value); break;
                    }
                }
                r.Convert(rgba);
            }
        }
        finally
        {
            r.ReturnScratch();
            ArrayPool<Item>.Shared.Return(items);
            images.AsSpan(0, nImages).Clear(); // drop the tile and surface arrays
            ArrayPool<(IntSize Size, byte[] Pixels)?>.Shared.Return(images);
            if (regions.Length != 0) ArrayPool<int>.Shared.Return(regions);
            if (starts.Length != 0) ArrayPool<int>.Shared.Return(starts);
            if (entries.Length != 0) ArrayPool<int>.Shared.Return(entries);
            if (pixels.Length != 0) ArrayPool<Vector128<float>>.Shared.Return(pixels);
            if (ready.Length != 0) ArrayPool<bool>.Shared.Return(ready);
        }
    }

    // The pixel rectangle a primitive touches: its bounds ∩ mask, rounded outward, within columns [0, w) and rows [top, bottom).
    static bool ClipRect(in Bounds b, in Bounds mask, int w, int top, int bottom, out int x0, out int y0, out int x1, out int y1)
    {
        var clip = b.Intersect(mask);
        x0 = Math.Max(0, (int)MathF.Floor(clip.Left)); y0 = Math.Max(top, (int)MathF.Floor(clip.Top));
        x1 = Math.Min(w, (int)MathF.Ceiling(clip.Right)); y1 = Math.Min(bottom, (int)MathF.Ceiling(clip.Bottom));
        return x0 < x1 && y0 < y1;
    }

    // Reads a path's triangles (as drawing would, so a bad vertex index throws here) and appends each one's region within the
    // path's pixel rectangle, empty for zero area, four ints per triangle. Returns the number of triangles.
    static int Triangles(in PathPrimitive p, PrimitiveList<PathVertex> verts, int x0, int y0, int x1, int y1, ref int[] regions, ref int used)
    {
        int first = used;
        for (int i = p.VertexStart; i < p.VertexStart + p.VertexCount; i += 3)
        {
            var a = verts[i]; var bb = verts[i + 1]; var c = verts[i + 2];
            if (regions.Length < (used + 1) * 4)
            {
                var grown = ArrayPool<int>.Shared.Rent(Math.Max(64, regions.Length * 2));
                regions.AsSpan().CopyTo(grown);
                if (regions.Length != 0) ArrayPool<int>.Shared.Return(regions);
                regions = grown;
            }
            int at = used++ * 4;
            float area = (bb.Xy.X - a.Xy.X) * (c.Xy.Y - a.Xy.Y) - (bb.Xy.Y - a.Xy.Y) * (c.Xy.X - a.Xy.X);
            if (area == 0) { regions.AsSpan(at, 4).Clear(); continue; }
            TriangleRegion(a.Xy, bb.Xy, c.Xy, area, x0, y0, x1, y1, out regions[at], out regions[at + 1], out regions[at + 2], out regions[at + 3]);
        }
        return used - first;
    }

    // Draws one band of rows [_top, _bottom) at a time; every method clips its rows to the band.
    ref struct Raster
    {
        readonly Span<Vector128<float>> _px; // the band, one pixel per element: R, G, B, A
        readonly Span<bool> _ready;          // band row cleared to the clear color; rows never drawn are written straight as bytes
        readonly Span<float> _coverage;      // [cov]: a for a monochrome sprite's alpha, [256 + cov]: 1 − a
        readonly int _w;
        readonly Vector128<float> _clear;
        readonly bool _clearWild;
        int _top, _bottom;
        int _coverageBits;
        bool _coverageValid;
        int[]? _ints;
        // False while every pixel of the band is finite (and below Huge). Then p·0 is ±0, so an opaque color c·1 + p·0 can be stored
        // as c: equal up to the sign of zero, which no later step turns into a different byte. Set once a write may break that.
        bool _maybeNonFinite;

        internal Raster(Span<Vector128<float>> pixels, Span<bool> ready, Span<float> coverage, int w, Rgba clear)
        {
            _px = pixels; _ready = ready; _coverage = coverage; _w = w;
            _clear = Vector128.Create(clear.R, clear.G, clear.B, clear.A);
            _clearWild = !Vector128.LessThanAll(Vector128.Abs(_clear), Vector128.Create(Huge));
            _ints = [];
        }

        // Starts band [top, bottom): its rows read as the clear color until drawn.
        internal void Begin(int top, int bottom)
        {
            _top = top; _bottom = bottom;
            _ready[..(bottom - top)].Clear();
            _maybeNonFinite = _clearWild;
        }

        internal void ReturnScratch()
        {
            if (_ints is { Length: > 0 }) ArrayPool<int>.Shared.Return(_ints);
            _ints = [];
        }

        int[] Ints(int length)
        {
            if (_ints!.Length >= length) return _ints;
            ReturnScratch();
            return _ints = ArrayPool<int>.Shared.Rent(length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Span<Vector128<float>> Row(int y)
        {
            int i = y - _top;
            var row = _px.Slice(i * _w, _w);
            if (!_ready[i]) { row.Fill(_clear); _ready[i] = true; }
            return row;
        }

        // The primitive's pixel rectangle within this band.
        readonly bool Clip(in Bounds b, in Bounds mask, out int x0, out int y0, out int x1, out int y1) =>
            ClipRect(b, mask, _w, _top, _bottom, out x0, out y0, out x1, out y1);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void Track(Vector128<float> color, float a)
        {
            if (!_maybeNonFinite && !Vector128.LessThanAll(Vector128.Abs(color.WithElement(3, a)), Vector128.Create(Huge)))
                _maybeNonFinite = true;
        }

        // One pixel of the per-pixel rule.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void Blend(ref Vector128<float> p, Rgba c)
        {
            if (c.A <= 0) return;
            float a = Math.Clamp(c.A, 0, 1);
            var color = Vector128.Create(c.R, c.G, c.B, 1f);
            p = color * a + p * (1 - a);
            Track(color, a);
        }

        // The per-pixel rule for one color over columns [x0, x1) of row y.
        void Run(int y, int x0, int x1, Rgba c)
        {
            if (x0 >= x1 || c.A <= 0) return;
            float a = Math.Clamp(c.A, 0, 1);
            var color = Vector128.Create(c.R, c.G, c.B, 1f);
            var row = Row(y).Slice(x0, x1 - x0);
            if (a == 1 && !_maybeNonFinite) row.Fill(color);
            else
            {
                var ca = color * a;
                float ia = 1 - a;
                for (int i = 0; i < row.Length; i++) row[i] = ca + row[i] * ia;
            }
            Track(color, a);
        }

        // Shadows (color with half alpha) and underlines: one color over the clipped bounds.
        internal void Fill(in Bounds b, in Bounds mask, Rgba c)
        {
            if (c.A <= 0 || !Clip(b, mask, out int x0, out int y0, out int x1, out int y1)) return;
            for (int y = y0; y < y1; y++) Run(y, x0, x1, c);
        }

        // A quad or path background over columns [x0, x1) of row y. An sRGB gradient computes t for four pixels at a time and
        // lerps all four channels of a pixel in one vector; an Oklab gradient reuses its color while t keeps the same bits.
        void PaintSpan(in Paint paint, int y, float fy, int x0, int x1)
        {
            if (x0 >= x1) return;
            if (paint.IsSolid) { Run(y, x0, x1, paint.Color); return; }
            var row = Row(y);
            if (paint.IsSrgbGradient)
            {
                float yTerm = paint.YTerm(fy);
                for (int x = x0; x < x1; x += 4)
                {
                    var t = paint.T4(x, yTerm);
                    for (int j = 0, n = Math.Min(4, x1 - x); j < n; j++)
                    {
                        var color = paint.Lerp(t.GetElement(j));
                        float ca = color.GetElement(3);
                        if (ca <= 0) continue; // Blend's skip
                        float a = Math.Clamp(ca, 0, 1);
                        color = color.WithElement(3, 1f);
                        ref var p = ref row[x + j];
                        p = color * a + p * (1 - a);
                        Track(color, a);
                    }
                }
                return;
            }
            bool have = false;
            int lastBits = 0;
            Rgba last = default;
            for (int x = x0; x < x1; x++)
            {
                float fx = x + 0.5f;
                Rgba c;
                if (paint.IsGradient)
                {
                    float t = paint.T(fx, fy);
                    int bits = BitConverter.SingleToInt32Bits(t);
                    if (!have || bits != lastBits) { last = paint.Gradient(t); lastBits = bits; have = true; }
                    c = last;
                }
                else c = paint.At(fx, fy);
                Blend(ref row[x], c);
            }
        }

        // Per pixel: skipped outside InsideRounded(Bounds, CornerRadii); BorderColor where BorderColor.A > 0 and
        // fx < Left + bw.Left || fx ≥ Right − bw.Right || fy < Top + bw.Top || fy ≥ Bottom − bw.Bottom; the background otherwise.
        internal void Quad(in Quad q)
        {
            if (!Clip(q.Bounds, q.ContentMask, out int x0, out int y0, out int x1, out int y1)) return;
            var b = q.Bounds;
            var radii = q.CornerRadii;
            var bw = q.BorderWidths;
            var bc = q.BorderColor;
            var paint = new Paint(q.Background, b);
            var corners = new CornerColumns(b, radii, x0, x1);
            bool border = bc.A > 0;
            float left = b.Left + bw.Left, right = b.Right - bw.Right, top = b.Top + bw.Top, bottom = b.Bottom - bw.Bottom;
            // Inside a non-border row, [xa, xb) is the background and the rest the border.
            int xa = border ? FirstNotBelow(left, x0, x1) : x0, xb = border ? FirstAtOrAbove(right, x0, x1) : x1;
            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                corners.Row(fy, out int zl, out int zr);
                if (zl >= zr) { QuadPixels(q, paint, y, fy, x0, x1, left, right, top, bottom); continue; }
                QuadPixels(q, paint, y, fy, x0, zl, left, right, top, bottom);
                if (!border) PaintSpan(paint, y, fy, zl, zr);
                else if (fy < top || fy >= bottom) Run(y, zl, zr, bc);
                else
                {
                    int s = Math.Max(zl, xa), e = Math.Min(zr, xb);
                    if (s >= e) Run(y, zl, zr, bc);
                    else { Run(y, zl, s, bc); PaintSpan(paint, y, fy, s, e); Run(y, e, zr, bc); }
                }
                QuadPixels(q, paint, y, fy, zr, x1, left, right, top, bottom);
            }
        }

        void QuadPixels(in Quad q, in Paint paint, int y, float fy, int x0, int x1, float left, float right, float top, float bottom)
        {
            if (x0 >= x1) return;
            var row = Row(y);
            bool border = q.BorderColor.A > 0;
            for (int x = x0; x < x1; x++)
            {
                float fx = x + 0.5f;
                if (!InsideRounded(q.Bounds, q.CornerRadii, fx, fy)) continue;
                bool inBorder = fx < left || fx >= right || fy < top || fy >= bottom;
                Blend(ref row[x], inBorder && border ? q.BorderColor : paint.At(fx, fy));
            }
        }

        // Per pixel: no tile → Color; otherwise coverage at (x − (int)Left, y − (int)Top), transparent outside the tile, as
        // Color with A = Color.A · coverage / 255.
        internal void Mono(in MonochromeSprite s, (IntSize Size, byte[] Pixels)? tile)
        {
            if (!Clip(s.Bounds, s.ContentMask, out int x0, out int y0, out int x1, out int y1)) return;
            var color = s.Color;
            if (tile is not { } t)
            {
                for (int y = y0; y < y1; y++) Run(y, x0, x1, color);
                return;
            }
            int left = (int)s.Bounds.Left, top = (int)s.Bounds.Top, tw = t.Size.Width, th = t.Size.Height;
            int xs = (int)Math.Max(x0, (long)left), xe = (int)Math.Min(x1, (long)left + tw);
            if (xs >= xe) return;
            var alpha = Coverage(color.A);
            var rgb = Vector128.Create(color.R, color.G, color.B, 1f);
            bool store = !_maybeNonFinite;
            var src = t.Pixels;
            for (int y = y0; y < y1; y++)
            {
                int ty = y - top;
                if (ty < 0 || ty >= th) continue;
                var row = Row(y);
                int offset = ty * tw - left;
                for (int x = xs; x < xe; x++)
                {
                    int cov = src[offset + x];
                    float a = alpha[cov];
                    if (a == 0) continue; // coverage alpha ≤ 0
                    ref var p = ref row[x];
                    p = a == 1 && store ? rgb : rgb * a + p * alpha[256 + cov];
                }
            }
            if (!(Vector128.LessThanAll(Vector128.Abs(rgb), Vector128.Create(Huge)) && float.IsFinite(color.A))) _maybeNonFinite = true;
        }

        // a per coverage byte for a sprite color alpha: 0 where Color.A · cov / 255 ≤ 0 (skipped), else its clamp to [0, 1].
        ReadOnlySpan<float> Coverage(float colorA)
        {
            int bits = BitConverter.SingleToInt32Bits(colorA);
            if (!_coverageValid || bits != _coverageBits)
            {
                for (int cov = 0; cov < 256; cov++)
                {
                    float ca = colorA * cov / 255f;
                    float a = ca <= 0 ? 0 : Math.Clamp(ca, 0, 1);
                    _coverage[cov] = a;
                    _coverage[256 + cov] = 1 - a;
                }
                _coverageBits = bits;
                _coverageValid = true;
            }
            return _coverage;
        }

        // Per pixel: no tile → transparent; skipped outside InsideRounded(Bounds, CornerRadii); the texel at
        // ((int)Floor((fx − Left) / Width · tw), (int)Floor((fy − Top) / Height · th)), transparent outside the tile or at alpha
        // 0, as un-premultiplied BGRA (optionally grayscale) with alpha · Opacity.
        internal void Poly(in PolychromeSprite s, (IntSize Size, byte[] Pixels) t)
        {
            if (!Clip(s.Bounds, s.ContentMask, out int x0, out int y0, out int x1, out int y1)) return;
            var b = s.Bounds;
            int tw = t.Size.Width, th = t.Size.Height;
            var src = t.Pixels;
            var columns = Ints(x1 - x0);
            for (int x = x0; x < x1; x++) columns[x - x0] = (int)MathF.Floor((x + 0.5f - b.Left) / b.Width * tw);
            var corners = new CornerColumns(b, s.CornerRadii, x0, x1);
            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                int ty = (int)MathF.Floor((fy - b.Top) / b.Height * th);
                if (ty < 0 || ty >= th) continue;
                corners.Row(fy, out int zl, out int zr);
                var row = Row(y);
                int lastTx = -1;
                Rgba last = default;
                for (int x = x0; x < x1; x++)
                {
                    if ((x < zl || x >= zr) && !InsideRounded(b, s.CornerRadii, x + 0.5f, fy)) continue;
                    int tx = columns[x - x0];
                    if (tx < 0 || tx >= tw) continue;
                    if (tx != lastTx)
                    {
                        lastTx = tx;
                        int i = (ty * tw + tx) * 4;
                        float a = src[i + 3] / 255f;
                        if (a <= 0) { last = default; continue; }
                        float r = src[i + 2] / 255f / a, g = src[i + 1] / 255f / a, bl = src[i] / 255f / a;
                        if (s.Grayscale != 0) r = g = bl = 0.2126f * r + 0.7152f * g + 0.0722f * bl;
                        last = new Rgba(r, g, bl, a * s.Opacity);
                    }
                    Blend(ref row[x], last);
                }
            }
        }

        // Per pixel: skipped outside InsideRounded(Bounds, CornerRadii); the nearest image pixel, image stretched to Bounds,
        // alpha × Opacity.
        internal void Surface(in SurfaceSprite s, (IntSize Size, byte[] Pixels) img)
        {
            var b = s.Bounds;
            if (!Clip(b, s.ContentMask, out int x0, out int y0, out int x1, out int y1)) return;
            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                var row = Row(y);
                for (int x = x0; x < x1; x++)
                {
                    float fx = x + 0.5f;
                    if (!InsideRounded(b, s.CornerRadii, fx, fy)) continue;
                    int sx = Math.Clamp((int)((fx - b.Left) / b.Width * img.Size.Width), 0, img.Size.Width - 1);
                    int sy = Math.Clamp((int)((fy - b.Top) / b.Height * img.Size.Height), 0, img.Size.Height - 1);
                    int i = (sy * img.Size.Width + sx) * 4;
                    Blend(ref row[x], new Rgba(img.Pixels[i] / 255f, img.Pixels[i + 1] / 255f, img.Pixels[i + 2] / 255f, img.Pixels[i + 3] / 255f * s.Opacity));
                }
            }
        }

        // Per pixel: inside the element's rounded rect, minus the hole; the hole edge ramps linearly over ±BlurRadius.
        internal void InsetShadow(in InsetShadow s)
        {
            if (!Clip(s.Bounds, s.ContentMask, out int x0, out int y0, out int x1, out int y1)) return;
            for (int y = y0; y < y1; y++)
            {
                float fy = y + 0.5f;
                var row = Row(y);
                for (int x = x0; x < x1; x++)
                {
                    float fx = x + 0.5f;
                    if (!InsideRounded(s.Bounds, s.CornerRadii, fx, fy)) continue;
                    float d = RoundedDistance(s.HoleBounds, s.HoleCornerRadii, fx, fy);
                    float hole = s.BlurRadius <= 0 ? (d <= 0 ? 1 : 0) : Math.Clamp(0.5f - d / (2 * s.BlurRadius), 0, 1);
                    Blend(ref row[x], s.Color with { A = s.Color.A * (1 - hole) });
                }
            }
        }

        // Non-zero winding at pixel centers: each triangle with area ≠ 0 adds the sign of its area where w0, w1, w2 ≥ 0 and
        // s² − t ≤ 0 (Loop-Blinn), all computed as below; the background where the sum is not 0. No antialiasing. regions holds
        // each triangle's region within the path's whole pixel rectangle (see Triangles); here it is cut to the band.
        internal void Path(in PathPrimitive p, PrimitiveList<PathVertex> verts, ReadOnlySpan<int> regions)
        {
            if (!Clip(p.Bounds, p.ContentMask, out int x0, out int y0, out int x1, out int y1)) return;
            int width = x1 - x0, height = y1 - y0, stride = (width + 3) & ~3;
            var winding = Ints(checked(stride * height)).AsSpan(0, stride * height);
            winding.Clear();
            for (int t = 0, i = p.VertexStart; t < regions.Length; t += 4, i += 3)
            {
                int tx0 = regions[t], ty0 = Math.Max(y0, regions[t + 1]), tx1 = regions[t + 2], ty1 = Math.Min(y1, regions[t + 3]);
                if (tx0 >= tx1 || ty0 >= ty1) continue;
                var a = verts[i]; var bb = verts[i + 1]; var c = verts[i + 2];
                float area = (bb.Xy.X - a.Xy.X) * (c.Xy.Y - a.Xy.Y) - (bb.Xy.Y - a.Xy.Y) * (c.Xy.X - a.Xy.X);
                AddTriangle(winding, stride, x0, y0, a, bb, c, area, tx0, ty0, tx1, ty1);
            }
            var paint = new Paint(p.Color, p.Bounds);
            for (int y = y0; y < y1; y++)
            {
                var counts = winding.Slice((y - y0) * stride, width);
                float fy = y + 0.5f;
                int x = 0;
                while (x < width)
                {
                    int start = counts[x..].IndexOfAnyExcept(0);
                    if (start < 0) break;
                    start += x;
                    int run = counts[start..].IndexOf(0);
                    x = run < 0 ? width : start + run;
                    PaintSpan(paint, y, fy, x0 + start, x0 + x);
                }
            }
        }

        // Adds the triangle's sign where its inside test passes, four pixel centers per step, lane by lane in the same float
        // operations as the per-pixel rule. Steps start on a multiple of 4 from x0, so the last one may fill the row's padding.
        static void AddTriangle(Span<int> winding, int stride, int x0, int y0, in PathVertex a, in PathVertex b, in PathVertex c,
            float area, int tx0, int ty0, int tx1, int ty1)
        {
            var ax = Vector128.Create(a.Xy.X); var bx = Vector128.Create(b.Xy.X); var cx = Vector128.Create(c.Xy.X);
            var asx = Vector128.Create(a.St.X); var bsx = Vector128.Create(b.St.X); var csx = Vector128.Create(c.St.X);
            var asy = Vector128.Create(a.St.Y); var bsy = Vector128.Create(b.St.Y); var csy = Vector128.Create(c.St.Y);
            var lanes = Vector128.Create(0, 1, 2, 3);
            var half = Vector128.Create(0.5f);
            bool positive = area > 0;
            int first = x0 + ((tx0 - x0) & ~3);
            for (int y = ty0; y < ty1; y++)
            {
                float fy = y + 0.5f;
                float ay = a.Xy.Y - fy, by = b.Xy.Y - fy, cy = c.Xy.Y - fy;
                var row = MemoryMarshal.Cast<int, Vector128<int>>(winding.Slice((y - y0) * stride, stride));
                for (int x = first; x < tx1; x += 4)
                {
                    var fx = Vector128.ConvertToSingle(Vector128.Create(x) + lanes) + half;
                    var w0 = ((bx - fx) * cy - (cx - fx) * by) / area;
                    var w1 = ((cx - fx) * ay - (ax - fx) * cy) / area;
                    var w2 = Vector128<float>.One - w0 - w1;
                    var s = w0 * asx + w1 * bsx + w2 * csx;
                    var t = w0 * asy + w1 * bsy + w2 * csy;
                    var outside = Vector128.LessThan(w0, Vector128<float>.Zero) | Vector128.LessThan(w1, Vector128<float>.Zero)
                        | Vector128.LessThan(w2, Vector128<float>.Zero) | Vector128.GreaterThan(s * s - t, Vector128<float>.Zero);
                    var hit = ~outside.AsInt32(); // −1 where the triangle counts
                    ref var count = ref row[(x - x0) >> 2];
                    count = positive ? count - hit : count + hit;
                }
            }
        }

        // Converts the band into its rows of rgba: (byte)Math.Clamp((int)MathF.Round(v · 255), 0, 255) per channel.
        internal readonly void Convert(Span<byte> rgba)
        {
            Span<byte> clear = stackalloc byte[4];
            Quantize(_clear, clear);
            uint clearPixel = MemoryMarshal.Read<uint>(clear);
            for (int y = _top; y < _bottom; y++)
            {
                var dst = rgba.Slice(y * _w * 4, _w * 4);
                if (!_ready[y - _top]) { MemoryMarshal.Cast<byte, uint>(dst).Fill(clearPixel); continue; }
                var src = _px.Slice((y - _top) * _w, _w);
                int i = 0;
                for (; i + 4 <= src.Length; i += 4)
                {
                    var lo = Vector128.Narrow(Quantize(src[i]), Quantize(src[i + 1])).AsUInt16();
                    var hi = Vector128.Narrow(Quantize(src[i + 2]), Quantize(src[i + 3])).AsUInt16();
                    Vector128.Narrow(lo, hi).CopyTo(dst.Slice(i * 4, 16));
                }
                for (; i < src.Length; i++) Quantize(src[i], dst.Slice(i * 4, 4));
            }
        }
    }

    // NaN → 0; everything else rounds half to even and clamps to [0, 255], as the scalar saturating conversion does.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<int> Quantize(Vector128<float> v)
    {
        var r = Vector128.Round(v * 255f);
        r = Vector128.ConditionalSelect(Vector128.Equals(r, r), r, Vector128<float>.Zero);
        return Vector128.ConvertToInt32(Vector128.Min(Vector128.Max(r, Vector128<float>.Zero), Vector128.Create(255f)));
    }

    static void Quantize(Vector128<float> v, Span<byte> dst)
    {
        var q = Quantize(v);
        dst[0] = (byte)q.GetElement(0); dst[1] = (byte)q.GetElement(1); dst[2] = (byte)q.GetElement(2); dst[3] = (byte)q.GetElement(3);
    }

    // The pixels of [x0, x1) × [y0, y1) where a triangle's inside test can pass: its bounding box grown by a margin, or the whole
    // rectangle when no margin can be proven (non-finite input, slivers).
    //
    // Why the margin is safe. Let p be a pixel center at distance m > margin outside the box on some axis, D a bound on the
    // max-norm distance between any vertex and any pixel center, L the box's larger side, u = 2^-24 and W0, W1, W2 = 1 − W0 − W1
    // p's exact barycentric coordinates. Along that axis every vertex is m to m + L away from p, so some Wi ≤ −m / 2L. Each
    // computed edge product e = (Bx − fx)(Cy − fy) − (By − fy)(Cx − fx), and the area, is off by at most 9u·D² (9u·L²). If i is 0
    // or 1, e has the opposite sign of the area once 9u·D² ≤ |area|·m / 4L, so the computed wi is negative. If i is 2, the
    // computed w0 and w1 are within Δ of W0 and W1, and 1 − w0 − w1 is negative once 2Δ + u(1 + |w0|) ≤ m / 4L. Both conditions
    // only get easier as m grows, so checking them at the margin covers every pixel beyond it. The margin is then doubled.
    static void TriangleRegion(Point a, Point b, Point c, float area, int x0, int y0, int x1, int y1,
        out int rx0, out int ry0, out int rx1, out int ry1)
    {
        rx0 = x0; ry0 = y0; rx1 = x1; ry1 = y1;
        if (!(float.IsFinite(a.X) && float.IsFinite(a.Y) && float.IsFinite(b.X) && float.IsFinite(b.Y)
              && float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(area))) return;
        const double u = 1.0 / (1 << 24), tiny = 1e-30;
        double minX = Math.Min(a.X, Math.Min(b.X, c.X)), maxX = Math.Max(a.X, Math.Max(b.X, c.X));
        double minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        double extent = Math.Max(maxX - minX, maxY - minY);
        double reach = Math.Max(Math.Max(Math.Max(Math.Abs(maxX - (x0 + 0.5)), Math.Abs(x1 - 0.5 - minX)),
                                         Math.Max(Math.Abs(minX - (x0 + 0.5)), Math.Abs(x1 - 0.5 - maxX))),
                                Math.Max(Math.Max(Math.Abs(maxY - (y0 + 0.5)), Math.Abs(y1 - 0.5 - minY)),
                                         Math.Max(Math.Abs(minY - (y0 + 0.5)), Math.Abs(y1 - 0.5 - maxY))));
        double computedArea = Math.Abs((double)area), areaError = 9 * u * extent * extent + tiny;
        if (!(extent > 0) || !(computedArea > 4 * areaError)) return;
        double exactArea = computedArea - areaError; // lower bound on |exact area|
        double edgeError = 9 * u * reach * reach + tiny;
        double maxW = 2 * reach * reach / exactArea;
        double quotientError = edgeError / computedArea + 2 * reach * reach * areaError / (computedArea * exactArea);
        double wError = quotientError + u * (maxW + quotientError);
        double margin = 2 * Math.Max(1, 4 * extent * Math.Max(edgeError / exactArea, 2 * wError + u * (1 + maxW + wError)));
        if (!(margin < 1e7)) return;
        rx0 = (int)Math.Clamp(Math.Floor(minX - margin) - 1, x0, x1);
        rx1 = (int)Math.Clamp(Math.Ceiling(maxX + margin) + 1, x0, x1);
        ry0 = (int)Math.Clamp(Math.Floor(minY - margin) - 1, y0, y1);
        ry1 = (int)Math.Clamp(Math.Ceiling(maxY + margin) + 1, y0, y1);
    }

    // Columns of one row of a rounded rect whose centers need InsideRounded: [x0, left) and [right, x1). Elsewhere none of its
    // four corner conditions holds, so it returns true. Column limits use the same comparisons and are found once per primitive.
    struct CornerColumns(Bounds b, Corners r, int x0, int x1)
    {
        int _topLeft, _bottomLeft, _topRight, _bottomRight;
        bool _found;

        internal void Row(float fy, out int left, out int right)
        {
            left = x0; right = x1;
            bool tl = fy < b.Top + r.TopLeft, tr = fy < b.Top + r.TopRight;
            bool br = fy > b.Bottom - r.BottomRight, bl = fy > b.Bottom - r.BottomLeft;
            if (!(tl || tr || br || bl)) return;
            if (!_found)
            {
                _topLeft = FirstNotBelow(b.Left + r.TopLeft, x0, x1);         // fx < Left + TopLeft on [x0, _topLeft)
                _bottomLeft = FirstNotBelow(b.Left + r.BottomLeft, x0, x1);
                _topRight = FirstAbove(b.Right - r.TopRight, x0, x1);         // fx > Right − TopRight on [_topRight, x1)
                _bottomRight = FirstAbove(b.Right - r.BottomRight, x0, x1);
                _found = true;
            }
            if (tl) left = Math.Max(left, _topLeft);
            if (bl) left = Math.Max(left, _bottomLeft);
            if (tr) right = Math.Min(right, _topRight);
            if (br) right = Math.Min(right, _bottomRight);
        }
    }

    // Column searches over pixel centers x + 0.5f, using the exact comparison the per-pixel rule makes. Each predicate holds on a
    // prefix or suffix of [lo, hi); the guess lands next to the boundary and the loops settle it.
    static int Guess(float limit, int lo, int hi)
    {
        double g = Math.Ceiling(limit - 0.5);
        return g <= lo ? lo : g >= hi ? hi : (int)g;
    }

    // First x with !(x + 0.5f < limit), or hi.
    static int FirstNotBelow(float limit, int lo, int hi) => float.IsNaN(limit) ? lo : FirstAtOrAbove(limit, lo, hi);

    // First x with x + 0.5f ≥ limit, or hi.
    static int FirstAtOrAbove(float limit, int lo, int hi)
    {
        if (float.IsNaN(limit)) return hi;
        int x = Guess(limit, lo, hi);
        while (x > lo && x - 1 + 0.5f >= limit) x--;
        while (x < hi && !(x + 0.5f >= limit)) x++;
        return x;
    }

    // First x with x + 0.5f > limit, or hi.
    static int FirstAbove(float limit, int lo, int hi)
    {
        if (float.IsNaN(limit)) return hi;
        int x = Guess(limit, lo, hi);
        while (x > lo && x - 1 + 0.5f > limit) x--;
        while (x < hi && !(x + 0.5f > limit)) x++;
        return x;
    }

    // A quad or path background over its bounds. Gradient constants are computed once; per pixel the operations are those of
    // the definition: t = clamp(((fx − cx)·dx + (fy − cy)·dy) / (2·half) + 0.5, 0, 1), then a lerp in sRGB or Oklab.
    readonly struct Paint
    {
        readonly Background _bg;
        readonly Bounds _b;
        readonly float _dx, _dy, _half, _cx, _cy, _l1, _a1, _b1, _l2, _a2, _b2;
        readonly bool _oklab;
        readonly Vector128<float> _from, _span; // sRGB lerp: Color0 and Color1 − Color0, lane by lane

        internal Paint(in Background bg, in Bounds b)
        {
            _bg = bg; _b = b;
            IsSolid = bg.Kind == BackgroundKind.Solid;
            IsGradient = bg.Kind is not (BackgroundKind.Solid or BackgroundKind.PatternSlash or BackgroundKind.Checkerboard);
            if (!IsGradient) return;
            // Linear gradient: angle 0 = bottom→top, 90 = left→right.
            float rad = bg.Angle * MathF.PI / 180f;
            _dx = MathF.Sin(rad); _dy = -MathF.Cos(rad);
            _half = (MathF.Abs(_dx) * b.Width + MathF.Abs(_dy) * b.Height) / 2;
            _cx = b.Center.X; _cy = b.Center.Y;
            _oklab = bg.Kind == BackgroundKind.LinearGradientOklab;
            if (_oklab) { (_l1, _a1, _b1) = ToOklab(bg.Color0); (_l2, _a2, _b2) = ToOklab(bg.Color1); }
            var from = bg.Color0; var to = bg.Color1;
            _from = Vector128.Create(from.R, from.G, from.B, from.A);
            _span = Vector128.Create(to.R - from.R, to.G - from.G, to.B - from.B, to.A - from.A);
        }

        internal bool IsSolid { get; }
        internal bool IsGradient { get; }
        internal bool IsSrgbGradient => IsGradient && !_oklab;
        internal Rgba Color => _bg.Color0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal float T(float fx, float fy) =>
            _half <= 0 ? 0 : Math.Clamp(((fx - _cx) * _dx + (fy - _cy) * _dy) / (2 * _half) + 0.5f, 0, 1);

        // T for the centers of pixels x … x + 3 of a row whose (fy − cy)·dy is yTerm: the same operations lane by lane, with
        // Math.Clamp's comparisons (NaN and −0 pass through).
        internal float YTerm(float fy) => (fy - _cy) * _dy;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<float> T4(int x, float yTerm)
        {
            if (_half <= 0) return Vector128<float>.Zero;
            var fx = Vector128.ConvertToSingle(Vector128.Create(x) + Vector128.Create(0, 1, 2, 3)) + Vector128.Create(0.5f);
            var v = ((fx - Vector128.Create(_cx)) * Vector128.Create(_dx) + Vector128.Create(yTerm)) / Vector128.Create(2 * _half) + Vector128.Create(0.5f);
            v = Vector128.ConditionalSelect(Vector128.GreaterThan(v, Vector128<float>.One), Vector128<float>.One, v);
            return Vector128.ConditionalSelect(Vector128.LessThan(v, Vector128<float>.Zero), Vector128<float>.Zero, v);
        }

        // Gradient(t) for sRGB as one vector: a + (b − a)·t per channel.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<float> Lerp(float t) => _from + _span * t;

        // Oklab interpolation (Ottosson's published sRGB-linear ↔ Oklab transform); alpha interpolates linearly.
        internal Rgba Gradient(float t)
        {
            Rgba a = _bg.Color0, b = _bg.Color1;
            return _oklab
                ? FromOklab(_l1 + (_l2 - _l1) * t, _a1 + (_a2 - _a1) * t, _b1 + (_b2 - _b1) * t, a.A + (b.A - a.A) * t)
                : new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
        }

        internal Rgba At(float fx, float fy)
        {
            var bg = _bg; var b = _b;
            switch (bg.Kind)
            {
                case BackgroundKind.Solid: return bg.Color0;
                case BackgroundKind.PatternSlash:
                {
                    float hgt = bg.Stop0 + bg.Stop1;
                    if (hgt <= 0) return Rgba.Transparent;
                    float period = hgt * MathF.Sqrt(0.5f), threshold = period * (bg.Stop0 / hgt) / 2;
                    float u = ((fx - b.Left) + (fy - b.Top)) * MathF.Sqrt(0.5f);
                    float m = u % period; if (m < 0) m += period;
                    return MathF.Min(m, period - m) <= threshold ? bg.Color0 : Rgba.Transparent;
                }
                case BackgroundKind.Checkerboard:
                {
                    if (bg.Stop0 <= 0) return Rgba.Transparent;
                    long ix = (long)MathF.Floor((fx - b.Left) / bg.Stop0), iy = (long)MathF.Floor((fy - b.Top) / bg.Stop0);
                    return ((ix + iy) & 1) != 0 ? bg.Color0 : Rgba.Transparent;
                }
            }
            return Gradient(T(fx, fy));
        }
    }

    static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    static float ToGamma(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
    internal static (float L, float A, float B) ToOklab(Rgba c)
    {
        float r = ToLinear(c.R), g = ToLinear(c.G), bl = ToLinear(c.B);
        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * bl);
        float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * bl);
        float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * bl);
        return (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }
    internal static Rgba FromOklab(float L, float A, float B, float alpha)
    {
        float l = L + 0.3963377774f * A + 0.2158037573f * B, m = L - 0.1055613458f * A - 0.0638541728f * B, s = L - 0.0894841775f * A - 1.2914855480f * B;
        l = l * l * l; m = m * m * m; s = s * s * s;
        float r = 4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s;
        float g = -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s;
        float bl = -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s;
        return new Rgba(Math.Clamp(ToGamma(r), 0, 1), Math.Clamp(ToGamma(g), 0, 1), Math.Clamp(ToGamma(bl), 0, 1), alpha);
    }

    // Signed distance from (fx, fy) to a rounded rect (negative inside).
    static float RoundedDistance(Bounds b, Corners r, float fx, float fy)
    {
        float cx = b.Left + b.Width / 2, cy = b.Top + b.Height / 2;
        float rad = fx < cx ? (fy < cy ? r.TopLeft : r.BottomLeft) : (fy < cy ? r.TopRight : r.BottomRight);
        rad = MathF.Min(rad, MathF.Min(b.Width, b.Height) / 2);
        float qx = MathF.Abs(fx - cx) - (b.Width / 2 - rad), qy = MathF.Abs(fy - cy) - (b.Height / 2 - rad);
        float ox = MathF.Max(qx, 0), oy = MathF.Max(qy, 0);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0) - rad;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool InsideRounded(in Bounds b, in Corners r, float x, float y)
    {
        float rad; float cx, cy;
        if (x < b.Left + r.TopLeft && y < b.Top + r.TopLeft) { rad = r.TopLeft; cx = b.Left + rad; cy = b.Top + rad; }
        else if (x > b.Right - r.TopRight && y < b.Top + r.TopRight) { rad = r.TopRight; cx = b.Right - rad; cy = b.Top + rad; }
        else if (x > b.Right - r.BottomRight && y > b.Bottom - r.BottomRight) { rad = r.BottomRight; cx = b.Right - rad; cy = b.Bottom - rad; }
        else if (x < b.Left + r.BottomLeft && y > b.Bottom - r.BottomLeft) { rad = r.BottomLeft; cx = b.Left + rad; cy = b.Bottom - rad; }
        else return true;
        float ddx = x - cx, ddy = y - cy;
        return ddx * ddx + ddy * ddy <= rad * rad;
    }
}
