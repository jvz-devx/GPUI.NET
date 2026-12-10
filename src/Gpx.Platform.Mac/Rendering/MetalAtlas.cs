using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// Sprite atlas backed by MTLTextures. Packing happens in C# (skyline, bottom-left); pixels are uploaded with
/// replaceRegion into R8Unorm (monochrome glyph coverage) or BGRA8Unorm premultiplied (polychrome: emoji/images) textures.
/// Empty pages are released once their tiles are no longer reachable. Large tiles get their own page.
/// </summary>
internal sealed unsafe class MetalAtlas : IPlatformAtlas
{
    /// <summary>Edge length of a regular atlas texture (device px).</summary>
    public const int TextureSize = 1024;
    const int Gap = 1;   // empty texels between tiles so linear filtering never bleeds a neighbour in
    const int MaxTextureSize = 16384;
    int IPlatformAtlas.MaxTileSize => MaxTextureSize - Gap;

    readonly MetalContext _gpu;
    readonly AtlasResidency _residency;
    readonly AtlasResidency.CommitTile _commit;
    readonly AtlasPageBudget _pageBudget = new();
    readonly List<Page?>[] _pages = [new(), new()];
    readonly Stack<Page> _freeFramePages = new();
    readonly object _lock = new();
    uint _nextTileId;
    internal FrameAtlasImages FrameImages { get; }

    sealed class Page(IntSize size, Skyline? packer)
    {
        internal IntSize Size = size;
        internal Skyline? Packer { get; } = packer;
        internal int Tiles;
    }

    internal MetalAtlas(MetalContext gpu)
    {
        _gpu = gpu;
        _residency = new(ReleaseTile, Collect);
        _commit = CommitBuilt;
        FrameImages = new(UploadFrameImage, ReleaseFrameImage);
        AtlasMaintenance.Register(this, Collect, images: FrameImages);
    }

    /// <summary>Number of cached keys (including empty glyphs that produced no tile).</summary>
    public int Count { get { lock (_lock) return _residency.KeyCount; } }
    /// <summary>Number of MTLTextures of a kind.</summary>
    public int TextureCount(AtlasTextureKind kind)
    {
        lock (_lock) return _pages[(int)kind].Count(static page => page is not null);
    }

    internal void Collect() { lock (_lock) _residency.Collect(); }

    /// <inheritdoc/>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) =>
        _residency.GetOrBuild(_lock, key, build, _commit);

    AtlasTile? CommitBuilt(AtlasKey key, (IntSize Size, byte[] Pixels)? built)
    {
        _residency.Collect();
        if (built is { } bitmap && bitmap.Size.Width > 0 && bitmap.Size.Height > 0)
            return InsertLocked(key.Kind, bitmap.Size, bitmap.Pixels, key);
        _residency.Remember(key, null, 0);
        return null;
    }

    /// <summary>Uploads pixels as a new tile (not cached by key). For images and tests.</summary>
    public AtlasTile Insert(AtlasTextureKind kind, IntSize size, byte[] pixels)
    {
        lock (_lock)
        {
            _residency.Collect();
            return InsertLocked(kind, size, pixels);
        }
    }

