using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>
/// DX13 surfaces on wgpu (agent W): one host-owned RGBA8Unorm texture per <see cref="SurfaceId"/>, created on the renderer's device,
/// with a bind group (texture + the shared linear sampler) that the surface pipeline samples. Two ways to fill it:
/// CPU uploads through <see cref="ISurfaceHost.UploadSurface"/> (wgpuQueueWriteTexture; the texture is reused while the size is
/// unchanged and recreated when it changes), or GPU producers through <see cref="WgpuRenderer.CreateSurfaceTarget"/>, which hands
/// the app a scoped <see cref="WgpuSurfaceTarget"/> to render into on the same device and queue. All members take one lock, so
/// GPU producers may present from a background thread while the main thread uploads, destroys and draws.
/// Textures are only released (never destroyed) while frames may still sample them; wgpu frees them when the GPU is done.
/// </summary>
internal sealed unsafe class WgpuSurfaceStore : IDisposable
{
    internal sealed class Entry
    {
        public nint Texture, View, BindGroup;
        public IntSize Size;
        public ulong Generation;
        public bool HasContent;
        public bool Premultiplied;
        public WgpuSurfaceTarget? Target;
        // Target entries only: a CPU upload newer than the last Present (core's SurfaceSource uploads a CPU frame when its
        // generation is newer than the newest GPU present). Kept in its own texture so the producer's texture is never touched.
        public nint CpuTexture, CpuView, CpuBindGroup;
        public IntSize CpuSize;
        public bool CpuActive;
    }

    readonly WgpuContext _ctx;
    readonly Dictionary<ulong, Entry> _entries = [];
    readonly object _gate = new();
    bool _disposed;

    public WgpuSurfaceStore(WgpuContext ctx) => _ctx = ctx;

    public int Count { get { lock (_gate) return _entries.Count; } }
    public long Uploads { get; private set; }
    public long SpritesDrawn { get; set; }
    public long SpritesSkipped { get; set; }

    /// <summary>Bind group to sample for id, or 0 when nothing was uploaded/presented yet (the sprite is skipped).</summary>
    public nint BindGroupFor(ulong id, out bool premultiplied)
    {
        lock (_gate) return BindGroupForLocked(id, out premultiplied);
    }

    nint BindGroupForLocked(ulong id, out bool premultiplied)
    {
        premultiplied = false;
        if (!_entries.TryGetValue(id, out var e) || !e.HasContent) return 0;
        if (e.CpuActive) return e.CpuBindGroup;
        premultiplied = e.Premultiplied;
        return e.BindGroup;
    }

    public bool Premultiplied(ulong id) { lock (_gate) return _entries.TryGetValue(id, out var e) && e.Premultiplied && !e.CpuActive; }

    public void Upload(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        lock (_gate) UploadLocked(id, generation, size, rgba);
    }

    void UploadLocked(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (size.Width <= 0 || size.Height <= 0) return;
        long need = (long)size.Width * size.Height * 4;
        if (rgba.Length < need) throw new ArgumentException($"surface {id.Value}: {rgba.Length} bytes for {size.Width}x{size.Height} (need {need})", nameof(rgba));
        if (_ctx.DeviceLost) return;   // nothing can be drawn any more; keep the API safe to call
        if (_entries.TryGetValue(id.Value, out var e))
        {
            if (e.HasContent && generation <= e.Generation) return;   // generations increase strictly per id (uploads and presents): ignore stale uploads
        }
        else _entries[id.Value] = e = new Entry();
        nint texture; IntSize texSize;
        if (e.Target is not null)
        {
            // Native target entry: the newest generation wins, so this CPU frame is drawn until the producer presents a newer one.
            if (e.CpuTexture == 0 || e.CpuSize != size)
            {
                ReleaseCpu(e);
                if (!CreateTex(size, Usage.TextureBinding | Usage.TextureCopyDst, out e.CpuTexture, out e.CpuView, out e.CpuBindGroup, out e.CpuSize)) return;
            }
            texture = e.CpuTexture; texSize = e.CpuSize;
        }
        else
        {
            if (e.Texture == 0 || e.Size != size)
            {
                ReleaseGpu(e);
                if (!CreateTexture(e, size, Usage.TextureBinding | Usage.TextureCopyDst)) return;
            }
            texture = e.Texture; texSize = e.Size;
        }
        var dst = new WGPUTexelCopyTextureInfo { Texture = texture, Aspect = WGPUTextureAspect.All };
        var layout = new WGPUTexelCopyBufferLayout { BytesPerRow = (uint)(texSize.Width * 4), RowsPerImage = (uint)texSize.Height };
        var extent = new WGPUExtent3D { Width = (uint)texSize.Width, Height = (uint)texSize.Height, DepthOrArrayLayers = 1 };
        if (texSize == size)
        {
            fixed (byte* p = rgba) wgpuQueueWriteTexture(_ctx.Queue, &dst, p, (nuint)need, &layout, &extent);
        }
        else
        {
            // Larger than the device allows: keep the top-left part that fits (the sprite still stretches it to its bounds).
            var rowsLayout = new WGPUTexelCopyBufferLayout { BytesPerRow = (uint)(size.Width * 4), RowsPerImage = (uint)size.Height };
            fixed (byte* p = rgba) wgpuQueueWriteTexture(_ctx.Queue, &dst, p, (nuint)need, &rowsLayout, &extent);
        }
        e.Generation = generation;
        e.HasContent = true;
        if (e.Target is not null) e.CpuActive = true;
        else e.Premultiplied = false;
        Uploads++;
    }

