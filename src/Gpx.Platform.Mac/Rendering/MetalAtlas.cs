using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// Sprite atlas backed by MTLTextures (agent A). Packing happens in C# (skyline, bottom-left); pixels are uploaded with
/// replaceRegion into R8Unorm (monochrome glyph coverage) or BGRA8Unorm premultiplied (polychrome: emoji/images) textures.
/// When a texture is full a new one is added (TextureId.Index grows); nothing is evicted in v0.1.
/// Mirrors the observable contract of gpui's PlatformAtlas (get_or_insert_with); implementation is original.
/// </summary>
public sealed unsafe class MetalAtlas : IPlatformAtlas
{
    /// <summary>Edge length of a regular atlas texture (device px).</summary>
    public const int TextureSize = 1024;
    const int Gap = 1;   // empty texels between tiles so linear filtering never bleeds a neighbour in

    readonly MetalContext _gpu;
    readonly Dictionary<AtlasKey, AtlasTile?> _tiles = new();
    readonly List<Skyline>[] _packers = [new(), new()];
    readonly object _lock = new();
    uint _nextTileId;

    internal MetalAtlas(MetalContext gpu) => _gpu = gpu;

    /// <summary>Number of cached keys (including empty glyphs that produced no tile).</summary>
    public int Count { get { lock (_lock) return _tiles.Count; } }
    /// <summary>Number of MTLTextures of a kind.</summary>
    public int TextureCount(AtlasTextureKind kind) => N.gpx_gpu_atlas_texture_count(_gpu.Handle, (int)kind);

    /// <inheritdoc/>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build)
    {
        lock (_lock)
        {
            if (_tiles.TryGetValue(key, out var cached)) return cached;
            var built = build();
            AtlasTile? tile = built is { } b && b.Size.Width > 0 && b.Size.Height > 0 ? Insert(key.Kind, b.Size, b.Pixels) : null;
            _tiles[key] = tile;
            return tile;
        }
    }

    /// <summary>Uploads pixels as a new tile (not cached by key). For images and tests.</summary>
    public AtlasTile Insert(AtlasTextureKind kind, IntSize size, byte[] pixels)
    {
        lock (_lock)
        {
            int bpp = kind == AtlasTextureKind.Monochrome ? 1 : 4;
            if (pixels.Length < size.Width * size.Height * bpp)
                throw new ArgumentException($"atlas tile {size.Width}x{size.Height} needs {size.Width * size.Height * bpp} bytes, got {pixels.Length}");
            var packers = _packers[(int)kind];
            int index = -1, x = 0, y = 0;
            for (int i = 0; i < packers.Count; i++)
                if (packers[i].TryAllocate(size.Width + Gap, size.Height + Gap, out x, out y)) { index = i; break; }
            if (index < 0)
            {
                int side = TextureSize;
                while (side < size.Width + Gap || side < size.Height + Gap) side *= 2;
                if (side > 16384) throw new ArgumentException($"atlas tile too large: {size.Width}x{size.Height}");
                int created = N.gpx_gpu_atlas_add_texture(_gpu.Handle, (int)kind, side, side);
                if (created < 0) throw new InvalidOperationException("MTLTexture allocation failed");
                var packer = new Skyline(side, side);
                packers.Add(packer);
                index = packers.Count - 1;
                if (created != index) throw new InvalidOperationException("atlas texture index out of sync");
                if (!packer.TryAllocate(size.Width + Gap, size.Height + Gap, out x, out y)) throw new InvalidOperationException("atlas packing failed");
            }
            fixed (byte* p = pixels)
                N.gpx_gpu_atlas_upload(_gpu.Handle, (int)kind, index, x, y, size.Width, size.Height, p, size.Width * bpp);
            return new AtlasTile(new AtlasTextureId((uint)index, kind), _nextTileId++, 0, new IntBounds(x, y, size.Width, size.Height));
        }
    }

    /// <summary>Skyline bottom-left rectangle packer.</summary>
    sealed class Skyline(int width, int height)
    {
        readonly List<(int X, int Y, int W)> _nodes = [(0, 0, width)];

        public bool TryAllocate(int w, int h, out int x, out int y)
        {
            x = y = 0;
            int bestIndex = -1, bestY = int.MaxValue, bestW = int.MaxValue;
            for (int i = 0; i < _nodes.Count; i++)
            {
                int fy = Fit(i, w, h);
                if (fy < 0) continue;
                if (fy < bestY || (fy == bestY && _nodes[i].W < bestW))
                { bestIndex = i; bestY = fy; bestW = _nodes[i].W; x = _nodes[i].X; }
            }
            if (bestIndex < 0) return false;
            y = bestY;
            _nodes.Insert(bestIndex, (x, y + h, w));
            for (int i = bestIndex + 1; i < _nodes.Count; i++)
            {
                var prev = _nodes[i - 1];
                var n = _nodes[i];
                if (n.X >= prev.X + prev.W) break;
                int shrink = prev.X + prev.W - n.X;
                if (n.W - shrink <= 0) { _nodes.RemoveAt(i); i--; continue; }
                _nodes[i] = (n.X + shrink, n.Y, n.W - shrink);
                break;
            }
            for (int i = 0; i < _nodes.Count - 1; i++)
                if (_nodes[i].Y == _nodes[i + 1].Y) { _nodes[i] = (_nodes[i].X, _nodes[i].Y, _nodes[i].W + _nodes[i + 1].W); _nodes.RemoveAt(i + 1); i--; }
            return true;
        }

        int Fit(int index, int w, int h)
        {
            int x = _nodes[index].X;
            if (x + w > width) return -1;
            int remaining = w, y = 0, i = index;
            while (remaining > 0)
            {
                if (i >= _nodes.Count) return -1;
                y = Math.Max(y, _nodes[i].Y);
                if (y + h > height) return -1;
                remaining -= _nodes[i].W;
                i++;
            }
            return y;
        }
    }
}
