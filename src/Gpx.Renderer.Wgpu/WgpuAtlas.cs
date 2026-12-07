using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>
/// Glyph/image atlas on wgpu textures (agent W). Monochrome tiles live in R8Unorm textures (A8 coverage), polychrome tiles in
/// BGRA8Unorm textures (premultiplied BGRA, as the text system rasterizes emoji). Packing: skyline (bottom-left) per texture with
/// a 1-texel gap so linear filtering never bleeds a neighbour in. Uploads: wgpuQueueWriteTexture.
/// Growth: a texture starts at <see cref="InitialSize"/> and doubles (GPU copy of the old contents, tile coordinates stay valid)
/// up to <see cref="MaxSize"/>; after that a new texture is added (AtlasTextureId.Index grows). Nothing is evicted (as in v0.1 of
/// the Metal lane). Observable contract mirrors gpui's PlatformAtlas::get_or_insert_with; implementation is original.
/// </summary>
public sealed unsafe class WgpuAtlas : IPlatformAtlas, IDisposable
{
    /// <summary>Edge of a new atlas texture in pixels; a full texture doubles up to the device limit, then a new texture is added.</summary>
    public const int InitialSize = 512;
    const int Gap = 1;

    readonly WgpuRenderer _owner;
    readonly WgpuContext _ctx;
    readonly CreateTexture? _createTexture;
    readonly Dictionary<AtlasKey, AtlasTile?> _tiles = new();
    readonly List<Page>[] _pages = [new(), new()];
    readonly object _lock = new();
    uint _nextTileId;
    bool _disposed;

    /// <summary>Largest texture edge (min of 4096 and the device limit).</summary>
    public int MaxSize { get; }
    /// <summary>Number of GPU texture growths performed (for tests/diagnostics).</summary>
    public int GrowCount { get; private set; }

    sealed class Page
    {
        public nint Texture, View, BindGroup;
        public int Size;
        public Skyline Packer = null!;
    }

    internal delegate nint CreateTexture(nint device, WGPUTextureDescriptor* descriptor);

    internal WgpuAtlas(WgpuRenderer owner, WgpuContext ctx, CreateTexture? createTexture = null)
    {
        _owner = owner;
        _ctx = ctx;
        _createTexture = createTexture;
        MaxSize = (int)Math.Min(4096u, Math.Max(1024u, ctx.Limits.MaxTextureDimension2D));
    }

    /// <summary>Cached keys (including empty glyphs that produced no tile).</summary>
    public int Count { get { lock (_lock) return _tiles.Count; } }
    /// <summary>Number of GPU textures of a kind (monochrome R8 or polychrome BGRA8) currently allocated.</summary>
    public int TextureCount(AtlasTextureKind kind) { lock (_lock) return _pages[(int)kind].Count; }
    /// <summary>Current size in pixels of one atlas texture.</summary>
    public IntSize TextureSize(AtlasTextureId id) { lock (_lock) { var p = _pages[(int)id.Kind][(int)id.Index]; return new IntSize(p.Size, p.Size); } }

