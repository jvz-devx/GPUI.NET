using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace Gpx.Examples;

/// <summary>
/// In-app self-test harness used by the example apps (GPX_SELFTEST=1 or --self-test).
/// Input is injected with Gpx.Platform.Mac's Simulate* methods, which build real NSEvents and send them through
/// [NSWindow sendEvent:] / the NSTextInputClient methods (no Accessibility permission, in-process only).
/// Evidence: &lt;out&gt;/selftest.json + PNG captures read back from the presented Metal frame (Window.CaptureFrame).
/// Exit code 0 only when every step passed.
/// </summary>
public sealed class SelfTestRunner
{
    public sealed record Step(string Name, bool Ok, string Detail, double AtMs);
    public sealed record PixelProbe(string Name, int X, int Y, uint ExpectRgb, int Tolerance)
    {
        public Rgba Actual { get; set; }
        public bool Ok { get; set; }
    }
    public sealed record CaptureRecord(string Name, string File, int Width, int Height, int DistinctColors, IReadOnlyList<PixelProbe> Probes);

    readonly string _app;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly List<Step> _steps = [];
    readonly List<(string Name, string Reason, double AtMs)> _blocked = [];
    readonly List<CaptureRecord> _captures = [];
    readonly List<(string Key, string? Str, double? Num, bool? Bool)> _facts = [];
    bool _finished;
    int _exitCode = 1;

    public MacPlatform Platform { get; }
    public string OutDir { get; }
    public int ExitCode => _exitCode;
    public bool AllOk => _steps.Count > 0 && _steps.TrueForAll(s => s.Ok);

    public static bool Requested(string[] args) =>
        Environment.GetEnvironmentVariable("GPX_SELFTEST") == "1" || args.Contains("--self-test");

    /// <summary>True when the app should not activate/steal focus (self-test, smoke, bench).</summary>
    public static bool NoActivate => Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1";

    public SelfTestRunner(string app, MacPlatform platform, string[] args)
    {
        _app = app;
        Platform = platform;
        string? outDir = Environment.GetEnvironmentVariable("GPX_SELFTEST_OUT");
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--out") outDir = args[i + 1];
        OutDir = Path.GetFullPath(outDir ?? Path.Combine("artifacts", "selftest", app));
        Directory.CreateDirectory(OutDir);
        _nativeStart = MacTestDiagnostics.Counters();
    }

    // Counters from the layers that did the work: the Objective-C shim's
    // AppKit handler counters and live native objects (MacTestDiagnostics.Counters) and the app core's diagnostics (App.Diagnostics).
    readonly MacCounterSnapshot _nativeStart;
    MacCounterSnapshot? _nativeEnd;
    AppDiagnostics? _appStart, _appEnd;

    RendererInfo? _renderer;
    /// <summary>Records the window's RendererInfo (renderer, backend, adapter, device type, software?) in the evidence.</summary>
    public void Renderer(Window window)
    {
        _renderer = window.RendererInfo;
        Fact("renderer", _renderer.Renderer);
        Fact("scaleFactor", window.ScaleFactor);
        Fact("contentSize", $"{window.ViewportSize.Width}x{window.ViewportSize.Height}");
    }

    public void Fact(string key, string? value) => _facts.Add((key, value, null, null));
    public void Fact(string key, double value) => _facts.Add((key, null, value, null));
    public void Fact(string key, bool value) => _facts.Add((key, null, null, value));

    /// <summary>
    /// Records a step that could not run because something it depends on is missing (for example a renderer without surface
    /// support). Not a pass: it is listed under "blocked" in the JSON, "complete" becomes false and the summary line names it.
    /// </summary>
    public void Blocked(string name, string reason)
    {
        _blocked.Add((name, reason, _clock.Elapsed.TotalMilliseconds));
        Console.Error.WriteLine($"[selftest] BLOCKED {name}: {reason}");
    }

    public bool Check(string name, bool ok, string detail)
    {
        _steps.Add(new Step(name, ok, detail, _clock.Elapsed.TotalMilliseconds));
        Console.Error.WriteLine($"[selftest] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
        return ok;
    }

    /// <summary>Runs body on the main thread (continuations resume there), then writes evidence and quits the app.</summary>
    public void Start(App cx, Func<App, Task> body, TimeSpan timeout)
    {
        _appStart = cx.Diagnostics;
        // Real-time deadline posted back to the main thread (Start runs there, inside Application.Run).
        var main = SynchronizationContext.Current ?? throw new InvalidOperationException("Start must run on the main thread");
        _ = Task.Delay(timeout).ContinueWith(_ => main.Post(_ =>
        {
            if (_finished) return;
            Check("timeout", false, $"self-test did not finish within {timeout.TotalSeconds:F0} s");
            Finish(cx);
        }, null), TaskScheduler.Default);
        cx.Spawn(async app =>
        {
            try { await body(app); }
            catch (Exception e) { Check("exception", false, e.ToString()); }
            finally { Finish(app); }
        });
    }

    /// <summary>Waits until the window has drawn n more frames (or ~1 s per frame passes: hidden windows may not tick).</summary>
    public static async Task Frames(Window window, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.OnNextFrame((_, _) => tcs.TrySetResult());
            await Task.WhenAny(tcs.Task, Task.Delay(1000));
        }
    }

