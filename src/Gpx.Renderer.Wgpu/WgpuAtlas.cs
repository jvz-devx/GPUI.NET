using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>Glyph/image atlas: monochrome tiles in R8Unorm, polychrome in BGRA8Unorm (premultiplied, as the text system
/// rasterizes emoji). Skyline packing with a 1-texel gap so linear filtering never bleeds a neighbour in. A regular texture starts
/// at <see cref="InitialSize"/> and can double within the resident budget; larger tiles get their own page.</summary>
internal sealed unsafe class WgpuAtlas : NativeAtlas, IDisposable
{
    public const int InitialSize = 512;
    const int OrdinaryMaxSize = 1024;

    readonly WgpuRenderer _owner;
    readonly WgpuContext _ctx;
    readonly CreateTexture? _createTexture;
    readonly TextureOperations? _textureOperations;
    readonly AtlasResidency.CommitBuild _commitOutsideGate;
    readonly Action _ensureAvailable;
    readonly List<Page?>[] _pages = [new(), new()];
    readonly Stack<Page> _freeFramePages = new();
    bool _disposed;

    public int MaxSize => MaxTileSize + Gap;
    public int GrowCount { get; private set; }

    sealed class Page
    {
        public nint Texture, View, BindGroup;
        public IntSize Size;
        public int Tiles;
        public AtlasSkyline? Packer;
    }

    internal delegate nint CreateTexture(nint device, WGPUTextureDescriptor* descriptor);
    internal sealed record TextureOperations(Func<nint, nint> CreateView, Action<nint, IntSize, byte[]> Upload, Action<nint> Release);

    internal WgpuAtlas(WgpuRenderer owner, WgpuContext ctx, CreateTexture? createTexture = null, TextureOperations? textureOperations = null)
        : base((int)Math.Clamp(ctx.Limits.MaxTextureDimension2D, 1024u, (uint)AtlasPageBudget.WgpuMaxPageSize))
    {
        _owner = owner;
        _ctx = ctx;
        _createTexture = createTexture;
        _textureOperations = textureOperations;
        _commitOutsideGate = CommitOutsideGate;
        _ensureAvailable = EnsureAvailable;
    }

    public int TextureCount(AtlasTextureKind kind) { lock (Gate) return _pages[(int)kind].Count(static page => page is not null); }
    public IntSize TextureSize(AtlasTextureId id) { lock (Gate) return _pages[(int)id.Kind][(int)id.Index]!.Size; }

    internal override void Collect()
    {
        using var operation = _owner.TryEnterAtlasMutation();
        if (!operation.Acquired) return;
        lock (Gate) { if (!_disposed) Residency.Collect(); }
    }

    /// <summary>Returns the cached tile for the key, or calls <paramref name="build"/>, packs its pixels (R8 coverage or premultiplied
    /// BGRA8, rows tightly packed) and uploads them. Null when build returns null or an empty size (cached too). Thread-safe.</summary>
    public override AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) =>
        Residency.GetOrBuild(Gate, key, build, Commit, _ensureAvailable, _commitOutsideGate);

    void EnsureAvailable() => ObjectDisposedException.ThrowIf(_disposed || _owner.IsDisposed, this);

    AtlasTile? CommitOutsideGate(ulong ticket, AtlasKey key, (IntSize Size, byte[] Pixels)? built)
    {
        using var operation = EnterMutation();
        return Residency.CompleteBuild(Gate, ticket, key, built, Commit, _ensureAvailable);
    }

    /// <summary>Uploads pixels as a new, uncached tile (images, tests). Monochrome: A8; Polychrome: premultiplied BGRA8.</summary>
    public AtlasTile Insert(AtlasTextureKind kind, IntSize size, byte[] pixels)
    {
        using var operation = EnterMutation();
        lock (Gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Residency.Collect();
            return InsertLocked(kind, size, pixels);
        }
    }

    WgpuRenderer.OperationLease EnterMutation()
    {
        var operation = _owner.TryEnterAtlasMutation();
        ObjectDisposedException.ThrowIf(!operation.Acquired, this);
        return operation;
    }

    protected override AtlasTile Place(AtlasTextureKind kind, IntSize size, byte[] pixels, int bpp)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int w = size.Width + Gap, h = size.Height + Gap;
        var pages = _pages[(int)kind];
        int index = -1, x = 0, y = 0;
        bool shared = w <= OrdinaryMaxSize && h <= OrdinaryMaxSize;
        if (shared)
        {
            for (int i = 0; i < pages.Count; i++)
                if (pages[i] is { Size: { Width: <= OrdinaryMaxSize, Height: <= OrdinaryMaxSize }, Packer: { } packer } && packer.TryAllocate(w, h, out x, out y)) { index = i; break; }
            if (index < 0 && pages.Count > 0 && pages[^1] is { Size: { Width: InitialSize, Height: InitialSize }, Packer: not null } newest && PageBudget.Fits(kind, OrdinaryMaxSize))
            {
                Grow(kind, newest);
                if (newest.Packer.TryAllocate(w, h, out x, out y)) index = pages.Count - 1;
            }
        }
        if (index < 0)
        {
            int side = w <= InitialSize && h <= InitialSize ? InitialSize : OrdinaryMaxSize;
            var pageSize = shared ? new IntSize(side, side) : new IntSize(w, h);
            PageBudget.MakeRoom(kind, pageSize, Residency, nativePage: true);
            var created = CreatePage(kind, pageSize, new AtlasSkyline(pageSize.Width, pageSize.Height));
            index = pages.IndexOf(null);
            if (index < 0) { index = pages.Count; pages.Add(created); }
            else pages[index] = created;
            if (!created.Packer!.TryAllocate(w, h, out x, out y)) throw new InvalidOperationException("atlas packing failed");
        }
        var page = pages[index]!;
        Upload(page.Texture, bpp, x, y, size, pixels);
        page.Tiles++;
        return new(new AtlasTextureId((uint)index, kind), NextTileId++, 0, new IntBounds(x, y, size.Width, size.Height));
    }

    protected override AtlasTile UploadFrameImage(IntSize size, byte[] pixels)
    {
        using var operation = EnterMutation();
        lock (Gate)
        {
            EnsureAvailable();
            var pageSize = new IntSize(size.Width + Gap, size.Height + Gap);
            const AtlasTextureKind kind = AtlasTextureKind.Polychrome;
            var page = CreatePage(kind, pageSize, null);
            try { Upload(page.Texture, 4, 0, 0, size, pixels); }
            catch { ReleasePage(kind, page); _freeFramePages.Push(page); throw; }
            var pages = _pages[(int)kind];
            int index = pages.IndexOf(null);
            if (index < 0) { index = pages.Count; pages.Add(page); }
            else pages[index] = page;
            page.Tiles = 1;
            return new(new AtlasTextureId((uint)index, kind), NextTileId++, 0, new IntBounds(0, 0, size.Width, size.Height));
        }
    }

    protected override void ReleaseFrameImage(AtlasTile tile)
    {
        lock (Gate) { if (!_disposed) ReleaseTile(tile); }
    }

    protected override void ReleaseTile(AtlasTile tile)
    {
        var pages = _pages[(int)tile.TextureId.Kind];
        int index = (int)tile.TextureId.Index;
        var page = pages[index]!;
        if (--page.Tiles != 0) return;
        ReleasePage(tile.TextureId.Kind, page);
        if (page.Packer is null) _freeFramePages.Push(page);
        pages[index] = null;
        while (pages.Count > 0 && pages[^1] is null) pages.RemoveAt(pages.Count - 1);
    }

    static WGPUTextureFormat FormatOf(AtlasTextureKind kind) => kind == AtlasTextureKind.Monochrome ? WGPUTextureFormat.R8Unorm : WGPUTextureFormat.BGRA8Unorm;

    Page CreatePage(AtlasTextureKind kind, IntSize size, AtlasSkyline? packer)
    {
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null,
            Usage = Usage.TextureBinding | Usage.TextureCopyDst | Usage.TextureCopySrc,
            Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = (uint)size.Width, Height = (uint)size.Height, DepthOrArrayLayers = 1 },
            Format = FormatOf(kind),
            MipLevelCount = 1,
            SampleCount = 1,
        };
        var tex = _createTexture is { } create ? create(_ctx.Device, &d) : wgpuDeviceCreateTexture(_ctx.Device, &d);
        if (tex == 0) throw new InvalidOperationException($"atlas texture {size.Width}x{size.Height} allocation failed");
        FrameProfiler.Count(FrameCounter.AtlasTextures);
        var view = _textureOperations is { } operations ? operations.CreateView(tex) : wgpuTextureCreateView(tex, null);
        if (packer is not null)
        {
            PageBudget.Add(kind, size);
            PageBudget.OnNativePageAdded();
        }
        var page = packer is null && _freeFramePages.TryPop(out var free) ? free : new Page();
        page.Texture = tex; page.View = view; page.Size = size; page.Packer = packer;
        return page;
    }

    void Grow(AtlasTextureKind kind, Page page)
    {
        int newSide = Math.Min(page.Size.Width * 2, MaxSize);
        var next = CreatePage(kind, new IntSize(newSide, newSide), page.Packer);
        var enc = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
        var src = new WGPUTexelCopyTextureInfo { Texture = page.Texture, Aspect = WGPUTextureAspect.All };
        var dst = new WGPUTexelCopyTextureInfo { Texture = next.Texture, Aspect = WGPUTextureAspect.All };
        var extent = new WGPUExtent3D { Width = (uint)page.Size.Width, Height = (uint)page.Size.Height, DepthOrArrayLayers = 1 };
        wgpuCommandEncoderCopyTextureToTexture(enc, &src, &dst, &extent);
        var cmd = wgpuCommandEncoderFinish(enc, null);
        wgpuQueueSubmit(_ctx.Queue, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(enc);
        // wgpu keeps the old texture alive until the copy has executed; our references can go now.
        ReleasePage(kind, page);
        page.Texture = next.Texture; page.View = next.View; page.BindGroup = 0;
        page.Size = next.Size;
        page.Packer!.Extend(newSide, newSide);
        GrowCount++;
    }

    void Upload(nint texture, int bpp, int x, int y, IntSize size, byte[] pixels)
    {
        if (_textureOperations is { } operations)
        {
            operations.Upload(texture, size, pixels);
            return;
        }
        var dst = new WGPUTexelCopyTextureInfo { Texture = texture, Origin = new WGPUOrigin3D { X = (uint)x, Y = (uint)y }, Aspect = WGPUTextureAspect.All };
        var layout = new WGPUTexelCopyBufferLayout { BytesPerRow = (uint)(size.Width * bpp), RowsPerImage = (uint)size.Height };
        var extent = new WGPUExtent3D { Width = (uint)size.Width, Height = (uint)size.Height, DepthOrArrayLayers = 1 };
        fixed (byte* p = pixels)
            wgpuQueueWriteTexture(_ctx.Queue, &dst, p, (nuint)(size.Width * size.Height * bpp), &layout, &extent);
    }

    /// <summary>Bind group for a tile's texture, created lazily while the renderer holds its frame-operation lease.</summary>
    internal nint BindGroup(AtlasTextureId id)
    {
        lock (Gate)
        {
            var pages = _pages[(int)id.Kind];
            if (id.Index >= pages.Count || pages[(int)id.Index] is not { } page) return 0;
            if (page.BindGroup != 0) return page.BindGroup;
            var entries = stackalloc WGPUBindGroupEntry[2];
            entries[0] = new WGPUBindGroupEntry { Binding = 0, TextureView = page.View };
            entries[1] = new WGPUBindGroupEntry { Binding = 1, Sampler = _ctx.Sampler };
            var d = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.AtlasLayout, EntryCount = 2, Entries = entries };
            page.BindGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &d);
            return page.BindGroup;
        }
    }

    void ReleasePage(AtlasTextureKind kind, Page p)
    {
        if (p.BindGroup != 0) { wgpuBindGroupRelease(p.BindGroup); p.BindGroup = 0; }
        if (p.View != 0) { wgpuTextureViewRelease(p.View); p.View = 0; }
        if (p.Texture == 0) return;
        if (_textureOperations is { } operations) operations.Release(p.Texture);
        else wgpuTextureRelease(p.Texture);
        p.Texture = 0;
        if (p.Packer is not null) PageBudget.Remove(kind, p.Size);
    }

    /// <summary>Releases all atlas textures and bind groups, or leaves them to renderer cleanup if it has already started.</summary>
    public void Dispose()
    {
        using var operation = _owner.TryEnterAtlasMutation();
        if (operation.Acquired) ReleaseResources();
    }

    internal void ReleaseResources()
    {
        lock (Gate)
        {
            if (_disposed) return;
            _disposed = true;
            for (int kind = 0; kind < _pages.Length; kind++)
            {
                foreach (var page in _pages[kind]) if (page is not null) ReleasePage((AtlasTextureKind)kind, page);
                _pages[kind].Clear();
            }
            _freeFramePages.Clear();
            Residency.Close();
        }
    }
}
