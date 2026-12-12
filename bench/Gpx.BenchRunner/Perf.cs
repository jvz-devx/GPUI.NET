using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>
/// <c>perf</c>: launches an app executable on a real window and backend, reads the app's own trace lines and writes
/// perf.json plus the gzipped raw process log to --out.
/// <list type="bullet">
/// <item>startup: --runs launches; the time from spawn to GPX_FIRST_PRESENT on the shared Stopwatch clock (the app's
/// renderer stamps it at submit or, on Metal, at the presented time). Run 1 is "first launch" (true cold start needs a
/// file-cache flush the runner can't do), runs 2..N are warm.</item>
/// <item>animate | scroll | resize | soak | idle | latency | latency-scroll: GPX_PERF in the app (examples/Shared/PerfProbe.cs) runs the workload. The
/// summary pairs the renderer's GPX_FRAME / GPX_PRESENTED lines inside the measured span with the app's GPX_PERF_SAMPLE
/// memory samples and the runner's own OS-level samples of the process.</item>
/// </list>
/// Present intervals come from GPX_PRESENTED presented_ns (Metal, the time the frame reached the display) or else
/// GPX_FRAME present_call_ns (wgpu: hand-off to the compositor, not on-screen time); the summary names which.
/// </summary>
static class Perf
{
    public static int Run(Ctx c)
    {
        var o = c.Opt;
        string exe = o.Exe ?? c.AppExe(o.App);
        if (!File.Exists(exe)) { Ctx.Log("no executable at " + exe); return 2; }
        string outDir = o.Out ?? Path.Combine(c.Root, "results/perf", c.Stamp);
        Directory.CreateDirectory(outDir);
        var result = new JsonObject
        {
            ["tool"] = "Gpx.BenchRunner perf", ["workload"] = o.Workload, ["exe"] = exe, ["exe_bytes"] = new FileInfo(exe).Length,
            ["app_bytes"] = DirBytes(AppRoot(exe)), ["app_root"] = AppRoot(exe), ["sha"] = o.Sha, ["label"] = o.Label,
            ["os"] = System.Runtime.InteropServices.RuntimeInformation.OSDescription, ["stamp"] = c.Stamp,
            ["renderer_requested"] = o.Renderer ?? "app default", ["env"] = new JsonObject(),
        };
        int rc = o.Workload == "startup" ? Startup(c, exe, outDir, result) : Workload(c, exe, outDir, result);
        File.WriteAllText(Path.Combine(outDir, "perf.json"), Json.Str(result) + "\n");
        Ctx.Log($"perf {o.Workload}: {(rc == 0 ? "ok" : "FAILED")} -> {Path.Combine(outDir, "perf.json")}");
        return rc;
    }

    static Dictionary<string, string?> Env(Ctx c, JsonObject result)
    {
        var env = c.AppEnv();
        env["GPX_TRACE_FRAMES"] = c.Opt.Workload == "startup" ? null : "1";
        env["GPX_TRACE_STARTUP"] = "1";
        env["GPX_DIAG"] = "1";
        // The app is never activated (GPX_NO_ACTIVATE=1); without this the inactive-window throttle (33 ms) would be measured.
        env["GPX_FRAME_THROTTLE"] = "0";
        if (c.Opt.Workload != "startup")
        {
            env["GPX_PERF"] = c.Opt.Workload;
            // wgpu leaves TIMESTAMP_QUERY off by default; workload runs want gpu_ms. Ignored by the Metal renderer.
            env["GPX_WGPU_TIMESTAMPS"] = "1";
        }
        if (c.Opt.Frames is { } f) env["GPX_PERF_FRAMES"] = f.ToString(CultureInfo.InvariantCulture);
        if (c.Opt.Seconds is { } s) env["GPX_PERF_SECONDS"] = s.ToString(CultureInfo.InvariantCulture);
        if (c.Opt.Phases) env["GPX_PERF_PHASES"] = "1";
        var recorded = (JsonObject)result["env"]!;
        foreach (var kv in env.OrderBy(k => k.Key, StringComparer.Ordinal)) recorded[kv.Key] = kv.Value;
        return env;
    }