    /// <summary>Returns the cached tile for the key, or calls <paramref name="build"/> once, packs its pixels (R8 coverage or premultiplied
    /// BGRA8, rows tightly packed) and uploads them. Null when build returns null or an empty size (cached too). Thread-safe.</summary>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build)
    {
        using var operation = EnterMutation();
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_tiles.TryGetValue(key, out var cached)) return cached;
            var built = build();
            ObjectDisposedException.ThrowIf(_disposed, this);
            AtlasTile? tile = built is { } b && b.Size.Width > 0 && b.Size.Height > 0 ? InsertLocked(key.Kind, b.Size, b.Pixels) : null;
            _tiles[key] = tile;
            return tile;
        }
    }

    /// <summary>Uploads pixels as a new, uncached tile (images, tests). Monochrome: A8; Polychrome: premultiplied BGRA8.</summary>
    public AtlasTile Insert(AtlasTextureKind kind, IntSize size, byte[] pixels)
    {
        using var operation = EnterMutation();
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return InsertLocked(kind, size, pixels);
        }
    }

    WgpuRenderer.OperationLease EnterMutation()
    {
        var operation = _owner.TryEnterAtlasMutation();
        ObjectDisposedException.ThrowIf(!operation.Acquired, this);
        return operation;
    }

    AtlasTile InsertLocked(AtlasTextureKind kind, IntSize size, byte[] pixels)
    {
        int bpp = kind == AtlasTextureKind.Monochrome ? 1 : 4;
        if (pixels.Length < size.Width * size.Height * bpp)
            throw new ArgumentException($"atlas tile {size.Width}x{size.Height} needs {size.Width * size.Height * bpp} bytes, got {pixels.Length}");
        int w = size.Width + Gap, h = size.Height + Gap;
        if (w > MaxSize || h > MaxSize) throw new ArgumentException($"atlas tile too large: {size.Width}x{size.Height} (max {MaxSize - Gap})");
        var pages = _pages[(int)kind];
        int index = -1, x = 0, y = 0;
        for (int i = 0; i < pages.Count; i++)
            if (pages[i].Packer.TryAllocate(w, h, out x, out y)) { index = i; break; }
        // Grow the newest texture (doubling) until the tile fits or the maximum is reached.
        while (index < 0 && pages.Count > 0 && pages[^1].Size < MaxSize)
        {
            Grow(kind, pages[^1]);
            if (pages[^1].Packer.TryAllocate(w, h, out x, out y)) index = pages.Count - 1;
        }
        if (index < 0)
        {
            int side = InitialSize;
            while (side < w || side < h) side *= 2;
            pages.Add(CreatePage(kind, side, new Skyline(side, side)));
            index = pages.Count - 1;
            if (!pages[index].Packer.TryAllocate(w, h, out x, out y)) throw new InvalidOperationException("atlas packing failed");
        }
        Upload(pages[index].Texture, kind, x, y, size, pixels);
        return new AtlasTile(new AtlasTextureId((uint)index, kind), _nextTileId++, 0, new IntBounds(x, y, size.Width, size.Height));
    }

    static WGPUTextureFormat FormatOf(AtlasTextureKind kind) => kind == AtlasTextureKind.Monochrome ? WGPUTextureFormat.R8Unorm : WGPUTextureFormat.BGRA8Unorm;

    Page CreatePage(AtlasTextureKind kind, int side, Skyline packer)
    {
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null,
            Usage = Usage.TextureBinding | Usage.TextureCopyDst | Usage.TextureCopySrc,
            Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = (uint)side, Height = (uint)side, DepthOrArrayLayers = 1 },
            Format = FormatOf(kind),
            MipLevelCount = 1,
            SampleCount = 1,
        };
        var tex = _createTexture is { } create ? create(_ctx.Device, &d) : wgpuDeviceCreateTexture(_ctx.Device, &d);
        if (tex == 0) throw new InvalidOperationException($"atlas texture {side}x{side} allocation failed");
        var view = wgpuTextureCreateView(tex, null);
        return new Page { Texture = tex, View = view, Size = side, Packer = packer };
    }

    void Grow(AtlasTextureKind kind, Page page)
    {
        int newSide = Math.Min(page.Size * 2, MaxSize);
        var next = CreatePage(kind, newSide, page.Packer);
        var enc = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
        var src = new WGPUTexelCopyTextureInfo { Texture = page.Texture, Aspect = WGPUTextureAspect.All };
        var dst = new WGPUTexelCopyTextureInfo { Texture = next.Texture, Aspect = WGPUTextureAspect.All };
        var extent = new WGPUExtent3D { Width = (uint)page.Size, Height = (uint)page.Size, DepthOrArrayLayers = 1 };
        wgpuCommandEncoderCopyTextureToTexture(enc, &src, &dst, &extent);
        var cmd = wgpuCommandEncoderFinish(enc, null);
        wgpuQueueSubmit(_ctx.Queue, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(enc);
        // wgpu keeps the old texture alive until the copy has executed; our references can go now.
        ReleasePage(page);
        page.Texture = next.Texture; page.View = next.View; page.BindGroup = 0;
        page.Size = newSide;
        page.Packer.Extend(newSide, newSide);
        GrowCount++;
    }

    void Upload(nint texture, AtlasTextureKind kind, int x, int y, IntSize size, byte[] pixels)
    {
        int bpp = kind == AtlasTextureKind.Monochrome ? 1 : 4;
        var dst = new WGPUTexelCopyTextureInfo { Texture = texture, Origin = new WGPUOrigin3D { X = (uint)x, Y = (uint)y }, Aspect = WGPUTextureAspect.All };
        var layout = new WGPUTexelCopyBufferLayout { BytesPerRow = (uint)(size.Width * bpp), RowsPerImage = (uint)size.Height };
        var extent = new WGPUExtent3D { Width = (uint)size.Width, Height = (uint)size.Height, DepthOrArrayLayers = 1 };
        fixed (byte* p = pixels)
            wgpuQueueWriteTexture(_ctx.Queue, &dst, p, (nuint)(size.Width * size.Height * bpp), &layout, &extent);
    }

    /// <summary>Bind group for a tile's texture, created lazily while the renderer holds its frame-operation lease.</summary>
    internal nint BindGroup(AtlasTextureId id)
    {
        lock (_lock)
        {
            var pages = _pages[(int)id.Kind];
            if (id.Index >= pages.Count) return 0;
            var page = pages[(int)id.Index];
            if (page.BindGroup != 0) return page.BindGroup;
            var entries = stackalloc WGPUBindGroupEntry[2];
            entries[0] = new WGPUBindGroupEntry { Binding = 0, TextureView = page.View };
            entries[1] = new WGPUBindGroupEntry { Binding = 1, Sampler = _ctx.Sampler };
            var d = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.AtlasLayout, EntryCount = 2, Entries = entries };
            page.BindGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &d);
            return page.BindGroup;
        }
    }

    static void ReleasePage(Page p)
    {
        if (p.BindGroup != 0) { wgpuBindGroupRelease(p.BindGroup); p.BindGroup = 0; }
        if (p.View != 0) { wgpuTextureViewRelease(p.View); p.View = 0; }
        if (p.Texture != 0) { wgpuTextureRelease(p.Texture); p.Texture = 0; }
    }

    /// <summary>Releases all atlas textures and bind groups, or leaves them to renderer cleanup if it has already started.</summary>
    public void Dispose()
    {
        using var operation = _owner.TryEnterAtlasMutation();
        if (operation.Acquired) ReleaseResources();
    }

    internal void ReleaseResources()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var list in _pages) { foreach (var p in list) { if (p.Texture != 0) wgpuTextureDestroy(p.Texture); ReleasePage(p); } list.Clear(); }
            _tiles.Clear();
        }
    }

    /// <summary>Skyline bottom-left packer (own implementation). Extend() enlarges the area after a texture growth.</summary>
    internal sealed class Skyline
    {
        readonly List<(int X, int Y, int W)> _nodes;
        int _width, _height;

        public Skyline(int width, int height) { _width = width; _height = height; _nodes = [(0, 0, width)]; }

        public void Extend(int width, int height)
        {
            if (width > _width)
            {
                var last = _nodes[^1];
                if (last.Y == 0) _nodes[^1] = (last.X, 0, last.W + width - _width);
                else _nodes.Add((_width, 0, width - _width));
                _width = width;
            }
            _height = Math.Max(_height, height);
        }

        public bool TryAllocate(int w, int h, out int x, out int y)
        {
            x = y = 0;
            int best = -1, bestY = int.MaxValue, bestWidth = int.MaxValue;
            for (int i = 0; i < _nodes.Count; i++)
            {
                int top = FitAt(i, w, h);
                if (top < 0) continue;
                if (top < bestY || (top == bestY && _nodes[i].W < bestWidth)) { best = i; bestY = top; bestWidth = _nodes[i].W; x = _nodes[i].X; }
            }
            if (best < 0) return false;
            y = bestY;
            _nodes.Insert(best, (x, y + h, w));
            // Trim the nodes now covered by the new segment.
            for (int i = best + 1; i < _nodes.Count;)
            {
                var prev = _nodes[i - 1]; var n = _nodes[i];
                int prevEnd = prev.X + prev.W;
                if (n.X >= prevEnd) break;
                int overlap = prevEnd - n.X;
                if (n.W <= overlap) { _nodes.RemoveAt(i); continue; }
                _nodes[i] = (n.X + overlap, n.Y, n.W - overlap);
                break;
            }
            // Merge neighbours at equal height.
            for (int i = 0; i + 1 < _nodes.Count;)
            {
                if (_nodes[i].Y == _nodes[i + 1].Y) { _nodes[i] = (_nodes[i].X, _nodes[i].Y, _nodes[i].W + _nodes[i + 1].W); _nodes.RemoveAt(i + 1); }
                else i++;
            }
            return true;
        }

        int FitAt(int index, int w, int h)
        {
            int x = _nodes[index].X;
            if (x + w > _width) return -1;
            int remaining = w, top = 0;
            for (int i = index; remaining > 0; i++)
            {
                if (i >= _nodes.Count) return -1;
                top = Math.Max(top, _nodes[i].Y);
                if (top + h > _height) return -1;
                remaining -= _nodes[i].W;
            }
            return top;
        }
    }
}
