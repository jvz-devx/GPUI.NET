using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>Renders a <see cref="Scene"/> into a native surface or an offscreen texture. Per frame the primitive lists are uploaded
/// verbatim into per-kind storage buffers, then one render pass replays the batches in paint order with one instanced
/// triangle-strip draw per batch (first_instance addresses the batch). Clipping is a fragment discard in every shader;
/// blending is premultiplied over a non-sRGB (unorm) target, like the Metal lane.</summary>
internal sealed unsafe partial class WgpuRenderer : IRenderer, ISurfaceHost, INativeSurfaceHost, IPresentGatedRenderer, IPresentationResult, ISurfaceTransparency, ISurfaceCrop
{
    readonly WgpuContext _ctx;
    readonly WgpuAtlas _atlas;
    readonly bool _offscreen;
    readonly bool _composition;
    readonly PlatformSurface _platformSurface;
    readonly Thread? _windowThread;
    ISurfaceBackend? _backend;                // native surface (or a test fake); null offscreen
    WGPUTextureFormat _surfaceFormat, _viewFormat;
    WGPUCompositeAlphaMode _alphaMode;
    WGPUPresentMode _presentMode;
    bool _surfaceCopySrc, _configured;
    nint _target, _targetView;               // offscreen target
    IntSize _size;
    float _scale;
    nint _uniform;
    IntSize _uploadedSize;
    long _glyphVersion;
    readonly KindBuffer[] _kinds = new KindBuffer[WgpuContext.KindCount];
    readonly WgpuSurfaceStore _surfaces;
    SurfaceSprite[] _surfaceScratch = new SurfaceSprite[8];
    ulong[] _surfaceIds = new ulong[8];
    PrimitiveBatch[] _batches = new PrimitiveBatch[64];
    int _batchCount;
    Rgba _clear = Rgba.White;
    bool _hasFrame, _capturing;
    long _frames;
    static int s_firstPresentLogged;
    static long s_frameCounter;

    struct KindBuffer { public nint Buffer; public nint BindGroup; public ulong Capacity; }

