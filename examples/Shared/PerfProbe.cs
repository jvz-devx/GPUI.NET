using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text;
using Gpx;

namespace Gpx.Examples;

/// <summary>
/// Scripted performance run inside a real window (GPX_PERF=&lt;workload&gt;; bench/Gpx.BenchRunner perf drives it). Each display
/// frame runs one workload step from <see cref="Window.OnNextFrame(System.Action{Window, App})"/>, so the window draws on every
/// frame the platform gives it. After GPX_PERF_WARMUP frames (default 120) it measures GPX_PERF_FRAMES frames (default 1200), or
/// GPX_PERF_SECONDS seconds when that is set, then quits. On stderr it writes GPX_PERF_START, a GPX_PERF_SAMPLE line every
/// GPX_PERF_SAMPLE_MS (default 1000) with process and managed-heap memory, and GPX_PERF_DONE. The renderer's own GPX_FRAME and
/// GPX_PRESENTED lines (GPX_TRACE_FRAMES=1) carry per-frame CPU, GPU and present times. GPX_PERF_PHASES=1 also attaches an
/// <see cref="IWindowInspector"/> and reports the layout, paint and platform-draw split. The inspector allocates a report per
/// frame, so the runner takes phases in a separate run.
/// </summary>
public sealed class PerfProbe : IWindowInspector
{
    public static string? Workload => Environment.GetEnvironmentVariable("GPX_PERF");

    readonly string _workload;
    readonly int _warmup = Env("GPX_PERF_WARMUP", 120), _frames = Env("GPX_PERF_FRAMES", 1200);
    readonly long _seconds = Env("GPX_PERF_SECONDS", 0), _sampleMs = Env("GPX_PERF_SAMPLE_MS", 1000);
    readonly bool _phases = Environment.GetEnvironmentVariable("GPX_PERF_PHASES") == "1";
    readonly Action<long, Window, App> _step;
    readonly List<(double Layout, double Paint, double PlatformDraw, double Total, bool PaintOnly)> _phaseSamples = [];
    long _tick, _startNs, _nextSampleNs;
    long _allocStart;
    int _gcStart0, _gcStart1, _gcStart2;
    TimeSpan _gcPauseStart;
    bool _done;

    PerfProbe(string workload, Action<long, Window, App> step) { _workload = workload; _step = step; }

    /// <summary>Starts the workload in window; step runs once per frame with the frame index (0-based, warm-up included).</summary>
    public static void Start(string workload, Window window, Action<long, Window, App> step)
    {
        StartGcTrace();
        var probe = new PerfProbe(workload, step);
        if (probe._phases) window.Inspector = probe;
        window.OnNextFrame(probe.Tick);
    }

    /// <summary>Sends synthetic input to the window's platform input path (set by a launcher that can).
    /// Latency workloads inject ctrl-] / ctrl-[ at random 40-140 ms gaps and write GPX_PERF_INJECT with the send time; the first
    /// GPX_FRAME submitted after it is the frame that shows the change (input and frames share the UI thread).</summary>
    public static Func<PlatformInput, DispatchEventResult>? Injector { get; set; }
    static GcTrace? s_gcTrace;

    static void StartGcTrace()
    {
        if (Environment.GetEnvironmentVariable("GPX_PERF_GCTRACE") == "1") s_gcTrace ??= new GcTrace();
    }

    /// <summary>Injects ctrl-] / ctrl-[ while <paramref name="running"/> is true.</summary>
    public static void StartInjection(App app, Func<bool> running)
    {
        if (Injector is not { } inject) { Emit("GPX_PERF_INJECT_UNAVAILABLE", "\"reason\":\"no injector on this launcher\""); return; }
        app.Spawn(async _ =>
        {
            var rng = new Random(1234);
            bool widen = true;
            while (running())
            {
                await Task.Delay(rng.Next(40, 140));
                if (!running()) break;
                var key = new Keystroke(new Modifiers(Control: true), widen ? "]" : "[");
                long t = NowNs();
                var r = inject(new KeyDownEvent(key));
                inject(new KeyUpEvent(key));
                widen = !widen;
                Emit("GPX_PERF_INJECT", $"\"t_ns\":{t},\"handled\":{(r.Propagate ? "false" : "true")}");
            }
        });
    }