    /// <summary>replace = false: an id that already has a live target throws (CreateSurfaceTarget). replace = true: the earlier
    /// target is invalidated and its texture released (INativeSurfaceHost.CreateNativeTarget semantics).</summary>
    public WgpuSurfaceTarget CreateTarget(WgpuRenderer owner, SurfaceId id, IntSize size, bool replace)
    {
        lock (_gate) return CreateTargetLocked(owner, id, size, replace);
    }

    WgpuSurfaceTarget CreateTargetLocked(WgpuRenderer owner, SurfaceId id, IntSize size, bool replace)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (size.Width <= 0 || size.Height <= 0) throw new ArgumentOutOfRangeException(nameof(size), "surface size must be positive");
        if (_ctx.DeviceLost) throw new InvalidOperationException("the wgpu device was lost");
        if (_entries.TryGetValue(id.Value, out var old))
        {
            if (old.Target is not null && !replace) throw new InvalidOperationException($"surface {id.Value} already has a WgpuSurfaceTarget");
            DestroyLocked(id);
        }
        var e = new Entry();
        if (!CreateTexture(e, size, Usage.TextureBinding | Usage.TextureCopyDst | Usage.TextureCopySrc | Usage.TextureRenderAttachment))
            throw new InvalidOperationException($"surface texture {size.Width}x{size.Height} allocation failed");
        e.Premultiplied = true;
        try { e.Target = new WgpuSurfaceTarget(owner, this, id, e); }
        catch { ReleaseGpu(e); throw; }
        _entries[id.Value] = e;
        return e.Target;
    }

    internal void Present(Entry e, ulong generation)
    {
        lock (_gate)
        {
            if (!OwnsLocked(e)) throw new ObjectDisposedException(nameof(WgpuSurfaceTarget), "surface target is no longer valid");
            if (e.HasContent && generation <= e.Generation) throw new ArgumentOutOfRangeException(nameof(generation), $"generation {generation} is not newer than {e.Generation}");
            PresentLocked(e, generation);
        }
    }

    /// <summary>INativeSurfaceTarget.Present: false instead of throwing (invalid target, stale generation, device lost).</summary>
    internal bool TryPresent(Entry e, ulong generation)
    {
        lock (_gate)
        {
            if (_ctx.DeviceLost || !OwnsLocked(e) || (e.HasContent && generation <= e.Generation)) return false;
            PresentLocked(e, generation);
            return true;
        }
    }

    void PresentLocked(Entry e, ulong generation)
    {
        e.Generation = generation;
        e.HasContent = true;
        e.CpuActive = false;
    }

    internal bool Owns(Entry e) { lock (_gate) return OwnsLocked(e); }

    bool OwnsLocked(Entry e) => !_disposed && e.Target is { OwnerDisposed: false } target &&
        _entries.TryGetValue(target.Id.Value, out var cur) && ReferenceEquals(cur, e);

    public void Destroy(SurfaceId id)
    {
        lock (_gate) DestroyLocked(id);
    }

    internal void DestroyIfOwned(Entry e)
    {
        lock (_gate) if (OwnsLocked(e)) DestroyLocked(e.Target!.Id);
    }

    void DestroyLocked(SurfaceId id)
    {
        if (_disposed || !_entries.Remove(id.Value, out var e)) return;
        ReleaseGpu(e);
        e.Target?.Invalidate();
    }

    bool CreateTexture(Entry e, IntSize size, ulong usage)
    {
        if (!CreateTex(size, usage, out e.Texture, out e.View, out e.BindGroup, out e.Size)) return false;
        e.HasContent = false;
        return true;
    }

    bool CreateTex(IntSize size, ulong usage, out nint texture, out nint view, out nint bindGroup, out IntSize actual)
    {
        int max = (int)_ctx.Limits.MaxTextureDimension2D;
        if (max > 0) size = new IntSize(Math.Min(size.Width, max), Math.Min(size.Height, max));
        actual = size; view = 0; bindGroup = 0;
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null, Usage = usage, Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = (uint)size.Width, Height = (uint)size.Height, DepthOrArrayLayers = 1 },
            Format = WGPUTextureFormat.RGBA8Unorm, MipLevelCount = 1, SampleCount = 1,
        };
        texture = wgpuDeviceCreateTexture(_ctx.Device, &d);
        if (texture == 0) return false;
        view = wgpuTextureCreateView(texture, null);
        var entries = stackalloc WGPUBindGroupEntry[2];
        entries[0] = new WGPUBindGroupEntry { Binding = 0, TextureView = view };
        entries[1] = new WGPUBindGroupEntry { Binding = 1, Sampler = _ctx.Sampler };
        var gd = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.AtlasLayout, EntryCount = 2, Entries = entries };
        bindGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &gd);
        return true;
    }

    static void ReleaseGpu(Entry e)
    {
        if (e.BindGroup != 0) { wgpuBindGroupRelease(e.BindGroup); e.BindGroup = 0; }
        if (e.View != 0) { wgpuTextureViewRelease(e.View); e.View = 0; }
        if (e.Texture != 0) { wgpuTextureRelease(e.Texture); e.Texture = 0; }
        ReleaseCpu(e);
        e.HasContent = false;
    }

    static void ReleaseCpu(Entry e)
    {
        if (e.CpuBindGroup != 0) { wgpuBindGroupRelease(e.CpuBindGroup); e.CpuBindGroup = 0; }
        if (e.CpuView != 0) { wgpuTextureViewRelease(e.CpuView); e.CpuView = 0; }
        if (e.CpuTexture != 0) { wgpuTextureRelease(e.CpuTexture); e.CpuTexture = 0; }
        e.CpuActive = false;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var e in _entries.Values) { ReleaseGpu(e); e.Target?.Invalidate(); }
            _entries.Clear();
            _disposed = true;
        }
    }
}