    static int Startup(Ctx c, string exe, string outDir, JsonObject result)
    {
        var env = Env(c, result);
        var runs = new JsonArray();
        bool ok = true;
        for (int i = 1; i <= c.Opt.Runs; i++)
        {
            using var p = Launched.Start(exe, [], env, Path.GetFileName(exe), Path.GetDirectoryName(exe), group: false);
            var first = p.WaitTag("GPX_FIRST_PRESENT", TimeSpan.FromSeconds(60), out var fp);
            p.WaitTag("GPX_DIAG", TimeSpan.FromSeconds(2), out var diag);
            long? rss = OsMemory.Sample(p.Proc.Id)?["rss_bytes"]?.L();
            string how = p.Stop();
            Save(p, Path.Combine(outDir, $"startup-{i}.log.gz"));
            var run = new JsonObject { ["run"] = i, ["kind"] = i == 1 ? "first launch" : "warm", ["stopped_by"] = how };
            if (first is null || fp is null) { ok = false; run["error"] = "no GPX_FIRST_PRESENT within 60 s"; }
            else
            {
                long at = fp["presented_ns"] is JsonValue pv && pv.TryGetValue<long>(out var pn) && pn > 0 ? pn : fp["uptime_ns"]!.L();
                run["first_present_ms"] = Math.Round((at - p.SpawnNs) / 1e6, 3);
                run["first_present_kind"] = fp["presented_ns"] is JsonValue v && v.TryGetValue<long>(out var x) && x > 0 ? "presented (on screen)" : "submitted";
                run["renderer"] = fp["renderer"]?.ToString();
                run["rss_bytes_at_first_present"] = rss;
            }
            run["diag"] = diag?.DeepClone();
            runs.Push(run);
            Thread.Sleep(1000);
        }
        result["runs"] = runs;
        var warm = runs.Skip(1).Select(r => r?["first_present_ms"]).Where(v => v is not null).Select(v => v!.D()).ToList();
        if (warm.Count > 0) result["warm_first_present_ms"] = Stats(warm);
        return ok ? 0 : 1;
    }

    static int Workload(Ctx c, string exe, string outDir, JsonObject result)
    {
        var env = Env(c, result);
        using var p = Launched.Start(exe, [], env, Path.GetFileName(exe), Path.GetDirectoryName(exe), group: false);
        var osSamples = new JsonArray();
        long sampleEvery = (long)(c.Opt.SampleMs * 1_000_000);
        long next = 0;
        int budgetS = c.Opt.Seconds is { } s ? s + 120 : 300;
        var deadline = DateTime.UtcNow.AddSeconds(budgetS);
        JsonObject? done = null;
        while (DateTime.UtcNow < deadline && !p.HasExited)
        {
            if (p.WaitTag("GPX_PERF_DONE", TimeSpan.FromMilliseconds(200), out done) is not null) break;
            long now = Clock.UptimeNs();
            if (now >= next && OsMemory.Sample(p.Proc.Id) is { } m) { m["uptime_ns"] = now; osSamples.Push(m); next = now + sampleEvery; }
        }
        done ??= p.WaitTag("GPX_PERF_DONE", TimeSpan.FromSeconds(2), out var late) is not null ? late : null;
        var code = p.WaitExit(TimeSpan.FromSeconds(15));
        string how = code is null ? p.Stop() : "exited";
        Save(p, Path.Combine(outDir, "process.log.gz"));
        result["exit_code"] = code;
        result["ended_by"] = how;
        result["os_samples"] = osSamples;
        var lines = p.Lines();
        Summarize(lines, result);
        // An occluded app can keep ticking and print DONE without drawing a single frame.
        // Keep its memory samples for diagnosis, but don't report a successful rendering run.
        string? error = done is null ? "no GPX_PERF_DONE (timeout or crash)"
            : code is null ? "app did not exit after GPX_PERF_DONE"
            : code != 0 ? $"app exited with code {code}"
            : result["start"] is null ? "no GPX_PERF_START"
            : c.Opt.Workload != "idle" && result["frames"]?.L() == 0 &&
                result["renderer"]?.ToString() is "wgpu" or "metal" or "d3d11" ? "no GPU frames recorded during workload (window occluded?)"
            : null;
        if (error is null) return 0;
        result["error"] = error;
        Ctx.Log(error);
        return 1;
    }

