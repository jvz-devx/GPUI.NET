using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>Fixed-size skyline pages for sprites, dedicated textures for large images. Only Bind touches the immediate context.</summary>
[SupportedOSPlatform("windows")]
internal sealed class D3D11Atlas : IPlatformAtlas, IDisposable
{
    const int Side = 1024, Gap = 1;
    public int MaxTileSize => AtlasPageBudget.WgpuMaxPageSize - Gap;
    internal FrameAtlasImages FrameImages { get; }

    readonly D3D11Device _gpu;
    readonly object _gate = new();
    readonly AtlasResidency _residency;
    readonly AtlasResidency.CommitTile _commit;
    readonly Action _ensureAvailable;
    readonly AtlasPageBudget _budget = new();
    readonly Dictionary<AtlasTextureId, Page> _pages = new();
    uint _nextPage, _nextTile;
    bool _disposed;

    sealed class Page(IntSize size, byte[] initial, AtlasSkyline? packer)
    {
        internal readonly IntSize Size = size;
        internal readonly AtlasSkyline? Packer = packer;
        internal int Tiles;
        internal byte[]? Initial = initial;
        internal readonly List<(IntBounds Bounds, byte[] Pixels)> Pending = new();
        internal D3D11Texture? Texture;

        internal void Write(IntBounds bounds, ReadOnlySpan<byte> pixels, int bpp)
        {
            // Until the first draw, batch all glyphs into one zero-filled page, including transparent filtering gaps.
            if (Initial is null) { Pending.Add((bounds, pixels.ToArray())); return; }
            int pitch = bounds.Width * bpp;
            for (int row = 0; row < bounds.Height; row++)
                pixels.Slice(row * pitch, pitch).CopyTo(Initial.AsSpan(((bounds.Y + row) * Size.Width + bounds.X) * bpp));
        }
    }

    internal D3D11Atlas(D3D11Device gpu)
    {
        _gpu = gpu;
        _residency = new(ReleaseTile, CollectResidency);
        _commit = CommitBuilt;
        _ensureAvailable = EnsureAvailable;
        FrameImages = new(AcquireImage, ReleaseImage);
        AtlasMaintenance.Register(this, CollectResidency, images: FrameImages);
    }

    void EnsureAvailable() => ObjectDisposedException.ThrowIf(_disposed, this);

    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) =>
        _residency.GetOrBuild(_gate, key, build, _commit, _ensureAvailable);

    AtlasTile? CommitBuilt(AtlasKey key, (IntSize Size, byte[] Pixels)? built)
    {
        _residency.Collect();
        if (built is not { } bitmap || bitmap.Size.Width <= 0 || bitmap.Size.Height <= 0)
        {
            _residency.Remember(key, null, 0);
            return null;
        }
        var (size, pixels) = bitmap;
        if (size.Width > MaxTileSize || size.Height > MaxTileSize)
            throw new ArgumentException($"Atlas tile too large: {size.Width}x{size.Height}.");
        int bpp = key.Kind == AtlasTextureKind.Monochrome ? 1 : 4;
        int bytes = size.Width * size.Height * bpp;
        if (pixels.Length < bytes) throw new ArgumentException($"Atlas tile needs {bytes} bytes, got {pixels.Length}.");
        var (id, x, y) = Allocate(key.Kind, size, bpp);
        var bounds = new IntBounds(x, y, size.Width, size.Height);
        var page = _pages[id];
        page.Write(bounds, pixels.AsSpan(0, bytes), bpp);
        page.Tiles++;
        var tile = _residency.Track(new(id, _nextTile++, 0, bounds));
        _residency.Remember(key, tile, bytes);
        return tile;
    }

    (AtlasTextureId Id, int X, int Y) Allocate(AtlasTextureKind kind, IntSize size, int bpp)
    {
        int w = size.Width + Gap, h = size.Height + Gap;
        bool shared = w <= Side && h <= Side;
        if (shared)
            foreach (var (id, page) in _pages)
                if (id.Kind == kind && page.Packer is { } packer && packer.TryAllocate(w, h, out int x, out int y))
                    return (id, x, y);

        var extent = shared ? new IntSize(Side, Side) : new IntSize(w, h);
        _budget.MakeRoom(kind, extent, _residency, nativePage: true);
        var skyline = shared ? new AtlasSkyline(Side, Side) : null;
        skyline?.TryAllocate(w, h, out _, out _); // First tile always fits at the origin.
        var next = new AtlasTextureId(_nextPage++, kind);
        _pages.Add(next, new(extent, new byte[extent.Width * extent.Height * bpp], skyline));
        _budget.Add(kind, extent);
        _budget.OnNativePageAdded();
        return (next, 0, 0);
    }

    AtlasTile AcquireImage(IntSize size, byte[] pixels)
    {
        lock (_gate)
        {
            EnsureAvailable();
            var id = new AtlasTextureId(_nextPage++, AtlasTextureKind.Polychrome);
            _pages.Add(id, new(size, pixels, null) { Tiles = 1 });
            return new(id, _nextTile++, 0, new(0, 0, size.Width, size.Height));
        }
    }

    void ReleaseImage(AtlasTile tile)
    {
        lock (_gate) { if (!_disposed) Retire(_pages[tile.TextureId], tile.TextureId); }
    }

    void ReleaseTile(AtlasTile tile)
    {
        var page = _pages[tile.TextureId];
        if (--page.Tiles != 0) return;
        _budget.Remove(tile.TextureId.Kind, page.Size);
        Retire(page, tile.TextureId);
    }

    void Retire(Page page, AtlasTextureId id)
    {
        _pages.Remove(id);
        page.Texture?.Dispose();
    }

    void CollectResidency() { lock (_gate) { if (!_disposed) _residency.Collect(); } }

    // PSSetShaderResources retains its own reference. Bind before releasing the lock so an
    // idle collection or a worker dropping the last tile cannot invalidate a borrowed view.
    internal bool Bind(D3D11Pipeline pipeline, AtlasTextureId id)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(id, out var page)) return false;
            if (page.Texture is null)
            {
                var format = id.Kind == AtlasTextureKind.Monochrome ? D3D11Texture.Format.R8Unorm : D3D11Texture.Format.Bgra8Unorm;
                page.Texture = new(_gpu, page.Size, format, page.Initial);
                page.Initial = null;
            }
            foreach (var (bounds, pixels) in page.Pending) page.Texture.Upload(_gpu.Context, bounds, pixels);
            page.Pending.Clear();
            pipeline.BindTexture(0, page.Texture.View);
            return true;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _residency.Close();
            foreach (var page in _pages.Values) page.Texture?.Dispose();
            _pages.Clear();
        }
    }
}
