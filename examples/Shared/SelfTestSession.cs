using System.Diagnostics;
using System.Text.Json;
using static Gpx.Examples.CaptureRecord;

namespace Gpx.Examples;

/// <summary>One UI-thread test run. The portable runner can also save partial evidence from its watchdog.</summary>
public abstract class SelfTestSession
{
    public sealed record Step(string Name, bool Ok, string Detail, double AtMs);

    protected readonly object Gate = new();
    protected readonly Stopwatch Clock = Stopwatch.StartNew();
    protected bool Finished;
    readonly string _app;
    readonly List<Step> _steps = [];
    readonly List<CaptureRecord> _captures = [];
    readonly List<(string Name, string Reason, double AtMs)> _unavailable = [];

    public string OutDir { get; }
    public int ExitCode { get; protected set; } = 1;
    public bool AllOk => _steps.Count > 0 && _steps.TrueForAll(s => s.Ok) && FatalError is null;
    protected int Passed => _steps.Count(s => s.Ok);
    protected int Total => _steps.Count;
    protected bool Complete => _unavailable.Count == 0;
    protected string? FatalError { get; set; }
    internal abstract bool Portable { get; }

    public static bool Requested(string[] args) =>
        Environment.GetEnvironmentVariable("GPX_SELFTEST") == "1" || args.Contains("--self-test");

    /// <summary>True when the app should not activate/steal focus (self-test, smoke, bench).</summary>
    public static bool NoActivate => Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") == "1";

    protected SelfTestSession(string app, string[] args)
    {
        _app = app;
        string? outDir = Environment.GetEnvironmentVariable("GPX_SELFTEST_OUT");
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "--out") outDir = args[i + 1];
        OutDir = Path.GetFullPath(outDir ?? Path.Combine("artifacts", "selftest", app));
        Directory.CreateDirectory(OutDir);
    }

    internal void Unavailable(string name, string reason)
    {
        lock (Gate) _unavailable.Add((name, reason, Clock.Elapsed.TotalMilliseconds));
        Console.Error.WriteLine($"[selftest] {(Portable ? "NOT CHECKED" : "BLOCKED")} {name}: {reason}");
    }

    internal bool CheckPainted(string name, string[] probes)
    {
        var missing = probes.Where(p => Probe.BoundsOf(p) is null).ToList();
        return Check(name, missing.Count == 0, missing.Count == 0 ? $"{probes.Length} probes painted" : "missing: " + string.Join(", ", missing));
    }

    public bool Check(string name, bool ok, string detail)
    {
        lock (Gate) _steps.Add(new Step(name, ok, detail, Clock.Elapsed.TotalMilliseconds));
        Console.Error.WriteLine($"[selftest] {(ok ? "PASS" : "FAIL")} {name}: {detail}");
        return ok;
    }

    /// <summary>Reads back the last presented frame, writes a PNG and evaluates pixel probes (device px).</summary>
    public CaptureRecord? Capture(string name, Window window, params PixelProbe[] probes)
    {
        var img = window.CaptureFrame();
        if (img is null)
        {
            Check($"capture:{name}", false, Portable ? "CaptureFrame returned null (renderer without read-back)" : "CaptureFrame returned null");
            return null;
        }
        var rec = CaptureRecord.Write(OutDir, name, img, probes);
        lock (Gate) _captures.Add(rec);
        Check($"capture:{name}", rec.Passed, rec.Detail);
        return rec;
    }

    protected void Run(App cx, Func<App, Task> body, TimeSpan timeout, Action<Action> schedule)
    {
        var main = SynchronizationContext.Current ?? throw new InvalidOperationException(
            Portable ? "Start must run on the UI thread" : "Start must run on the main thread");
        schedule(() => main.Post(_ =>
        {
            if (Finished) return;
            Check("timeout", false, $"self-test did not finish within {timeout.TotalSeconds:F0} s");
            Finish(cx);
        }, null));
        cx.Spawn(async app =>
        {
            try { await body(app); }
            catch (Exception e) { Check("exception", false, e.ToString()); }
            finally { Finish(app); }
        });
    }

    protected virtual void BeforeWrite(App cx) { }
    protected abstract void WriteHeader(Utf8JsonWriter w);

    void Finish(App cx)
    {
        lock (Gate)
        {
            if (Finished) return;
            Finished = true;
            ExitCode = AllOk ? 0 : 1;
        }
        BeforeWrite(cx);
        TryWrite();
        string label = Portable ? "not checked" : "BLOCKED";
        string suffix = Complete ? "" : $", {_unavailable.Count} {label} ({string.Join(", ", _unavailable.Select(n => n.Name))})";
        Console.Error.WriteLine($"[selftest] {(ExitCode == 0 ? "OK" : "FAILED")} — {Passed}/{Total} steps passed{suffix}; evidence in {OutDir}");
        cx.Quit();
    }

    protected void TryWrite()
    {
        try { WriteJson(); }
        catch (Exception e) { Console.Error.WriteLine($"[selftest] could not write evidence: {e}"); if (ExitCode == 0) ExitCode = 1; }
    }

    void WriteJson()
    {
        using var ms = new MemoryStream();
        lock (Gate)
        {
            using var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true });
            w.WriteStartObject();
            w.WriteString("app", _app);
            w.WriteBoolean("ok", AllOk && ExitCode == 0);
            WriteHeader(w);
            w.WriteStartArray("steps");
            foreach (var s in _steps)
            {
                w.WriteStartObject();
                w.WriteString("name", s.Name); w.WriteBoolean("ok", s.Ok); w.WriteString("detail", s.Detail); w.WriteNumber("atMs", Math.Round(s.AtMs, 1));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray(Portable ? "not_checked" : "blocked");
            foreach (var (name, reason, at) in _unavailable)
            {
                w.WriteStartObject();
                w.WriteString("name", name); w.WriteString("reason", reason);
                if (!Portable) w.WriteNumber("atMs", Math.Round(at, 1));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("captures");
            foreach (var c in _captures)
            {
                w.WriteStartObject();
                w.WriteString("name", c.Name); w.WriteString("file", c.File);
                w.WriteNumber("width", c.Width); w.WriteNumber("height", c.Height);
                w.WriteNumber(Portable ? "distinctColors" : "distinctColorsSampled", c.DistinctColors);
                w.WriteStartArray("probes");
                foreach (var p in c.Probes)
                {
                    w.WriteStartObject();
                    w.WriteString("name", p.Name); w.WriteNumber("x", p.X); w.WriteNumber("y", p.Y);
                    w.WriteString(Portable ? "want" : "expectRgb", Hex(p.ExpectRgb));
                    if (!Portable) w.WriteNumber("tolerance", p.Tolerance);
                    w.WriteString(Portable ? "got" : "actualRgb", Hex(p.Actual)); w.WriteBoolean("ok", p.Ok);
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