    static void Summarize(List<OutLine> lines, JsonObject result)
    {
        JsonObject? start = null, done = null, diag = null;
        var frames = new List<JsonObject>();
        var presented = new Dictionary<long, long>();
        var samples = new JsonArray();
        var skips = new List<long>();
        foreach (var l in lines)
        {
            if (l.TryTag("GPX_PERF_START", out var j)) start = j;
            else if (l.TryTag("GPX_PERF_DONE", out j)) done = j;
            else if (l.TryTag("GPX_PERF_SAMPLE", out j)) samples.Push(j);
            else if (diag is null && l.TryTag("GPX_DIAG", out j)) diag = j;
            else if (l.TryTag("GPX_FRAME", out j)) frames.Add(j!);
            else if (l.TryTag("GPX_PRESENTED", out j) && j!["presented_ns"] is JsonValue v && v.TryGetValue<long>(out var pn) && pn > 0) presented[j["n"]!.L()] = pn;
            if (l.Text.Contains("frame skipped", StringComparison.Ordinal)) skips.Add(l.RecvNs);
        }
        result["diag"] = diag?.DeepClone();
        result["start"] = start?.DeepClone();
        result["done"] = done?.DeepClone();
        result["app_samples"] = samples;
        if (start is null || done is null) return;
        long t0 = start["uptime_ns"]!.L(), t1 = done["uptime_ns"]!.L();
        // Renderer messages for frames it could not draw (occluded, no drawable) inside the measured span; the runner's receive
        // time is on the same clock as the app's uptime_ns.
        result["skipped_frame_messages"] = skips.Count(t => t >= t0 && t <= t1 + 50_000_000);
        var measured = frames.Where(f => f["uptime_ns"]!.L() >= t0 && f["uptime_ns"]!.L() <= t1).OrderBy(f => f["n"]!.L()).ToList();
        result["frames"] = measured.Count;
        result["renderer"] = measured.Select(f => f["renderer"]?.ToString()).FirstOrDefault(r => r is not null) ?? start["renderer"]?.ToString();
        long refresh = measured.Select(f => f["interval_ns"]?.L() ?? 0).Where(x => x > 0).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        result["refresh_interval_ms"] = refresh > 0 ? Math.Round(refresh / 1e6, 4) : null;
        result["cpu_ms"] = Stats(measured.Select(f => f["cpu_ms"]!.D()).ToList());
        var gpu = measured.Where(f => f["gpu_ms"] is JsonValue).Select(f => f["gpu_ms"]!.D()).ToList();
        result["gpu_ms"] = gpu.Count > 0 ? Stats(gpu) : null;
        result["gpu_ms_reason"] = gpu.Count > 0 ? null : measured.Select(f => f["gpu_ms_reason"]?.ToString()).FirstOrDefault(r => r is not null) ?? "no gpu_ms in GPX_FRAME";

        List<long> times;
        string kind;
        var onScreen = measured.Select(f => presented.TryGetValue(f["n"]!.L(), out var t) ? t : 0).Where(t => t > 0).ToList();
        if (onScreen.Count > measured.Count / 2) { times = onScreen; kind = "presented_ns (on screen, Metal presentedTime)"; }
        else { times = measured.Select(f => f["present_call_ns"]?.L() ?? 0).Where(t => t > 0).ToList(); kind = "present_call_ns (hand-off to the compositor, not on-screen time)"; }
        if (times.Count < 2) { times = measured.Select(f => f["uptime_ns"]!.L()).ToList(); kind = "uptime_ns (submit time; no present timestamps)"; }
        times.Sort();
        var intervals = new List<double>();
        for (int i = 1; i < times.Count; i++) intervals.Add((times[i] - times[i - 1]) / 1e6);
        var pacing = Stats(intervals);
        pacing["source"] = kind;
        if (intervals.Count > 1)
        {
            double mean = intervals.Average();
            pacing["jitter_stddev_ms"] = Math.Round(Math.Sqrt(intervals.Sum(x => (x - mean) * (x - mean)) / (intervals.Count - 1)), 4);
            if (refresh > 0)
            {
                double r = refresh / 1e6;
                pacing["jitter_mean_abs_dev_from_refresh_ms"] = Math.Round(intervals.Average(x => Math.Abs(x - r)), 4);
                pacing["late_intervals_over_1_5x_refresh"] = intervals.Count(x => x > 1.5 * r);
                pacing["missed_refreshes"] = intervals.Where(x => x > 1.5 * r).Sum(x => (int)Math.Round(x / r) - 1);
                pacing["expected_refreshes"] = (int)Math.Round((times[^1] - times[0]) / (double)refresh);
            }
        }
        result["present_interval_ms"] = pacing;
        // Ten-second windows: drift over a long run.
        if (t1 - t0 > 30_000_000_000L)
        {
            var windows = new JsonArray();
            for (long w = t0; w < t1; w += 10_000_000_000L)
            {
                var inW = measured.Where(f => f["uptime_ns"]!.L() >= w && f["uptime_ns"]!.L() < w + 10_000_000_000L).ToList();
                if (inW.Count == 0) continue;
                var cpu = inW.Select(f => f["cpu_ms"]!.D()).ToList();
                var g = inW.Where(f => f["gpu_ms"] is JsonValue).Select(f => f["gpu_ms"]!.D()).ToList();
                windows.Push(new JsonObject
                {
                    ["t_s"] = (w - t0) / 1_000_000_000, ["frames"] = inW.Count,
                    ["cpu_p50"] = Pct(cpu, 0.5), ["cpu_p99"] = Pct(cpu, 0.99),
                    ["gpu_p50"] = g.Count > 0 ? Pct(g, 0.5) : null, ["gpu_p99"] = g.Count > 0 ? Pct(g, 0.99) : null,
                });
            }
            result["windows_10s"] = windows;
        }
    }

