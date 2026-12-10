using Gpx.BenchRunner;

// Gpx smoke and perf driver. Usage:
//   Gpx.BenchRunner smoke [--app Workbench] [--package|--no-package] [--renderer metal|wgpu]
//     ./gx smoke (holds the shared lock). Output: results/smoke/<stamp>/ (smoke.json, process.log, selftest.json, PNG captures).
//   Gpx.BenchRunner perf --workload startup|animate|scroll|resize|soak|idle [--exe PATH | --app Name] [--renderer metal|wgpu]
//     [--runs N] [--frames N] [--seconds N] [--phases] [--sample-ms N] [--sha SHA] [--label TEXT] [--out DIR]
//     Real window, real backend. Output: perf.json and gzipped process logs (Perf.cs). Set GPX_BENCH_MAX_MIN above the run length.
var opt = Options.Parse(args);
// Watchdog: the driver runs under the shared lock; never hold it longer than GPX_BENCH_MAX_MIN (default 20) minutes.
var maxMin = int.TryParse(Environment.GetEnvironmentVariable("GPX_BENCH_MAX_MIN"), out var mm) ? mm : 20;
var watchdog = new Thread(() => { Thread.Sleep(TimeSpan.FromMinutes(maxMin)); Console.Error.WriteLine($"[bench] watchdog: exceeded {maxMin} min, exiting"); Environment.Exit(3); }) { IsBackground = true };
watchdog.Start();
return opt.Command switch
{
    "smoke" => Smoke.Run(new Ctx(opt)),
    "perf" => Perf.Run(new Ctx(opt)),
    _ => Usage(),
};

static int Usage()
{
    Console.Error.WriteLine("usage: Gpx.BenchRunner smoke [--app Name] [--package|--no-package] [--renderer metal|wgpu]\n"
        + "       Gpx.BenchRunner perf --workload startup|animate|scroll|resize|soak|idle [--exe PATH | --app Name] [options]");
    return 2;
}

sealed class Options
{
    public string Command = "help";
    public string App = "Workbench";
    public bool? Package;            // null: package only if the .app is missing
    public string? Renderer;         // GPX_RENDERER for the launched app (metal|wgpu); null = app default
    public string Workload = "startup";
    public string? Exe, Out, Sha, Label;
    public int Runs = 6;
    public int? Frames, Seconds;
    public bool Phases;
    public double SampleMs = 1000;
    public static Options Parse(string[] a)
    {
        var o = new Options();
        for (int i = 0; i < a.Length; i++)
        {
            string Next() => i + 1 < a.Length ? a[++i] : throw new ArgumentException("missing value for " + a[i]);
            switch (a[i])
            {
                case "--app": o.App = Next(); break;
                case "--package": o.Package = true; break;
                case "--no-package": o.Package = false; break;
                case "--renderer": o.Renderer = Next(); break;
                case "--workload": o.Workload = Next(); break;
                case "--exe": o.Exe = Path.GetFullPath(Next()); break;
                case "--out": o.Out = Path.GetFullPath(Next()); break;
                case "--sha": o.Sha = Next(); break;
                case "--label": o.Label = Next(); break;
                case "--runs": o.Runs = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--frames": o.Frames = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--seconds": o.Seconds = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--sample-ms": o.SampleMs = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--phases": o.Phases = true; break;
                default:
                    if (a[i].StartsWith('-')) throw new ArgumentException("unknown option " + a[i]);
                    o.Command = a[i]; break;
            }
        }
        return o;
    }
}

/// <summary>Paths and the launch environment for the smoke run.</summary>
sealed class Ctx
{
    public readonly Options Opt;
    public readonly string Root;
    public readonly string Stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
    public Ctx(Options o)
    {
        Opt = o;
        Root = Environment.GetEnvironmentVariable("GPX_ROOT") ?? Directory.GetCurrentDirectory();
    }
    public string AppExe(string app) => Path.Combine(Root, "artifacts/gx/package", app + ".app", "Contents/MacOS", app);
    public string Rel(string p) => Path.GetRelativePath(Root, p);

    /// <summary>Makes sure artifacts/gx/package/&lt;app&gt;.app exists (runs ./gx package, re-entrant under the lock).</summary>
    public bool EnsurePackaged(string app)
    {
        bool need = Opt.Package ?? !File.Exists(AppExe(app));
        if (!need) return true;
        Log($"packaging {app} (./gx package {app})");
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Root, "gx")) { UseShellExecute = false };
        psi.ArgumentList.Add("package");
        psi.ArgumentList.Add(app);
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit();
        return p.ExitCode == 0 && File.Exists(AppExe(app));
    }

    /// <summary>Env the launched app gets: on screen but not activated, private pasteboard, startup trace.</summary>
    public Dictionary<string, string?> AppEnv()
    {
        var e = new Dictionary<string, string?>
        {
            ["GPX_NO_ACTIVATE"] = "1",
            // GPX_BACKGROUND=0 + GPX_NO_ACTIVATE=1: window on screen (orderFrontRegardless), app not activated, focus unchanged.
            // wgpu-native gets no drawable for a covered window.
            ["GPX_BACKGROUND"] = "0",
            ["GPX_PASTEBOARD_NAME"] = "dev.scratch.gpx.smoke." + Environment.ProcessId,
            ["GPX_TRACE_STARTUP"] = "1",
            ["GPX_DIAG"] = "1",
            ["GPX_IN_LOCK"] = null,
        };
        if (Opt.Renderer is not null) e["GPX_RENDERER"] = Opt.Renderer;
        return e;
    }

    public static void Log(string s) => Console.Error.WriteLine("[bench] " + s);
}