    /// <summary>Simple delay that resumes on the main thread.</summary>
    public static Task Delay(int ms) => Task.Delay(ms);

    /// <summary>Reads back the last presented frame, writes a PNG and evaluates pixel probes (device px).</summary>
    public CaptureRecord? Capture(string name, Window window, params PixelProbe[] probes)
    {
        var img = window.CaptureFrame();
        if (img is null) { Check($"capture:{name}", false, "CaptureFrame returned null"); return null; }
        var file = $"{name}.png";
        PngWriter.Write(Path.Combine(OutDir, file), img);
        foreach (var p in probes)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= img.Width || p.Y >= img.Height) { p.Ok = false; continue; }
            p.Actual = img.GetPixel(p.X, p.Y);
            p.Ok = Near(p.Actual, p.ExpectRgb, p.Tolerance);
        }
        var rec = new CaptureRecord(name, file, img.Width, img.Height, DistinctColors(img), probes);
        _captures.Add(rec);
        bool ok = probes.All(p => p.Ok) && rec.DistinctColors > 1;
        Check($"capture:{name}", ok, $"{img.Width}x{img.Height}, {rec.DistinctColors} distinct colours (sampled); probes: " +
            string.Join(", ", probes.Select(p => $"{p.Name}@{p.X},{p.Y} want {Hex(p.ExpectRgb)} got {Hex(p.Actual)} {(p.Ok ? "ok" : "FAIL")}")));
        return rec;
    }

    public static bool Near(Rgba c, uint rgb, int tol)
    {
        int r = (int)MathF.Round(c.R * 255), g = (int)MathF.Round(c.G * 255), b = (int)MathF.Round(c.B * 255);
        return Math.Abs(r - (int)((rgb >> 16) & 0xFF)) <= tol && Math.Abs(g - (int)((rgb >> 8) & 0xFF)) <= tol && Math.Abs(b - (int)(rgb & 0xFF)) <= tol;
    }
    public static string Hex(uint rgb) => $"#{rgb:x6}";
    public static string Hex(Rgba c) => $"#{(int)MathF.Round(c.R * 255):x2}{(int)MathF.Round(c.G * 255):x2}{(int)MathF.Round(c.B * 255):x2}";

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
        if (_finished) return;
        _finished = true;
        _exitCode = AllOk ? 0 : 1;
        _nativeEnd = MacTestDiagnostics.Counters();
        _appEnd = cx.Diagnostics;
        try { WriteJson(); }
        catch (Exception e) { Console.Error.WriteLine($"[selftest] could not write evidence: {e}"); _exitCode = 1; }
        string blocked = _blocked.Count == 0 ? "" : $", {_blocked.Count} BLOCKED ({string.Join(", ", _blocked.Select(b => b.Name))})";
        Console.Error.WriteLine($"[selftest] {(_exitCode == 0 ? "OK" : "FAILED")} — {_steps.Count(s => s.Ok)}/{_steps.Count} steps passed{blocked}; evidence in {OutDir}");
        cx.Quit();
    }

    void WriteJson()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("app", _app);
            w.WriteBoolean("ok", AllOk);
            w.WriteBoolean("complete", _blocked.Count == 0);
            w.WriteString("platform", Platform.Name);
            w.WriteString("injection", "MacWindowSimulation.Simulate*: synthesized NSEvents via [NSWindow sendEvent:]; text/IME via the view's NSTextInputClient methods");
            w.WriteString("pasteboard", Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") ?? "(none: clipboard steps skipped)");
            w.WriteNumber("elapsedMs", Math.Round(_clock.Elapsed.TotalMilliseconds, 1));
            w.WriteString("startedUtc", DateTime.UtcNow.AddMilliseconds(-_clock.Elapsed.TotalMilliseconds).ToString("O"));
            foreach (var (k, s, n, b) in _facts)
            {
                if (s is not null) w.WriteString(k, s);
                else if (n is { } d) w.WriteNumber(k, d);
                else if (b is { } bb) w.WriteBoolean(k, bb);
                else w.WriteNull(k);
            }
            if (_renderer is { } ri)
            {
                w.WriteStartObject("rendererInfo");
                w.WriteString("renderer", ri.Renderer); w.WriteString("backend", ri.Backend); w.WriteString("adapter", ri.Adapter);
                w.WriteString("deviceType", ri.DeviceType); w.WriteBoolean("software", ri.IsSoftware); w.WriteString("driver", ri.Driver);
                w.WriteEndObject();
            }
            WriteCounters(w);
            w.WriteStartArray("steps");
            foreach (var s in _steps)
            {
                w.WriteStartObject();
                w.WriteString("name", s.Name); w.WriteBoolean("ok", s.Ok); w.WriteString("detail", s.Detail); w.WriteNumber("atMs", Math.Round(s.AtMs, 1));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("blocked");
            foreach (var (name, reason, at) in _blocked)
            {
                w.WriteStartObject();
                w.WriteString("name", name); w.WriteString("reason", reason); w.WriteNumber("atMs", Math.Round(at, 1));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("captures");
            foreach (var c in _captures)
            {
                w.WriteStartObject();
                w.WriteString("name", c.Name); w.WriteString("file", c.File);
                w.WriteNumber("width", c.Width); w.WriteNumber("height", c.Height); w.WriteNumber("distinctColorsSampled", c.DistinctColors);
                w.WriteStartArray("probes");
                foreach (var p in c.Probes)
                {
                    w.WriteStartObject();
                    w.WriteString("name", p.Name); w.WriteNumber("x", p.X); w.WriteNumber("y", p.Y);
                    w.WriteString("expectRgb", Hex(p.ExpectRgb)); w.WriteNumber("tolerance", p.Tolerance);
                    w.WriteString("actualRgb", Hex(p.Actual)); w.WriteBoolean("ok", p.Ok);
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

    void WriteCounters(Utf8JsonWriter w)
    {
        if (_nativeEnd is not { } e) return;
        var s = _nativeStart;
        // nativeInput: how many times each AppKit handler in the shim ran during the self-test (end minus start).
        w.WriteStartObject("nativeInput");
        w.WriteString("source", "gpx_debug_counters (native/src, incremented inside the NSView/NSTextInputClient handlers); end minus start");
        void D(string k, long a, long b) => w.WriteNumber(k, b - a);
        D("keyDown", s.KeyDown, e.KeyDown); D("keyUp", s.KeyUp, e.KeyUp); D("flagsChanged", s.FlagsChanged, e.FlagsChanged);
        D("mouseDown", s.MouseDown, e.MouseDown); D("mouseUp", s.MouseUp, e.MouseUp); D("mouseMoved", s.MouseMoved, e.MouseMoved);
        D("mouseDragged", s.MouseDragged, e.MouseDragged); D("mouseExited", s.MouseExited, e.MouseExited); D("scrollWheel", s.ScrollWheel, e.ScrollWheel);
        D("performKeyEquivalent", s.PerformKeyEquivalent, e.PerformKeyEquivalent); D("interpretKeyEvents", s.InterpretKeyEvents, e.InterpretKeyEvents);
        D("insertText", s.InsertText, e.InsertText); D("setMarkedText", s.SetMarkedText, e.SetMarkedText); D("unmarkText", s.UnmarkText, e.UnmarkText);
        D("syntheticPosted", s.SyntheticPosted, e.SyntheticPosted); D("framesPresented", s.FramesPresented, e.FramesPresented);
        D("displayLinkCallbacks", s.DisplayLinkCallbacks, e.DisplayLinkCallbacks);
        w.WriteEndObject();
        // lifecycle: live objects when the runner was created (before any window) and when it finished (main window still open).
        w.WriteStartObject("lifecycle");
        void N(string name, MacCounterSnapshot c)
        {
            w.WriteStartObject(name);
            w.WriteNumber("windowsLive", c.WindowsLive); w.WriteNumber("viewsLive", c.ViewsLive); w.WriteNumber("metalLayersLive", c.MetalLayersLive);
            w.WriteNumber("gpuContextsLive", c.GpuContextsLive); w.WriteNumber("textSystemsLive", c.TextSystemsLive);
            w.WriteNumber("atlasTexturesLive", c.AtlasTexturesLive); w.WriteNumber("surfacesLive", c.SurfacesLive);
            w.WriteNumber("windowsCreated", c.WindowsCreated); w.WriteNumber("windowsDestroyed", c.WindowsDestroyed);
            w.WriteNumber("managedHandles", c.ManagedHandles);
            w.WriteEndObject();
        }
        void A(string name, AppDiagnostics? d)
        {
            if (d is not { } a) return;
            w.WriteStartObject(name);
            w.WriteNumber("liveEntities", a.LiveEntities); w.WriteNumber("openWindows", a.OpenWindows);
            w.WriteNumber("activeSubscriptions", a.ActiveSubscriptions); w.WriteNumber("pendingEffects", a.PendingEffects);
            w.WriteNumber("pendingBackgroundWork", a.PendingBackgroundWork);
            w.WriteEndObject();
        }
        N("nativeAtStart", s); N("nativeAtEnd", e);
        A("appAtStart", _appStart); A("appAtEnd", _appEnd);
        w.WriteEndObject();
    }
}