    public static JsonObject Stats(List<double> v)
    {
        if (v.Count == 0) return new JsonObject { ["count"] = 0 };
        var s = v.OrderBy(x => x).ToList();
        return new JsonObject
        {
            ["count"] = s.Count, ["mean"] = Math.Round(s.Average(), 4), ["p50"] = Pct(s, 0.5), ["p95"] = Pct(s, 0.95),
            ["p99"] = Pct(s, 0.99), ["min"] = Math.Round(s[0], 4), ["max"] = Math.Round(s[^1], 4),
        };
    }

    // Nearest-rank percentile.
    static double Pct(List<double> v, double p)
    {
        var s = v.OrderBy(x => x).ToList();
        return Math.Round(s[Math.Clamp((int)Math.Ceiling(p * s.Count) - 1, 0, s.Count - 1)], 4);
    }

    static void Save(Launched p, string path)
    {
        using var f = File.Create(path);
        using var z = new GZipStream(f, CompressionLevel.SmallestSize);
        using var w = new StreamWriter(z);
        foreach (var l in p.Lines()) w.WriteLine($"{(l.RecvNs - p.SpawnNs) / 1e6:F3}ms {(l.IsErr ? "E" : "O")} {l.Text}");
    }

    // A macOS .app bundle counts whole; elsewhere the executable's directory (the AOT binary and its native libraries).
    static string AppRoot(string exe)
    {
        int i = exe.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
        return i >= 0 ? exe[..(i + 4)] : Path.GetDirectoryName(exe)!;
    }

    static long DirBytes(string dir) => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
}

/// <summary>OS-level memory of a running process: what the OS charges it, beside the app's own managed-heap samples.</summary>
static class OsMemory
{
    static long s_lastFootprintNs = long.MinValue / 2;

