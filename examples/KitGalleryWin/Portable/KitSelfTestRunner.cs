// KitGallery self-test on Windows, Linux and headless: evidence + exit codes. Platform-neutral counterpart of
// examples/Shared/SelfTestRunner.cs (that one is macOS-only: AppKit injection, MacPlatform counters). Shared by KitGalleryWin,
// KitGalleryLinux and the headless host (linked).
// Exit codes: 0 every check passed; 1 a check failed or the soft deadline hit; 3 fatal error (platform or window could not start);
// 4 hard watchdog (the UI thread stopped responding: partial evidence written, process exited).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Gpx;
using Gpx.Examples;

namespace KitGalleryExample;

sealed class KitSelfTestRunner
{
    public sealed record Step(string Name, bool Ok, string Detail, double AtMs);
    public sealed record PixelProbe(string Name, int X, int Y, uint ExpectRgb, int Tolerance)
    {
        public Rgba Actual { get; set; }
        public bool Ok { get; set; }
    }
    sealed record CaptureRecord(string Name, string File, int Width, int Height, int DistinctColors, IReadOnlyList<PixelProbe> Probes);

    readonly object _gate = new();
    readonly string _app, _platform;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly DateTime _startedUtc = DateTime.UtcNow;
    readonly List<Step> _steps = [];
    readonly List<(string Name, string Reason)> _notChecked = [];
    readonly List<CaptureRecord> _captures = [];
    readonly List<(string Key, string Value)> _facts = [];
    string _driver = "", _injection = "";
    string? _fatal;
    bool _finished;

    public string OutDir { get; }
    public TimeSpan Timeout { get; }
    public int ExitCode { get; private set; } = 1;
    bool AllOk => _steps.Count > 0 && _steps.TrueForAll(s => s.Ok) && _fatal is null;

    public static bool Requested(string[] args) =>
        Environment.GetEnvironmentVariable("GPX_SELFTEST") == "1" || args.Contains("--self-test");
    public static bool NoActivate => Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1";

