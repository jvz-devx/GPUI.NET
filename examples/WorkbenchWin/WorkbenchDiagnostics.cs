// Workbench on Windows. Records what a Windows run of the Workbench actually got, as JSON + a log next to the exe.
//   JSON : <exe dir>\workbench-diag.json  (override: --diag <path> or GPX_DIAG_OUT; off for normal runs: GPX_DIAG=0)
//   log  : same name with .log (timestamped [diag] lines; run.cmd additionally captures stdout/stderr in workbench-run.log)
//   Nothing is written outside the JSON's directory (no %TEMP% fallback).
//   --self-test / GPX_SELFTEST=1 (as the Mac app; also --diag-smoke / GPX_DIAG_SMOKE=1): unattended automation (WorkbenchAutomation.cs), then exit. Hard bound: a watchdog thread
//   writes the partial JSON and calls Environment.Exit(4) after --diag-timeout <s> / GPX_DIAG_TIMEOUT_S (default 110, max 120).
// Exit codes (smoke): 0 every non-informational check passed; 1 a check failed or the soft timeout hit; 3 fatal error; 4 hard watchdog.
// Hand-written with Utf8JsonWriter (no reflection serialization: Native AOT safe). State is guarded by one lock because the
// watchdog thread may serialize while the UI thread is stuck.
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Gpx;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Testing;

namespace WorkbenchExample;

[SupportedOSPlatform("windows")]
sealed class WorkbenchDiagnostics
{
    sealed record Check(string Name, string Category, bool Ok, string Detail, bool Informational, double AtMs);
    sealed record ResizeEvent(double AtMs, float LogicalW, float LogicalH, float Scale, int DeviceW, int DeviceH, uint Dpi);

    readonly object _gate = new();
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly DateTime _startUtc = DateTime.UtcNow;
    readonly string? _path, _logPath;
    readonly List<Check> _checks = [];
    readonly List<(string Label, double AtMs, string WindowJson)> _snapshots = [];
    readonly List<ResizeEvent> _resizes = [];
    readonly List<(string Key, string RawJson)> _facts = [];
    readonly List<(string Where, string Text, double AtMs)> _exceptions = [];
    readonly List<string> _notes = [];
    int _resizeCount;
    double? _firstFrameMs;
    long _drawsAtFirstFrame;
    WindowsPlatform? _platform;
    Window? _window;
    Subscription? _boundsSubscription;
    SynchronizationContext? _ui;
    App? _app;
    string? _fatal;
    string _phase = "starting";
    bool _finished, _writePending;
    double _lastWriteMs = -1e9;

    public bool Smoke { get; }
    public TimeSpan HardTimeout { get; } = TimeSpan.FromSeconds(110);
    public int ExitCode { get; private set; }
    public string? FilePath => _path;
    public string? Directory => _path is null ? null : Path.GetDirectoryName(_path);
    public double Ms => _clock.Elapsed.TotalMilliseconds;

