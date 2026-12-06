using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;

namespace WorkbenchExample;

/// <summary>
/// Produces animated frames for a <see cref="SurfaceSource"/> on a background thread (DX13). The pixels are computed on the CPU
/// (a moving interference pattern plus a live sine chart and a crosshair at the last pointer position); the renderer uploads each
/// submitted frame into a GPU texture it owns and composites it like any other element. Frames are sized to the element in device px.
/// </summary>
public sealed class SurfaceProducer
{
    readonly SurfaceSource _source;
    readonly Thread _thread;
    readonly byte[] _palette = new byte[256 * 3];
    readonly int[] _sin = new int[1024];
    volatile bool _animate = true;
    volatile bool _suspended;
    volatile float _speed = 1f;
    volatile int _px = -1, _py = -1;
    double _t;
    long _produced;

    public SurfaceProducer(SurfaceSource source)
    {
        _source = source;
        for (int i = 0; i < 1024; i++) _sin[i] = (int)(Math.Sin(i * Math.PI * 2 / 1024) * 64);
        for (int i = 0; i < 256; i++)
        {
            double a = i / 255.0 * Math.PI * 2;
            _palette[i * 3 + 0] = (byte)(40 + 50 * (1 + Math.Sin(a)));
            _palette[i * 3 + 1] = (byte)(60 + 60 * (1 + Math.Sin(a + 2.1)));
            _palette[i * 3 + 2] = (byte)(110 + 70 * (1 + Math.Sin(a + 4.2)));
        }
        _thread = new Thread(Run) { IsBackground = true, Name = "workbench-surface" };
        _thread.Start();
    }

    public SurfaceSource Source => _source;
    public long Produced => Interlocked.Read(ref _produced);
    public bool Animate { get => _animate; set => _animate = value; }
    public float Speed { get => _speed; set => _speed = value; }
    /// <summary>True while the GPU mode draws the surface: the thread stops producing CPU frames (they would win, being newer).</summary>
    public bool Suspended { get => _suspended; set => _suspended = value; }
    /// <summary>Last pointer position in surface device px (from <c>OnSurfacePointer</c>); the producer draws a crosshair there.</summary>
    public void Pointer(Point p) { _px = (int)p.X; _py = (int)p.Y; }

    void Run()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double last = 0;
        bool drewPaused = false;
        while (!_source.IsDisposed)
        {
            double now = clock.Elapsed.TotalSeconds;
            if (_animate) { _t += (now - last) * _speed; drewPaused = false; }
            last = now;
            if (_suspended || (!_animate && drewPaused)) { Thread.Sleep(15); continue; }
            var frame = _source.TryBeginFrame();
            if (frame is null) { Thread.Sleep(2); continue; }  // not laid out yet, or max frames in flight
            Draw(frame.Pixels, frame.Size.Width, frame.Size.Height, _t);
            if (frame.Submit()) Interlocked.Increment(ref _produced);
            drewPaused = !_animate;
            Thread.Sleep(15); // about 60 frames/s; the producer, not the UI, sets the surface frame rate
        }
    }

    void Draw(Span<byte> px, int w, int h, double t)
    {
        int tx = (int)(t * 220), ty = (int)(t * 150), tz = (int)(t * 90);
        for (int y = 0; y < h; y++)
        {
            int sy = _sin[(y + ty) & 1023];
            var row = px.Slice(y * w * 4, w * 4);
            for (int x = 0; x < w; x++)
            {
                int v = _sin[(x + tx) & 1023] + sy + _sin[((x + y) / 2 + tz) & 1023];
                int c = (v + 192) * 255 / 384;
                int o = x * 4;
                row[o] = _palette[c * 3]; row[o + 1] = _palette[c * 3 + 1]; row[o + 2] = _palette[c * 3 + 2]; row[o + 3] = 255;
            }
        }
        // Live chart: a sine wave scrolling with time, 3 px thick.
        for (int x = 0; x < w; x++)
        {
            double phase = (x / (double)Math.Max(1, w)) * Math.PI * 4 + t * 3;
            int cy = (int)(h * 0.5 + Math.Sin(phase) * h * 0.3);
            for (int d = -2; d <= 2; d++) Put(px, w, h, x, cy + d, 255, 255, 255);
        }
        // Crosshair at the last pointer position.
        int pxp = _px, pyp = _py;
        if (pxp >= 0 && pyp >= 0)
        {
            for (int d = -14; d <= 14; d++) { Put(px, w, h, pxp + d, pyp, 255, 220, 0); Put(px, w, h, pxp, pyp + d, 255, 220, 0); }
        }
    }

    static void Put(Span<byte> px, int w, int h, int x, int y, byte r, byte g, byte b)
    {
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
        int o = (y * w + x) * 4;
        px[o] = r; px[o + 1] = g; px[o + 2] = b; px[o + 3] = 255;
    }
}