    /// <summary>--out DIR (or GPX_SELFTEST_OUT; default artifacts/selftest/&lt;app&gt;), --timeout SECONDS (default 90, 20..600).
    /// Starts a hard watchdog thread right away: Timeout + 20 s after start it writes what it has and exits with 4.</summary>
    public KitSelfTestRunner(string app, string platform, string[] args)
    {
        _app = app; _platform = platform;
        string? outDir = Environment.GetEnvironmentVariable("GPX_SELFTEST_OUT");
        double secs = 90;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--out") outDir = args[i + 1];
            else if (args[i] == "--timeout" && double.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out var s)) secs = Math.Clamp(s, 20, 600);
        }
        Timeout = TimeSpan.FromSeconds(secs);
        OutDir = Path.GetFullPath(outDir ?? Path.Combine("artifacts", "selftest", app));
        Directory.CreateDirectory(OutDir);
        Fact("os", RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture);
        Fact("process", $"pid {Environment.ProcessId}, {(RuntimeFeature() ? "Native AOT" : "JIT")}, .NET {Environment.Version}");
        foreach (var k in new[] { "GPX_RENDERER", "GPX_NO_ACTIVATE", "GPX_LINUX_IME", "GPX_X11_SCALE_FACTOR", "DISPLAY", "WAYLAND_DISPLAY" })
            if (Environment.GetEnvironmentVariable(k) is { } v) Fact("env_" + k, v);
        var hard = new Thread(() =>
        {
            Thread.Sleep(Timeout + TimeSpan.FromSeconds(20));
            lock (_gate) { if (_finished) return; _fatal ??= $"hard watchdog: the self-test did not finish within {(Timeout + TimeSpan.FromSeconds(20)).TotalSeconds:F0} s"; _finished = true; ExitCode = 4; }
            TryWrite(); Console.Error.WriteLine("[selftest] " + _fatal); Environment.Exit(4);
        }) { IsBackground = true, Name = "kitgallery-selftest-watchdog" };
        hard.Start();
    }

    static bool RuntimeFeature() => !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;

    public void Driver(IKitDriver d) { _driver = d.Name; _injection = d.Injection; }
    public void Fact(string key, string? value) { lock (_gate) _facts.Add((key, value ?? "")); }

    public bool Check(string name, bool ok, string detail)
    {
        lock (_gate) _steps.Add(new Step(name, ok, detail, _clock.Elapsed.TotalMilliseconds));
        Console.Error.WriteLine($"[selftest] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
        return ok;
    }

    /// <summary>A step this platform or run cannot check (no private clipboard, no native accessibility client). Listed under
    /// "not_checked"; it is neither a pass nor a failure.</summary>
    public void NotChecked(string name, string reason)
    {
        lock (_gate) _notChecked.Add((name, reason));
        Console.Error.WriteLine($"[selftest] NOT CHECKED {name}: {reason}");
    }

    /// <summary>Fatal error before or outside the steps: evidence is written with exit code 3.</summary>
    public void Fatal(string where, Exception? e)
    {
        lock (_gate) { if (_finished) return; _fatal = $"{where}: {e?.GetType().Name}: {e?.Message}"; }
        Console.Error.WriteLine("[selftest] FATAL " + _fatal + Environment.NewLine + e);
        lock (_gate) { _finished = true; ExitCode = 3; }
        TryWrite();
    }

    /// <summary>Runs body on the UI thread (continuations resume there). A real-time soft deadline (Timeout) records a failed
    /// "timeout" step and quits; the hard watchdog (Timeout + 20 s) covers a blocked UI thread.</summary>
    public void Start(App cx, Func<App, Task> body)
    {
        // Called on the UI thread inside Application.Run, whose SynchronizationContext posts to the main thread.
        var main = SynchronizationContext.Current ?? throw new InvalidOperationException("Start must run on the UI thread");
        var soft = new Thread(() =>
        {
            Thread.Sleep(Timeout);
            main.Post(_ =>
            {
                if (_finished) return;
                Check("timeout", false, $"self-test did not finish within {Timeout.TotalSeconds:F0} s");
                Finish(cx);
            }, null);
        }) { IsBackground = true, Name = "kitgallery-selftest-deadline" };
        soft.Start();
        cx.Spawn(async app =>
        {
            try { await body(app); }
            catch (Exception e) { Check("exception", false, e.ToString()); }
            finally { Finish(app); }
        });
    }

    /// <summary>Waits until the window has drawn n more frames (or ~1 s per frame passes: an unfocused window may not tick).</summary>
    public static async Task Frames(Window window, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.OnNextFrame((_, _) => tcs.TrySetResult());
            await Task.WhenAny(tcs.Task, Task.Delay(1000));
        }
    }

    /// <summary>Reads back the last presented frame (Window.CaptureFrame), writes a PNG and evaluates pixel probes (device px).</summary>
    public void Capture(string name, Window window, params PixelProbe[] probes)
    {
        var img = window.CaptureFrame();
        if (img is null) { Check($"capture:{name}", false, "CaptureFrame returned null (renderer without read-back)"); return; }
        var file = $"{name}.png";
        PngWriter.Write(Path.Combine(OutDir, file), img);
        foreach (var p in probes)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= img.Width || p.Y >= img.Height) { p.Ok = false; continue; }
            p.Actual = img.GetPixel(p.X, p.Y);
            p.Ok = Near(p.Actual, p.ExpectRgb, p.Tolerance);
        }
        var rec = new CaptureRecord(name, file, img.Width, img.Height, DistinctColors(img), probes);
        lock (_gate) _captures.Add(rec);
        Check($"capture:{name}", probes.All(p => p.Ok) && rec.DistinctColors > 1, $"{img.Width}x{img.Height}, {rec.DistinctColors} distinct colours (sampled); probes: " +
            string.Join(", ", probes.Select(p => $"{p.Name}@{p.X},{p.Y} want {Hex(p.ExpectRgb)} got {Hex(p.Actual)} {(p.Ok ? "ok" : "FAIL")}")));
    }

    public static bool Near(Rgba c, uint rgb, int tol)
    {
        int r = (int)MathF.Round(c.R * 255), g = (int)MathF.Round(c.G * 255), b = (int)MathF.Round(c.B * 255);
        return Math.Abs(r - (int)((rgb >> 16) & 0xFF)) <= tol && Math.Abs(g - (int)((rgb >> 8) & 0xFF)) <= tol && Math.Abs(b - (int)(rgb & 0xFF)) <= tol;
    }
    static string Hex(uint rgb) => $"#{rgb:x6}";
    static string Hex(Rgba c) => $"#{(int)MathF.Round(c.R * 255):x2}{(int)MathF.Round(c.G * 255):x2}{(int)MathF.Round(c.B * 255):x2}";

    static int DistinctColors(RgbaImage img)
    {
        var set = new HashSet<uint>();
        int step = Math.Max(1, img.Width * img.Height / 20000);
        for (int i = 0; i < img.Width * img.Height && set.Count < 4096; i += step)
        {
            int o = i * 4;
            set.Add((uint)(img.Pixels[o] << 16 | img.Pixels[o + 1] << 8 | img.Pixels[o + 2]));
        }
        return set.Count;
    }

    void Finish(App cx)
    {
        lock (_gate)
        {
            if (_finished) return;
            _finished = true;
            ExitCode = AllOk ? 0 : 1;
        }
        TryWrite();
        int pass, total; lock (_gate) { pass = _steps.Count(s => s.Ok); total = _steps.Count; }
        string nc = _notChecked.Count == 0 ? "" : $", {_notChecked.Count} not checked ({string.Join(", ", _notChecked.Select(n => n.Name))})";
        Console.Error.WriteLine($"[selftest] {(ExitCode == 0 ? "OK" : "FAILED")} — {pass}/{total} steps passed{nc}; evidence in {OutDir}");
        cx.Quit();
    }

    void TryWrite()
    {
        try { WriteJson(); }
        catch (Exception e) { Console.Error.WriteLine($"[selftest] could not write evidence: {e}"); if (ExitCode == 0) ExitCode = 1; }
    }

    void WriteJson()
    {
        using var ms = new MemoryStream();
        lock (_gate)
        {
            using var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            w.WriteString("app", _app);
            w.WriteBoolean("ok", AllOk && ExitCode == 0);
            w.WriteNumber("exit_code", ExitCode);
            w.WriteString("platform", _platform);
            w.WriteString("driver", _driver);
            w.WriteString("injection", _injection);
            w.WriteString("pasteboard", Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") ?? "(none)");
            w.WriteString("startedUtc", _startedUtc.ToString("O"));
            w.WriteNumber("elapsedMs", Math.Round(_clock.Elapsed.TotalMilliseconds, 1));
            if (_fatal is not null) w.WriteString("fatal", _fatal); else w.WriteNull("fatal");
            w.WriteStartObject("facts");
            foreach (var (k, v) in _facts) w.WriteString(k, v);
            w.WriteEndObject();
            w.WriteNumber("passed", _steps.Count(s => s.Ok));
            w.WriteNumber("failed", _steps.Count(s => !s.Ok));
            w.WriteStartArray("steps");
            foreach (var s in _steps)
            {
                w.WriteStartObject();
                w.WriteString("name", s.Name); w.WriteBoolean("ok", s.Ok); w.WriteString("detail", s.Detail); w.WriteNumber("atMs", Math.Round(s.AtMs, 1));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("not_checked");
            foreach (var (n, r) in _notChecked) { w.WriteStartObject(); w.WriteString("name", n); w.WriteString("reason", r); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteStartArray("captures");
            foreach (var c in _captures)
            {
                w.WriteStartObject();
                w.WriteString("name", c.Name); w.WriteString("file", c.File); w.WriteNumber("width", c.Width); w.WriteNumber("height", c.Height);
                w.WriteNumber("distinctColors", c.DistinctColors);
                w.WriteStartArray("probes");
                foreach (var p in c.Probes)
                {
                    w.WriteStartObject();
                    w.WriteString("name", p.Name); w.WriteNumber("x", p.X); w.WriteNumber("y", p.Y); w.WriteString("want", Hex(p.ExpectRgb));
                    w.WriteString("got", Hex(p.Actual)); w.WriteBoolean("ok", p.Ok);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(OutDir, "selftest.json"), ms.ToArray());
    }
}
