using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>
/// Renders a Gpx <see cref="Scene"/> with wgpu into either a native surface (CAMetalLayer on macOS, HWND on Windows,
/// Wayland/Xlib on Linux) or an offscreen texture. Per frame: the five primitive lists are uploaded verbatim into per-kind
/// read-only storage buffers (wgpuQueueWriteBuffer), then one render pass replays Scene.Batches() in paint order with one
/// instanced triangle-strip draw per batch (first_instance addresses the batch). Clipping (ContentMask) is a fragment discard in
/// every shader. Blending is premultiplied over a non-sRGB (unorm) target, like the Metal lane. Readback copies the target into
/// a 256-byte-row-aligned buffer (wgpuCommandEncoderCopyTextureToBuffer) and converts to straight-alpha RGBA8.
/// Frame structure mirrors gpui's renderers (gpui_macos metal_renderer.rs draw → batches → per-kind draw calls); code is original.
/// </summary>
internal sealed unsafe partial class WgpuRenderer : IRenderer, ISurfaceHost, INativeSurfaceHost, IPresentGatedRenderer, IPresentationResult, ISurfaceTransparency
{
    readonly WgpuContext _ctx;
    readonly WgpuAtlas _atlas;
    readonly bool _offscreen;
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
    /// <summary>Renderer, backend and adapter of the shared context (see <see cref="WgpuContext.Info"/>).</summary>
    public RendererInfo Info => _ctx.Info;
    /// <summary>The glyph/image atlas whose tiles this renderer samples.</summary>
    public IPlatformAtlas Atlas => _atlas;
    /// <summary>The atlas with its wgpu-specific diagnostics.</summary>
    internal WgpuAtlas WgpuAtlas => _atlas;
    /// <summary>The process-wide wgpu context (instance, adapter, device, queue) this renderer uses.</summary>
    internal WgpuContext Context => _ctx;
    /// <summary>Target size in device pixels.</summary>
    internal IntSize Size => _size;
    /// <summary>Device pixels per logical pixel.</summary>
    internal float ScaleFactor => _scale;
    /// <summary>True for an offscreen renderer (no native surface).</summary>
    internal bool IsOffscreen => _offscreen;
    /// <summary>Batches drawn in the last frame.</summary>
    internal int LastBatchCount => _batchCount;
    /// <summary>CPU time to encode + submit the last frame (ms).</summary>
    internal double LastCpuMs { get; private set; }
    /// <summary>True when Capture() copies the presented swapchain texture itself (surface supports COPY_SRC).</summary>
    internal bool CapturesSwapchainTexture => !_offscreen && _surfaceCopySrc;
    /// <summary>Frames presented to the native surface (Draw), and frames skipped because no surface texture was available.</summary>
    internal long PresentedFrames { get; private set; }
    /// <summary>Frames not presented because wgpu gave no surface texture (e.g. Occluded); a deferred present may show them later.</summary>
    internal long SkippedFrames { get; private set; }
    /// <summary>Status of the last skipped frame (e.g. Timeout, Occluded), null if none.</summary>
    internal string? LastSkipReason { get; private set; }
    /// <summary>Where the last Capture() read pixels from: "swapchain" (the presented surface texture), "offscreen" (offscreen
    /// renderer target) or "rerender" (surface texture unavailable, e.g. occluded window: the last frame re-rendered into a temporary
    /// texture of the surface format). Null before the first capture.</summary>
    internal string? LastCaptureSource { get; private set; }
    /// <summary>DX13 surfaces currently held (CPU uploads + native targets).</summary>
    internal int SurfaceCount => _surfaces?.Count ?? 0;
    /// <summary>Cumulative counters: CPU uploads accepted, surface sprites drawn, and sprites skipped (no content for their id).</summary>
    internal (long Uploads, long Drawn, long Skipped) SurfaceStats => (_surfaces.Uploads, _surfaces.SpritesDrawn, _surfaces.SpritesSkipped);

