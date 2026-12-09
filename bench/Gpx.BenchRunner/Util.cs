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

    // Non-generic add (JsonArray.Add<T> is RequiresDynamicCode/RequiresUnreferencedCode).
    public static void Push(this JsonArray a, JsonNode? n) => a.Add(n);
}

static class Json
{
    public static string Str(JsonNode n) => n.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    public static JsonNode? TryParse(string s) { try { return JsonNode.Parse(s); } catch { return null; } }
}

/// <summary>Interference snapshot (the Mac is shared; the smoke result records what else was running) and the frontmost app.</summary>
static class Machine
{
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
