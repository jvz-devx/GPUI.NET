using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>Direct3D 11 hardware renderer. All drawing uses the window thread's immediate context.
/// The atlas accepts builds from other threads but defers GPU uploads until a batch uses that page.</summary>
[SupportedOSPlatform("windows")]
internal sealed class D3D11Renderer : IRenderer, IPresentationResult, ISurfaceHost, INativeSurfaceHost, IPresentGatedRenderer
{
    readonly D3D11Device _gpu;
    readonly D3D11Context _shared;
    readonly D3D11Pipeline _pipeline;
    readonly D3D11Atlas _atlas;
    readonly D3D11Surfaces _surfaces;
    readonly Action<string> _onDeviceLost;
    readonly D3D11Instances[] _buffers = new D3D11Instances[D3D11Pipeline.Coverage];
    readonly AtlasFrame _frame = new();
    readonly PathCoveragePlan _paths = new();
    readonly D3D11Coverage _coverage = new();
    readonly D3D11DamageTracker _damage = new();
    D3D11Instances _vertices;
    PrimitiveBatch[] _batches = [];
    PrimitiveBatch[] _clipped = [];
    int _batchCount;
    long _glyphVersion, _batchGlyphVersion;
    SurfaceSprite[] _surfaceScratch = [];
    readonly bool _window;
    readonly bool _traceFrames = Environment.GetEnvironmentVariable("GPX_TRACE_FRAMES") == "1";
    readonly bool _traceStartup = Environment.GetEnvironmentVariable("GPX_TRACE_STARTUP") == "1";
    long _presents;
    readonly Thread _thread = Thread.CurrentThread;
    bool _disposed, _hasFrame, _fallbackRequested;
    long _blockedSince;
    IntSize _requested;

    internal bool PartialRedraw { get; set; } = Environment.GetEnvironmentVariable("GPX_D3D11_PARTIAL") != "0";
    internal long PartialFrames { get; private set; }
    internal long FullFrames { get; private set; }
    internal IntBounds? LastDamage { get; private set; }
    internal long LastFrameBytesUploaded { get; private set; }
    internal long LastFrameDraws { get; private set; }
    internal long GlyphVersionReuses { get; private set; }
    internal long BatchReuses { get; private set; }
    internal long ClippedBatchFrames { get; private set; }

    // Only the native test harness requests WARP. Window selection always requires hardware.
    internal D3D11Renderer(nint hwnd, IntSize devicePixels, float scaleFactor, bool warp = false)
    {
        _window = hwnd != 0;
        _requested = devicePixels;
        _gpu = new(hwnd, devicePixels, warp);
        _shared = _gpu.SharedContext;
        _onDeviceLost = OnSharedDeviceLost;
        try
        {
            _atlas = _shared.Atlas;
            _pipeline = _shared.Pipeline;
            _surfaces = new(_gpu);
            if (_window) _shared.SubscribeLoss(_onDeviceLost);
            if (Environment.GetEnvironmentVariable("GPX_DIAG") == "1")
                Console.Error.WriteLine("GPX_DIAG {\"renderer\":\"d3d11\",\"backend\":\"dx11\",\"software\":" + (Info.IsSoftware ? "true" : "false") + ",\"composition\":" + (_gpu.UsesComposition ? "true" : "false") + ",\"adapter\":" +
                    JsonText.Quote(Info.Adapter) + ",\"driver\":" + JsonText.Quote(Info.Driver) + "}");
        }
        catch { _shared.UnsubscribeLoss(_onDeviceLost); _surfaces?.Dispose(); _gpu.Dispose(); throw; }
    }

    void ResetDamage()
    {
        _damage.Reset();
        _glyphVersion = 0;
        _batchGlyphVersion = 0;
    }

    void OnSharedDeviceLost(string reason)
    {
        if (_disposed) return;
        _hasFrame = false;
        ResetDamage();
        _gpu.InvalidateSwapChainHistory();
        RequestFallback(reason);
    }

