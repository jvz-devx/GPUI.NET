using Gpx.BenchRunner;

// Gpx smoke driver for ./gx smoke (which holds the shared lock). Usage:
//   Gpx.BenchRunner smoke [--app Workbench] [--package|--no-package] [--renderer metal|wgpu]
// Output: results/smoke/<stamp>/ (smoke.json, process.log, the app's selftest.json and PNG captures).
var opt = Options.Parse(args);
// Watchdog: the driver runs under the shared lock; never hold it longer than GPX_BENCH_MAX_MIN (default 20) minutes.
var maxMin = int.TryParse(Environment.GetEnvironmentVariable("GPX_BENCH_MAX_MIN"), out var mm) ? mm : 20;
var watchdog = new Thread(() => { Thread.Sleep(TimeSpan.FromMinutes(maxMin)); Console.Error.WriteLine($"[bench] watchdog: exceeded {maxMin} min, exiting"); Environment.Exit(3); }) { IsBackground = true };
watchdog.Start();
if (opt.Command != "smoke")
{
    Console.Error.WriteLine("usage: Gpx.BenchRunner smoke [--app Name] [--package|--no-package] [--renderer metal|wgpu]");
    return 2;
}
return Smoke.Run(new Ctx(opt));

sealed class Options
{
    public string Command = "help";
    public string App = "Workbench";
    public bool? Package;            // null: package only if the .app is missing
    public string? Renderer;         // GPX_RENDERER for the launched app (metal|wgpu); null = app default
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
