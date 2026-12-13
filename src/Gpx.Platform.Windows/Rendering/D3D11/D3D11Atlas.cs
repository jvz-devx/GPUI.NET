using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>Fixed-size skyline pages for sprites, dedicated textures for large images. Only Bind touches the immediate context.</summary>
[SupportedOSPlatform("windows")]
internal sealed class D3D11Atlas : NativeAtlas, IDisposable
{
    const int Side = 1024;

    readonly D3D11Context _shared;
    readonly Action _ensureAvailable;
    readonly Dictionary<AtlasTextureId, Page> _pages = new();
    uint _nextPage;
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

    internal D3D11Atlas(D3D11Context shared) : base(AtlasPageBudget.WgpuMaxPageSize)
    {
        _shared = shared;
        _ensureAvailable = EnsureAvailable;
    }

    void EnsureAvailable() => ObjectDisposedException.ThrowIf(_disposed, this);

    public override AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) =>
        Residency.GetOrBuild(Gate, key, build, Commit, _ensureAvailable);

    protected override AtlasTile Place(AtlasTextureKind kind, IntSize size, byte[] pixels, int bpp)
    {
        var (id, x, y) = Allocate(kind, size, bpp);
        var bounds = new IntBounds(x, y, size.Width, size.Height);
        var page = _pages[id];
        page.Write(bounds, pixels.AsSpan(0, size.Width * size.Height * bpp), bpp);
        page.Tiles++;
        return new(id, NextTileId++, 0, bounds);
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
        PageBudget.MakeRoom(kind, extent, Residency, nativePage: true);
        var skyline = shared ? new AtlasSkyline(Side, Side) : null;
        skyline?.TryAllocate(w, h, out _, out _); // First tile always fits at the origin.
        var next = new AtlasTextureId(_nextPage++, kind);
        _pages.Add(next, new(extent, new byte[extent.Width * extent.Height * bpp], skyline));
        PageBudget.Add(kind, extent);
        PageBudget.OnNativePageAdded();
        return (next, 0, 0);
    }

    protected override AtlasTile UploadFrameImage(IntSize size, byte[] pixels)
    {
        lock (Gate)
        {
            EnsureAvailable();
            var id = new AtlasTextureId(_nextPage++, AtlasTextureKind.Polychrome);
            _pages.Add(id, new(size, pixels, null) { Tiles = 1 });
            return new(id, NextTileId++, 0, new(0, 0, size.Width, size.Height));
        }
    }

    protected override void ReleaseFrameImage(AtlasTile tile)
    {
        lock (Gate) { if (!_disposed) Retire(_pages[tile.TextureId], tile.TextureId); }
    }

    protected override void ReleaseTile(AtlasTile tile)
    {
        var page = _pages[tile.TextureId];
        if (--page.Tiles != 0) return;
        PageBudget.Remove(tile.TextureId.Kind, page.Size);
        Retire(page, tile.TextureId);
    }

    void Retire(Page page, AtlasTextureId id)
    {
        _pages.Remove(id);
        page.Texture?.Dispose();
    }

    internal override void Collect() { lock (Gate) { if (!_disposed) Residency.Collect(); } }

    // PSSetShaderResources retains its own reference. Bind before releasing the lock so an
    // idle collection or a worker dropping the last tile cannot invalidate a borrowed view.
    internal bool Bind(D3D11Pipeline pipeline, AtlasTextureId id)
    {
        lock (Gate)
        {
            if (!_pages.TryGetValue(id, out var page)) return false;
            if (page.Texture is null)
            {
                var format = id.Kind == AtlasTextureKind.Monochrome ? D3D11Texture.Format.R8Unorm : D3D11Texture.Format.Bgra8Unorm;
                page.Texture = new(_shared.Device, page.Size, format, page.Initial);
                page.Initial = null;
            }
            foreach (var (bounds, pixels) in page.Pending) page.Texture.Upload(_shared.Context, bounds, pixels);
            page.Pending.Clear();
            pipeline.BindTexture(0, page.Texture.View);
            return true;
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_disposed) return;
            _disposed = true;
            Residency.Close();
            foreach (var page in _pages.Values) page.Texture?.Dispose();
            _pages.Clear();
        }
    }
}