    AtlasTile InsertLocked(AtlasTextureKind kind, IntSize size, byte[] pixels, AtlasKey? key = null)
    {
        int bpp = kind == AtlasTextureKind.Monochrome ? 1 : 4;
        int width = size.Width, height = size.Height;
        if (width > MaxTextureSize - Gap || height > MaxTextureSize - Gap) throw new ArgumentException($"atlas tile too large: {width}x{height}");
        if (width <= 0 || height <= 0)
            throw new ArgumentException($"invalid atlas tile size: {width}x{height}");
        var bytes = ByteSize(kind, size);
        if (pixels.LongLength < bytes)
            throw new ArgumentException($"atlas tile {width}x{height} needs {bytes} bytes, got {pixels.Length}");
        var pages = _pages[(int)kind];
        int index = -1, x = 0, y = 0;
        var pageSize = PageSizeFor(size);
        if (pageSize.Width == TextureSize && pageSize.Height == TextureSize)
            for (int i = 0; i < pages.Count; i++)
                if (pages[i] is { Size: { Width: TextureSize, Height: TextureSize }, Packer: { } packer } && packer.TryAllocate(width + Gap, height + Gap, out x, out y)) { index = i; break; }
        if (index < 0)
        {
            _pageBudget.MakeRoom(kind, pageSize, _residency, nativePage: true);
            var packer = new Skyline(pageSize.Width, pageSize.Height);
            var created = new Page(pageSize, packer);
            if (!packer.TryAllocate(width + Gap, height + Gap, out x, out y)) throw new InvalidOperationException("atlas packing failed");
            index = pages.IndexOf(null);
            if (index < 0) index = pages.Count;
            if (N.gpx_gpu_atlas_add_texture(_gpu.Handle, (int)kind, index, pageSize.Width, pageSize.Height) < 0)
                throw new InvalidOperationException("MTLTexture allocation failed");
            _pageBudget.Add(kind, pageSize);
            _pageBudget.OnNativePageAdded();
            if (index == pages.Count) pages.Add(created);
            else pages[index] = created;
        }
        fixed (byte* pixelPointer = pixels)
            N.gpx_gpu_atlas_upload(_gpu.Handle, (int)kind, index, x, y, width, height, pixelPointer, width * bpp);
        pages[index]!.Tiles++;
        var tile = _residency.Track(new(new AtlasTextureId((uint)index, kind), _nextTileId++, 0,
            new IntBounds(x, y, width, height)));
        if (key is { } cacheKey) _residency.Remember(cacheKey, tile, bytes);
        return tile;
    }

    static long ByteSize(AtlasTextureKind kind, IntSize size) => (long)size.Width * size.Height * (kind == AtlasTextureKind.Monochrome ? 1 : 4);

    AtlasTile UploadFrameImage(IntSize size, byte[] pixels)
    {
        lock (_lock)
        {
            var pageSize = new IntSize(size.Width + Gap, size.Height + Gap);
            if (pageSize.Width > MaxTextureSize || pageSize.Height > MaxTextureSize)
                throw new ArgumentException($"atlas tile too large: {size.Width}x{size.Height}");
            const AtlasTextureKind kind = AtlasTextureKind.Polychrome;
            var pages = _pages[(int)kind];
            int index = pages.IndexOf(null);
            if (index < 0) index = pages.Count;
            if (N.gpx_gpu_atlas_add_texture(_gpu.Handle, (int)kind, index, pageSize.Width, pageSize.Height) < 0)
                throw new InvalidOperationException("MTLTexture allocation failed");
            var page = _freeFramePages.TryPop(out var free) ? free : new Page(pageSize, null);
            page.Size = pageSize;
            page.Tiles = 1;
            if (index == pages.Count) pages.Add(page);
            else pages[index] = page;
            fixed (byte* pixelPointer = pixels)
                N.gpx_gpu_atlas_upload(_gpu.Handle, (int)kind, index, 0, 0, size.Width, size.Height, pixelPointer, size.Width * 4);
            return new(new AtlasTextureId((uint)index, kind), _nextTileId++, 0, new IntBounds(0, 0, size.Width, size.Height));
        }
    }

    void ReleaseFrameImage(AtlasTile tile) { lock (_lock) ReleaseTile(tile); }

    internal static IntSize PageSizeFor(IntSize tileSize)
    {
        int width = tileSize.Width + Gap, height = tileSize.Height + Gap;
        return width <= TextureSize && height <= TextureSize ? new(TextureSize, TextureSize) : new(width, height);
    }

    void ReleaseTile(AtlasTile tile)
    {
        var pages = _pages[(int)tile.TextureId.Kind];
        int index = (int)tile.TextureId.Index;
        var page = pages[index]!;
        if (--page.Tiles != 0) return;
        N.gpx_gpu_atlas_remove_texture(_gpu.Handle, (int)tile.TextureId.Kind, index);
        if (page.Packer is not null) _pageBudget.Remove(tile.TextureId.Kind, page.Size);
        else _freeFramePages.Push(page);
        pages[index] = null;
        while (pages.Count > 0 && pages[^1] is null) pages.RemoveAt(pages.Count - 1);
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
