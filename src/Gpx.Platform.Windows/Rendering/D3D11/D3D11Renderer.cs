using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>Direct3D 11 hardware renderer. All drawing uses the window thread's immediate context.
/// The atlas accepts builds from other threads but defers GPU uploads until a batch uses that page.</summary>
[SupportedOSPlatform("windows")]
internal sealed class D3D11Renderer : IRenderer, IPresentationResult, ISurfaceHost, IPresentGatedRenderer
{
    readonly D3D11Device _gpu;
    readonly D3D11Pipeline _pipeline;
    readonly D3D11Atlas _atlas;
    readonly D3D11Surfaces _surfaces;
    readonly D3D11Instances[] _buffers = new D3D11Instances[D3D11Pipeline.Coverage];
    readonly AtlasFrame _frame = new();
    readonly PathCoveragePlan _paths = new();
    readonly D3D11Coverage _coverage = new();
    D3D11Instances _vertices;
    PrimitiveBatch[] _batches = [];
    readonly bool _window;
    readonly bool _traceFrames = Environment.GetEnvironmentVariable("GPX_TRACE_FRAMES") == "1";
    readonly bool _traceStartup = Environment.GetEnvironmentVariable("GPX_TRACE_STARTUP") == "1";
    long _presents;
    readonly Thread _thread = Thread.CurrentThread;
    bool _disposed, _hasFrame, _fallbackRequested;
    long _blockedSince;
    IntSize _requested;