    /// <summary>GPX_PERF=latency: no animation; injects input for GPX_PERF_SECONDS (default 20), then quits.</summary>
    public static void StartLatencyIdle(Window window, App app)
    {
        StartGcTrace();
        long seconds = Env("GPX_PERF_SECONDS", 20);
        long start = NowNs();
        bool running = true;
        Emit("GPX_PERF_START", $"\"workload\":\"latency\",\"uptime_ns\":{start},\"frame\":{window.FrameCount},\"renderer\":\"{window.RendererName}\"");
        long frame0 = window.FrameCount;
        StartInjection(app, () => running);
        app.Spawn(async app =>
        {
            await app.BackgroundExecutor.Timer(TimeSpan.FromSeconds(seconds));
            running = false;
            await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(200));
            Sample(window, app, NowNs());
            Emit("GPX_PERF_DONE", $"\"workload\":\"latency\",\"uptime_ns\":{NowNs()},\"elapsed_ns\":{NowNs() - start},\"frames_drawn\":{window.FrameCount - frame0}");
            s_gcTrace?.Report();
            app.Quit();
        });
    }

    /// <summary>GPX_PERF_GCTRACE=1 (JIT builds; Native AOT has no runtime EventSource): GC starts by generation and reason, and
    /// AllocationTick samples (~100 KB each) by type and kind, written as GPX_PERF_GC at the end.</summary>
    sealed class GcTrace : EventListener
    {
        readonly object _lock = new();
        readonly Dictionary<string, int> _gcs = new();
        readonly Dictionary<string, (long Bytes, int Ticks)> _types = new();

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.Payload is null || e.PayloadNames is null) return;
            var names = e.PayloadNames;
            var payload = e.Payload;
            object? P(string n) { int i = names.IndexOf(n); return i >= 0 ? payload[i] : null; }
            if (e.EventName?.StartsWith("GCStart", StringComparison.Ordinal) == true)
            {
                string k = $"gen{P("Depth")} reason{P("Reason")} type{P("Type")}";
                lock (_lock) _gcs[k] = _gcs.GetValueOrDefault(k) + 1;
            }
            else if (e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) == true)
            {
                long bytes = Convert.ToInt64(P("AllocationAmount64") ?? P("AllocationAmount") ?? 0L, CultureInfo.InvariantCulture);
                string k = $"{P("TypeName")} kind{P("AllocationKind")}";
                lock (_lock) { var v = _types.GetValueOrDefault(k); _types[k] = (v.Bytes + bytes, v.Ticks + 1); }
            }
        }

        public void Report()
        {
            lock (_lock)
            {
                var sb = new StringBuilder("\"gc_starts\":{");
                sb.Append(string.Join(",", _gcs.OrderBy(k => k.Key).Select(k => $"\"{k.Key}\":{k.Value}")));
                sb.Append("},\"alloc_ticks\":[");
                sb.Append(string.Join(",", _types.OrderByDescending(k => k.Value.Bytes).Take(40)
                    .Select(k => $"{{\"type\":\"{k.Key.Replace("\"", "'")}\",\"bytes\":{k.Value.Bytes},\"ticks\":{k.Value.Ticks}}}")));
                sb.Append(']');
                Emit("GPX_PERF_GC", sb.ToString());
            }
        }
    }

    /// <summary>GPX_PERF=idle: requests no frames; samples memory every GPX_PERF_SAMPLE_MS for GPX_PERF_SECONDS (default 10), then quits.</summary>
    public static void StartIdle(Window window, App app)
    {
        long seconds = Env("GPX_PERF_SECONDS", 10), sampleMs = Env("GPX_PERF_SAMPLE_MS", 1000);
        app.Spawn(async app =>
        {
            long start = NowNs();
            Emit("GPX_PERF_START", $"\"workload\":\"idle\",\"uptime_ns\":{start},\"frame\":{window.FrameCount},\"renderer\":\"{window.RendererName}\"");
            long frame0 = window.FrameCount;
            while (NowNs() - start < seconds * 1_000_000_000)
            {
                Sample(window, app, NowNs());
                await Task.Delay(TimeSpan.FromMilliseconds(sampleMs));
            }
            Sample(window, app, NowNs());
            Emit("GPX_PERF_DONE", $"\"workload\":\"idle\",\"uptime_ns\":{NowNs()},\"elapsed_ns\":{NowNs() - start},\"frames_drawn\":{window.FrameCount - frame0}");
            app.Quit();
        });
    }

    public bool CaptureNodes => false;

    public void OnFrame(Window window, FrameReport r)
    {
        if (_startNs != 0 && !_done) _phaseSamples.Add((r.LayoutMs, r.PaintMs, r.PlatformDrawMs, r.TotalMs, r.PaintOnly));
    }

    void Tick(Window window, App app)
    {
        long now = NowNs();
        if (_tick == _warmup)
        {
            _startNs = now;
            _nextSampleNs = now;
            _allocStart = GC.GetTotalAllocatedBytes();
            (_gcStart0, _gcStart1, _gcStart2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
            _gcPauseStart = GC.GetTotalPauseDuration();
            Emit("GPX_PERF_START", $"\"workload\":\"{_workload}\",\"uptime_ns\":{now},\"frame\":{window.FrameCount},\"renderer\":\"{window.RendererName}\"");
        }
        if (_startNs != 0 && now >= _nextSampleNs)
        {
            Sample(window, app, now);
            _nextSampleNs = now + _sampleMs * 1_000_000;
        }
        _step(_tick, window, app);
        _tick++;
        bool finished = _startNs != 0 && (_seconds > 0 ? now - _startNs >= _seconds * 1_000_000_000 : _tick - _warmup >= _frames);
        if (!finished) { window.OnNextFrame(Tick); return; }
        _done = true;
        Sample(window, app, now);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"\"workload\":\"{_workload}\",\"uptime_ns\":{now},\"elapsed_ns\":{now - _startNs},\"steps\":{_tick - _warmup}");
        sb.Append(CultureInfo.InvariantCulture, $",\"frame\":{window.FrameCount},\"allocated_bytes\":{GC.GetTotalAllocatedBytes() - _allocStart}");
        sb.Append(CultureInfo.InvariantCulture, $",\"gc0\":{GC.CollectionCount(0) - _gcStart0},\"gc1\":{GC.CollectionCount(1) - _gcStart1},\"gc2\":{GC.CollectionCount(2) - _gcStart2}");
        sb.Append(CultureInfo.InvariantCulture, $",\"gc_pause_ms\":{(GC.GetTotalPauseDuration() - _gcPauseStart).TotalMilliseconds:F3}");
        if (_phases) AppendPhases(sb);
        Emit("GPX_PERF_DONE", sb.ToString());
        s_gcTrace?.Report();
        app.Quit();
    }

    void AppendPhases(StringBuilder sb)
    {
        var full = _phaseSamples.Where(p => !p.PaintOnly).ToList();
        sb.Append(CultureInfo.InvariantCulture, $",\"phase_frames\":{_phaseSamples.Count},\"paint_only_frames\":{_phaseSamples.Count - full.Count}");
        void Add(string name, IEnumerable<double> values)
        {
            var s = Summary.Of(values.ToList());
            sb.Append(CultureInfo.InvariantCulture, $",\"{name}\":{{\"mean\":{s.Mean:F4},\"p50\":{s.P50:F4},\"p95\":{s.P95:F4},\"p99\":{s.P99:F4},\"max\":{s.Max:F4}}}");
        }
        Add("layout_ms", full.Select(p => p.Layout));
        Add("paint_ms", _phaseSamples.Select(p => p.Paint));
        Add("platform_draw_ms", _phaseSamples.Select(p => p.PlatformDraw));
        Add("window_draw_ms", _phaseSamples.Select(p => p.Total));
    }

    static void Sample(Window window, App app, long now)
    {
        var gc = GC.GetGCMemoryInfo();
        using var self = Process.GetCurrentProcess();
        Emit("GPX_PERF_SAMPLE", string.Create(CultureInfo.InvariantCulture,
            $"\"uptime_ns\":{now},\"frame\":{window.FrameCount},\"working_set\":{Environment.WorkingSet},\"private_bytes\":{self.PrivateMemorySize64}," +
            $"\"managed_heap\":{gc.HeapSizeBytes},\"managed_live\":{GC.GetTotalMemory(false)},\"committed\":{gc.TotalCommittedBytes}," +
            $"\"allocated\":{GC.GetTotalAllocatedBytes()},\"gc2\":{GC.CollectionCount(2)},\"threads\":{self.Threads.Count}," +
            $"\"handles\":{self.HandleCount},\"windows\":{app.Windows.Count}"));
    }

    static void Emit(string tag, string body)
    {
        Console.Error.WriteLine(tag + " {" + body + "}");
        Console.Error.Flush();
    }

    static long NowNs() => (long)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency));

    static int Env(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