    public static JsonObject? Sample(int pid)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                var o = new JsonObject();
                foreach (var line in File.ReadLines($"/proc/{pid}/status"))
                {
                    var parts = line.Split(':', 2);
                    if (parts.Length != 2) continue;
                    string key = parts[0] switch { "VmRSS" => "rss_bytes", "RssAnon" => "rss_anon_bytes", "VmHWM" => "rss_peak_bytes", "Threads" => "threads", _ => "" };
                    if (key.Length == 0) continue;
                    var val = parts[1].Trim().Split(' ')[0];
                    o[key] = key == "threads" ? long.Parse(val, CultureInfo.InvariantCulture) : long.Parse(val, CultureInfo.InvariantCulture) * 1024;
                }
                o["fds"] = Directory.GetFiles($"/proc/{pid}/fd").Length;
                AddDrmFdinfo(o, pid);
                return o;
            }
            if (OperatingSystem.IsMacOS())
            {
                // phys_footprint (what Activity Monitor shows as Memory, GPU allocations included) needs footprint(1).
                var rss = Sh.Out("/bin/ps", "-o", "rss=", "-p", pid.ToString(CultureInfo.InvariantCulture));
                var o = new JsonObject { ["rss_bytes"] = long.Parse(rss, CultureInfo.InvariantCulture) * 1024 };
                // footprint(1) inspects the task's VM map; at most every 10 s so it does not disturb the frames being measured.
                long now = Clock.UptimeNs();
                if (now - s_lastFootprintNs < 10_000_000_000L) return o;
                s_lastFootprintNs = now;
                var fp = Sh.Out("/usr/bin/footprint", "-p", pid.ToString(CultureInfo.InvariantCulture), "--format", "bytes");
                if (System.Text.RegularExpressions.Regex.Match(fp, @"Footprint: (\d+) B") is { Success: true } total)
                    o["phys_footprint_bytes"] = long.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture);
                // GPU-backed memory the process owns (Metal buffers and textures, IOSurfaces): dirty bytes of those categories.
                long gpu = 0;
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(fp, @"^\s*(\d+) B\s+\d+ B\s+\d+ B\s+\d+\s+(IOAccelerator.*|IOSurface.*)$", System.Text.RegularExpressions.RegexOptions.Multiline))
                    gpu += long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                o["gpu_dirty_bytes"] = gpu;
                return o;
            }
            using var proc = System.Diagnostics.Process.GetProcessById(pid);
            var w = new JsonObject
            {
                ["rss_bytes"] = proc.WorkingSet64, ["private_bytes"] = proc.PrivateMemorySize64, ["handles"] = proc.HandleCount,
                ["threads"] = proc.Threads.Count,
            };
            if (OperatingSystem.IsWindows()) WinGpuMemory.Add(w, pid, proc.Handle);
            return w;
        }
        catch { return null; }
    }

    // Linux DRM client stats (/proc/<pid>/fdinfo, drm-usage-stats): GPU buffer memory and render-engine busy time per DRM
    // client, summed once per drm-client-id because several fds can share one client.
    static void AddDrmFdinfo(JsonObject o, int pid)
    {
        var clients = new Dictionary<string, (long Total, long Resident, long RenderNs)>();
        foreach (var path in Directory.GetFiles($"/proc/{pid}/fdinfo"))
        {
            string? id = null; long total = 0, resident = 0, render = 0;
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    var parts = line.Split(':', 2);
                    if (parts.Length != 2 || !parts[0].StartsWith("drm-", StringComparison.Ordinal)) continue;
                    var v = parts[1].Trim().Split(' ');
                    if (!long.TryParse(v[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) { if (parts[0] == "drm-client-id") id = v[0]; continue; }
                    long scale = v.Length > 1 ? v[1] switch { "KiB" => 1024, "MiB" => 1024 * 1024, "GiB" => 1L << 30, _ => 1 } : 1;
                    switch (parts[0])
                    {
                        case "drm-client-id": id = v[0]; break;
                        case "drm-engine-render": render = n; break;
                        default:
                            if (parts[0].StartsWith("drm-total-", StringComparison.Ordinal)) total += n * scale;
                            else if (parts[0].StartsWith("drm-resident-", StringComparison.Ordinal)) resident += n * scale;
                            break;
                    }
                }
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            if (id is not null) clients[id] = (total, resident, render);
        }
        if (clients.Count == 0) return;
        o["drm_clients"] = clients.Count;
        o["gpu_total_bytes"] = clients.Values.Sum(c => c.Total);
        o["gpu_resident_bytes"] = clients.Values.Sum(c => c.Resident);
        o["gpu_render_busy_ns"] = clients.Values.Sum(c => c.RenderNs);
    }
}
