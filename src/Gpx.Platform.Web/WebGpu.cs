using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using Gpx.Rendering;

namespace Gpx.Platform.Web;

// Retain CPU pixels for device loss. Only the first use of a tile uploads its bytes.
internal sealed partial class WebGpu
{
    internal static readonly RendererInfo Info = new("webgpu", "WebGPU", "Browser adapter", "Unknown", false, "gpx.wgsl");
    readonly AtlasFrame _sprites = new();
    readonly PathCoveragePlan _paths = new();
    PrimitiveBatch[] _batches = [];
    readonly HashSet<uint> _tiles = [];
    readonly HashSet<uint> _used = [];
    IntSize _size;

    internal bool TryDraw(Scene scene, SoftwareAtlas atlas, Dictionary<SurfaceId, (IntSize Size, byte[] Pixels)> surfaces)
    {
        if (!Available()) return false;
        _size = scene.ViewportSize;
        _sprites.Update(scene);
        try
        {
            long skipped = _paths.Skipped;
            var coverage = _paths.Pack(scene, _size, 8192);
            if (_paths.Skipped != skipped || _size.Width > 8192 || _size.Height > 8192) return false;
            _used.Clear();
            foreach (ref readonly var sprite in scene.MonochromeSprites.AsSpan())
                if (!EnsureTile(atlas, sprite.Tile)) return false;
            foreach (ref readonly var sprite in scene.PolychromeSprites.AsSpan())
                if (!EnsureTile(atlas, sprite.Tile)) return false;

            // Binding numbers are the storage bindings in gpx.wgsl. AtlasFrame strips managed leases.
            Upload(1, scene.Shadows.AsSpan());
            Upload(2, scene.Quads.AsSpan());
            Upload(3, scene.Underlines.AsSpan());
            Upload<MonochromeSpriteData>(4, _sprites.Monos);
            Upload<PolychromeSpriteData>(5, _sprites.Polys);
            Upload(6, scene.Surfaces.AsSpan());
            Upload(8, scene.InsetShadows.AsSpan());
            if (coverage.Height > 0)
            {
                Upload<PathCoveragePlan.GPath>(7, _paths.Entries);
                Upload(9, scene.PathVertices.AsSpan());
                BeginPaths(coverage.Width, coverage.Height);
                for (int i = 0; i < _paths.Count; i++)
                {
                    ref var region = ref _paths.Entries[i];
                    if (region.Rw > 0) Path(i, _paths.VertexStart(i), _paths.VertexCount(i),
                        (int)region.Tx, (int)region.Ty, (int)region.Rw, (int)region.Rh);
                }
            }

            var color = scene.ClearColor;
            Begin(_size.Width, _size.Height, color.R, color.G, color.B, color.A);
            int count = _sprites.CollectBatches(scene, ref _batches);
            foreach (ref readonly var batch in _batches.AsSpan(0, count))
            {
                if (batch.Kind == PrimitiveKind.Path && coverage.Height == 0) continue;
                if (batch.Kind == PrimitiveKind.Surface)
                {
                    for (int i = batch.Start; i < batch.Start + batch.Count; i++)
                        if (surfaces.TryGetValue(scene.Surfaces.AsSpan()[i].SurfaceId, out var surface))
                            Surface(i, surface.Size, surface.Pixels);
                }
                else Batch((int)batch.Kind + 1, batch.Start, batch.Count, (int)batch.TextureId.Index);
            }
            End();
            _tiles.IntersectWith(_used);
            return true;
        }
        catch (JSException error)
        {
            Disable(error.Message);
            return false;
        }
        finally { _sprites.Clear(); }
    }

    unsafe bool EnsureTile(SoftwareAtlas atlas, in AtlasTile tile)
    {
        if (!_used.Add(tile.TileId) || _tiles.Contains(tile.TileId)) return true;
        var b = tile.Bounds;
        if (tile.Lease is FrameAtlasImageLease || b.Width > SoftwareAtlas.PageSize || b.Height > SoftwareAtlas.PageSize ||
            atlas.TilePixels(tile) is not { } pixels) return false;
        fixed (byte* ptr = pixels.Pixels)
            Tile((int)tile.TextureId.Kind + 4, (int)tile.TextureId.Index, SoftwareAtlas.PageSize, b.X, b.Y, b.Width, b.Height, (int)ptr);
        _tiles.Add(tile.TileId);
        return true;
    }

    static unsafe void Upload<T>(int binding, ReadOnlySpan<T> span) where T : unmanaged
    {
        if (span.IsEmpty) return;
        var bytes = MemoryMarshal.AsBytes(span);
        fixed (byte* ptr = bytes) Buffer(binding, (int)ptr, bytes.Length);
    }

    static unsafe void Surface(int index, IntSize size, byte[] pixels)
    {
        fixed (byte* ptr = pixels) DrawSurface(index, size.Width, size.Height, (int)ptr);
    }

    internal RgbaImage Capture() => new(_size.Width, _size.Height, Readback());

    [JSImport("gpu.available", "gpx")] internal static partial bool Available();
    [JSImport("gpu.disable", "gpx")] static partial void Disable(string message);
    [JSImport("gpu.buffer", "gpx")] static partial void Buffer(int binding, int address, int bytes);
    [JSImport("gpu.tile", "gpx")] static partial void Tile(int binding, int page, int size, int x, int y, int w, int h, int address);
    [JSImport("gpu.beginPaths", "gpx")] static partial void BeginPaths(int width, int height);
    [JSImport("gpu.path", "gpx")] static partial void Path(int index, int start, int count, int x, int y, int w, int h);
    [JSImport("gpu.begin", "gpx")] static partial void Begin(int width, int height, double r, double g, double b, double a);
    [JSImport("gpu.batch", "gpx")] static partial void Batch(int binding, int start, int count, int page);
    [JSImport("gpu.surface", "gpx")] static partial void DrawSurface(int index, int width, int height, int address);
    [JSImport("gpu.end", "gpx")] static partial void End();
    [JSImport("gpu.readback", "gpx")] private static partial byte[] Readback();
}