/// <summary>The "Live surface" tab: controls on the left, the surface on the right. Pointer input on the surface reaches the app state.
/// Two producers: CPU frames from a background thread (both renderers), or, with "Render on the GPU", a WGSL shader that renders
/// into the renderer's own texture (wgpu only; on Metal the switch falls back to CPU frames and shows why).</summary>
public sealed class SurfacePanel : IRender<SurfacePanel>
{
    readonly Entity<WorkbenchState> _state;
    public SurfaceProducer Producer { get; }
    public FocusHandle SurfaceFocus { get; }
    GpuSurfaceRenderer? _gpu;
    bool _gpuLoop, _gpuDrewPaused;
    double _gpuTime;
    Point _pointer = new(-1, -1);

    /// <summary>The GPU renderer while GPU mode is active, else null.</summary>
    public GpuSurfaceRenderer? Gpu => _gpu;
    /// <summary>Why GPU mode is not active although it was requested (null when it is active or not requested).</summary>
    public string? GpuReason { get; private set; }

    public SurfacePanel(Entity<WorkbenchState> state, Context<SurfacePanel> cx)
    {
        _state = state;
        // Disposed when this entity is released (the window closes); the producer thread then ends.
        Producer = new SurfaceProducer(SurfaceSource.Create(cx));
        SurfaceFocus = cx.FocusHandle().TabStop(true);
        cx.Observe(state, (self, s, cx) =>
        {
            var st = s.Read(cx);
            self.Producer.Animate = st.Animate;
            self.Producer.Speed = st.Speed;
            if (st.GpuSurface && self._gpu is null) self.StartGpu(cx);
            else if (!st.GpuSurface && (self._gpu is not null || self.GpuReason is not null)) self.StopGpu(null);
            self._gpuDrewPaused = false;
            cx.Notify();
        }).Detach();
        // GPU targets have a fixed size: take a new one when the element is resized (main thread, like every GPU call here).
        Producer.Source.Resized += (_, _) =>
        {
            if (_gpu is not null && !_gpu.Retarget(out var why)) StopGpu(why);
            _gpuDrewPaused = false;
        };
        cx.OnRelease((self, _) => { self._gpuLoop = false; self._gpu?.Dispose(); self._gpu = null; });
    }