/// <summary>
/// A host-owned wgpu texture that an app renders into on the renderer's own device and queue (DX13, GPU producers).
/// Scoped handle: <see cref="Device"/>, <see cref="Queue"/>, <see cref="Texture"/> and <see cref="TextureView"/> are borrowed from
/// the renderer (do not release them). The accessors work until this target is disposed, the surface id is destroyed (core does that
/// when the window closes) or the renderer is disposed; after that they throw <see cref="ObjectDisposedException"/> and
/// <see cref="IsValid"/> is false. The target holds its own reference on the shared wgpu context, so a device handle a producer thread
/// is still using never dangles: the device lives until the renderer and every target are disposed — always dispose the target.
/// Usage per frame (any thread): encode a render pass (or copies) into <see cref="TextureView"/>, submit it on <see cref="Queue"/>,
/// call <see cref="Present"/> with a newer generation, then ask the window to repaint (core's SurfaceSource does not drive native
/// targets yet). Submission order on the single wgpu queue puts the producer's work before the frame that samples it, so no fence is
/// needed. Content is premultiplied-alpha RGBA8Unorm (non-sRGB,
/// like every other texture of this renderer). Size is fixed: to resize, dispose and create a new target.
/// This is not a zero-copy path for external decoders (video, other APIs): their frames still have to be uploaded or rendered
/// into this texture.
/// </summary>
public sealed class WgpuSurfaceTarget : INativeSurfaceTarget
{
    readonly WgpuRenderer _owner;
    readonly WgpuSurfaceStore _store;
    readonly WgpuSurfaceStore.Entry _entry;
    WgpuContext? _ctxRef;
    volatile bool _valid = true;

    internal WgpuSurfaceTarget(WgpuRenderer owner, WgpuSurfaceStore store, SurfaceId id, WgpuSurfaceStore.Entry entry)
        : this(owner, store, id, entry, AcquireContext(owner)) { }

