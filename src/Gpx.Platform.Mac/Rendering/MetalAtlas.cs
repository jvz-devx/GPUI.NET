using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>R8Unorm (monochrome) or premultiplied BGRA8Unorm (polychrome) textures. Empty pages are released once their tiles are
/// unreachable; large tiles get their own page.</summary>
internal sealed unsafe class MetalAtlas : NativeAtlas
{
    /// <summary>Device px.</summary>
    public const int TextureSize = 1024;
    const int MaxTextureSize = 16384;

    readonly MetalContext _gpu;
    readonly List<Page?>[] _pages = [new(), new()];
    readonly Stack<Page> _freeFramePages = new();

    sealed class Page(IntSize size, AtlasSkyline? packer)
    {
        internal IntSize Size = size;
        internal AtlasSkyline? Packer { get; } = packer;
        internal int Tiles;
    }

    internal MetalAtlas(MetalContext gpu) : base(MaxTextureSize)
    {
        _gpu = gpu;
    }

    public int TextureCount(AtlasTextureKind kind)
    {
        lock (Gate) return _pages[(int)kind].Count(static page => page is not null);
    }

    internal override void Collect() { lock (Gate) Residency.Collect(); }

    public override AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) =>
        Residency.GetOrBuild(Gate, key, build, Commit);

    /// <summary>Not cached by key.</summary>
    public AtlasTile Insert(AtlasTextureKind kind, IntSize size, byte[] pixels)
    {
        lock (Gate)
        {
            Residency.Collect();
            return InsertLocked(kind, size, pixels);
        }
    }

    protected override AtlasTile Place(AtlasTextureKind kind, IntSize size, byte[] pixels, int bpp)
    {
        int width = size.Width, height = size.Height;
        var pages = _pages[(int)kind];
        int index = -1, x = 0, y = 0;
        var pageSize = PageSizeFor(size);
        if (pageSize.Width == TextureSize && pageSize.Height == TextureSize)
            for (int i = 0; i < pages.Count; i++)
                if (pages[i] is { Size: { Width: TextureSize, Height: TextureSize }, Packer: { } packer } && packer.TryAllocate(width + Gap, height + Gap, out x, out y)) { index = i; break; }
        if (index < 0)
        {
            PageBudget.MakeRoom(kind, pageSize, Residency, nativePage: true);
            var packer = new AtlasSkyline(pageSize.Width, pageSize.Height);
            var created = new Page(pageSize, packer);
            if (!packer.TryAllocate(width + Gap, height + Gap, out x, out y)) throw new InvalidOperationException("atlas packing failed");
            index = pages.IndexOf(null);
            if (index < 0) index = pages.Count;
            if (N.gpx_gpu_atlas_add_texture(_gpu.Handle, (int)kind, index, pageSize.Width, pageSize.Height) < 0)
                throw new InvalidOperationException("MTLTexture allocation failed");
            PageBudget.Add(kind, pageSize);
            PageBudget.OnNativePageAdded();
            if (index == pages.Count) pages.Add(created);
            else pages[index] = created;
        }
        fixed (byte* pixelPointer = pixels)
            N.gpx_gpu_atlas_upload(_gpu.Handle, (int)kind, index, x, y, width, height, pixelPointer, width * bpp);
        pages[index]!.Tiles++;
        return new(new AtlasTextureId((uint)index, kind), NextTileId++, 0, new IntBounds(x, y, size.Width, size.Height));
    }

    protected override AtlasTile UploadFrameImage(IntSize size, byte[] pixels)
    {
        lock (Gate)
        {
            var pageSize = new IntSize(size.Width + Gap, size.Height + Gap);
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
            return new(new AtlasTextureId((uint)index, kind), NextTileId++, 0, new IntBounds(0, 0, size.Width, size.Height));
        }
    }

    protected override void ReleaseFrameImage(AtlasTile tile) { lock (Gate) ReleaseTile(tile); }

    internal static IntSize PageSizeFor(IntSize tileSize)
    {
        int width = tileSize.Width + Gap, height = tileSize.Height + Gap;
        return width <= TextureSize && height <= TextureSize ? new(TextureSize, TextureSize) : new(width, height);
    }

    protected override void ReleaseTile(AtlasTile tile)
    {
        var pages = _pages[(int)tile.TextureId.Kind];
        int index = (int)tile.TextureId.Index;
        var page = pages[index]!;
        if (--page.Tiles != 0) return;
        N.gpx_gpu_atlas_remove_texture(_gpu.Handle, (int)tile.TextureId.Kind, index);
        if (page.Packer is not null) PageBudget.Remove(tile.TextureId.Kind, page.Size);
        else _freeFramePages.Push(page);
        pages[index] = null;
        while (pages.Count > 0 && pages[^1] is null) pages.RemoveAt(pages.Count - 1);
    }
}