    void StartGpu(Context<SurfacePanel> cx)
    {
        _gpu = GpuSurfaceRenderer.TryStart(Producer.Source, out var why);
        if (_gpu is null) { GpuReason = why; return; }
        GpuReason = null;
        Producer.Suspended = true;
        _gpuDrewPaused = false;
        if (_gpuLoop) return;
        _gpuLoop = true;
        // The GPU frames are encoded on the main thread (about 60 per second): the renderer releases target textures on the main
        // thread, so a frame can never be encoded into a texture that is being released.
        cx.Spawn(async (weak, app) =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double last = 0;
            while (true)
            {
                await Task.Delay(16);
                bool more = weak.Upgrade() is { } e && e.Update(app, (self, c) =>
                {
                    double now = clock.Elapsed.TotalSeconds, dt = now - last;
                    last = now;
                    return self.GpuTick(dt);
                });
                if (!more) return;
            }
        });
    }

    bool GpuTick(double dt)
    {
        if (!_gpuLoop) return false;
        if (_gpu is null) { _gpuLoop = false; return false; }
        bool animate = Producer.Animate;
        if (animate) _gpuTime += dt * Producer.Speed;
        else if (_gpuDrewPaused) return true;
        if (!_gpu.Render((float)_gpuTime, _pointer))
        {
            if (!_gpu.IsValid) StopGpu("the GPU target is no longer valid (window closed or device lost)");
            return _gpuLoop;
        }
        _gpuDrewPaused = !animate;
        return true;
    }

    void StopGpu(string? reason)
    {
        _gpu?.Dispose();
        _gpu = null;
        _gpuLoop = false;
        GpuReason = reason;
        Producer.Suspended = false;   // CPU frames carry newer generations, so they replace the GPU texture from the next frame
    }

    public IIntoElement Render(Window window, Context<SurfacePanel> cx)
    {
        var s = _state.Read(cx);
        var t = cx.KitTheme();
        var c = t.Colors;
        var src = Producer.Source;
        var state = _state;
        string status = src.Status switch
        {
            SurfaceStatus.Unsupported => "not supported by this renderer: " + (src.LastError ?? "no reason given"),
            var other => other.ToString().ToLowerInvariant(),
        };
        string producer = _gpu is not null ? $"GPU · {_gpu.Name} shader" : "CPU · background thread";

        var controls = Ui.Div().Flex().FlexCol().Gap(12).W(Length.Px(230)).FlexShrink0()
            .Child(Ui.Div().FontWeight(t.Typography.Semibold).Child("Surface controls"))
            .Child(Probe.Wrap("animate-switch", Kit.Switch("animate", s.Animate).Label("Animate")
                .OnChange((v, _, app) => state.Update(app, (st, c2) => st.SetAnimate(v, c2)))))
            .Child(Probe.Wrap("gpu-switch", Kit.Switch("gpu", s.GpuSurface).Label("Render on the GPU")
                .OnChange((v, _, app) => state.Update(app, (st, c2) => st.SetGpuSurface(v, c2)))))
            .Child(Ui.Div().Flex().FlexRow().Gap(8)
                .Child(Probe.Wrap("slower", Kit.Button("Slower").Outline().Small().Id("slower")
                    .OnClick((_, _, app) => state.Update(app, (st, c2) => st.SetSpeed(st.Speed / 2, c2)))))
                .Child(Probe.Wrap("faster", Kit.Button("Faster").Outline().Small().Id("faster")
                    .OnClick((_, _, app) => state.Update(app, (st, c2) => st.SetSpeed(st.Speed * 2, c2))))))
            .Child(Stat(t, "speed", $"×{s.Speed:0.##}"))
            .Child(Stat(t, "producer", producer))
            .Child(Stat(t, "status", status))
            .Child(Stat(t, "size", $"{src.Size.Width}×{src.Size.Height} device px"))
            .Child(Stat(t, "presented frame", Math.Max(src.PresentedGeneration, src.NativePresentedGeneration).ToString("N0")))
            .Child(Stat(t, "dropped frames", src.DroppedFrames.ToString("N0")))
            .Child(Stat(t, "pointer events", s.SurfacePointerEvents.ToString("N0")))
            .Child(Stat(t, "last pointer", s.LastSurfaceEvent is { } k ? $"{k} at {s.LastSurfacePoint.X:0},{s.LastSurfacePoint.Y:0}" : "—"));
        if (GpuReason is { } why)
            controls = controls.Child(Ui.Div().TextColor(c.MutedForeground).TextSize(t.Typography.Xs).Child("GPU mode not available: " + why));
        controls = controls.Child(Ui.Div().TextColor(c.MutedForeground).TextSize(t.Typography.Xs)
            .Child("CPU frames come from a background thread. With \"Render on the GPU\", a shader (WGSL on wgpu, MSL on Metal) draws into the renderer's texture instead. Click or drag on the surface to move the crosshair."));

        var surface = Probe.Wrap("surface", Ui.Surface(src)
            .Id("surface")
            .TrackFocus(SurfaceFocus)
            .Flex1().H(Length.Full).Rounded(t.Radius.Lg)
            .OnSurfacePointer((e, _, app) =>
            {
                if (e.Kind is SurfacePointerKind.Down or SurfacePointerKind.Move && e.Inside)
                {
                    Producer.Pointer(e.Position);
                    _pointer = e.Position;
                    _gpuDrewPaused = false;
                }
                state.Update(app, (st, c2) => st.SurfaceInput(e, c2));
            }));

        return Ui.Div().Flex().FlexRow().Gap(16).Flex1().MinH(Length.Px(0)).Child(controls).Child(surface);
    }

    static Div Stat(KitTheme t, string label, string value) => Ui.Div().Flex().FlexRow().Gap(8).TextSize(t.Typography.Sm)
        .Child(Ui.Div().W(Length.Px(110)).FlexShrink0().TextColor(t.Colors.MutedForeground).Child(label))
        .Child(Ui.Div().Flex1().Child(value));
}