    public RendererInfo Info => _gpu.Info;
    public IPlatformAtlas Atlas => _atlas;
    internal D3D11Device Gpu => _gpu;
    public bool LastDrawPresented { get; private set; }
    public Func<string?>? PresentPrecondition { get; set; }
    public string? PresentBlockedReason { get; private set; }
    public event Action<string>? FallbackRequested;

    void CheckAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_thread != Thread.CurrentThread) throw new InvalidOperationException("Use the D3D11 renderer on its creating thread.");
    }

    public void UploadSurface(SurfaceId id, ulong generation, IntSize size, ReadOnlySpan<byte> rgba)
    {
        CheckAccess();
        _surfaces.UploadSurface(id, generation, size, rgba);
    }

    public void DestroySurface(SurfaceId id)
    {
        // SurfaceSource detaches from its old host after the window has switched renderers.
        if (_disposed) return;
        CheckAccess();
        _surfaces.DestroySurface(id);
    }

    public INativeSurfaceTarget? CreateNativeTarget(SurfaceId id, IntSize size)
    {
        if (_disposed) return null;
        CheckAccess();
        return _surfaces.CreateNativeTarget(id, size);
    }

    public void Resize(IntSize devicePixels, float scaleFactor)
    {
        CheckAccess();
        if (devicePixels == _requested) return;
        _requested = devicePixels; // Resize the swap chain only after checking presentation is allowed.
        _hasFrame = false;
        LastDrawPresented = false;
    }

    public RgbaImage? Capture()
    {
        CheckAccess();
        return _hasFrame ? _gpu.Capture() : null;
    }

    public void Draw(Scene scene)
    {
        CheckAccess();
        LastDrawPresented = false;
        if (_window && PresentPrecondition?.Invoke() is { } reason)
        {
            _gpu.InvalidateSwapChainHistory();
            if (PresentBlockedReason is null) _blockedSince = Environment.TickCount64;
            PresentBlockedReason = reason;
            if (Environment.TickCount64 - _blockedSince >= 2000) RequestFallback(reason);
            return;
        }
        if (_disposed) return;
        if (_shared.DeviceLost)
        {
            if (_window) RequestFallback(_shared.DeviceLostReason ?? "D3D11 device lost");
            return;
        }
        try
        {
            long start = _traceFrames ? Stopwatch.GetTimestamp() : 0;
            _gpu.Resize(_requested);
            _shared.EnsureContextState();
            scene.Finish(); // settle draw order and update GlyphVersion / Patched before diffing
            var surfaceSpan = PrepareSurfaces(scene.Surfaces.AsSpan());
            bool usePartial = PartialRedraw && _gpu.SupportsPartialClear;
            bool special = scene.Paths.Count > 0 || surfaceSpan.Length > 0;
            long uploaded = 0, draws = 0;
            IntBounds? scissor = null;
            if (usePartial)
            {
                _damage.Begin(_gpu.Size, scene.ClearColor, _hasFrame, special);
                uploaded += UploadDiff(PrimitiveKind.Shadow, scene.Shadows.AsSpan());
                uploaded += UploadDiff(PrimitiveKind.Quad, scene.Quads.AsSpan());
                uploaded += UploadDiff(PrimitiveKind.Underline, scene.Underlines.AsSpan());
                if (_glyphVersion != 0 && _glyphVersion == scene.GlyphVersion)
                {
                    if (!_frame.Monos.IsEmpty) _damage.NoteKept(_frame.Monos[^1].Order);
                    GlyphVersionReuses++;
                }
                else
                {
                    _glyphVersion = 0;
                    _frame.Update(scene, _atlas.FrameImages);
                    uploaded += UploadDiff<MonochromeSpriteData>(PrimitiveKind.MonochromeSprite, _frame.Monos);
                    uploaded += UploadDiff<PolychromeSpriteData>(PrimitiveKind.PolychromeSprite, _frame.Polys);
                    _glyphVersion = scene.GlyphVersion;
                }
                uploaded += UploadDiff(PrimitiveKind.Surface, surfaceSpan);
                uploaded += UploadDiff(PrimitiveKind.InsetShadow, scene.InsetShadows.AsSpan());
                _damage.Finish();
                scissor = _damage.Scissor();
            }
            else
            {
                ResetDamage();
                _frame.Update(scene, _atlas.FrameImages);
                uploaded += Upload(PrimitiveKind.Shadow, scene.Shadows.AsSpan());
                uploaded += Upload(PrimitiveKind.Quad, scene.Quads.AsSpan());
                uploaded += Upload(PrimitiveKind.Underline, scene.Underlines.AsSpan());
                uploaded += Upload<MonochromeSpriteData>(PrimitiveKind.MonochromeSprite, _frame.Monos);
                uploaded += Upload<PolychromeSpriteData>(PrimitiveKind.PolychromeSprite, _frame.Polys);
                uploaded += Upload(PrimitiveKind.Surface, surfaceSpan);
                uploaded += Upload(PrimitiveKind.InsetShadow, scene.InsetShadows.AsSpan());
            }

            if (scissor is { Width: 0 } or { Height: 0 })
            {
                // Identical frame: the retained target already holds the exact pixels.
            }
            else
            {
                ReadOnlySpan<PrimitiveBatch> drawBatches;
                bool clipped = false;
                if (scissor is { } area && scene.Animation)
                {
                    int clippedCount = scene.DamageBatches(area, ref _clipped);
                    if (clippedCount >= 0)
                    {
                        drawBatches = _clipped.AsSpan(0, clippedCount);
                        clipped = true;
                        ClippedBatchFrames++;
                    }
                    else drawBatches = CollectFullBatches(scene);
                }
                else drawBatches = CollectFullBatches(scene);

                bool paths = scissor is null && DrawCoverage(scene);
                _pipeline.Begin(_gpu.TargetView, _gpu.Size, scene.ClearColor, coverage: false, scissor: scissor);
                foreach (ref readonly var batch in drawBatches)
                    if (clipped || scissor is null || BatchOverlaps(scene, batch, scissor.Value))
                        draws += DrawBatch(scene, batch, paths);
                _pipeline.BindTexture(0, 0);
            }
            _hasFrame = true;
            LastDamage = scissor;
            LastFrameBytesUploaded = uploaded;
            LastFrameDraws = draws;
            if (scissor is not null) PartialFrames++;
            else FullFrames++;
            bool profile = FrameProfiler.On;
            long handoff = (_traceFrames || profile) ? Stopwatch.GetTimestamp() : 0;
            LastDrawPresented = _gpu.Present(scissor);
            long end = (_traceFrames || profile || _traceStartup) ? Stopwatch.GetTimestamp() : 0;
            if (profile) FrameProfiler.Add(FrameProfilePhase.Present, end - handoff);
            if (LastDrawPresented && (_traceFrames || _traceStartup)) TracePresent(start, handoff, end, scissor is not null);
            PresentBlockedReason = null;
            _fallbackRequested = false;
        }
        catch (WindowsApiException e) when (_window && FallbackRequested is not null)
        {
            _hasFrame = false;
            ResetDamage();
            _gpu.InvalidateSwapChainHistory();
            if (D3D11Presentation.IsDeviceRemovedHResult(e.HResult) || _shared.CheckDeviceRemoved() < 0)
                _shared.MarkDeviceLost(e.Message);
            else
                RequestFallback(e.Message);
        }
    }

    ReadOnlySpan<PrimitiveBatch> CollectFullBatches(Scene scene)
    {
        bool reuseBatches = _glyphVersion != 0 && _glyphVersion == _batchGlyphVersion
            && scene.Patched > 0 && scene.PolychromeSprites.Count == 0;
        if (reuseBatches) BatchReuses++;
        else
        {
            _batchCount = _frame.CollectBatches(scene, ref _batches);
            _batchGlyphVersion = _glyphVersion != 0 && scene.PolychromeSprites.Count == 0 ? _glyphVersion : 0;
        }
        return _batches.AsSpan(0, _batchCount);
    }

    // Measure CPU encoding separately from the copy + DXGI Present call (which can wait for vsync).
    // The return time is not the time at which the frame reached the monitor.
    void TracePresent(long start, long handoff, long end, bool partial)
    {
        long ns = (long)(end * (1e9 / Stopwatch.Frequency));
        if (++_presents == 1 && _traceStartup)
            Console.Error.WriteLine($"GPX_FIRST_PRESENT {{\"uptime_ns\":{ns},\"presented_ns\":null,\"renderer\":\"d3d11\",\"width\":{_gpu.Size.Width},\"height\":{_gpu.Size.Height}}}");
        if (_traceFrames)
        {
            double cpu = Stopwatch.GetElapsedTime(start, handoff).TotalMilliseconds;
            double present = Stopwatch.GetElapsedTime(handoff, end).TotalMilliseconds;
            string redraw = partial ? "partial" : "full";
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"GPX_FRAME {{\"n\":{_presents},\"uptime_ns\":{ns},\"renderer\":\"d3d11\",\"redraw\":\"{redraw}\",\"cpu_ms\":{cpu:F4},\"present_ms\":{present:F4},\"gpu_ms\":null,\"gpu_ms_reason\":\"no D3D11 timestamp queries\"}}"));
        }
    }

    void RequestFallback(string reason)
    {
        PresentBlockedReason = reason;
        if (_fallbackRequested) return;
        _fallbackRequested = true;
        FallbackRequested?.Invoke(reason);
    }

    ReadOnlySpan<SurfaceSprite> PrepareSurfaces(ReadOnlySpan<SurfaceSprite> surfaces)
    {
        if (surfaces.IsEmpty) return surfaces;
        if (_surfaceScratch.Length < surfaces.Length)
            _surfaceScratch = new SurfaceSprite[Math.Max(surfaces.Length, _surfaceScratch.Length * 2)];
        for (int i = 0; i < surfaces.Length; i++)
        {
            var s = surfaces[i];
            s.Padding0 = _surfaces.IsPremultiplied(s.SurfaceId) ? 1u : 0u; // shader premultiplied flag (GSurface in gpx.wgsl)
            _surfaceScratch[i] = s;
        }
        return _surfaceScratch.AsSpan(0, surfaces.Length);
    }

    unsafe long Upload<T>(PrimitiveKind kind, ReadOnlySpan<T> data) where T : unmanaged
    {
        _buffers[(int)kind].Upload(_gpu, data);
        return (long)data.Length * sizeof(T);
    }

    unsafe long UploadDiff<T>(PrimitiveKind kind, ReadOnlySpan<T> data) where T : unmanaged
    {
        int k = (int)kind;
        bool rewrite = _buffers[k].EnsureCapacity(_gpu, checked((uint)data.Length * (uint)sizeof(T)));
        var writer = new BufferWriter(_gpu, _buffers, k);
        return _damage.DiffKind(kind, data, rewrite, ref writer);
    }

    readonly struct BufferWriter(D3D11Device gpu, D3D11Instances[] buffers, int index) : D3D11DamageTracker.IRangeWriter
    {
        public void Write(ReadOnlySpan<byte> bytes, int offset, int count) => buffers[index].WriteBytes(gpu, bytes, offset, count);
    }

    bool BatchOverlaps(Scene scene, in PrimitiveBatch batch, IntBounds scissor) => batch.Kind switch
    {
        PrimitiveKind.Shadow => D3D11DamageTracker.BatchOverlaps(scene.Shadows.AsSpan(), batch.Start, batch.Count, scissor),
        PrimitiveKind.Quad => D3D11DamageTracker.BatchOverlaps(scene.Quads.AsSpan(), batch.Start, batch.Count, scissor),
        PrimitiveKind.Underline => D3D11DamageTracker.BatchOverlaps(scene.Underlines.AsSpan(), batch.Start, batch.Count, scissor),
        PrimitiveKind.MonochromeSprite => D3D11DamageTracker.BatchOverlaps<MonochromeSpriteData>(_frame.Monos, batch.Start, batch.Count, scissor),
        PrimitiveKind.PolychromeSprite => D3D11DamageTracker.BatchOverlaps<PolychromeSpriteData>(_frame.Polys, batch.Start, batch.Count, scissor),
        PrimitiveKind.Surface => D3D11DamageTracker.BatchOverlaps(scene.Surfaces.AsSpan(), batch.Start, batch.Count, scissor),
        PrimitiveKind.InsetShadow => D3D11DamageTracker.BatchOverlaps(scene.InsetShadows.AsSpan(), batch.Start, batch.Count, scissor),
        _ => true,
    };

    bool DrawCoverage(Scene scene)
    {
        var required = _paths.Pack(scene, _gpu.Size, 16384);
        if (required.Height == 0) return false;
        _coverage.Ensure(_gpu.Device, required);
        Upload<PathCoveragePlan.GPath>(PrimitiveKind.Path, _paths.Entries);
        _vertices.Upload(_gpu, scene.PathVertices.AsSpan());
        _pipeline.Begin(_coverage.Target, _coverage.Size, Rgba.Transparent, coverage: true);
        _pipeline.BindVertex(9, _vertices.View);
        for (int i = 0; i < _paths.Count; i++)
        {
            ref readonly var p = ref _paths.Entries[i];
            if (p.Rw <= 0) continue;
            _pipeline.Scissor((int)p.Tx, (int)p.Ty, (int)p.Rw, (int)p.Rh);
            _pipeline.Draw(D3D11Pipeline.Coverage, _buffers[(int)PrimitiveKind.Path].View,
                i, 1, _paths.VertexStart(i), _paths.VertexCount(i));
        }
        return true;
    }

    long DrawBatch(Scene scene, in PrimitiveBatch batch, bool paths)
    {
        int kind = (int)batch.Kind;
        nint instances = _buffers[kind].View;
        switch (batch.Kind)
        {
            case PrimitiveKind.Surface:
                long surfaceDraws = 0;
                for (int i = batch.Start; i < batch.Start + batch.Count; i++)
                {
                    ref readonly var sprite = ref scene.Surfaces.AsSpan()[i];
                    nint texture = _surfaces.View(sprite.SurfaceId, sprite.Generation);
                    if (texture == 0) continue;
                    _pipeline.BindTexture(0, texture);
                    _pipeline.Draw(kind, instances, i, 1);
                    surfaceDraws++;
                }
                return surfaceDraws;
            case PrimitiveKind.Path:
                if (!paths) return 0;
                _pipeline.BindTexture(2, _coverage.View);
                break;
            case PrimitiveKind.MonochromeSprite:
            case PrimitiveKind.PolychromeSprite:
                if (!_atlas.Bind(_pipeline, batch.TextureId)) return 0;
                break;
        }
        // gpx.wgsl vs_quad draws a quad as up to four rectangles in 22 strip vertices (quad_piece).
        _pipeline.Draw(kind, instances, batch.Start, batch.Count, vertices: batch.Kind == PrimitiveKind.Quad ? 22 : 4);
        return 1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        CheckAccess();
        _disposed = true;
        _shared.UnsubscribeLoss(_onDeviceLost);
        _frame.Clear();
        _surfaces.Dispose();
        _vertices.Dispose();
        _coverage.Dispose();
        foreach (ref var buffer in _buffers.AsSpan()) buffer.Dispose();
        _gpu.Dispose();
    }
}