    /// <summary>Format the render pipelines target (offscreen: RGBA8Unorm; surface: the non-sRGB view of the surface format).</summary>
    internal string TargetFormat => (_offscreen ? WGPUTextureFormat.RGBA8Unorm : _viewFormat).ToString();
    public RendererInfo Info => _ctx.Info;
    public IPlatformAtlas Atlas => _atlas;
    internal WgpuAtlas WgpuAtlas => _atlas;
    internal WgpuContext Context => _ctx;
    /// <summary>Test hook: every pipeline of this renderer's target format exists once this returns.</summary>
    internal void CreateAllPipelines() => _ctx.CreateAllPipelines(_offscreen ? WGPUTextureFormat.RGBA8Unorm : _viewFormat, PartialRedraw);
    // Size is in device pixels; ScaleFactor is device pixels per logical pixel.
    internal IntSize Size => _size;
    internal float ScaleFactor => _scale;
    internal bool IsOffscreen => _offscreen;
    internal int LastBatchCount => _batchCount;
    /// <summary>CPU time to encode + submit the last frame (ms).</summary>
    internal double LastCpuMs { get; private set; }
    /// <summary>True when Capture() copies the presented swapchain texture itself (surface supports COPY_SRC).</summary>
    internal bool CapturesSwapchainTexture => !_offscreen && _surfaceCopySrc;
    internal long PresentedFrames { get; private set; }
    /// <summary>Frames not presented because wgpu gave no surface texture (e.g. Occluded); a deferred present may show them later.</summary>
    internal long SkippedFrames { get; private set; }
    internal string? LastSkipReason { get; private set; }
    /// <summary>"swapchain", "offscreen" or "rerender" (no surface texture, e.g. occluded: the last frame re-rendered into a
    /// temporary texture of the surface format). Null before the first capture.</summary>
    internal string? LastCaptureSource { get; private set; }
    internal int SurfaceCount => _surfaces?.Count ?? 0;
    internal (long Uploads, long Drawn, long Skipped) SurfaceStats => (_surfaces.Uploads, _surfaces.SpritesDrawn, _surfaces.SpritesSkipped);

    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        using var operation = EnterOperation();
        _surfaces.Upload(id, generation, size, rgba);
    }

    public void DestroySurface(SurfaceId id)
    {
        using var operation = TryEnterOperation();
        if (operation.Acquired) _surfaces.Destroy(id);
    }

    /// <summary>SurfaceSprites with this id sample the target's texture after its first Present.</summary>
    internal WgpuSurfaceTarget CreateSurfaceTarget(SurfaceId id, IntSize devicePixels)
    {
        using var operation = EnterOperation();
        return _surfaces.CreateTarget(this, id, devicePixels, replace: false);
    }

    /// <summary>Creates a <see cref="WgpuSurfaceTarget"/> for id, replacing (invalidating) an earlier
    /// target for the same id. Null when the renderer is disposed, the device was lost or the size is empty.</summary>
    INativeSurfaceTarget? INativeSurfaceHost.CreateNativeTarget(SurfaceId id, IntSize size)
    {
        using var operation = TryEnterOperation();
        if (!operation.Acquired || _ctx.DeviceLost || size.Width <= 0 || size.Height <= 0) return null;
        try { return _surfaces.CreateTarget(this, id, size, replace: true); }
        catch (InvalidOperationException) { return null; }
    }

    WgpuRenderer(PlatformSurface surface, IntSize size, float scale, bool offscreen, Func<ISurfaceBackend>? backend = null,
        Func<WgpuContext>? acquire = null, bool fakeComposition = false)
    {
        _offscreen = offscreen;
        _platformSurface = surface;
        _windowThread = surface.Kind == SurfaceKind.None ? null : Thread.CurrentThread;
        _scale = scale <= 0 ? 1 : scale;
        _ctx = acquire?.Invoke() ?? WgpuContext.Acquire();
        _composition = fakeComposition || (surface.Kind == SurfaceKind.Win32Hwnd && _ctx.UsesComposition);
        try
        {
            _atlas = new WgpuAtlas(this, _ctx);
            _surfaces = new WgpuSurfaceStore(_ctx);
            var ud = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferUniform | Usage.BufferCopyDst, Size = 16 };
            _uniform = wgpuDeviceCreateBuffer(_ctx.Device, &ud);
            if (offscreen) Resize(size, _scale);
            else
            {
                try
                {
                    _backend = backend?.Invoke() ?? new NativeSurfaceBackend(CreateSurface(surface));
                    var caps = ChooseSurfaceConfig();
                    // Under the render-only rule the first configure is validated now, while D3D12 can still take the window
                    // (CreateWithVulkanRetry); on any other backend it stays lazy, as before, and a problem blocks presenting.
                    if (_ctx.RenderOnlyVulkan && ConfigProblem(caps) is { } problem)
                        throw new InvalidOperationException("surface cannot be configured: " + problem);
                }
                catch (Exception e) when (_ctx.RenderOnlyVulkan)
                {
                    WgpuContext.DemoteVulkan(_ctx, e.Message);
                    throw new VulkanSurfaceException(e);
                }
                Resize(size, _scale);
                // Pipelines compile while the window's first layout runs; the first frame waits only for the kinds it draws.
                if (s_prewarm) _ctx.StartPrewarm(_viewFormat, SurfaceRetainable);
            }
            InitTiming();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Read back with <see cref="Render"/> or <see cref="Capture"/>. Throws when no adapter or device is available.</summary>
    public static WgpuRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => new(PlatformSurface.None, devicePixels, scaleFactor, true);
    /// <summary>Call from the thread that owns the window (main thread on macOS).</summary>
    internal static WgpuRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
    {
        if (surface.Kind == SurfaceKind.None || surface.Handle0 == 0) throw new ArgumentException("no native surface handle", nameof(surface));
        return CreateWithVulkanRetry(() => new(surface, devicePixels, scaleFactor, false));
    }

    /// <summary>Tests: a surface renderer over a fake backend, so configure never reaches wgpu-native's aborting configure.</summary>
    internal static WgpuRenderer CreateWithBackend(ISurfaceBackend backend, IntSize devicePixels, float scaleFactor, bool composition = false)
        => new(PlatformSurface.None, devicePixels, scaleFactor, false, () => backend, fakeComposition: composition);

    /// <summary>Tests: <see cref="CreateForSurface"/>'s path with fake surfaces (one per attempt) and an injected context source.</summary>
    internal static WgpuRenderer CreateWithBackends(Func<ISurfaceBackend> backend, Func<WgpuContext> acquire, IntSize devicePixels, float scaleFactor)
        => CreateWithVulkanRetry(() => new(PlatformSurface.None, devicePixels, scaleFactor, false, backend, acquire));

    /// <summary>The surface of a window failed on the render-only rule's Vulkan context (creation, capabilities or the first
    /// configure's validation). The rule is off for the process by the time this is thrown.</summary>
    internal sealed class VulkanSurfaceException(Exception inner)
        : InvalidOperationException("Vulkan on the render-only GPU failed at the surface: " + inner.Message, inner);

    /// <summary>The rule may only put a Vulkan attempt in front of the default chain: when its surface fails, the window is created
    /// once more on a fresh context, which runs the default chain (D3D12), so it lands there and not on the software renderer.
    /// Any other failure propagates as before (the platform's software fallback).</summary>
    static WgpuRenderer CreateWithVulkanRetry(Func<WgpuRenderer> create)
    {
        try { return create(); }
        catch (VulkanSurfaceException e)
        {
            Console.Error.WriteLine($"[gpx] wgpu: {e.Message}; creating the window's renderer again on D3D12");
            return create();
        }
    }

    internal WgpuRenderer(WgpuContext context, ISurfaceBackend? backend, WgpuAtlas.CreateTexture? createAtlasTexture = null,
        WgpuAtlas.TextureOperations? atlasTextureOperations = null)
    {
        _ctx = context;
        _backend = backend;
        _offscreen = backend is null;
        _atlas = new WgpuAtlas(this, context, createAtlasTexture, atlasTextureOperations);
        _surfaces = new WgpuSurfaceStore(context);
    }

    nint CreateSurface(PlatformSurface s)
    {
        var d = new WGPUSurfaceDescriptor { Label = WGPUStringView.Null };
        nint result;
        switch (s.Kind)
        {
            case SurfaceKind.MetalLayer:
            {
                var src = new WGPUSurfaceSourceMetalLayer { Chain = new WGPUChainedStruct { SType = SType.SurfaceSourceMetalLayer }, Layer = s.Handle0 };
                d.NextInChain = &src.Chain;
                result = wgpuInstanceCreateSurface(_ctx.Instance, &d);
                break;
            }
            case SurfaceKind.Win32Hwnd:
            {
                var src = new WGPUSurfaceSourceWindowsHWND { Chain = new WGPUChainedStruct { SType = SType.SurfaceSourceWindowsHWND }, Hwnd = s.Handle0, Hinstance = s.Handle1 };
                d.NextInChain = &src.Chain;
                result = wgpuInstanceCreateSurface(_ctx.Instance, &d);
                break;
            }
            case SurfaceKind.WaylandSurface:
            {
                var src = new WGPUSurfaceSourceWaylandSurface { Chain = new WGPUChainedStruct { SType = SType.SurfaceSourceWaylandSurface }, Display = s.Handle0, Surface = s.Handle1 };
                d.NextInChain = &src.Chain;
                result = wgpuInstanceCreateSurface(_ctx.Instance, &d);
                break;
            }
            case SurfaceKind.XlibWindow:
            {
                var src = new WGPUSurfaceSourceXlibWindow { Chain = new WGPUChainedStruct { SType = SType.SurfaceSourceXlibWindow }, Display = s.Handle0, Window = (ulong)s.Handle1 };
                d.NextInChain = &src.Chain;
                result = wgpuInstanceCreateSurface(_ctx.Instance, &d);
                break;
            }
            default: throw new ArgumentException($"unsupported surface kind {s.Kind}");
        }
        if (result == 0) throw new InvalidOperationException($"wgpuInstanceCreateSurface({s.Kind}) failed");
        return result;
    }

    static WGPUTextureFormat Unorm(WGPUTextureFormat f) => f switch
    {
        WGPUTextureFormat.BGRA8UnormSrgb => WGPUTextureFormat.BGRA8Unorm,
        WGPUTextureFormat.RGBA8UnormSrgb => WGPUTextureFormat.RGBA8Unorm,
        _ => f,
    };

    bool _waylandAlpha, _alphaSelectionDirty;
    // Wayland with wp_viewport: the swapchain may be larger than the window (rounded up like a DirectComposition buffer) and the
    // compositor shows its top-left _size part. GPX_WGPU_OVERSIZE=0 turns it off.
    Action<IntSize, IntSize>? _crop;
    IntSize _cropClient, _cropBuffer;
    static readonly bool s_oversize = Environment.GetEnvironmentVariable("GPX_WGPU_OVERSIZE") != "0";
    /// <summary>The swapchain may be larger than the client area: DirectComposition, or a cropping platform surface.</summary>
    bool Oversized => _composition || _crop is not null;

    void ISurfaceCrop.EnableCrop(Action<IntSize, IntSize> crop)
    {
        using var operation = TryEnterOperation(windowOperation: true);
        if (!operation.Acquired || _offscreen || !s_oversize) return;
        _crop = crop;
    }

    void ApplyCrop()
    {
        if (_crop is null || (_cropClient == _size && _cropBuffer == _bufferSize)) return;
        _cropClient = _size; _cropBuffer = _bufferSize;
        _crop(_size, _bufferSize);
    }
    internal bool LastDrawPresented { get; private set; }
    bool IPresentationResult.LastDrawPresented => LastDrawPresented;
    void ISurfaceTransparency.RequestTransparency(bool transparent) => RequestTransparency(transparent);

    /// <summary>Selects a premultiplied-alpha surface on Wayland when the window is transparent (ISurfaceTransparency).</summary>
    internal void RequestTransparency(bool transparent)
    {
        using var operation = TryEnterOperation(windowOperation: true);
        if (!operation.Acquired) return;
        if (_platformSurface.Kind != SurfaceKind.WaylandSurface || _waylandAlpha == transparent) return;
        _waylandAlpha = transparent;
        _alphaSelectionDirty = true;
        _needsConfigure = true;
    }

    internal static WGPUCompositeAlphaMode SelectAlpha(ReadOnlySpan<WGPUCompositeAlphaMode> modes, bool transparentWayland)
    {
        if (transparentWayland)
        {
            if (modes.Contains(WGPUCompositeAlphaMode.Premultiplied)) return WGPUCompositeAlphaMode.Premultiplied;
            if (modes.Contains(WGPUCompositeAlphaMode.Unpremultiplied)) return WGPUCompositeAlphaMode.Unpremultiplied;
        }
        if (modes.Contains(WGPUCompositeAlphaMode.Opaque)) return WGPUCompositeAlphaMode.Opaque;
        return modes.IsEmpty ? WGPUCompositeAlphaMode.Auto : modes[0];
    }

    SurfaceCaps ChooseSurfaceConfig()
    {
        var caps = _backend!.GetCapabilities(_ctx.Adapter);
        if (caps is null || caps.Formats.Length == 0)
            throw new InvalidOperationException("surface is not compatible with the wgpu adapter");
        ChooseFrom(caps);
        return caps;
    }

    void ChooseFrom(SurfaceCaps caps)
    {
        // Gpx colors are sRGB-encoded and blended as such, so render into a unorm view: prefer a unorm 8-bit format, else
        // configure an *Srgb format with the matching unorm view format so the stored values stay sRGB-encoded.
        var formats = caps.Formats;
        WGPUTextureFormat chosen = WGPUTextureFormat.Undefined;
        foreach (var f in formats) if (f is WGPUTextureFormat.BGRA8Unorm or WGPUTextureFormat.RGBA8Unorm) { chosen = f; break; }
        if (chosen == WGPUTextureFormat.Undefined)
            foreach (var f in formats) if (f is WGPUTextureFormat.BGRA8UnormSrgb or WGPUTextureFormat.RGBA8UnormSrgb) { chosen = f; break; }
        if (chosen == WGPUTextureFormat.Undefined && formats.Length > 0) chosen = formats[0];
        _surfaceFormat = chosen;
        _viewFormat = Unorm(chosen);
        var alphas = caps.AlphaModes;
        _alphaMode = SelectAlpha(alphas, _waylandAlpha);
        var modes = caps.PresentModes;
        _presentMode = modes.Contains(WGPUPresentMode.Fifo) || modes.Length == 0 ? WGPUPresentMode.Fifo : modes[0];
        if (s_diag) Console.Error.WriteLine($"GPX_WGPU_SURFACE {{\"present_mode\":\"{_presentMode}\",\"offered\":\"{string.Join(",", modes)}\"}}");
        _surfaceCopySrc = (caps.Usages & Usage.TextureCopySrc) != 0;
    }

    /// <summary>Changes the target size (device pixels) and scale; reconfigures the surface or recreates the offscreen texture.
    /// Composition surfaces can keep a larger backing texture without stretching the image (docs/WGPU.md section 5).</summary>
    public void Resize(IntSize devicePixels, float scaleFactor)
    {
        using var operation = EnterOperation(windowOperation: true);
        if (scaleFactor > 0) _scale = scaleFactor;
        var size = new IntSize(Math.Max(1, devicePixels.Width), Math.Max(1, devicePixels.Height));
        int max = (int)_ctx.Limits.MaxTextureDimension2D;
        if (max > 0) size = new IntSize(Math.Min(size.Width, max), Math.Min(size.Height, max));
        if (size == _size && (_offscreen ? _target != 0 : _configured && !_needsConfigure)) return;
        _size = size;
        if (_offscreen)
        {
            ReleaseTarget();
            var d = new WGPUTextureDescriptor
            {
                Label = WGPUStringView.Null,
                Usage = Usage.TextureRenderAttachment | Usage.TextureCopySrc,
                Dimension = WGPUTextureDimension.D2,
                Size = new WGPUExtent3D { Width = (uint)size.Width, Height = (uint)size.Height, DepthOrArrayLayers = 1 },
                Format = WGPUTextureFormat.RGBA8Unorm,
                MipLevelCount = 1,
                SampleCount = 1,
            };
            _target = wgpuDeviceCreateTexture(_ctx.Device, &d);
            if (_target == 0) throw new InvalidOperationException($"offscreen target {size.Width}x{size.Height} allocation failed");
            _targetView = wgpuTextureCreateView(_target, null);
            _hasFrame = false;
            _retainedCurrent = false;
        }
        else
        {
            // The surface is (re)configured lazily, right before the next acquire, after the platform precondition and the
            // current surface capabilities were checked (TryConfigure); a failing wgpuSurfaceConfigure would abort the process.
            // Never undo a forced reconfigure after a blocked or lost surface.
            if (!Oversized || !FitsCompositionBuffer(size)) _needsConfigure = true;
            _intervalNs = DisplayInterval.ForMetalLayer(_platformSurface);   // the window may have moved to another screen
        }
    }

    /// <summary>Uploads the scene, encodes one frame and submits it; on a surface it presents (or defers the present when the window
    /// is occluded). Not thread-safe: call from one thread per renderer (the window's main thread).</summary>
    public void Draw(Scene scene)
    {
        using var operation = EnterOperation(windowOperation: true);
        LastDrawPresented = false;
        if (_ctx.DeviceLost)
        {
            // A lost device never presents again in this renderer (docs/WGPU.md section 10): ask the window to fall back now.
            if (!_offscreen) { Block(DeviceLostReason); RequestFallbackIfBlocked(immediately: true); }
            return;
        }
        long t0 = Stopwatch.GetTimestamp();
        Upload(scene);
        CollectBatches(scene);
        _clear = scene.ClearColor;
        _hasFrame = true;
        _canPartial = _retainedCurrent;
        _retainedCurrent = false;
        if (_offscreen)
        {
            int slot = BeginTiming();
            var enc = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
            var scissor = PartialRedraw && _canPartial ? DamageScissor() : null;
            Encode(enc, _targetView, WGPUTextureFormat.RGBA8Unorm, slot, scissor);
            NoteRedraw(scissor, retained: true);
            EncodeTimingResolve(enc, slot);
            Submit(enc);
            long submitted = Stopwatch.GetTimestamp();
            LastCpuMs = Stopwatch.GetElapsedTime(t0, submitted).TotalMilliseconds;
            _frames++;
            EndTiming(slot, LastCpuMs, submitted, 0, presented: false);
            return;
        }
        long acquireStart = Stopwatch.GetTimestamp();
        bool acquired = AcquireSurfaceTexture(out var tex);
        long acquireEnd = Stopwatch.GetTimestamp();
        _lastAcquireMs = Stopwatch.GetElapsedTime(acquireStart, acquireEnd).TotalMilliseconds;
        FrameProfiler.Add(FrameProfilePhase.Acquire, acquireEnd - acquireStart);
        if (!acquired)
        {
            // Queue writes hold staging memory until the next submit. Flush this frame's buffers and any
            // pre-draw atlas/surface uploads even if no drawable arrives. Capture and retry reuse the buffers.
            SubmitSkippedUploads();
            if (IsDisposed) return;
            RequestFallbackIfBlocked(immediately: _vulkanSurfaceFailed);
            if (IsDisposed) return;
            // No surface texture (wgpu reports Occluded until the window server says the window is visible, ~100 ms after it
            // opens, or while it is covered). Keep the frame and present it later from a main-run-loop timer, so a window whose app
            // requests no further frames does not stay blank.
            _pendingPresent = true;
            ArmRetry();
            return;
        }
        _pendingPresent = false;
        PresentEncoded(tex, t0);
    }

    void SubmitSkippedUploads()
    {
        // No swap-chain pacing while occluded. On a CPU adapter a burst of writes can starve
        // the software queue and leave even a tiny capture behind seconds of pending copies.
        // Give the previous submission a bounded chance to retire. Never block in a native
        // wait or delay a visible frame, the first skip, or a hardware adapter.
        if (_pendingPresent && _ctx.Info.IsSoftware)
        {
            long start = Stopwatch.GetTimestamp();
            while (!_ctx.DeviceLost && wgpuDevicePoll(_ctx.Device, 0, null) == 0
                && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 8)
                Thread.Sleep(1);
        }
        if (!_ctx.DeviceLost) wgpuQueueSubmit(_ctx.Queue, 0, null);
    }

    IntSize _lastPresentedSize;
    double _lastAcquireMs = -1;
    /// <summary>DirectComposition clips the visual to the client and orders presentations. X11 has no
    /// resize handshake. Neither benefits from blocking the UI thread after presenting.</summary>
    internal bool SyncResizePresent => !Oversized && _platformSurface.Kind != SurfaceKind.XlibWindow;
    /// <summary>Frames presented synchronously because the surface size changed since the previous present (live resize):
    /// Draw waits until the GPU finished the frame before it returns to AppKit's resize handler. Stays 0 when
    /// <see cref="SyncResizePresent"/> is off.</summary>
    internal long SyncResizePresents { get; private set; }
    internal double LastSyncPresentWaitMs { get; private set; }
    /// <summary>Test hook: read back every presented frame into <see cref="LastPresentedImage"/> (synchronous map, slow).</summary>
    internal bool ReadBackPresentedFrames { get; set; }
    /// <summary>The last presented frame when <see cref="ReadBackPresentedFrames"/> is on (straight-alpha RGBA8, device px).</summary>
    internal RgbaImage? LastPresentedImage { get; private set; }

    /// <summary>A frame whose size differs from the previous present (live resize) waits for the GPU when
    /// <see cref="SyncResizePresent"/> is on, so the new-size drawable reaches the compositor before AppKit commits the window's new
    /// frame; wgpu-native has no presentsWithTransaction.</summary>
    void PresentEncoded(nint tex, long t0)
    {
        bool resized = _lastPresentedSize != default && _lastPresentedSize != _size;
        int slot = BeginTiming();
        nint view = 0;
        long submitted, presentTs;
        double presentMs;
        try
        {
            view = CreateSurfaceView(tex);
            // Partial when the retained frame is the previous one and the damage is small; a full frame after a full frame
            // (scrolling) skips the retained texture and its blit; otherwise full into the retained texture, so the next frame
            // can be partial.
            IntBounds? scissor = null;
            bool retained = false;
            if (SurfaceRetainable)
            {
                var damage = DamageScissor();
                if (damage is not null && _canPartial) { scissor = damage; retained = true; }
                else retained = !(damage is null && _previousFull);
            }
            if (retained)
            {
                var encoder = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
                Encode(encoder, RetainedView(), _viewFormat, slot, scissor, blitFollows: true);
                BlitRetained(encoder, view, slot);
                EncodeTimingResolve(encoder, slot);
                Submit(encoder);
                if (ReadBackPresentedFrames) LastPresentedImage = ReadBack(tex, _viewFormat, null);
            }
            else if (ReadBackPresentedFrames) LastPresentedImage = ReadBack(tex, _viewFormat, view, slot);
            else
            {
                var encoder = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
                Encode(encoder, view, _viewFormat, slot);
                EncodeTimingResolve(encoder, slot);
                Submit(encoder);
            }
            NoteRedraw(scissor, retained);
            submitted = Stopwatch.GetTimestamp();
            LastCpuMs = Stopwatch.GetElapsedTime(t0, submitted).TotalMilliseconds;
            ApplyCrop();
            LastDrawPresented = _backend!.Present() == WGPUStatus.Success;
            if (!LastDrawPresented) PresentErrors++;
            presentTs = Stopwatch.GetTimestamp();
            presentMs = Stopwatch.GetElapsedTime(submitted, presentTs).TotalMilliseconds;
            FrameProfiler.Add(FrameProfilePhase.Present, presentTs - submitted);
            if (resized && SyncResizePresent)
            {
                _ctx.PollWait();
                long waited = Stopwatch.GetTimestamp();
                LastSyncPresentWaitMs = Stopwatch.GetElapsedTime(presentTs, waited).TotalMilliseconds;
                FrameProfiler.Add(FrameProfilePhase.Present, waited - presentTs);
                SyncResizePresents++;
            }
            _lastPresentedSize = _size;
        }
        finally
        {
            if (view != 0) wgpuTextureViewRelease(view);
            wgpuTextureRelease(tex);
        }
        _frames++;
        PresentedFrames++;
        EndTiming(slot, LastCpuMs, submitted, presentTs, presented: true, _lastAcquireMs, presentMs);
        _lastAcquireMs = -1;
        TraceStartup(submitted);
    }

    readonly AtlasFrame _atlasFrame = new();
    bool _pendingPresent, _retrying;
    nint _retryTimer;
    GCHandle _retryHandle;
    int _retryTicks;
    /// <summary>Frames that were skipped at Draw time and presented later by the retry timer.</summary>
    internal long DeferredPresents { get; private set; }
    internal bool HasPendingPresent => _pendingPresent;

    void ArmRetry()
    {
        if (_offscreen || _retryTimer != 0 || !OperatingSystem.IsMacOS()) return;
        _retryHandle = GCHandle.Alloc(this, GCHandleType.Weak);
        var ctx = new CF.CFRunLoopTimerContext { Info = GCHandle.ToIntPtr(_retryHandle) };
        _retryTicks = 0;
        _retryTimer = CF.CFRunLoopTimerCreate(0, CF.CFAbsoluteTimeGetCurrent() + RetryFastInterval, RetryFastInterval, 0, 0, &OnRetryTimer, &ctx);
        if (_retryTimer == 0) { _retryHandle.Free(); return; }
        CF.CFRunLoopAddTimer(CF.CFRunLoopGetMain(), _retryTimer, CF.CommonModes);
        if (s_diag || s_traceStartup) Console.Error.WriteLine("[gpx] wgpu: frame skipped, deferred present armed");
    }

    const double RetryFastInterval = 1.0 / 60, RetrySlowInterval = 0.25;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnRetryTimer(nint timer, nint info)
    {
        try { (GCHandle.FromIntPtr(info).Target as WgpuRenderer)?.RetryPresent(); }
        catch (Exception e) { Console.Error.WriteLine("[gpx] wgpu deferred present failed: " + e.Message); }
    }

    void RetryPresent()
    {
        using var operation = TryEnterOperation(windowOperation: true);
        if (!operation.Acquired) return;
        if (!_pendingPresent || _ctx.DeviceLost || _backend is null) { StopRetry(); return; }
        _retryTicks++;
        bool ok;
        nint tex;
        _retrying = true;
        try { ok = AcquireSurfaceTexture(out tex); }
        finally { _retrying = false; }
        if (!ok)
        {
            if (IsDisposed) return;
            // Still occluded: after ~1 s of 60 Hz attempts, poll every 250 ms (each attempt returns immediately).
            if (_retryTicks >= 60) CF.CFRunLoopTimerSetNextFireDate(_retryTimer, CF.CFAbsoluteTimeGetCurrent() + RetrySlowInterval);
            if ((s_diag || s_traceStartup) && (_retryTicks == 1 || _retryTicks == 60 || _retryTicks % 240 == 0))
                Console.Error.WriteLine($"[gpx] wgpu: deferred present retry {_retryTicks}: still {LastSkipReason}");
            return;
        }
        _pendingPresent = false;
        _lastAcquireMs = -1;
        PresentEncoded(tex, Stopwatch.GetTimestamp());
        DeferredPresents++;
        if (s_diag || s_traceStartup) Console.Error.WriteLine($"[gpx] wgpu: deferred present succeeded after {_retryTicks} retries");
        StopRetry();
    }

    void StopRetry()
    {
        if (_retryTimer != 0)
        {
            CF.CFRunLoopTimerInvalidate(_retryTimer);
            CF.CFRelease(_retryTimer);
            _retryTimer = 0;
        }
        if (_retryHandle.IsAllocated) _retryHandle.Free();
    }

    /// <summary>Straight-alpha RGBA8 copy of the last drawn frame: on a surface from the swapchain texture when available
    /// (<see cref="CapturesSwapchainTexture"/>), otherwise re-rendered offscreen. Null before the first Draw. Blocks on the GPU.</summary>
    public RgbaImage? Capture()
    {
        using var operation = EnterOperation(windowOperation: true);
        if (!_hasFrame) return null;
        _capturing = true;
        try
        {
            var img = CaptureCore();
            if (s_diag)
                Console.Error.WriteLine($"[gpx] wgpu capture: source={LastCaptureSource}, presented={PresentedFrames}, skipped={SkippedFrames}{(LastSkipReason is null ? "" : " (" + LastSkipReason + ")")}");
            return img;
        }
        finally { _capturing = false; }
    }

    RgbaImage? CaptureCore()
    {
        if (_offscreen) { LastCaptureSource = "offscreen"; return ReadBack(_target, WGPUTextureFormat.RGBA8Unorm, null); }
        // Surface: re-encode the last frame (its instance data is still in the GPU buffers) into a fresh swapchain texture,
        // copy that texture back before presenting it (same content as the frame on screen). If the surface does not allow
        // COPY_SRC, render the same frame into a temporary texture of the same format instead.
        if (_surfaceCopySrc && AcquireSurfaceTexture(out var tex))
        {
            nint view = 0;
            try
            {
                view = CreateSurfaceView(tex);
                var img = ReadBack(tex, _viewFormat, view);
                LastCaptureSource = "swapchain";
                _pendingPresent = false;   // the re-encoded frame is presented below
                if (_backend!.Present() != WGPUStatus.Success) PresentErrors++;
                return img;
            }
            finally
            {
                if (view != 0) wgpuTextureViewRelease(view);
                wgpuTextureRelease(tex);
            }
        }
        if (IsDisposed) return null;
        var d = new WGPUTextureDescriptor
        {
            Label = WGPUStringView.Null, Usage = Usage.TextureRenderAttachment | Usage.TextureCopySrc, Dimension = WGPUTextureDimension.D2,
            Size = new WGPUExtent3D { Width = (uint)_size.Width, Height = (uint)_size.Height, DepthOrArrayLayers = 1 },
            Format = _viewFormat, MipLevelCount = 1, SampleCount = 1,
        };
        var tmp = wgpuDeviceCreateTexture(_ctx.Device, &d);
        var tmpView = wgpuTextureCreateView(tmp, null);
        LastCaptureSource = "rerender";
        try { return ReadBack(tmp, _viewFormat, tmpView); }
        finally { wgpuTextureViewRelease(tmpView); wgpuTextureDestroy(tmp); wgpuTextureRelease(tmp); }
    }

    /// <summary>Convenience for tests and tools: Resize to the scene's viewport (if set), Draw, Capture.</summary>
    public RgbaImage Render(Scene scene)
    {
        if (scene.ViewportSize is { Width: > 0, Height: > 0 } v && v != _size) Resize(v, scene.ScaleFactor);
        Draw(scene);
        return Capture() ?? throw new InvalidOperationException("wgpu capture failed");
    }

    /// <summary>Checks device and platform first (a "no" skips the frame without touching the surface), then a lazy validated
    /// configure (TryConfigure); Outdated/Lost reconfigure the same way. Returns false (frame skipped) whenever any step says no.</summary>
    bool AcquireSurfaceTexture(out nint texture)
    {
        texture = 0;
        if (_backend is null) return false;
        if (!CheckPresentAllowed()) return false;
        if ((!_configured || _needsConfigure) && !TryConfigure()) return false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var status = _backend.GetCurrentTexture(out var st);
            switch (status)
            {
                case WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal:
                case WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal:
                    texture = st;
                    if (texture != 0) Unblock();
                    return texture != 0;
                case WGPUSurfaceGetCurrentTextureStatus.Outdated:
                case WGPUSurfaceGetCurrentTextureStatus.Lost:
                    if (st != 0) wgpuTextureRelease(st);
                    if (status == WGPUSurfaceGetCurrentTextureStatus.Lost) SurfaceLostRecoveries++; else SurfaceOutdatedRecoveries++;
                    _needsConfigure = true;
                    if (!CheckPresentAllowed() || !TryConfigure()) return false;
                    continue;
                default:   // Timeout / Occluded / Error: skip this frame
                    if (st != 0) wgpuTextureRelease(st);
                    NoteSkip(status.ToString());
                    return false;
            }
        }
        NoteSkip("surface lost/outdated after reconfigure");
        return false;
    }

    void NoteSkip(string reason)
    {
        if (_capturing) return;
        LastSkipReason = reason;
        if (_retrying) return;
        SkippedFrames++;
        if (SkippedFrames == 1 && (s_traceStartup || s_traceFrames || s_diag))
            Console.Error.WriteLine($"[gpx] wgpu: no surface texture ({reason}); frame skipped");
    }

    nint CreateSurfaceView(nint texture)
    {
        var vd = new WGPUTextureViewDescriptor
        {
            Label = WGPUStringView.Null, Format = _viewFormat, Dimension = WGPUTextureViewDimension.D2,
            BaseMipLevel = 0, MipLevelCount = 1, BaseArrayLayer = 0, ArrayLayerCount = 1, Aspect = WGPUTextureAspect.All,
            Usage = Usage.TextureRenderAttachment,
        };
        return wgpuTextureCreateView(texture, &vd);
    }

    void Upload(Scene scene)
    {
        scene.Finish();   // settle the draw order before any kind list is uploaded (batch coalescing reorders the lists)
        BeginDamage(scene);
        if (_size != _uploadedSize)
        {
            float* globals = stackalloc float[4] { _size.Width, _size.Height, 0, 0 };
            wgpuQueueWriteBuffer(_ctx.Queue, _uniform, 0, globals, 16);
            _uploadedSize = _size;
        }
        UploadKind(PrimitiveKind.Shadow, scene.Shadows.AsWritableSpan());
        UploadKind(PrimitiveKind.Quad, CullOccluded(scene.Quads.AsWritableSpan()));
        UploadKind(PrimitiveKind.Underline, scene.Underlines.AsWritableSpan());
        if (_glyphVersion != 0 && _glyphVersion == scene.GlyphVersion)
        {
            if (!_atlasFrame.Monos.IsEmpty) NoteKept(_atlasFrame.Monos[^1].Order);
        }
        else
        {
            _glyphVersion = 0;
            _atlasFrame.Update(scene, _atlas.FrameImages);
            UploadKind(PrimitiveKind.MonochromeSprite, _atlasFrame.Monos);
            UploadKind(PrimitiveKind.PolychromeSprite, _atlasFrame.Polys);
            _glyphVersion = scene.GlyphVersion;
        }
        UploadKind(PrimitiveKind.InsetShadow, scene.InsetShadows.AsWritableSpan());
        PreparePaths(scene);
        CheckBackgroundKinds(scene);
        var sf = scene.Surfaces.AsSpan();
        if (sf.Length > 0)
        {
            if (_surfaceScratch.Length < sf.Length)
            {
                int n = Math.Max(sf.Length, _surfaceScratch.Length * 2);
                _surfaceScratch = new SurfaceSprite[n]; _surfaceIds = new ulong[n];
            }
            for (int i = 0; i < sf.Length; i++)
            {
                var s = sf[i];
                s.Padding0 = _surfaces.Premultiplied(s.SurfaceId.Value) ? 1u : 0u;   // shader flag, see GSurface in gpx.wgsl
                _surfaceScratch[i] = s;
                _surfaceIds[i] = s.SurfaceId.Value;
            }
            UploadKind(PrimitiveKind.Surface, _surfaceScratch.AsSpan(0, sf.Length));
        }
        FinishDamage();
    }

    void UploadKind<T>(PrimitiveKind kind, Span<T> items) where T : unmanaged
    {
        ref var kb = ref _kinds[(int)kind];
        ulong bytes = (ulong)(items.Length * sizeof(T));
        bool rewrite = false;
        if (bytes > kb.Capacity)
        {
            rewrite = true;
            ulong cap = Math.Max(4096, kb.Capacity);
            while (cap < bytes) cap *= 2;
            if (kb.BindGroup != 0) { wgpuBindGroupRelease(kb.BindGroup); kb.BindGroup = 0; }
            if (kb.Buffer != 0) { wgpuBufferDestroy(kb.Buffer); wgpuBufferRelease(kb.Buffer); }
            var bd = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferStorage | Usage.BufferCopyDst, Size = cap };
            kb.Buffer = wgpuDeviceCreateBuffer(_ctx.Device, &bd);
            if (kb.Buffer == 0) throw new InvalidOperationException($"instance buffer ({cap} bytes) allocation failed");
            kb.Capacity = cap;
            var entries = stackalloc WGPUBindGroupEntry[2];
            entries[0] = new WGPUBindGroupEntry { Binding = 0, Buffer = _uniform, Offset = 0, Size = 16 };
            entries[1] = new WGPUBindGroupEntry { Binding = (uint)kind + 1, Buffer = kb.Buffer, Offset = 0, Size = cap };
            var gd = new WGPUBindGroupDescriptor { Label = WGPUStringView.Null, Layout = _ctx.KindLayout(kind), EntryCount = 2, Entries = entries };
            kb.BindGroup = wgpuDeviceCreateBindGroup(_ctx.Device, &gd);
            if (kind == PrimitiveKind.Path) InvalidateCoveragePassGroup();   // it binds this buffer too
        }
        UploadKindDiff(kind, items, rewrite);
    }

    // Frame profile hook (FrameProfile.cs): a pipeline the frame had to create, or wait for while prewarm creates it, counts as
    // Pipeline time. Checked at the call site, so WgpuContext.Pipeline stays as it is.
    nint ProfiledPipeline(WgpuContext.PipelineSet set, int kind)
    {
        if (!FrameProfiler.On || Volatile.Read(ref set.Handles[kind]) != 0) return _ctx.Pipeline(set, kind);
        var profile = FrameProfiler.Begin();
        try { return _ctx.Pipeline(set, kind); }
        finally { FrameProfiler.End(FrameProfilePhase.Pipeline, profile); FrameProfiler.Count(FrameCounter.Pipelines); }
    }

    PrimitiveBatch[] _clipped = [];
    int _clippedCount;
    IntBounds? _clip;
    long _batchGlyphVersion;

    void CollectBatches(Scene scene)
    {
        bool reuseBatches = _glyphVersion != 0 && _glyphVersion == _batchGlyphVersion
            && scene.Patched > 0 && scene.PolychromeSprites.Count == 0;
        if (!reuseBatches)
        {
            _batchCount = _atlasFrame.CollectBatches(scene, ref _batches);
            _batchGlyphVersion = _glyphVersion != 0 && scene.PolychromeSprites.Count == 0 ? _glyphVersion : 0;
        }
        _clip = PartialRedraw && _retainedCurrent && scene.Animation ? DamageScissor() : null;
        _clippedCount = _clip is { } area ? scene.DamageBatches(area, ref _clipped) : -1;
    }

    /// <summary>Encodes the frame into view: in full (cleared), or with a scissor (WgpuRenderer.Damage.cs) over the loaded previous
    /// frame, where the scissor is cleared and every batch drawn again inside it.</summary>
    void Encode(nint encoder, nint view, WGPUTextureFormat format, int timingSlot = -1, IntBounds? scissor = null, bool blitFollows = false)
    {
        // Premultiplied in float, as the quad shader premultiplies the partial redraw's fill (EncodeFill).
        var fillColor = FillColor;
        float a = fillColor.A;
        var color = new WGPURenderPassColorAttachment
        {
            View = view,
            DepthSlice = Sentinel.DepthSliceUndefined,
            LoadOp = scissor is null ? WGPULoadOp.Clear : WGPULoadOp.Load,
            StoreOp = WGPUStoreOp.Store,
            ClearValue = new WGPUColor { R = fillColor.R * a, G = fillColor.G * a, B = fillColor.B * a, A = a },   // premultiplied
        };
        var rp = new WGPURenderPassDescriptor { Label = WGPUStringView.Null, ColorAttachmentCount = 1, ColorAttachments = &color };
        // A retry or capture can require the full upload even if Draw expected a partial redraw.
        bool clipped = _clippedCount >= 0 && scissor is not null && scissor == _clip;
        int batchCount = clipped ? _clippedCount : _batchCount;
        var batches = clipped ? _clipped : _batches;
        // Only the kinds this frame draws get a pipeline now, before any pass is open.
        var set = _ctx.PipelinesFor(format);
        var pipelines = stackalloc nint[WgpuContext.KindCount];
        for (int i = 0; i < WgpuContext.KindCount; i++) pipelines[i] = 0;
        for (int i = 0; i < batchCount; i++)
        {
            var b = batches[i];
            int k = (int)b.Kind;
            if (b.Count > 0 && WgpuContext.Draws(k) && pipelines[k] == 0) pipelines[k] = ProfiledPipeline(set, k);
        }
        WGPUPassTimestampWrites tw = default, pathTw;
        if (timingSlot >= 0)
        {
            tw = TimestampWritesFor(timingSlot);
            if (blitFollows) tw.EndOfPassWriteIndex = uint.MaxValue;   // the blit pass writes the end, so gpu_ms covers it
            rp.TimestampWrites = &tw;
        }
        if (_pathsReady)
        {
            // Path coverage pre-pass. When timed, the frame's begin timestamp moves to this pass so gpu_ms covers both passes.
            WGPUPassTimestampWrites* ptw = null;
            if (timingSlot >= 0) { pathTw = tw; pathTw.EndOfPassWriteIndex = uint.MaxValue; tw.BeginningOfPassWriteIndex = uint.MaxValue; ptw = &pathTw; }
            EncodePathPass(encoder, ptw);
        }
        var pass = wgpuCommandEncoderBeginRenderPass(encoder, &rp);
        SetClientViewport(pass);
        int boundKind = -1; nint boundAtlas = 0;
        if (scissor is { } sc)
        {
            if (sc.Width <= 0 || sc.Height <= 0) batchCount = 0;   // nothing changed: the loaded frame is the frame
            else
            {
                wgpuRenderPassEncoderSetScissorRect(pass, (uint)sc.X, (uint)sc.Y, (uint)sc.Width, (uint)sc.Height);
                EncodeFill(pass, format);
            }
        }
        for (int i = 0; i < batchCount; i++)
        {
            var b = batches[i];
            if (b.Count <= 0) continue;
            int k = (int)b.Kind;
            if (!WgpuContext.Draws(k) || pipelines[k] == 0)
            {
                // A kind without a pipeline: skip it and say so once, never draw it as something else and never throw.
                ReportUnsupported(b.Kind.ToString(), $"{b.Kind} primitives are not drawn by the wgpu renderer yet; skipped");
                continue;
            }
            if (k != boundKind)
            {
                wgpuRenderPassEncoderSetPipeline(pass, pipelines[k]);
                wgpuRenderPassEncoderSetBindGroup(pass, 0, _kinds[k].BindGroup, 0, null);
                boundKind = k; boundAtlas = 0;
            }
            if (b.Kind == PrimitiveKind.Surface)
            {
                // One draw per sprite: each samples its own surface texture. No content for the id → skip (never crash).
                for (int j = 0; j < b.Count; j++)
                {
                    var group = _surfaces.BindGroupFor(_surfaceIds[b.Start + j], out _);
                    if (group == 0) { if (!_capturing) _surfaces.SpritesSkipped++; continue; }
                    if (group != boundAtlas) { wgpuRenderPassEncoderSetBindGroup(pass, 1, group, 0, null); boundAtlas = group; }
                    wgpuRenderPassEncoderDraw(pass, 4, 1, 0, (uint)(b.Start + j));
                    if (!_capturing) _surfaces.SpritesDrawn++;
                }
                continue;
            }
            if (b.Kind == PrimitiveKind.Path)
            {
                if (!_pathsReady) continue;   // nothing visible this frame (all regions empty) or no coverage texture
                if (_covGroup != boundAtlas) { wgpuRenderPassEncoderSetBindGroup(pass, 1, _covGroup, 0, null); boundAtlas = _covGroup; }
            }
            if (b.Kind is PrimitiveKind.MonochromeSprite or PrimitiveKind.PolychromeSprite)
            {
                var group = _atlas.BindGroup(b.TextureId);
                if (group == 0) continue;   // tile from another atlas or a texture that no longer exists: skip, never crash
                if (group != boundAtlas) { wgpuRenderPassEncoderSetBindGroup(pass, 1, group, 0, null); boundAtlas = group; }
            }
            // A quad is up to four rectangles in 22 strip vertices (gpx.wgsl quad_piece: clipped to its mask, a hollow quad skips its inside).
            wgpuRenderPassEncoderDraw(pass, b.Kind == PrimitiveKind.Quad ? 22u : 4u, (uint)b.Count, 0, (uint)b.Start);
        }
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
    }

    static readonly HashSet<string> s_reported = new();
    /// <summary>Logs an unsupported feature once per process (stderr, "[gpx] wgpu: ...").</summary>
    static void ReportUnsupported(string key, string message)
    {
        lock (s_reported) { if (!s_reported.Add(key)) return; }
        Console.Error.WriteLine("[gpx] wgpu: " + message);
    }

    // Background kinds the WGSL bg_fill implements: 0 solid, 1 sRGB gradient, 2 slash pattern, 3 checkerboard, 4 Oklab gradient.
    // A newer kind would be drawn as an sRGB gradient by the shader; report it once instead of staying silent.
    static void CheckBackgroundKinds(Scene scene)
    {
        foreach (ref readonly var q in scene.Quads.AsSpan())
            if ((uint)q.Background.Kind > 4) { ReportUnsupported("bg" + (uint)q.Background.Kind, $"background kind {(uint)q.Background.Kind} is not supported; drawn as an sRGB gradient"); break; }
    }

    void Submit(nint encoder)
    {
        var cmd = wgpuCommandEncoderFinish(encoder, null);
        wgpuQueueSubmit(_ctx.Queue, 1, &cmd);
        wgpuCommandBufferRelease(cmd);
        wgpuCommandEncoderRelease(encoder);
    }

    sealed class MapResult { public int Status; }
    static readonly ConcurrentDictionary<nint, MapResult> s_readbackMaps = new();
    static long s_nextReadbackMap;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnMapped(WGPUMapAsyncStatus status, WGPUStringView message, void* ud1, void* ud2)
    {
        if (s_readbackMaps.TryRemove((nint)ud1, out var result))
            Volatile.Write(ref result.Status, (int)status);
    }

    internal void MapReadback(nint buffer, nuint size, int timeoutMilliseconds)
    {
        nint token = checked((nint)Interlocked.Increment(ref s_nextReadbackMap));
        var result = new MapResult();
        var callback = new WGPUCallbackInfo
        {
            Mode = WGPUCallbackMode.AllowProcessEvents,
            Callback = (delegate* unmanaged[Cdecl]<WGPUMapAsyncStatus, WGPUStringView, void*, void*, void>)&OnMapped,
            Userdata1 = (void*)token,
        };
        s_readbackMaps[token] = result;
        try
        {
            _ctx.MapRead(buffer, size, callback);
            var elapsed = Stopwatch.StartNew();
            int status;
            while ((status = Volatile.Read(ref result.Status)) == 0 && elapsed.ElapsedMilliseconds < timeoutMilliseconds)
            {
                _ctx.ProcessPendingEvents();
                if (Volatile.Read(ref result.Status) == 0) Thread.Sleep(1);
            }
            if (status != (int)WGPUMapAsyncStatus.Success)
                throw new InvalidOperationException($"readback map failed ({(status == 0 ? "timeout" : ((WGPUMapAsyncStatus)status).ToString())})");
        }
        finally { s_readbackMaps.TryRemove(token, out _); }
    }

    /// <summary>Optionally renders the last frame into <paramref name="renderView"/> first, then copies <paramref name="texture"/>
    /// to a mappable buffer (rows padded to 256 bytes) and returns straight-alpha RGBA8.</summary>
    RgbaImage ReadBack(nint texture, WGPUTextureFormat format, nint? renderView, int timingSlot = -1)
    {
        int w = _size.Width, h = _size.Height;
        uint bytesPerRow = (uint)((w * 4 + 255) & ~255);
        ulong total = (ulong)bytesPerRow * (ulong)h;
        var bd = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferMapRead | Usage.BufferCopyDst, Size = total };
        var buffer = wgpuDeviceCreateBuffer(_ctx.Device, &bd);
        try
        {
            var enc = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
            if (renderView is { } rv) { Encode(enc, rv, format, timingSlot); EncodeTimingResolve(enc, timingSlot); }
            var src = new WGPUTexelCopyTextureInfo { Texture = texture, Aspect = WGPUTextureAspect.All };
            var dst = new WGPUTexelCopyBufferInfo { Buffer = buffer, Layout = new WGPUTexelCopyBufferLayout { BytesPerRow = bytesPerRow, RowsPerImage = (uint)h } };
            var extent = new WGPUExtent3D { Width = (uint)w, Height = (uint)h, DepthOrArrayLayers = 1 };
            wgpuCommandEncoderCopyTextureToBuffer(enc, &src, &dst, &extent);
            Submit(enc);

            MapReadback(buffer, (nuint)total, 5000);
            var mapped = (byte*)wgpuBufferGetConstMappedRange(buffer, 0, (nuint)total);
            if (mapped == null) throw new InvalidOperationException("readback mapping returned null");
            var pixels = new byte[w * h * 4];
            bool bgra = format is WGPUTextureFormat.BGRA8Unorm or WGPUTextureFormat.BGRA8UnormSrgb;
            fixed (byte* outp = pixels)
            {
                for (int y = 0; y < h; y++)
                {
                    byte* s = mapped + (long)y * bytesPerRow;
                    byte* d = outp + (long)y * w * 4;
                    for (int x = 0; x < w; x++, s += 4, d += 4)
                    {
                        int r0 = bgra ? s[2] : s[0], g0 = s[1], b0 = bgra ? s[0] : s[2], a0 = s[3];
                        if (a0 == 255 || a0 == 0) { d[0] = (byte)r0; d[1] = (byte)g0; d[2] = (byte)b0; d[3] = (byte)a0; continue; }
                        // premultiplied -> straight, rounded (same rounding as the Metal lane's readback)
                        d[0] = (byte)Math.Min(255, (r0 * 255 + a0 / 2) / a0);
                        d[1] = (byte)Math.Min(255, (g0 * 255 + a0 / 2) / a0);
                        d[2] = (byte)Math.Min(255, (b0 * 255 + a0 / 2) / a0);
                        d[3] = (byte)a0;
                    }
                }
            }
            wgpuBufferUnmap(buffer);
            return new RgbaImage(w, h, pixels);
        }
        finally
        {
            wgpuBufferDestroy(buffer);
            wgpuBufferRelease(buffer);
        }
    }

    static readonly bool s_traceStartup = Environment.GetEnvironmentVariable("GPX_TRACE_STARTUP") == "1";
    /// <summary>GPX_WGPU_PREWARM=0 leaves pipelines a frame has not drawn yet to the frame that first needs them.</summary>
    static readonly bool s_prewarm = Environment.GetEnvironmentVariable("GPX_WGPU_PREWARM") != "0";
    static readonly bool s_traceFrames = Environment.GetEnvironmentVariable("GPX_TRACE_FRAMES") == "1";
    static readonly bool s_diag = Environment.GetEnvironmentVariable("GPX_DIAG") == "1";

    // GPX_FRAME lines are printed when a frame's timing completes (WgpuRenderer.Timing.cs), with gpu_ms from pass timestamps.
    void TraceStartup(long submittedTimestamp)
    {
        if (!s_traceStartup) return;
        ulong ns = ToNs(submittedTimestamp);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (Interlocked.Exchange(ref s_firstPresentLogged, 1) == 0)
            Console.Error.WriteLine("GPX_FIRST_PRESENT {\"uptime_ns\":" + ns + ",\"presented_ns\":null,\"renderer\":\"wgpu\",\"width\":" + _size.Width
                + ",\"height\":" + _size.Height + ",\"scale\":" + _scale.ToString("F1", inv) + "}");
    }

    void ReleaseTarget()
    {
        if (_targetView != 0) { wgpuTextureViewRelease(_targetView); _targetView = 0; }
        if (_target != 0) { wgpuTextureDestroy(_target); wgpuTextureRelease(_target); _target = 0; }
    }

    void ReleaseFrameResources()
    {
        DisposePaths();
        for (int k = 0; k < _kinds.Length; k++)
        {
            ref var kb = ref _kinds[k];
            if (kb.BindGroup != 0) { wgpuBindGroupRelease(kb.BindGroup); kb.BindGroup = 0; }
            if (kb.Buffer != 0) { wgpuBufferDestroy(kb.Buffer); wgpuBufferRelease(kb.Buffer); kb.Buffer = 0; }
            kb.Capacity = 0;
        }
        if (_uniform != 0) { wgpuBufferDestroy(_uniform); wgpuBufferRelease(_uniform); _uniform = 0; }
        ReleaseTarget();
        ReleaseDamageResources();
        ResetDamage();
        _atlasFrame.Clear();
        _atlas?.ReleaseResources();
    }
}
