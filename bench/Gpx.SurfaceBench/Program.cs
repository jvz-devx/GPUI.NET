using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace SurfaceBench;

/// <summary>Root view: a title and one 640×360 surface fed by <see cref="Producer"/>.</summary>
sealed class BenchView : IRender<BenchView>
{
    public SurfaceSource Source { get; }

    public BenchView(Context<BenchView> cx) { Source = SurfaceSource.Create(cx, Bench.Env("GPX_SURFACE_INFLIGHT", 2)); }

    public IIntoElement Render(Window window, Context<BenchView> cx) =>
        Ui.Div().Flex().FlexCol().Gap2().P4().SizeFull().Bg(Colors.Rgb(0x1e1e2e)).TextColor(Colors.Rgb(0xcdd6f4))
            .Child(Ui.Text("Gpx surface frame pacing (DX13)"))
            .Child(Ui.Surface(Source).Id("bench-surface").W(Length.Px(640)).H(Length.Px(360)));
}

/// <summary>Fills frames on a background thread. hz &gt; 0: one frame per 1/hz s (a slot is skipped when no frame can be begun);
/// hz = 0: a new frame as soon as one can be begun (bounded by the source's frames in flight).</summary>
sealed class Producer
{
    readonly SurfaceSource _src;
    readonly double _hz;
    readonly Thread _thread;
    volatile bool _stop;
    public readonly ConcurrentDictionary<ulong, long> SubmitTicks = new();
    public readonly List<double> FillMs = new();
    public long Produced, BeginNull;

    readonly INativeSurfaceTarget? _target;

    public Producer(SurfaceSource src, double hz, INativeSurfaceTarget? target = null)
    {
        _src = src; _hz = hz; _target = target;
        _thread = new Thread(Run) { IsBackground = true, Name = "surface-bench-producer" };
        _thread.Start();
    }

    public void Stop() { _stop = true; _thread.Join(2000); }

    void Run()
    {
        long period = _hz > 0 ? (long)(Stopwatch.Frequency / _hz) : 0;
        long next = Stopwatch.GetTimestamp();
        while (!_stop && !_src.IsDisposed)
        {
            if (period > 0)
            {
                long now = Stopwatch.GetTimestamp();
                if (now - next > 4 * period) next = now;            // fell far behind (e.g. window not laid out yet): resync
                while ((now = Stopwatch.GetTimestamp()) < next)
                {
                    long left = next - now;
                    if (left > Stopwatch.Frequency / 500) Thread.Sleep(1); else Thread.SpinWait(64);
                }
                next += period;
            }
            if (_target is not null) { GpuStep(); continue; }
            var f = _src.TryBeginFrame();
            if (f is null) { Interlocked.Increment(ref BeginNull); if (period == 0) Thread.Sleep(1); continue; }
            long t0 = Stopwatch.GetTimestamp();
            Fill(f.Pixels, f.Size.Width, f.Size.Height, f.Generation);
            long t1 = Stopwatch.GetTimestamp();
            lock (FillMs) FillMs.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
            SubmitTicks[f.Generation] = t1;
            if (f.Submit()) Interlocked.Increment(ref Produced);
        }
    }

    ulong _gpuCount;

    void GpuStep()
    {
        ulong n = ++_gpuCount;
        var c = new Rgba(((n * 3) & 0xFF) / 255f, 0x30 / 255f, 0x50 / 255f, 1f);
        long t0 = Stopwatch.GetTimestamp();
        bool ok = _target switch
        {
            MetalSurfaceTarget m => m.DebugClear(c),
            WgpuSurfaceTarget w => WgpuClear.Run(w, c),
            _ => false,
        };
        long t1 = Stopwatch.GetTimestamp();
        if (!ok) { Interlocked.Increment(ref BeginNull); if (_hz == 0) Thread.Sleep(1); return; }
        lock (FillMs) FillMs.Add(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds);
        if (_src.PresentNative(_target!))
        {
            SubmitTicks[_src.NativePresentedGeneration] = t1;   // single producer: the generation PresentNative just took
            Interlocked.Increment(ref Produced);
        }
        if (_hz == 0) Thread.Yield();
    }

