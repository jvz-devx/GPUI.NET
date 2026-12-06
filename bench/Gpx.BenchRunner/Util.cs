using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>System-wide monotonic clock shared with the measured apps: clock_gettime_nsec_np(CLOCK_UPTIME_RAW).</summary>
static partial class Clock
{
    const int CLOCK_UPTIME_RAW = 8;
    [LibraryImport("/usr/lib/libSystem.B.dylib")]
    private static partial ulong clock_gettime_nsec_np(int clockId);
    public static long UptimeNs() => (long)clock_gettime_nsec_np(CLOCK_UPTIME_RAW);

    /// <summary>|Stopwatch.GetTimestamp() - uptime ns| in ns (expected ~0: .NET on macOS uses the same clock, Frequency 1e9).</summary>
    public static long StopwatchSkewNs()
    {
        long a = UptimeNs();
        long s = Stopwatch.GetTimestamp();
        long b = UptimeNs();
        if (Stopwatch.Frequency != 1_000_000_000) return long.MaxValue;
        return Math.Abs(s - (a + b) / 2);
    }
}

static class Sh
{
    /// <summary>Runs a short command and returns its stdout (stderr merged). Never throws on a non-zero exit.</summary>
    public static (int Code, string Out) Run(string file, params string[] args) => RunIn(null, file, args);

    /// <summary>Hard limit for helper commands so a stuck tool can never hold the shared lock (GPX_BENCH_CMD_TIMEOUT s, default 900).</summary>
    static readonly int TimeoutMs = (int.TryParse(Environment.GetEnvironmentVariable("GPX_BENCH_CMD_TIMEOUT"), out var s) ? s : 900) * 1000;

    public static (int Code, string Out) RunIn(string? cwd, string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (cwd is not null) psi.WorkingDirectory = cwd;
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var sb = new StringBuilder();
        var err = p.StandardError.ReadToEndAsync();
        var outp = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(TimeoutMs))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            p.WaitForExit(5000);
            return (124, $"[timeout after {TimeoutMs / 1000} s: {file} {string.Join(' ', args)}]");
        }
        p.WaitForExit(2000);
        if (!outp.Wait(2000) || !err.Wait(2000)) sb.Append("[output truncated: pipe held open by a grandchild]");
        else sb.Append(outp.Result).Append(err.Result);
        return (p.ExitCode, sb.ToString());
    }

    public static string Out(string file, params string[] args) => Run(file, args).Out.Trim();
}

static class Stats
{
    /// <summary>Nearest-rank percentile (p in 0..100) of the values.</summary>
    public static double Pct(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0) return double.NaN;
        int rank = (int)Math.Ceiling(p / 100.0 * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }

    public static JsonObject Summary(IEnumerable<double> values, int decimals = 3)
    {
        var v = values.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
        var o = new JsonObject { ["n"] = v.Count };
        if (v.Count == 0) return o;
        o["min"] = R(v[0], decimals);
        o["median"] = R(Pct(v, 50), decimals);
        o["mean"] = R(v.Average(), decimals);
        o["p90"] = R(Pct(v, 90), decimals);
        o["p95"] = R(Pct(v, 95), decimals);
        o["p99"] = R(Pct(v, 99), decimals);
        o["max"] = R(v[^1], decimals);
        return o;
    }

    public static double R(double x, int d = 3) => Math.Round(x, d);
}

static class JsonArrayExt
{
    /// <summary>Numeric value of a JSON node whatever CLR type backs it (int/long/double/parsed element).</summary>
    public static double D(this JsonNode n)
    {
        var v = n.AsValue();
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<float>(out var f)) return f;
        return double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
    }
    public static long L(this JsonNode n) => (long)n.D();

    // Non-generic adds (JsonArray.Add<T> is RequiresDynamicCode/RequiresUnreferencedCode).
    public static void Push(this JsonArray a, JsonNode? n) => a.Add(n);
    public static void Push(this JsonArray a, string s) => a.Add((JsonNode?)JsonValue.Create(s));
    public static void Push(this JsonArray a, double d) => a.Add((JsonNode?)JsonValue.Create(d));
}

static class Json
{
    public static JsonArray Arr(IEnumerable<double> xs, int d = 3) { var a = new JsonArray(); foreach (var x in xs) a.Push(Stats.R(x, d)); return a; }
    public static JsonArray Arr(IEnumerable<string> xs) { var a = new JsonArray(); foreach (var x in xs) a.Push(x); return a; }
    public static string Str(JsonNode n) => n.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    public static JsonNode? TryParse(string s) { try { return JsonNode.Parse(s); } catch { return null; } }
    public static string Inv(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>Machine description + interference snapshots (the Mac is shared; every result records what else was running).</summary>
static class Machine
{
    public static JsonObject Describe()
    {
        return new JsonObject
        {
            ["os"] = Sh.Out("/usr/bin/sw_vers", "-productVersion") + " (" + Sh.Out("/usr/bin/sw_vers", "-buildVersion") + ")",
            ["model"] = Sh.Out("/usr/sbin/sysctl", "-n", "hw.model"),
            ["cpu"] = Sh.Out("/usr/sbin/sysctl", "-n", "machdep.cpu.brand_string"),
            ["ncpu"] = int.TryParse(Sh.Out("/usr/sbin/sysctl", "-n", "hw.ncpu"), out var n) ? n : -1,
            ["mem_gib"] = long.TryParse(Sh.Out("/usr/sbin/sysctl", "-n", "hw.memsize"), out var m) ? m / (1024 * 1024 * 1024) : -1,
            ["runner_nice"] = Sh.Out("/bin/ps", "-o", "nice=", "-p", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)),
            ["dotnet_runtime"] = RuntimeInformation.FrameworkDescription,
            ["clock"] = "clock_gettime_nsec_np(CLOCK_UPTIME_RAW)",
            ["stopwatch_skew_ns"] = Clock.StopwatchSkewNs(),
        };
    }

    public static JsonObject Interference()
    {
        var top = Sh.Run("/bin/ps", "-A", "-r", "-o", "pid=,pcpu=,rss=,comm=").Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(8);
        var arr = new JsonArray();
        foreach (var l in top)
        {
            var parts = l.Trim().Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            var comm = parts[3];
            int slash = comm.LastIndexOf('/');
            arr.Push(new JsonObject
            {
                ["pid"] = parts[0], ["cpu_pct"] = parts[1], ["rss_kib"] = parts[2],
                ["name"] = slash >= 0 ? comm[(slash + 1)..] : comm,
            });
        }
        return new JsonObject
        {
            ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["loadavg"] = Sh.Out("/usr/sbin/sysctl", "-n", "vm.loadavg"),
            ["top_cpu"] = arr,
        };
    }

    /// <summary>Name of the frontmost app (LaunchServices; read-only, needs no permission).</summary>
    public static string Frontmost()
    {
        var asn = Sh.Out("/usr/bin/lsappinfo", "front");
        if (asn.Length == 0) return "?";
        var info = Sh.Out("/usr/bin/lsappinfo", "info", "-only", "name", asn);
        // format: "LSDisplayName"="App Name"
        int eq = info.IndexOf("=\"", StringComparison.Ordinal);
        int end = info.LastIndexOf('"');
        return eq >= 0 && end > eq + 1 ? info[(eq + 2)..end] : info;
    }
}
