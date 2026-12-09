using System.Globalization;
using System.Text.Json.Nodes;
using Gpx.BenchRunner;

// Gpx benchmark + smoke driver (agent E). Usage (normally via ./gx bench / ./gx smoke, which hold the shared lock):
//   Gpx.BenchRunner <suite> [--app Workbench] [--runs N] [--cold N] [--frames N] [--package] [--no-package] [--label s]
//   [--variant wgpu|nowgpu] [--renderer metal|wgpu] [--variants (size: both wgpu variants)] [--background (covered window; Metal only)]
// Suites: size startup idle scroll datagrid surface devloop smoke all clock
// Output: results/bench/<suite>-<stamp>.json (+ raw logs in results/bench/raw/<suite>-<stamp>/), smoke: results/smoke/<stamp>/.
var opt = Options.Parse(args);
// Watchdog: the driver runs under the shared lock; never hold it longer than GPX_BENCH_MAX_MIN (default 20) minutes.
var maxMin = int.TryParse(Environment.GetEnvironmentVariable("GPX_BENCH_MAX_MIN"), out var mm) ? mm : 20;
var watchdog = new Thread(() => { Thread.Sleep(TimeSpan.FromMinutes(maxMin)); Console.Error.WriteLine($"[bench] watchdog: exceeded {maxMin} min, exiting"); Environment.Exit(3); }) { IsBackground = true };
watchdog.Start();
var ctx = new Ctx(opt);
int rc = opt.Suite switch
{
    "size" => Suites.Size(ctx),
    "startup" => Suites.Startup(ctx),
    "idle" => Suites.Idle(ctx),
    "scroll" => Suites.Scroll(ctx),
    "datagrid" => Suites.Datagrid(ctx),
    "surface" => SurfaceSuite.Run(ctx),
    "devloop" => DevLoop.Run(ctx),
    "smoke" => Smoke.Run(ctx),
    "clock" => Suites.ClockCheck(ctx),
    "baseline" => Suites.Baseline(ctx),
    "all" => Suites.All(ctx),
    _ => Usage(),
};
return rc;

static int Usage()
{
    Console.Error.WriteLine("usage: Gpx.BenchRunner size|startup|idle|scroll|datagrid|surface|devloop|smoke|baseline|clock|all [--app Name] [--runs N] [--cold N] [--frames N] [--package|--no-package] [--label s]");
    return 2;
}

sealed class Options
{
    public string Suite = "help";
    public string App = "Workbench";
    public int Runs = 10, Cold = 3, Frames = 600, IdleRuns = 3, ScrollRuns = 3;
    public bool? Package;            // null: package only if the .app is missing
    public string? Label;
    public string? Variant;          // null | "wgpu" | "nowgpu" (artifacts/gx/package-<variant>/, built with ./gx package --wgpu on|off)
    public string? Renderer;         // GPX_RENDERER for launched apps (metal|wgpu); null = app default
    public bool BothVariants;        // size: package and measure both wgpu variants
    public bool Background;          // --background: covered window (orderBack). Default: on screen, app not activated (A's GPX_BACKGROUND=0 mode, needed by wgpu)
    public static Options Parse(string[] a)
    {
        var o = new Options();
        for (int i = 0; i < a.Length; i++)
        {
            string Next() => i + 1 < a.Length ? a[++i] : throw new ArgumentException("missing value for " + a[i]);
            switch (a[i])
            {
                case "--app": o.App = Next(); break;
                case "--runs": o.Runs = int.Parse(Next(), CultureInfo.InvariantCulture); o.IdleRuns = o.ScrollRuns = Math.Min(o.Runs, 5); break;
                case "--cold": o.Cold = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--frames": o.Frames = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--package": o.Package = true; break;
                case "--background": o.Background = true; break;
                case "--no-package": o.Package = false; break;
                case "--label": o.Label = Next(); break;
                case "--variant": o.Variant = Next(); break;
                case "--renderer": o.Renderer = Next(); break;
                case "--variants": o.BothVariants = true; break;
                case "--phase": Environment.SetEnvironmentVariable("GPX_DEVLOOP_PHASE", Next()); break;
                default:
                    if (a[i].StartsWith('-')) throw new ArgumentException("unknown option " + a[i]);
                    o.Suite = a[i]; break;
            }
        }
        return o;
    }
}