    // --------------------------------------------------------------------------------------------- ISurfaceHost (DX13)
    /// <inheritdoc/>
    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        using var operation = EnterOperation();
        _surfaces.Upload(id, generation, size, rgba);
    }

    /// <inheritdoc/>
    public void DestroySurface(SurfaceId id)
    {
        using var operation = TryEnterOperation();
        if (operation.Acquired) _surfaces.Destroy(id);
    }

    /// <summary>
    /// Creates a host-owned texture for <paramref name="id"/> that the app renders into with wgpu on this renderer's device
    /// (see <see cref="WgpuSurfaceTarget"/>). SurfaceSprites with this id sample it after the first Present. From a window:
    /// <c>if (window.SurfaceHost is WgpuRenderer wgpu) target = wgpu.CreateSurfaceTarget(id, size);</c>
    /// </summary>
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

    WgpuRenderer(PlatformSurface surface, IntSize size, float scale, bool offscreen, ISurfaceBackend? backend = null)
    {
        _offscreen = offscreen;
        _platformSurface = surface;
        _windowThread = surface.Kind == SurfaceKind.None ? null : Thread.CurrentThread;
        _scale = scale <= 0 ? 1 : scale;
        _ctx = WgpuContext.Acquire();
        try
        {
            _atlas = new WgpuAtlas(this, _ctx);
            _surfaces = new WgpuSurfaceStore(_ctx);
            var ud = new WGPUBufferDescriptor { Label = WGPUStringView.Null, Usage = Usage.BufferUniform | Usage.BufferCopyDst, Size = 16 };
            _uniform = wgpuDeviceCreateBuffer(_ctx.Device, &ud);
            if (offscreen) Resize(size, _scale);
            else
            {
                _backend = backend ?? new NativeSurfaceBackend(CreateSurface(surface));
                ChooseSurfaceConfig();
                Resize(size, _scale);
            }
            InitTiming();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Creates a renderer that draws into an RGBA8Unorm texture of the given device-pixel size; read it back with
    /// <see cref="Render"/> or <see cref="Capture"/>. Throws when no adapter or device is available.</summary>
    public static WgpuRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => new(PlatformSurface.None, devicePixels, scaleFactor, true);
    /// <summary>Creates a renderer that presents to a native surface (CAMetalLayer, HWND, Wayland or Xlib) with Fifo present mode.
    /// Call from the thread that owns the window (main thread on macOS). Throws for a missing handle or when wgpu cannot configure it.</summary>
    internal static WgpuRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
    {
        if (surface.Kind == SurfaceKind.None || surface.Handle0 == 0) throw new ArgumentException("no native surface handle", nameof(surface));
        return new(surface, devicePixels, scaleFactor, false);
    }

    /// <summary>Tests: a surface renderer over a fake surface backend, so the configure/acquire state machine runs without a
    /// native window and without ever reaching wgpu-native's aborting configure.</summary>
    internal static WgpuRenderer CreateWithBackend(ISurfaceBackend backend, IntSize devicePixels, float scaleFactor)
        => new(PlatformSurface.None, devicePixels, scaleFactor, false, backend);

    internal WgpuRenderer(WgpuContext context, ISurfaceBackend? backend, WgpuAtlas.CreateTexture? createAtlasTexture = null,
        WgpuAtlas.TextureOperations? atlasTextureOperations = null)
    {
        _ctx = context;
        _backend = backend;
        _offscreen = backend is null;
        _atlas = new WgpuAtlas(this, context, createAtlasTexture, atlasTextureOperations);
        _surfaces = new WgpuSurfaceStore(context);
    }

    // --------------------------------------------------------------------------------------------- surface setup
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
    /// <summary>Whether the last Draw presented a frame (IPresentationResult).</summary>
    internal bool LastDrawPresented { get; private set; }
    /// <inheritdoc/>
    bool IPresentationResult.LastDrawPresented => LastDrawPresented;
    /// <inheritdoc/>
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

    void ChooseSurfaceConfig()
    {
        var caps = _backend!.GetCapabilities(_ctx.Adapter);
        if (caps is null || caps.Formats.Length == 0)
            throw new InvalidOperationException("surface is not compatible with the wgpu adapter");
        ChooseFrom(caps);
    }

    /// <summary>Picks format, view format, alpha mode, present mode and COPY_SRC from the capabilities.</summary>
    void ChooseFrom(SurfaceCaps caps)
    {
        // sRGB handling: Gpx colors are sRGB-encoded and blended as such (like GPUI and the Metal lane), so we render into
        // a unorm (non-sRGB) view. Prefer a unorm 8-bit format; if the surface only offers *Srgb, configure it with the
        // matching unorm view format so the stored values stay the sRGB-encoded ones.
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
        _surfaceCopySrc = (caps.Usages & Usage.TextureCopySrc) != 0;
    }

    // --------------------------------------------------------------------------------------------- IRenderer
    /// <summary>Changes the target size (device pixels) and scale; reconfigures the surface or recreates the offscreen texture.
    /// The next present after a size change waits for the GPU so a live resize shows the new size (docs/WGPU.md section 5).</summary>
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
        }
        else
        {
            // The surface is (re)configured lazily, right before the next acquire, after the platform precondition and the
            // current surface capabilities were checked (TryConfigure); a failing wgpuSurfaceConfigure would abort the process.
            _needsConfigure = true;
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
        if (_offscreen)
        {
            int slot = BeginTiming();
            var enc = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
            Encode(enc, _targetView, WGPUTextureFormat.RGBA8Unorm, slot);
            EncodeTimingResolve(enc, slot);
            Submit(enc);
            long submitted = Stopwatch.GetTimestamp();
            LastCpuMs = Stopwatch.GetElapsedTime(t0, submitted).TotalMilliseconds;
            _frames++;
            EndTiming(slot, LastCpuMs, submitted, 0, presented: false);
            return;
        }
        if (!AcquireSurfaceTexture(out var tex))
        {
            if (IsDisposed) return;
            RequestFallbackIfBlocked(immediately: false);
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

    IntSize _lastPresentedSize;
    /// <summary>Frames presented synchronously because the surface size changed since the previous present (live resize):
    /// Draw waits until the GPU finished the frame before it returns to AppKit's resize handler.</summary>
    internal long SyncResizePresents { get; private set; }
    /// <summary>Wait time of the last synchronous resize present (ms).</summary>
    internal double LastSyncPresentWaitMs { get; private set; }
    /// <summary>Test/diagnostic hook: read back every presented surface texture into <see cref="LastPresentedImage"/>
    /// (copy before present, synchronous map). Slow; off by default.</summary>
    internal bool ReadBackPresentedFrames { get; set; }
    /// <summary>The last presented frame when <see cref="ReadBackPresentedFrames"/> is on (straight-alpha RGBA8, device px).</summary>
    internal RgbaImage? LastPresentedImage { get; private set; }

    /// <summary>Encodes the current frame (instance data already uploaded) into the acquired surface texture and presents it.
    /// A frame whose size differs from the previous present (live resize: MacWindow draws synchronously inside the resize
    /// callback) is presented synchronously: the call waits for the GPU, so the new-size drawable is handed to the compositor
    /// before AppKit commits the window's new frame. wgpu-native has no presentsWithTransaction, so this is the closest it gets.</summary>
    void PresentEncoded(nint tex, long t0)
    {
        bool resized = _lastPresentedSize != default && _lastPresentedSize != _size;
        int slot = BeginTiming();
        nint view = 0;
        long submitted, presentTs;
        try
        {
            view = CreateSurfaceView(tex);
            if (ReadBackPresentedFrames) LastPresentedImage = ReadBack(tex, _viewFormat, view, slot);
            else
            {
                var encoder = wgpuDeviceCreateCommandEncoder(_ctx.Device, null);
                Encode(encoder, view, _viewFormat, slot);
                EncodeTimingResolve(encoder, slot);
                Submit(encoder);
            }
            submitted = Stopwatch.GetTimestamp();
            LastCpuMs = Stopwatch.GetElapsedTime(t0, submitted).TotalMilliseconds;
            LastDrawPresented = _backend!.Present() == WGPUStatus.Success;
            if (!LastDrawPresented) PresentErrors++;
            presentTs = Stopwatch.GetTimestamp();
            if (resized)
            {
                _ctx.PollWait();
                LastSyncPresentWaitMs = Stopwatch.GetElapsedTime(presentTs).TotalMilliseconds;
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
        EndTiming(slot, LastCpuMs, submitted, presentTs, presented: true);
        TraceStartup(submitted);
    }

    // --------------------------------------------------------------------------------------------- deferred present (macOS)
    readonly AtlasFrame _atlasFrame = new();
    bool _pendingPresent, _retrying;
    nint _retryTimer;
    GCHandle _retryHandle;
    int _retryTicks;
    /// <summary>Frames that were skipped at Draw time and presented later by the retry timer.</summary>
    internal long DeferredPresents { get; private set; }
    /// <summary>True while a skipped frame waits to be presented.</summary>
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

    // --------------------------------------------------------------------------------------------- frame encoding
    /// <summary>Acquires the next surface texture. Checks the device and platform first (a "no" skips the frame
    /// without touching the surface), then a lazy, validated configure (TryConfigure), then wgpuSurfaceGetCurrentTexture; Outdated/Lost
    /// reconfigure through the same validated path. Returns false (frame skipped) whenever any step says no.</summary>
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
        float* globals = stackalloc float[4] { _size.Width, _size.Height, 0, 0 };
        wgpuQueueWriteBuffer(_ctx.Queue, _uniform, 0, globals, 16);
        UploadKind(PrimitiveKind.Shadow, scene.Shadows.AsWritableSpan());
        UploadKind(PrimitiveKind.Quad, scene.Quads.AsWritableSpan());
        UploadKind(PrimitiveKind.Underline, scene.Underlines.AsWritableSpan());
        _atlasFrame.Update(scene, _atlas.FrameImages);
        UploadKind(PrimitiveKind.MonochromeSprite, _atlasFrame.Monos);
        UploadKind(PrimitiveKind.PolychromeSprite, _atlasFrame.Polys);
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
    }

    void UploadKind<T>(PrimitiveKind kind, Span<T> items) where T : unmanaged
    {
        if (items.Length == 0) return;
        ref var kb = ref _kinds[(int)kind];
        ulong bytes = (ulong)(items.Length * sizeof(T));
        if (bytes > kb.Capacity)
        {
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
        fixed (T* p = items) wgpuQueueWriteBuffer(_ctx.Queue, kb.Buffer, 0, p, (nuint)bytes);
    }

    void CollectBatches(Scene scene)
    {
        _batchCount = 0;
        var batches = scene.EnumerateBatches();
        while (batches.MoveNext())
        {
            var b = batches.Current;
            if (b.Kind != PrimitiveKind.PolychromeSprite || b.TextureId.Index != FrameAtlasImageLease.TextureIndex)
            {
                Add(b);
                continue;
            }
            var polys = _atlasFrame.Polys;
            int end = b.Start + b.Count;
            for (int start = b.Start; start < end;)
            {
                var textureId = polys[start].Tile.TextureId;
                int next = start + 1;
                while (next < end && polys[next].Tile.TextureId == textureId) next++;
                Add(new(b.Kind, start, next - start, textureId));
                start = next;
            }
        }

        void Add(PrimitiveBatch batch)
        {
            if (_batchCount == _batches.Length) Array.Resize(ref _batches, _batches.Length * 2);
            _batches[_batchCount++] = batch;
        }
    }

    void Encode(nint encoder, nint view, WGPUTextureFormat format, int timingSlot = -1)
    {
        double a = Math.Clamp(_clear.A, 0, 1);
        var color = new WGPURenderPassColorAttachment
        {
            View = view,
            DepthSlice = Sentinel.DepthSliceUndefined,
            LoadOp = WGPULoadOp.Clear,
            StoreOp = WGPUStoreOp.Store,
            ClearValue = new WGPUColor { R = _clear.R * a, G = _clear.G * a, B = _clear.B * a, A = a },   // premultiplied
        };
        var rp = new WGPURenderPassDescriptor { Label = WGPUStringView.Null, ColorAttachmentCount = 1, ColorAttachments = &color };
        WGPUPassTimestampWrites tw = default, pathTw;
        if (timingSlot >= 0) { tw = TimestampWritesFor(timingSlot); rp.TimestampWrites = &tw; }
        if (_pathsReady)
        {
            // Path coverage pre-pass. When timed, the frame's begin timestamp moves to this pass so gpu_ms covers both passes.
            WGPUPassTimestampWrites* ptw = null;
            if (timingSlot >= 0) { pathTw = tw; pathTw.EndOfPassWriteIndex = uint.MaxValue; tw.BeginningOfPassWriteIndex = uint.MaxValue; ptw = &pathTw; }
            EncodePathPass(encoder, ptw);
        }
        var pass = wgpuCommandEncoderBeginRenderPass(encoder, &rp);
        var pipelines = _ctx.Pipelines(format);
        int boundKind = -1; nint boundAtlas = 0;
        for (int i = 0; i < _batchCount; i++)
        {
            var b = _batches[i];
            if (b.Count <= 0) continue;
            int k = (int)b.Kind;
            if (!WgpuContext.Draws(k) || pipelines[k] == 0)
            {
                // A kind this renderer cannot draw (Path today, or one added to PrimitiveKind later): skip it and say so once,
                // never draw it as something else and never throw.
                if (!_capturing) UnsupportedPrimitivesSkipped += b.Count;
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
            wgpuRenderPassEncoderDraw(pass, 4, (uint)b.Count, 0, (uint)b.Start);
        }
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
    }

    /// <summary>Primitives of kinds this renderer cannot draw (e.g. Path) that were skipped, summed over drawn frames.</summary>
    internal long UnsupportedPrimitivesSkipped { get; private set; }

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

    // --------------------------------------------------------------------------------------------- readback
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

    // --------------------------------------------------------------------------------------------- tracing
    static readonly bool s_traceStartup = Environment.GetEnvironmentVariable("GPX_TRACE_STARTUP") == "1";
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

    // --------------------------------------------------------------------------------------------- cleanup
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
        _atlasFrame.Clear();
        _atlas?.ReleaseResources();
    }
}