    public WorkbenchDiagnostics(string[] args)
    {
        string? path = Environment.GetEnvironmentVariable("GPX_DIAG_OUT");
        Smoke = Environment.GetEnvironmentVariable("GPX_DIAG_SMOKE") == "1" || Environment.GetEnvironmentVariable("GPX_SELFTEST") == "1";
        double timeoutS = double.TryParse(Environment.GetEnvironmentVariable("GPX_DIAG_TIMEOUT_S"), NumberStyles.Float, CultureInfo.InvariantCulture, out var envS) ? envS : 110;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--diag" && i + 1 < args.Length) path = args[++i];
            else if (args[i] is "--diag-smoke" or "--self-test") Smoke = true;
            else if (args[i] == "--diag-timeout" && i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) timeoutS = s;
        }
        HardTimeout = TimeSpan.FromSeconds(Math.Clamp(timeoutS, 20, 120));
        if (Environment.GetEnvironmentVariable("GPX_DIAG") == "0" && !Smoke) return;
        _path = Path.GetFullPath(path ?? Path.Combine(AppContext.BaseDirectory, "workbench-diag.json"));
        _logPath = Path.ChangeExtension(_path, ".log");
        try { System.IO.Directory.CreateDirectory(Path.GetDirectoryName(_path)!); File.WriteAllText(_logPath, ""); } catch (Exception e) { Console.Error.WriteLine("[diag] cannot write log: " + e.Message); }
        Log($"diag json {_path}; log {_logPath}; smoke={Smoke}; hard timeout {HardTimeout.TotalSeconds:F0} s; pid {Environment.ProcessId}");
        Write();
        if (Smoke) StartWatchdog();
    }

    void StartWatchdog()
    {
        var t = new Thread(() =>
        {
            Thread.Sleep(HardTimeout);
            lock (_gate)
            {
                if (_finished) return;
                _phase = $"watchdog: hard timeout after {HardTimeout.TotalSeconds:F0} s (partial results; last phase before: {_phase})";
                _checks.Add(new Check("watchdog:finished-in-time", "run", false, _phase, false, Ms));
                ExitCode = 4;
                _finished = true;
            }
            Log("WATCHDOG: " + _phase + " -> Environment.Exit(4)");
            Write();
            Environment.Exit(4);
        }) { IsBackground = true, Name = "gpx-diag-watchdog" };
        t.Start();
    }

    public void Log(string message)
    {
        var line = $"{DateTime.UtcNow:HH:mm:ss.fff} +{Ms / 1000:F3}s {message}";
        Console.Error.WriteLine("[diag] " + line);
        if (_logPath is null) return;
        lock (_gate) { try { File.AppendAllText(_logPath, line + Environment.NewLine); } catch { } }
    }

    public void Phase(string phase) { lock (_gate) _phase = phase; Log("phase: " + phase); Write(); }

    public void Platform(WindowsPlatform platform) { _platform = platform; Phase("platform created"); }

    public void Attach(App cx, Window window)
    {
        _app = cx; _window = window;
        _ui = SynchronizationContext.Current;   // the UI thread's context inside Application.Run: WriteSoon posts through it
        // Every bounds change (resize, move, DPI change) is recorded with the size and scale Gpx.Window then reports.
        _boundsSubscription = window.ObserveBounds((w, _) =>
        {
            var size = w.ViewportSize; var scale = w.ScaleFactor;
            var d = NativeFacts.DevicePixelSize(w);
            lock (_gate)
            {
                _resizeCount++;
                _resizes.Add(new ResizeEvent(Ms, size.Width, size.Height, scale, d.Width, d.Height, NativeFacts.Dpi(w)));
                if (_resizes.Count > 64) _resizes.RemoveAt(0);
            }
            WriteSoon();
        });
        Phase("window opened");
        Snapshot("opened");
        window.OnNextFrame((_, _) =>
        {
            long draws = NativeFacts.DrawCount(window);
            lock (_gate) { _firstFrameMs = Ms; _drawsAtFirstFrame = draws; }
            Log($"first frame callback at {Ms:F0} ms (DrawCount {draws})");
            Snapshot("first-frame");
        });
    }

    public void Add(string category, string name, bool ok, string detail, bool informational = false)
    {
        lock (_gate) _checks.Add(new Check(name, category, ok, detail, informational, Ms));
        Log($"{(ok ? "PASS" : informational ? "INFO" : "FAIL")} [{category}] {name}: {detail}");
        WriteSoon();
    }

    public void Fact(string key, string? value) => Raw(key, value is null ? "null" : JsonSerializerQuote(value));
    public void Fact(string key, double value) => Raw(key, value.ToString("R", CultureInfo.InvariantCulture));
    public void Fact(string key, bool value) => Raw(key, value ? "true" : "false");
    public void Raw(string key, string rawJson) { lock (_gate) { _facts.RemoveAll(f => f.Key == key); _facts.Add((key, rawJson)); } }

    static string JsonSerializerQuote(string s)
    {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms)) j.WriteStringValue(s);
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Exception(string where, Exception? e)
    {
        lock (_gate) _exceptions.Add((where, e?.ToString() ?? "(null)", Ms));
        Log("EXCEPTION " + where + ": " + e?.GetType().Name + ": " + e?.Message);
        WriteSoon();
    }

    public void Note(string note) { lock (_gate) _notes.Add(note); Log("note: " + note); }

    public void Fatal(string where, Exception? e)
    {
        lock (_gate) { _fatal = where + ": " + (e?.ToString() ?? "(no exception object)"); if (ExitCode == 0) ExitCode = 3; }
        Log("FATAL " + _fatal);
        Write();
    }

    public void Finish(string reason)
    {
        lock (_gate)
        {
            if (_finished) return;
            _finished = true;
            _phase = "finished: " + reason;
        }
        if (_window is not null) Snapshot("final");
        lock (_gate)
        {
            if (Smoke && ExitCode == 0 && (_checks.Count == 0 || _checks.Exists(c => !c.Ok && !c.Informational))) ExitCode = 1;
        }
        Log($"finished: {reason}; exit code {ExitCode}; checks {_checks.Count(c => c.Ok)} pass / {_checks.Count(c => !c.Ok && !c.Informational)} fail / {_checks.Count(c => !c.Ok && c.Informational)} info");
        Write();
    }

    public static bool SoftwareOrWarp(RendererInfo ri) =>
        ri.IsSoftware || ri.Adapter.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) || ri.DeviceType.Equals("Cpu", StringComparison.OrdinalIgnoreCase);

    public static string Describe(RendererInfo i) =>
        $"renderer={i.Renderer} backend={i.Backend} adapter='{i.Adapter}' device_type={i.DeviceType} software={i.IsSoftware} driver='{i.Driver}'";

    public void Snapshot(string label)
    {
        if (_window is null) return;
        string json;
        try { json = WindowJson(_window); }
        catch (Exception e) { Exception("snapshot " + label, e); return; }
        lock (_gate)
        {
            _snapshots.Add((label, Ms, json));
            if (_snapshots.Count > 40) _snapshots.RemoveAt(2);
        }
        Write();
    }

    static string WindowJson(Window n)
    {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms))
        {
            var ri = n.RendererInfo;
            j.WriteStartObject();
            j.WriteString("hwnd", "0x" + NativeFacts.Hwnd(n).ToString("X"));
            j.WriteStartObject("renderer_info");
            j.WriteString("renderer", ri.Renderer); j.WriteString("backend", ri.Backend); j.WriteString("adapter", ri.Adapter);
            j.WriteString("device_type", ri.DeviceType); j.WriteBoolean("is_software", ri.IsSoftware); j.WriteString("driver", ri.Driver);
            j.WriteEndObject();
            j.WriteString("renderer_fallback_reason", WindowsWindowSimulation.GetRendererFallbackReason(n));
            j.WriteBoolean("backend_is_dx12", ri.Backend == "Dx12");
            j.WriteBoolean("software_or_warp", SoftwareOrWarp(ri));
            j.WriteNumber("dpi", NativeFacts.Dpi(n));
            j.WriteNumber("scale_factor", n.ScaleFactor);
            var d = NativeFacts.DevicePixelSize(n); var c = NativeFacts.ClientLogicalSize(n);
            j.WriteStartObject("client_device_px"); j.WriteNumber("w", d.Width); j.WriteNumber("h", d.Height); j.WriteEndObject();
            j.WriteStartObject("client_logical"); j.WriteNumber("w", c.Width); j.WriteNumber("h", c.Height); j.WriteEndObject();
            j.WriteStartObject("gpx_viewport_logical"); j.WriteNumber("w", n.ViewportSize.Width); j.WriteNumber("h", n.ViewportSize.Height); j.WriteEndObject();
            j.WriteNumber("gpx_scale_factor", n.ScaleFactor);
            j.WriteBoolean("is_maximized", n.IsMaximized);
            j.WriteBoolean("is_minimized", n.IsMinimized);
            j.WriteBoolean("is_active", n.IsActive);
            j.WriteNumber("draw_count", NativeFacts.DrawCount(n));
            j.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    void WriteSoon()
    {
        if (Ms - _lastWriteMs >= 250) { Write(); return; }
        if (_writePending || _ui is null) return;
        _writePending = true;
        var ui = _ui;
        _ = Task.Delay(250).ContinueWith(_ => ui.Post(_ => { _writePending = false; Write(); }, null), TaskScheduler.Default);
    }

    public void Write()
    {
        if (_path is null) return;
        lock (_gate)
        {
            try
            {
                var bytes = Build();
                var tmp = _path + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, _path, overwrite: true);
                _lastWriteMs = Ms;
            }
            catch (Exception e) { Console.Error.WriteLine("[diag] write failed: " + e.Message); }
        }
    }

    static string Meta(string key)
    {
        foreach (var a in typeof(WorkbenchDiagnostics).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            if (a.Key == key) return a.Value ?? "";
        return "";
    }

    byte[] Build()
    {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            j.WriteStartObject();
            j.WriteString("tool", "Workbench diagnostics (lane2 WorkbenchWin launcher, NOT in M1)");
            j.WriteNumber("schema", 2);
            j.WriteString("phase", _phase);
            j.WriteBoolean("smoke", Smoke);
            j.WriteNumber("hard_timeout_s", HardTimeout.TotalSeconds);
            j.WriteString("utc_start", _startUtc.ToString("O"));
            j.WriteString("utc_written", DateTime.UtcNow.ToString("O"));
            j.WriteNumber("elapsed_ms", Math.Round(Ms, 1));
            j.WriteString("command", Environment.CommandLine);
            j.WriteNumber("pid", Environment.ProcessId);
            j.WriteString("log_file", _logPath);
            j.WriteString("mode", RuntimeFeature.IsDynamicCodeSupported ? "jit" : "aot");
            j.WriteBoolean("is_dynamic_code_supported", RuntimeFeature.IsDynamicCodeSupported);
            j.WritePropertyName("environment");
            j.WriteRawValue(WindowsEnvironment.Json());   // includes execution_mode
            j.WriteStartObject("os_build");
            j.WriteString("os_version", Environment.OSVersion.Version.ToString());
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                    foreach (var name in new[] { "ProductName", "DisplayVersion", "EditionID", "CurrentBuild", "UBR", "BuildLabEx" })
                        j.WriteString(name, k?.GetValue(name)?.ToString());
                }
                catch (Exception e) { j.WriteString("registry_error", e.Message); }
            }
            j.WriteEndObject();
            j.WriteStartObject("build");
            j.WriteString("host", Meta("GpxBuildHost"));
            j.WriteString("launcher", Meta("GpxLauncher"));
            j.WriteString("note", OperatingSystem.IsWindows() && !Meta("GpxBuildHost").Contains("Windows", StringComparison.OrdinalIgnoreCase)
                ? "cross-compiled on another OS, executed on this machine" : "built and executed on this OS");
            j.WriteEndObject();
            j.WriteString("renderer_override", Renderers.EnvironmentOverride);
            j.WriteString("private_clipboard", Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME"));
            if (_platform is not null)
            {
                j.WriteStartObject("platform");
                j.WriteString("name", _platform.Name);
                foreach (var (key, value) in _platform.DesktopFacts()) j.WriteString(key, value);   // dpi_awareness, drag_drop_mode, ...
                j.WriteEndObject();
            }
            if (_app is not null)
            {
                try
                {
                    var a = _app.Diagnostics;
                    j.WriteStartObject("app");
                    j.WriteNumber("live_entities", a.LiveEntities); j.WriteNumber("open_windows", a.OpenWindows);
                    j.WriteEndObject();
                }
                catch (Exception e) { j.WriteString("app_error", e.Message); }
            }
            j.WriteStartObject("frames");
            j.WriteString("note", "first_frame_callback_ms: Window.OnNextFrame callback after the window opened, ms since process start of the recorder; draw_count: WindowsWindowSimulation.GetFrameMetrics(window).DrawCount (frames drawn and presented)");
            if (_firstFrameMs is { } ff) j.WriteNumber("first_frame_callback_ms", Math.Round(ff, 1)); else j.WriteNull("first_frame_callback_ms");
            j.WriteNumber("draw_count_at_first_frame_callback", _drawsAtFirstFrame);
            j.WriteNumber("draw_count_now", _window is null ? 0 : NativeFacts.DrawCount(_window));
            j.WriteEndObject();
            j.WriteStartArray("windows");
            if (_window is not null) { try { j.WriteRawValue(WindowJson(_window)); } catch (Exception e) { j.WriteStringValue("window snapshot failed: " + e.Message); } }
            j.WriteEndArray();
            j.WriteStartObject("facts");
            foreach (var (k, v) in _facts) { j.WritePropertyName(k); j.WriteRawValue(v); }
            j.WriteEndObject();
            j.WriteNumber("resize_event_count", _resizeCount);
            j.WriteStartArray("resize_events");
            foreach (var r in _resizes)
            {
                j.WriteStartObject();
                j.WriteNumber("at_ms", Math.Round(r.AtMs, 1)); j.WriteNumber("logical_w", r.LogicalW); j.WriteNumber("logical_h", r.LogicalH);
                j.WriteNumber("scale", r.Scale); j.WriteNumber("device_w", r.DeviceW); j.WriteNumber("device_h", r.DeviceH); j.WriteNumber("dpi", r.Dpi);
                j.WriteEndObject();
            }
            j.WriteEndArray();
            j.WriteStartArray("snapshots");
            foreach (var s in _snapshots)
            {
                j.WriteStartObject();
                j.WriteString("label", s.Label); j.WriteNumber("at_ms", Math.Round(s.AtMs, 1));
                j.WritePropertyName("window"); j.WriteRawValue(s.WindowJson);
                j.WriteEndObject();
            }
            j.WriteEndArray();
            j.WriteStartObject("summary");
            j.WriteNumber("pass", _checks.Count(c => c.Ok));
            j.WriteNumber("fail", _checks.Count(c => !c.Ok && !c.Informational));
            j.WriteNumber("info", _checks.Count(c => !c.Ok && c.Informational));
            j.WriteEndObject();
            j.WriteStartArray("checks");
            foreach (var c in _checks)
            {
                j.WriteStartObject();
                j.WriteString("category", c.Category); j.WriteString("name", c.Name);
                j.WriteString("status", c.Ok ? "pass" : c.Informational ? "info" : "fail");
                j.WriteString("detail", c.Detail); j.WriteNumber("at_ms", Math.Round(c.AtMs, 1));
                j.WriteEndObject();
            }
            j.WriteEndArray();
            j.WriteStartArray("exceptions");
            foreach (var (where, text, at) in _exceptions) { j.WriteStartObject(); j.WriteString("where", where); j.WriteNumber("at_ms", Math.Round(at, 1)); j.WriteString("exception", text); j.WriteEndObject(); }
            j.WriteEndArray();
            j.WriteStartArray("notes"); foreach (var n in _notes) j.WriteStringValue(n); j.WriteEndArray();
            j.WriteString("fatal", _fatal);
            j.WriteNumber("exit_code", ExitCode);
            j.WriteEndObject();
        }
        return ms.ToArray();
    }
}

/// <summary>Windows-only facts about the native window, read through public API only (this sample has no friend access to
/// Gpx.Platform.Windows): the HWND and frame metrics from WindowsWindowSimulation, the DPI from the scale factor.</summary>
[SupportedOSPlatform("windows")]
static class NativeFacts
{
    public static nint Hwnd(Window window) => WindowsWindowSimulation.GetHwnd(window);
    public static uint Dpi(Window window) => (uint)MathF.Round(window.ScaleFactor * 96f);
    public static long DrawCount(Window window) => WindowsWindowSimulation.GetFrameMetrics(window).DrawCount;
    public static IntSize DevicePixelSize(Window window) => WindowsWindowSimulation.GetFrameMetrics(window).DevicePixelSize;
    /// <summary>The Win32 client area in logical px (device px / scale), measured independently of Gpx.Window.ViewportSize.</summary>
    public static Size ClientLogicalSize(Window window)
    {
        var d = DevicePixelSize(window);
        return new Size(d.Width / window.ScaleFactor, d.Height / window.ScaleFactor);
    }
}