    // Only the native test harness requests WARP. Window selection always requires hardware.
    internal D3D11Renderer(nint hwnd, IntSize devicePixels, float scaleFactor, bool warp = false)
    {
        _window = hwnd != 0;
        _requested = devicePixels;
        _gpu = new(hwnd, devicePixels, warp);
        try
        {
            _atlas = new(_gpu);
            _surfaces = new(_gpu);
            _pipeline = new(_gpu);
            if (Environment.GetEnvironmentVariable("GPX_DIAG") == "1")
                Console.Error.WriteLine("GPX_DIAG {\"renderer\":\"d3d11\",\"backend\":\"dx11\",\"software\":" + (Info.IsSoftware ? "true" : "false") + ",\"composition\":" + (_gpu.UsesComposition ? "true" : "false") + ",\"adapter\":" +
                    JsonText.Quote(Info.Adapter) + ",\"driver\":" + JsonText.Quote(Info.Driver) + "}");
        }
        catch { _pipeline?.Dispose(); _surfaces?.Dispose(); _atlas?.Dispose(); _gpu.Dispose(); throw; }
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
            if (PresentBlockedReason is null) _blockedSince = Environment.TickCount64;
            PresentBlockedReason = reason;
            if (Environment.TickCount64 - _blockedSince >= 2000) RequestFallback(reason);
            return;
        }
        if (_disposed) return;
        try
        {
            long start = _traceFrames ? Stopwatch.GetTimestamp() : 0;
            _gpu.Resize(_requested);
            _frame.Update(scene, _atlas.FrameImages);
            int count = _frame.CollectBatches(scene, ref _batches);
            Upload(PrimitiveKind.Shadow, scene.Shadows.AsSpan());
            Upload(PrimitiveKind.Quad, scene.Quads.AsSpan());
            Upload(PrimitiveKind.Underline, scene.Underlines.AsSpan());
            Upload<MonochromeSpriteData>(PrimitiveKind.MonochromeSprite, _frame.Monos);
            Upload<PolychromeSpriteData>(PrimitiveKind.PolychromeSprite, _frame.Polys);
            Upload(PrimitiveKind.Surface, scene.Surfaces.AsSpan());
            Upload(PrimitiveKind.InsetShadow, scene.InsetShadows.AsSpan());
            bool paths = DrawCoverage(scene);
            _pipeline.Begin(_gpu.TargetView, _gpu.Size, scene.ClearColor, coverage: false);
            foreach (ref readonly var batch in _batches.AsSpan(0, count))
                DrawBatch(scene, batch, paths);
            _pipeline.BindTexture(0, 0);
            _hasFrame = true;
            long handoff = _traceFrames ? Stopwatch.GetTimestamp() : 0;
            LastDrawPresented = _gpu.Present();
            if (LastDrawPresented && (_traceFrames || _traceStartup)) TracePresent(start, handoff);
            PresentBlockedReason = null;
            _fallbackRequested = false;
        }
        catch (WindowsApiException e) when (_window && FallbackRequested is not null)
        {
            _hasFrame = false;
            RequestFallback(e.Message);
        }
    }

    // Measure CPU encoding separately from the copy + DXGI Present call (which can wait for vsync).
    // The return time is not the time at which the frame reached the monitor.
    void TracePresent(long start, long handoff)
    {
        long end = Stopwatch.GetTimestamp();
        long ns = (long)(end * (1e9 / Stopwatch.Frequency));
        if (++_presents == 1 && _traceStartup)
            Console.Error.WriteLine($"GPX_FIRST_PRESENT {{\"uptime_ns\":{ns},\"presented_ns\":null,\"renderer\":\"d3d11\",\"width\":{_gpu.Size.Width},\"height\":{_gpu.Size.Height}}}");
        if (_traceFrames)
        {
            double cpu = Stopwatch.GetElapsedTime(start, handoff).TotalMilliseconds;
            double present = Stopwatch.GetElapsedTime(handoff, end).TotalMilliseconds;
            Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"GPX_FRAME {{\"n\":{_presents},\"uptime_ns\":{ns},\"renderer\":\"d3d11\",\"cpu_ms\":{cpu:F4},\"present_ms\":{present:F4},\"gpu_ms\":null,\"gpu_ms_reason\":\"no D3D11 timestamp queries\"}}"));
        }
    }

    void RequestFallback(string reason)
    {
        PresentBlockedReason = reason;
        if (_fallbackRequested) return;
        _fallbackRequested = true;
        FallbackRequested?.Invoke(reason);
    }

    void Upload<T>(PrimitiveKind kind, ReadOnlySpan<T> data) where T : unmanaged =>
        _buffers[(int)kind].Upload(_gpu, data);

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

    void DrawBatch(Scene scene, in PrimitiveBatch batch, bool paths)
    {
        int kind = (int)batch.Kind;
        nint instances = _buffers[kind].View;
        switch (batch.Kind)
        {
            case PrimitiveKind.Surface:
                for (int i = batch.Start; i < batch.Start + batch.Count; i++)
                {
                    ref readonly var sprite = ref scene.Surfaces.AsSpan()[i];
                    nint texture = _surfaces.View(sprite.SurfaceId, sprite.Generation);
                    if (texture == 0) continue;
                    _pipeline.BindTexture(0, texture);
                    _pipeline.Draw(kind, instances, i, 1);
                }
                return;
            case PrimitiveKind.Path:
                if (!paths) return;
                _pipeline.BindTexture(2, _coverage.View);
                break;
            case PrimitiveKind.MonochromeSprite:
            case PrimitiveKind.PolychromeSprite:
                if (!_atlas.Bind(_pipeline, batch.TextureId)) return;
                break;
        }
        // gpx.wgsl vs_quad draws a quad as up to four rectangles in 22 strip vertices (quad_piece).
        _pipeline.Draw(kind, instances, batch.Start, batch.Count, vertices: batch.Kind == PrimitiveKind.Quad ? 22 : 4);
    }

    public void Dispose()
    {
        if (_disposed) return;
        CheckAccess();
        _disposed = true;
        _frame.Clear();
        _atlas.Dispose();
        _surfaces.Dispose();
        _vertices.Dispose();
        _coverage.Dispose();
        foreach (ref var buffer in _buffers.AsSpan()) buffer.Dispose();
        _pipeline.Dispose();
        _gpu.Dispose();
    }
}
