using System.Runtime.InteropServices;

namespace Gpx;

// The wgpu and D3D11 shaders share GPath's 112-byte layout. Each path gets a separate
// rectangular region in the coverage pass, clipped to its mask and the viewport.
internal sealed class PathCoveragePlan
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct GPath   // gpx.wgsl GPath (112 bytes)
    {
        public Bounds Bounds; public Bounds Mask; public Background Bg;
        public float Tx, Ty, Rw, Rh, Dx, Dy, Pad0, Pad1;
    }

    GPath[] _pathInfos = new GPath[16];
    int[] _pathVStart = new int[16], _pathVCount = new int[16];
    internal int Count { get; private set; }

    internal long Skipped { get; private set; }
    internal Span<GPath> Entries => _pathInfos.AsSpan(0, Count);
    internal int VertexStart(int path) => _pathVStart[path];
    internal int VertexCount(int path) => _pathVCount[path];

    internal IntSize Pack(Scene scene, IntSize size, int maxDim)
    {
        var ps = scene.Paths.AsSpan();
        Count = ps.Length;
        if (ps.Length == 0) return default;
        if (_pathInfos.Length < ps.Length)
        {
            int n = Math.Max(ps.Length, _pathInfos.Length * 2);
            _pathInfos = new GPath[n]; _pathVStart = new int[n]; _pathVCount = new int[n];
        }
        int texW = Math.Clamp(size.Width, 1, maxDim);
        int x = 0, y = 0, rowH = 0;
        for (int i = 0; i < ps.Length; i++)
        {
            var p = ps[i];
            var g = new GPath { Bounds = p.Bounds, Mask = p.ContentMask, Bg = p.Color };
            float l = Math.Max(Math.Max(p.Bounds.Origin.X, p.ContentMask.Origin.X), 0);
            float t = Math.Max(Math.Max(p.Bounds.Origin.Y, p.ContentMask.Origin.Y), 0);
            float r = Math.Min(Math.Min(p.Bounds.Origin.X + p.Bounds.Size.Width, p.ContentMask.Origin.X + p.ContentMask.Size.Width), size.Width);
            float b = Math.Min(Math.Min(p.Bounds.Origin.Y + p.Bounds.Size.Height, p.ContentMask.Origin.Y + p.ContentMask.Size.Height), size.Height);
            int il = (int)MathF.Floor(l), it = (int)MathF.Floor(t), w = (int)MathF.Ceiling(r) - il, h = (int)MathF.Ceiling(b) - it;
            if (w > 0 && h > 0 && p.VertexCount >= 3)
            {
                if (x + w > texW) { x = 0; y += rowH; rowH = 0; }
                if (w > texW || y + h > maxDim) Skipped++;
                else
                {
                    g.Tx = x; g.Ty = y; g.Rw = w; g.Rh = h; g.Dx = il; g.Dy = it;
                    x += w; rowH = Math.Max(rowH, h);
                }
            }
            _pathInfos[i] = g;
            _pathVStart[i] = p.VertexStart; _pathVCount[i] = p.VertexCount;
        }
        return new(texW, y + rowH);
    }
}