    internal WgpuSurfaceTarget(WgpuRenderer owner, WgpuSurfaceStore store, SurfaceId id, WgpuSurfaceStore.Entry entry, WgpuContext? contextReference)
    {
        _owner = owner; _store = store; Id = id; _entry = entry; Size = entry.Size;
        _ctxRef = contextReference;
    }

    static WgpuContext AcquireContext(WgpuRenderer owner)
    {
        var ctx = WgpuContext.Acquire();
        if (!ReferenceEquals(ctx, owner.Context)) { ctx.Release(); throw new InvalidOperationException("renderer context is not the shared wgpu context"); }
        return ctx;
    }

    /// <summary>The surface id this target renders for (the id SurfaceSprite primitives reference).</summary>
    public SurfaceId Id { get; }
    /// <summary>Texture size in pixels (clamped to the device's maximum texture dimension).</summary>
    public IntSize Size { get; }
    /// <summary>"wgpu" (INativeSurfaceTarget.Backend).</summary>
    public string Backend => "wgpu";
    /// <summary>Always RGBA8Unorm.</summary>
    internal WGPUTextureFormat Format => WGPUTextureFormat.RGBA8Unorm;
    /// <summary>The texture format as its webgpu.h value (<c>WGPUTextureFormat_RGBA8Unorm</c> = 0x16), for producers that create
    /// views or pipelines with their own wgpu binding.</summary>
    public uint WgpuTextureFormat => (uint)WGPUTextureFormat.RGBA8Unorm;
    /// <summary>The texture format name ("RGBA8Unorm"); content is premultiplied alpha.</summary>
    public string FormatName => "RGBA8Unorm";
    /// <summary>False once disposed, destroyed through ISurfaceHost.DestroySurface, the renderer was disposed or the device was lost.</summary>
    public bool IsValid => _valid && !OwnerDisposed && !_owner.Context.DeviceLost;
    internal bool OwnerDisposed => _owner.IsDisposed;
    /// <summary>The last generation passed to <see cref="Present"/> (0 = none yet).</summary>
    public ulong PresentedGeneration { get { lock (_entry) return _entry.HasContent ? _entry.Generation : 0; } }
    /// <summary>WGPUDevice to render with (the renderer's; do not release). Throws once the target is invalid.</summary>
    public nint Device => Checked(_owner.Context.Device);
    /// <summary>WGPUQueue to submit on before <see cref="Present"/> (do not release). Throws once the target is invalid.</summary>
    public nint Queue => Checked(_owner.Context.Queue);
    /// <summary>WGPUTexture to render into (RGBA8Unorm, premultiplied alpha, <see cref="Size"/>; usage RenderAttachment | TextureBinding
    /// | CopyDst | CopySrc). Owned by the renderer. Throws once the target is invalid.</summary>
    public nint Texture => Checked(_entry.Texture);
    /// <summary>A WGPUTextureView of <see cref="Texture"/> usable as a color attachment. Owned by the renderer.</summary>
    public nint TextureView => Checked(_entry.View);

    /// <summary>Marks the texture content submitted so far as frame <paramref name="generation"/> (strictly increasing). Sprites
    /// with this surface id draw it from the next frame on.</summary>
    public void Present(ulong generation)
    {
        Checked(0);
        lock (_entry) _store.Present(_entry, generation);
    }

    /// <summary>B's INativeSurfaceTarget.Present (core's SurfaceSource.PresentNative): like <see cref="Present"/>, but returns
    /// false instead of throwing when the target is invalid, the device was lost or the generation is not newer than the last
    /// upload/present for <see cref="Id"/>.</summary>
    bool INativeSurfaceTarget.Present(ulong generation) => _valid && _store.TryPresent(_entry, generation);

    nint Checked(nint value)
    {
        if (!_valid || !_store.Owns(_entry)) throw new ObjectDisposedException(nameof(WgpuSurfaceTarget), $"surface {Id.Value} target is no longer valid");
        if (_owner.Context.DeviceLost) throw new InvalidOperationException("the wgpu device was lost");
        return value;
    }

    internal void Invalidate() => _valid = false;

    /// <summary>Destroys the surface if it is still live (same as ISurfaceHost.DestroySurface(Id)) and releases this target's
    /// context reference. Idempotent; safe from any thread and after the renderer was disposed.</summary>
    public void Dispose()
    {
        if (_valid) { _valid = false; _store.DestroyIfOwned(_entry); }
        Interlocked.Exchange(ref _ctxRef, null)?.Release();
    }
}