/// <summary>Paths, env and result writing shared by all suites.</summary>
sealed class Ctx
{
    public readonly Options Opt;
    public readonly string Root;
    public readonly string Stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
    public Ctx(Options o)
    {
        Opt = o;
        Root = Environment.GetEnvironmentVariable("GPX_ROOT") ?? Directory.GetCurrentDirectory();
    }
    public string PackageDir(string? variant = null) { var v = variant ?? Opt.Variant; return Path.Combine(Root, "artifacts/gx", v is null ? "package" : "package-" + v); }
    public string AppBundle(string app) => Path.Combine(PackageDir(), app + ".app");
    public string AppExe(string app) => Path.Combine(AppBundle(app), "Contents/MacOS", app);
    public string Rel(string p) => Path.GetRelativePath(Root, p);
    public string RawDir(string suite) { var d = Path.Combine(Root, "results/bench/raw", suite + "-" + Stamp); Directory.CreateDirectory(d); return d; }

    /// <summary>Makes sure artifacts/gx/package/&lt;app&gt;.app exists (runs ./gx package, re-entrant under the lock).</summary>
    public bool EnsurePackaged(string app)
    {
        bool need = Opt.Package ?? !File.Exists(AppExe(app));
        if (!need) return true;
        Log($"packaging {app} (./gx package {app})");
        var (code, _) = Opt.Variant is null ? RunPassthrough(Path.Combine(Root, "gx"), "package", app)
            : RunPassthrough(Path.Combine(Root, "gx"), "package", app, "--wgpu", Opt.Variant == "wgpu" ? "on" : "off");
        return code == 0 && File.Exists(AppExe(app));
    }

    public (int, string) RunPassthrough(string file, params string[] args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit();
        return (p.ExitCode, "");
    }

    /// <summary>Env every measured app gets: no activation, private pasteboard, startup trace.</summary>
    public Dictionary<string, string?> AppEnv(bool frames = false)
    {
        var e = new Dictionary<string, string?>
        {
            ["GPX_NO_ACTIVATE"] = "1",
            // GPX_BACKGROUND=0 + GPX_NO_ACTIVATE=1: window on screen (orderFrontRegardless), app not activated, focus unchanged.
            // wgpu-native gets no drawable for a covered window, so the covered mode (--background) is only valid for Metal.
            ["GPX_BACKGROUND"] = Opt.Background ? "1" : "0",
            ["GPX_PASTEBOARD_NAME"] = "dev.scratch.gpx.bench." + Environment.ProcessId,
            ["GPX_TRACE_STARTUP"] = "1",
            ["GPX_DIAG"] = "1",
            ["GPX_IN_LOCK"] = null,
        };
        if (Opt.Renderer is not null) e["GPX_RENDERER"] = Opt.Renderer;
        if (frames) e["GPX_TRACE_FRAMES"] = "1";
        return e;
    }

    public JsonObject NewResult(string suite, string endpoints)
    {
        return new JsonObject
        {
            ["suite"] = suite,
            ["stamp"] = Stamp,
            ["label"] = Opt.Label,
            ["app"] = Opt.App,
            ["variant"] = Opt.Variant ?? "default",
            ["requested_renderer"] = Opt.Renderer ?? "app default",
            ["window_mode"] = Opt.Background ? "covered (GPX_BACKGROUND=1, orderBack)" : "on screen, not activated (GPX_NO_ACTIVATE=1 GPX_BACKGROUND=0)",
            ["endpoints"] = endpoints,
            ["machine"] = Machine.Describe(),
            ["interference_before"] = Machine.Interference(),
        };
    }

    public string Save(string suite, JsonObject result)
    {
        result["interference_after"] = Machine.Interference();
        var dir = Path.Combine(Root, "results/bench");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{suite}-{Stamp}.json");
        File.WriteAllText(path, Json.Str(result) + "\n");
        Log("wrote " + Rel(path));
        return path;
    }

    public static void Log(string s) => Console.Error.WriteLine("[bench] " + s);
}