    /// <summary>Background colour from the generation plus a 16 px bar that moves 8 px per generation (cheap: the bench measures pacing,
    /// not fill speed; fill time is reported separately).</summary>
    static void Fill(Span<byte> px, int w, int h, ulong gen)
    {
        uint bg = 0xFF000000u | (uint)((gen * 3) & 0xFF) << 16 | 0x30u << 8 | 0x50u;   // A B G R in memory order R,G,B,A
        uint bar = 0xFFFFFFFFu;
        int barX = (int)((gen * 8) % (ulong)Math.Max(1, w));
        var all = MemoryMarshal.Cast<byte, uint>(px);
        for (int y = 0; y < h; y++)
        {
            var row = all.Slice(y * w, w);
            row.Fill(bg);
            int x1 = Math.Min(w, barX + 16);
            if (barX < x1) row[barX..x1].Fill(bar);
        }
    }
}

/// <summary>GPU producer for the wgpu lane: one render pass that clears the target texture, submitted on the renderer's queue
/// (W's WgpuSurfaceTarget exposes Device/Queue/TextureView; wgpu queues may be used from any thread). The renderer's own bindings
/// are internal, so the few webgpu.h C entry points used here are declared below (same library, linked by W's build targets).</summary>
static unsafe partial class WgpuClear
{
    [StructLayout(LayoutKind.Sequential)] struct StringView { public byte* Data; public nuint Length; }
    [StructLayout(LayoutKind.Sequential)] struct EncoderDesc { public void* Next; public StringView Label; }
    [StructLayout(LayoutKind.Sequential)] struct Color { public double R, G, B, A; }
    [StructLayout(LayoutKind.Sequential)]
    struct ColorAttachment { public void* Next; public nint View; public uint DepthSlice; public nint ResolveTarget; public uint LoadOp; public uint StoreOp; public Color Clear; }
    [StructLayout(LayoutKind.Sequential)]
    struct PassDesc { public void* Next; public StringView Label; public nuint ColorCount; public ColorAttachment* Colors; public void* DepthStencil; public nint OcclusionQuerySet; public void* TimestampWrites; }

    const string Lib = "wgpu_native";
    [LibraryImport(Lib)] private static partial nint wgpuDeviceCreateCommandEncoder(nint device, EncoderDesc* desc);
    [LibraryImport(Lib)] private static partial nint wgpuCommandEncoderBeginRenderPass(nint encoder, PassDesc* desc);
    [LibraryImport(Lib)] private static partial void wgpuRenderPassEncoderEnd(nint pass);
    [LibraryImport(Lib)] private static partial void wgpuRenderPassEncoderRelease(nint pass);
    [LibraryImport(Lib)] private static partial nint wgpuCommandEncoderFinish(nint encoder, EncoderDesc* desc);
    [LibraryImport(Lib)] private static partial void wgpuQueueSubmit(nint queue, nuint count, nint* commands);
    [LibraryImport(Lib)] private static partial void wgpuCommandBufferRelease(nint commandBuffer);
    [LibraryImport(Lib)] private static partial void wgpuCommandEncoderRelease(nint encoder);

    const uint LoadOpClear = 2, StoreOpStore = 1;

    public static bool Run(WgpuSurfaceTarget t, Rgba c)
    {
        if (!t.IsValid) return false;
        var encDesc = new EncoderDesc();
        nint enc = wgpuDeviceCreateCommandEncoder(t.Device, &encDesc);
        if (enc == 0) return false;
        var att = new ColorAttachment { View = t.TextureView, DepthSlice = uint.MaxValue, LoadOp = LoadOpClear, StoreOp = StoreOpStore, Clear = new Color { R = c.R, G = c.G, B = c.B, A = c.A } };
        var rp = new PassDesc { ColorCount = 1, Colors = &att };
        nint pass = wgpuCommandEncoderBeginRenderPass(enc, &rp);
        wgpuRenderPassEncoderEnd(pass);
        wgpuRenderPassEncoderRelease(pass);
        var cbDesc = new EncoderDesc();
        nint cb = wgpuCommandEncoderFinish(enc, &cbDesc);
        wgpuQueueSubmit(t.Queue, 1, &cb);
        wgpuCommandBufferRelease(cb);
        wgpuCommandEncoderRelease(enc);
        return true;
    }
}

/// <summary>Records, after every drawn frame, which surface generation that frame showed (B's IWindowInspector hook; no node capture).</summary>
sealed class Observer(Func<ulong> generation) : IWindowInspector
{
    public bool CaptureNodes => false;
    public readonly List<(ulong Gen, long Ticks, long Frame)> Shown = new();
    public long Frames;
    ulong _last;

    public void OnFrame(Window window, FrameReport report)
    {
        Frames++;
        ulong g = generation();
        if (g != 0 && g != _last) { Shown.Add((g, Stopwatch.GetTimestamp(), report.Frame)); _last = g; }
    }
}

static class Bench
{
    public static int ExitCode;
    public static int Env(string name, int def) => int.TryParse(Environment.GetEnvironmentVariable(name), out var v) && v > 0 ? v : def;

    /// <summary>GPX_BENCH=surface: GPX_SURFACE_HZ (default 60; 0 = as fast as possible), GPX_BENCH_WARMUP shown updates (60), then
    /// GPX_BENCH_FRAMES shown updates (600) or GPX_BENCH_TIMEOUT_S (30). Prints GPX_BENCH_RESULT {json} and quits.</summary>
    public static void Run(App cx, Window window, MacWindow native, BenchView view)
    {
        double hz = double.TryParse(Environment.GetEnvironmentVariable("GPX_SURFACE_HZ"), System.Globalization.CultureInfo.InvariantCulture, out var h) && h >= 0 ? h : 60;
        int warmup = Env("GPX_BENCH_WARMUP", 60), frames = Env("GPX_BENCH_FRAMES", 600), timeoutS = Env("GPX_BENCH_TIMEOUT_S", 30);
        string? outPath = Environment.GetEnvironmentVariable("GPX_BENCH_OUT");
        var src = view.Source;
        bool gpu = Environment.GetEnvironmentVariable("GPX_SURFACE_PATH") == "gpu";
        // CPU path: PresentedGeneration is set when a window frame paints the surface, so it is the generation that frame drew.
        // GPU path: no public per-frame record of the drawn generation; the newest presented one at frame end is used (upper bound).
        var obs = new Observer(gpu ? () => src.NativePresentedGeneration : () => src.PresentedGeneration);
        window.Inspector = obs;
        Producer? producer = gpu ? null : new Producer(src, hz);
        cx.Spawn(async app =>
        {
            int code = 1;
            string? fail = null;
            try
            {
                var limit = Stopwatch.StartNew();
                if (gpu)
                {
                    while (src.Size.Width == 0 && limit.Elapsed.TotalSeconds < 10) await Task.Delay(20);   // painted once
                    var target = src.TryCreateNativeTarget(out var why);
                    if (target is null) throw new InvalidOperationException("no native surface target: " + (why ?? "no reason given"));
                    producer = new Producer(src, hz, target);
                    limit.Restart();
                }
                while (obs.Shown.Count < warmup && limit.Elapsed.TotalSeconds < 10) await Task.Delay(20);
                if (obs.Shown.Count < warmup) fail = $"warmup: only {obs.Shown.Count} surface updates reached a frame in 10 s (status {src.Status}, {src.LastError})";
                int start = obs.Shown.Count;
                long produced0 = Interlocked.Read(ref producer!.Produced), dropped0 = src.DroppedFrames, frames0 = obs.Frames, beginNull0 = Interlocked.Read(ref producer!.BeginNull);
                ulong presented0 = native.FrameStats.FramesPresented;
                long t0 = Stopwatch.GetTimestamp();
                limit.Restart();
                while (fail is null && obs.Shown.Count < start + frames && limit.Elapsed.TotalSeconds < timeoutS) await Task.Delay(20);
                long t1 = Stopwatch.GetTimestamp();
                producer!.Stop();
                double wallS = Stopwatch.GetElapsedTime(t0, t1).TotalSeconds;
                var shown = obs.Shown.Skip(start).ToList();
                if (fail is null && shown.Count < frames) fail = $"only {shown.Count} of {frames} surface updates reached a frame within {timeoutS} s";
                var latency = new List<double>(); var interval = new List<double>(); long skippedGens = 0;
                for (int i = 0; i < shown.Count; i++)
                {
                    if (producer!.SubmitTicks.TryGetValue(shown[i].Gen, out var sub)) latency.Add(Stopwatch.GetElapsedTime(sub, shown[i].Ticks).TotalMilliseconds);
                    if (i > 0)
                    {
                        interval.Add(Stopwatch.GetElapsedTime(shown[i - 1].Ticks, shown[i].Ticks).TotalMilliseconds);
                        skippedGens += (long)(shown[i].Gen - shown[i - 1].Gen) - 1;
                    }
                }
                List<double> fill; lock (producer!.FillMs) fill = producer!.FillMs.ToList();
                var info = ((IPlatformWindow)native).RendererInfo;
                using var ms = new MemoryStream();
                using (var w = new Utf8JsonWriter(ms))
                {
                    w.WriteStartObject();
                    w.WriteString("bench", "surface"); w.WriteString("app", "Gpx.SurfaceBench");
                    w.WriteBoolean("ok", fail is null);
                    if (fail is not null) w.WriteString("fail_reason", fail);
                    w.WriteString("renderer", info.Renderer); w.WriteString("platform", "macos-appkit");
                    w.WriteStartObject("window");
                    w.WriteNumber("width", window.ViewportSize.Width); w.WriteNumber("height", window.ViewportSize.Height); w.WriteNumber("scale", window.ScaleFactor);
                    w.WriteEndObject();
                    w.WriteStartObject("surface");
                    w.WriteNumber("width_px", src.Size.Width); w.WriteNumber("height_px", src.Size.Height); w.WriteNumber("max_frames_in_flight", src.MaxFramesInFlight);
                    w.WriteString("status", src.Status.ToString());
                    w.WriteString("path", gpu ? $"gpu ({src.NativeTarget?.Backend} native target: render-pass clear + PresentNative)" : "cpu-upload (SurfaceFrame.Submit)");
                    w.WriteEndObject();
                    w.WriteNumber("producer_hz_requested", hz);
                    w.WriteNumber("warmup", warmup); w.WriteNumber("frames", frames);
                    w.WriteNumber("shown_updates", shown.Count);
                    w.WriteNumber("produced", Interlocked.Read(ref producer!.Produced) - produced0);
                    w.WriteNumber("begin_frame_null", Interlocked.Read(ref producer!.BeginNull) - beginNull0);
                    w.WriteNumber("dropped_overtaken", src.DroppedFrames - dropped0);
                    w.WriteNumber("skipped_generations", skippedGens);
                    w.WriteNumber("window_frames", obs.Frames - frames0);
                    w.WriteNumber("frames_presented", (double)(native.FrameStats.FramesPresented - presented0));
                    w.WriteNumber("wall_s", Math.Round(wallS, 3));
                    w.WriteNumber("shown_rate_hz", Math.Round(shown.Count / Math.Max(wallS, 1e-9), 2));
                    if (shown.Count > 0) { w.WriteNumber("first_window_frame", shown[0].Frame); w.WriteNumber("last_window_frame", shown[^1].Frame); }
                    w.WriteString("latency_definition", gpu
                        ? "producer thread after the GPU clear was committed (just before PresentNative) -> end of the first window frame (IWindowInspector.OnFrame) at which that generation was the newest presented one; an upper bound on 'drawn', since core exposes no per-frame record of the drawn native generation; Stopwatch = CLOCK_UPTIME_RAW"
                        : "producer thread after the pixels were written (just before Submit) -> end of the first window frame that drew that generation (IWindowInspector.OnFrame, after the frame was handed to the platform); Stopwatch = CLOCK_UPTIME_RAW");
                    w.WriteString("interval_definition", "time between consecutive window frames that showed a new generation, same clock");
                    Samples(w, "latency_samples_ms", latency);
                    Samples(w, "update_interval_samples_ms", interval);
                    Samples(w, "fill_samples_ms", fill);
                    w.WriteEndObject();
                }
                var json = System.Text.Encoding.UTF8.GetString(ms.ToArray());
                Console.Out.WriteLine("GPX_BENCH_RESULT " + json);
                Console.Out.Flush();
                if (!string.IsNullOrEmpty(outPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
                    File.WriteAllText(outPath, json);
                }
                code = fail is null ? 0 : 1;
            }
            catch (Exception e) { Console.Error.WriteLine($"[surface-bench] failed: {e}"); code = 1; }
            finally { producer?.Stop(); window.Inspector = null; ExitCode = code; app.Quit(); }
        });
    }

    static void Samples(Utf8JsonWriter w, string name, List<double> v)
    {
        w.WriteStartArray(name);
        foreach (var x in v) w.WriteNumberValue(Math.Round(x, 4));
        w.WriteEndArray();
    }
}

static class Program
{
    static int Main()
    {
        Renderers.Register(new WgpuRendererFactory());   // GPX_RENDERER=metal selects A's Metal renderer instead
        var platform = new MacPlatform();
        bool bench = Environment.GetEnvironmentVariable("GPX_BENCH") == "surface";
        Application.New(platform).Run(cx =>
        {
            BenchView? view = null;
            var handle = cx.OpenWindow(new WindowOptions { Title = "Gpx surface bench", Bounds = new Bounds(240, 200, 700, 440) },
                (window, app) => app.New<BenchView>(c => view = new BenchView(c)));
            if (bench) Bench.Run(cx, handle.Window, platform.Windows[^1], view!);
            else
            {
                // Interactive: produce at 60 Hz until the window closes.
                _ = new Producer(view!.Source, 60);
                if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
            }
        });
        return Bench.ExitCode;
    }
}
