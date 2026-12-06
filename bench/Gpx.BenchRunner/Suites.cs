using System.Globalization;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

static class Suites
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------------------------------------------------------------- size
    public static int Size(Ctx c)
    {
        var app = c.Opt.App;
        if (!c.EnsurePackaged(app)) { Ctx.Log("package failed"); return 1; }
        var r = c.NewResult("size", "bytes on disk of the Release Native AOT build: the single executable, the sum of all regular files in the .app (logical bytes), the .app's allocated size (du -sk), and the UDZO DMG");
        r["app_size"] = SizeOf(c, app);
        if (c.Opt.BothVariants)
        {
            var vs = new JsonObject();
            foreach (var v in new[] { "wgpu", "nowgpu" })
            {
                c.Opt.Variant = v; var saved = c.Opt.Package; c.Opt.Package = true;
                bool ok = c.EnsurePackaged(app);
                c.Opt.Package = saved;
                vs[v] = ok ? SizeOf(c, app) : new JsonObject { ["error"] = "./gx package " + app + " --wgpu " + (v == "wgpu" ? "on" : "off") + " failed" };
            }
            c.Opt.Variant = null;
            if (vs["wgpu"]?["exe_bytes"] is JsonNode a && vs["nowgpu"]?["exe_bytes"] is JsonNode b) vs["wgpu_exe_delta_bytes"] = a.L() - b.L();
            r["variants"] = vs;
        }
        r["baselines"] = BaselineSizes(c);
        c.Save("size", r);
        Console.WriteLine(Json.Str(r["app_size"]!));
        return 0;
    }

    public static JsonObject SizeOf(Ctx c, string app)
    {
        var bundle = c.AppBundle(app);
        var exe = c.AppExe(app);
        long sum = Directory.EnumerateFiles(bundle, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        var du = Sh.Out("/usr/bin/du", "-sk", bundle).Split('\t')[0];
        var dmg = Directory.EnumerateFiles(c.PackageDir(), app + "-*-osx-arm64.dmg").OrderBy(f => f).LastOrDefault();
        var o = new JsonObject
        {
            ["exe"] = c.Rel(exe),
            ["exe_bytes"] = new FileInfo(exe).Length,
            ["app_bytes"] = sum,
            ["app_alloc_kib"] = long.TryParse(du, out var k) ? k : -1,
            ["files_in_bundle"] = Directory.EnumerateFiles(bundle, "*", SearchOption.AllDirectories).Count(),
            ["dmg"] = dmg is null ? null : c.Rel(dmg),
            ["dmg_bytes"] = dmg is null ? null : new FileInfo(dmg).Length,
            ["segments"] = Sh.Out("/usr/bin/size", "-m", exe).Split('\n').Where(l => l.StartsWith("Segment", StringComparison.Ordinal)).Select(l => l.Trim()).Aggregate(new JsonArray(), (a, l) => { a.Push(l); return a; }),
            ["mtime_utc"] = File.GetLastWriteTimeUtc(exe).ToString("O", Inv),
        };
        return o;
    }

    static JsonArray BaselineSizes(Ctx c)
    {
        var a = new JsonArray();
        foreach (var (name, path, what) in Baselines.Executables(c))
            if (File.Exists(path)) a.Push(new JsonObject { ["name"] = name, ["what"] = what, ["exe"] = c.Rel(path), ["exe_bytes"] = new FileInfo(path).Length });
        return a;
    }

    // ---------------------------------------------------------------- startup
    public static int Startup(Ctx c)
    {
        var app = c.Opt.App;
        if (!c.EnsurePackaged(app)) { Ctx.Log("package failed"); return 1; }
        var raw = c.RawDir("startup");
        var r = c.NewResult("startup", "start: driver clock (CLOCK_UPTIME_RAW) immediately before Process.Start of the bundle executable; end: the app's GPX_FIRST_PRESENT uptime_ns (after [commandBuffer commit] of the first frame with presentDrawable) and, when reported, presented_ns (CAMetalDrawable presentedTime). Each run is a fresh process, killed after the first present. cold-ish = first launch of a fresh copy of the bundle at a new path (file pages likely still in the OS cache: true cold start after reboot/purge is NOT measured); warm = repeated launches of the same bundle after one discarded launch.");
        r["exe_bytes"] = new FileInfo(c.AppExe(app)).Length;
        var cold = new JsonArray(); var warm = new JsonArray();
        var coldRoot = Path.Combine(c.Root, "artifacts/bench/cold-" + c.Stamp);
        for (int i = 0; i < c.Opt.Cold; i++)
        {
            var dst = Path.Combine(coldRoot, i.ToString(Inv), app + ".app");
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            Sh.Run("/usr/bin/ditto", c.AppBundle(app), dst);
            var exe = Path.Combine(dst, "Contents/MacOS", app);
            cold.Push(StartupRun(c, exe, [], "GPX_FIRST_PRESENT", Path.Combine(raw, $"cold-{i}.log")));
            Thread.Sleep(500);
        }
        try { Directory.Delete(coldRoot, true); } catch { }
        StartupRun(c, c.AppExe(app), [], "GPX_FIRST_PRESENT", Path.Combine(raw, "warm-discarded.log"));
        for (int i = 0; i < c.Opt.Runs; i++)
        {
            warm.Push(StartupRun(c, c.AppExe(app), [], "GPX_FIRST_PRESENT", Path.Combine(raw, $"warm-{i}.log")));
            Thread.Sleep(300);
        }
        r["cold_ish"] = Summarize(cold);
        r["warm"] = Summarize(warm);
        r["runs_cold_ish"] = cold;
        r["runs_warm"] = warm;
        r["raw_logs"] = c.Rel(raw);
        c.Save("startup", r);
        Console.WriteLine($"startup {app}: cold-ish median {r["cold_ish"]!["first_present_ms"]?["median"]} ms, warm median {r["warm"]!["first_present_ms"]?["median"]} ms p90 {r["warm"]!["first_present_ms"]?["p90"]} ms");
        return warm.All(x => x!["ok"]!.GetValue<bool>()) ? 0 : 1;
    }

    public static JsonObject StartupRun(Ctx c, string exe, string[] args, string tag, string logPath, Dictionary<string, string?>? extraEnv = null)
    {
        var env = c.AppEnv();
        if (extraEnv is not null) foreach (var kv in extraEnv) env[kv.Key] = kv.Value;
        string front0 = Machine.Frontmost();
        using var p = Launched.Start(exe, args, env, Path.GetFileName(exe));
        var line = p.WaitTag(tag, TimeSpan.FromSeconds(30), out var pl);
        string front1 = Machine.Frontmost();
        var stop = p.Stop();
        p.SaveLog(logPath);
        var o = new JsonObject
        {
            ["ok"] = line is not null,
            ["spawn_call_ms"] = Stats.R((p.StartedNs - p.SpawnNs) / 1e6),
            ["frontmost_before"] = front0,
            ["frontmost_after"] = front1,
            ["ended_by"] = stop,
        };
        if (line is null) { o["error"] = $"no {tag} line within 30 s (exited: {p.HasExited})"; return o; }
        long t = pl!["uptime_ns"]?.L() ?? line.RecvNs;
        o["first_present_ms"] = Stats.R((t - p.SpawnNs) / 1e6);
        o["line_received_ms"] = Stats.R((line.RecvNs - p.SpawnNs) / 1e6);
        if (pl["presented_ns"] is JsonValue pv && pv.TryGetValue<long>(out var pres) && pres > 0)
            o["presented_ms"] = Stats.R((pres - p.SpawnNs) / 1e6);
        o["renderer"] = pl["renderer"]?.GetValue<string>();
        o["renderer_info"] = RendererInfo(p);
        return o;
    }

    /// <summary>The app's GPX_DIAG line (renderer, backend, adapter, software flag ...), verbatim, or null.</summary>
    public static JsonNode? RendererInfo(Launched p)
    {
        foreach (var l in p.Lines()) if (l.TryTag("GPX_DIAG", out var d)) return d!.DeepClone();
        return null;
    }

    static JsonObject Summarize(JsonArray runs)
    {
        double[] Get(string k) => runs.Where(x => x![k] is not null).Select(x => x![k]!.D()).ToArray();
        return new JsonObject
        {
            ["ok_runs"] = runs.Count(x => x!["ok"]!.GetValue<bool>()),
            ["first_present_ms"] = Stats.Summary(Get("first_present_ms")),
            ["presented_ms"] = Stats.Summary(Get("presented_ms")),
            ["renderers"] = Json.Arr(runs.Select(x => x!["renderer"]?.GetValue<string>() ?? "?").Distinct()),
        };
    }

    // ---------------------------------------------------------------- idle
    public static int Idle(Ctx c)
    {
        var app = c.Opt.App;
        if (!c.EnsurePackaged(app)) { Ctx.Log("package failed"); return 1; }
        var raw = c.RawDir("idle");
        var r = c.NewResult("idle", "launch the bundle exe (no input), wait for GPX_FIRST_PRESENT, wait 5 s, then memory = phys_footprint from footprint(1) and RSS from ps; then CPU = process CPU time delta (ps time) over the next 10 s wall clock, as % of one core; frames = GPX_FRAME present lines (GPX_TRACE_FRAMES=1) inside that 10 s window (expected 0 when nothing is dirty).");
        var runs = new JsonArray();
        for (int i = 0; i < c.Opt.IdleRuns; i++) runs.Push(IdleRun(c, c.AppExe(app), [], "GPX_FIRST_PRESENT", Path.Combine(raw, $"run-{i}.log")));
        r["summary"] = SummarizeIdle(runs);
        r["runs"] = runs;
        r["raw_logs"] = c.Rel(raw);
        c.Save("idle", r);
        Console.WriteLine($"idle {app}: {Json.Str(r["summary"]!)}");
        return runs.All(x => x!["ok"]!.GetValue<bool>()) ? 0 : 1;
    }

    public static JsonObject SummarizeIdle(JsonArray runs)
    {
        double[] Get(string k) => runs.Where(x => x![k] is not null).Select(x => x![k]!.D()).ToArray();
        return new JsonObject
        {
            ["phys_footprint_mib"] = Stats.Summary(Get("phys_footprint_mib")),
            ["rss_mib"] = Stats.Summary(Get("rss_mib")),
            ["cpu_pct_10s"] = Stats.Summary(Get("cpu_pct_10s")),
            ["frames_in_10s"] = Stats.Summary(Get("frames_in_10s"), 0),
        };
    }

    public static JsonObject IdleRun(Ctx c, string exe, string[] args, string readyTag, string logPath)
    {
        using var p = Launched.Start(exe, args, c.AppEnv(frames: true), Path.GetFileName(exe));
        var o = new JsonObject();
        var ready = p.WaitTag(readyTag, TimeSpan.FromSeconds(30), out _);
        if (ready is null) { o["ok"] = false; o["error"] = $"no {readyTag} within 30 s"; p.Stop(); p.SaveLog(logPath); return o; }
        Thread.Sleep(5000);
        string pid = p.Proc.Id.ToString(Inv);
        var fp = Sh.Run("/usr/bin/footprint", "-p", pid, "-f", "bytes", "--noCategories").Out;
        long Bytes(string key)
        {
            foreach (var l in fp.Split('\n'))
            {
                var t = l.Trim();
                if (t.StartsWith(key + ":", StringComparison.Ordinal) && long.TryParse(t[(key.Length + 1)..].Trim().Split(' ')[0], out var v)) return v;
            }
            return -1;
        }
        long phys = Bytes("phys_footprint"), peak = Bytes("phys_footprint_peak");
        long.TryParse(Sh.Out("/bin/ps", "-o", "rss=", "-p", pid), out var rssKib);
        double cpu0 = CpuSeconds(pid); long t0 = Clock.UptimeNs();
        Thread.Sleep(10_000);
        double cpu1 = CpuSeconds(pid); long t1 = Clock.UptimeNs();
        o["renderer_info"] = RendererInfo(p);
        int frames = p.Lines().Count(l => l.RecvNs >= t0 && l.RecvNs <= t1 && l.TryTag("GPX_FRAME", out _));
        int framesTotal = p.Lines().Count(l => l.TryTag("GPX_FRAME", out _));
        bool exited = p.HasExited;
        o["ok"] = phys > 0 && !exited;
        o["phys_footprint_mib"] = Stats.R(phys / 1048576.0, 2);
        o["phys_footprint_peak_mib"] = Stats.R(peak / 1048576.0, 2);
        o["rss_mib"] = Stats.R(rssKib / 1024.0, 2);
        o["cpu_s_10s"] = Stats.R(cpu1 - cpu0, 3);
        o["cpu_pct_10s"] = Stats.R((cpu1 - cpu0) / ((t1 - t0) / 1e9) * 100.0, 2);
        o["frames_in_10s"] = frames;
        o["frames_total"] = framesTotal;
        o["frame_trace_seen"] = framesTotal > 0;
        o["cpu_resolution_s"] = 0.01;
        if (exited) o["error"] = "process exited during the idle window";
        p.Stop();
        p.SaveLog(logPath);
        return o;
    }

    /// <summary>Process CPU time (user+sys) in seconds from ps 'time' ([[dd-]hh:]mm:ss.ss).</summary>
    public static double CpuSeconds(string pid)
    {
        var s = Sh.Out("/bin/ps", "-o", "time=", "-p", pid);
        if (s.Length == 0) return double.NaN;
        double total = 0;
        foreach (var part in s.Replace('-', ':').Split(':')) total = total * 60 + double.Parse(part, Inv);
        return total;
    }

    // ---------------------------------------------------------------- scroll
    public static int Scroll(Ctx c) => ScrollLike(c, "scroll", "scroll", c.Opt.App, c.Opt.Renderer is null ? [null] : [c.Opt.Renderer], "GPX_BENCH=scroll workload inside the Release .app: 10,000-row uniform_list scrolled programmatically every frame for N frames after a warmup (see coord/issues/D-bench.md). " + ScrollEndpoints);

    /// <summary>DX12: KitGallery's 100,000-row Kit DataGrid scrolled every frame (GPX_BENCH=datagrid-scroll, coord/issues/K-E-datagrid-bench-and-gx-add.md),
    /// once per renderer (metal and wgpu unless --renderer is given). Adds layout_nodes (rendered node count) and max_visible_rows.</summary>
    public static int Datagrid(Ctx c) => ScrollLike(c, "datagrid", "datagrid-scroll", c.Opt.App == "Showcase" ? "KitGallery" : c.Opt.App,
        c.Opt.Renderer is null ? ["metal", "wgpu"] : [c.Opt.Renderer],
        "GPX_BENCH=datagrid-scroll workload inside the Release .app: Gpx.Kit DataGrid with 100,000 rows scrolled programmatically every frame for N frames after a warmup (K's contract, same JSON as D's scroll). layout_nodes = layout nodes per frame for the whole window (bounded = virtualized). " + ScrollEndpoints);

    const string ScrollEndpoints = "CPU frame time and GPU time are measured inside the app (app definitions copied into each run). Present intervals and dropped frames are computed by this driver from the GPX_FRAME present timestamps: dropped = intervals > 1.5x the nominal display interval; missed_vsyncs = sum(round(interval/nominal) - 1). A run without its result line within 180 s is a FAIL.";

    static int ScrollLike(Ctx c, string suite, string benchName, string app, string?[] renderers, string endpoints)
    {
        if (!c.EnsurePackaged(app)) { Ctx.Log("package failed"); return 1; }
        var raw = c.RawDir(suite);
        var r = c.NewResult(suite, endpoints);
        r["app"] = app;
        var runs = new JsonArray();
        foreach (var renderer in renderers)
        for (int i = 0; i < c.Opt.ScrollRuns; i++)
        {
            string tag = (renderer is null ? "" : renderer + "-") + "run-" + i;
            var outFile = Path.Combine(raw, tag + ".json");
            var env = c.AppEnv(frames: true);
            if (renderer is not null) env["GPX_RENDERER"] = renderer;
            env["GPX_BENCH"] = benchName; env["GPX_BENCH_RAW"] = "1"; env["GPX_BENCH_OUT"] = outFile;
            env["GPX_BENCH_FRAMES"] = c.Opt.Frames.ToString(Inv);
            using var p = Launched.Start(c.AppExe(app), [], env, app);
            var code = p.WaitExit(TimeSpan.FromSeconds(180));
            var stop = code is null ? p.Stop() : "exited";
            p.SaveLog(Path.Combine(raw, tag + ".log"));
            JsonObject? res = null;
            foreach (var l in p.Lines()) if (l.TryTag("GPX_BENCH_RESULT", out var pl)) res = pl;
            if (res is null && File.Exists(outFile)) res = Json.TryParse(File.ReadAllText(outFile)) as JsonObject;
            var run = new JsonObject { ["requested_renderer"] = renderer ?? "app default", ["exit_code"] = code, ["ended_by"] = stop, ["ok"] = code == 0 && res is not null };
            if (res is not null)
            {
                int warmup = res["warmup"] is JsonNode wn ? (int)wn.D() : 60;
                foreach (var k in new[] { "renderer", "platform", "window", "rows", "frames", "warmup", "px_per_frame", "cpu_definition", "gpu_definition", "first_row_end", "scroll_px_total", "frames_presented", "wall_s", "bench", "layout_nodes", "max_visible_rows", "gpu_samples" })
                    if (res[k] is not null) run[k] = res[k]!.DeepClone();
                run["cpu_frame_ms"] = FromSamples(res, "cpu_samples_ms", "cpu_frame_ms");
                run["gpu_frame_ms"] = FromSamples(res, "gpu_samples_ms", "gpu_frame_ms");
                var pres = PresentStats(p.Lines(), warmup);
                run["presents"] = pres;
                // Same-source GPU/CPU per frame for both lanes (W2-E-bench-gpu-from-trace.md): post-warmup GPX_FRAME gpu_ms / cpu_ms.
                run["gpu_frame_ms_trace"] = TraceField(p.Lines(), warmup, "gpu_ms");
                run["renderer_cpu_ms_trace"] = TraceField(p.Lines(), warmup, "cpu_ms");
                run["renderer_info"] = RendererInfo(p);
                // A run only counts when the window actually presented the measured frames (per-frame trace lines present).
                int traced = pres["frames_traced"] is JsonNode ft ? (int)ft.D() : 0;
                int wanted = (res["frames"] is JsonNode fw ? (int)fw.D() : c.Opt.Frames);
                bool presentedOk = traced >= wanted * 0.9;
                run["presented_ok"] = presentedOk;
                if (!presentedOk)
                {
                    run["ok"] = false;
                    run["fail_reason"] = $"only {traced} presented frames traced for {wanted} measured frames: CPU/GPU numbers do not describe on-screen frames";
                }
            }
            runs.Push(run);
            Thread.Sleep(500);
        }
        r["runs"] = runs;
        r["raw"] = c.Rel(raw);
        c.Save(suite, r);
        foreach (var run in runs) Console.WriteLine($"{suite} run ({run!["requested_renderer"]}, ok {run["ok"]}): cpu " + run!["cpu_frame_ms"]?.ToJsonString() + " gpu " + run["gpu_frame_ms"]?.ToJsonString() + " gpu_trace " + run["gpu_frame_ms_trace"]?.ToJsonString() + " presents " + run["presents"]?.ToJsonString() + (run["layout_nodes"] is null ? "" : " layout_nodes " + run["layout_nodes"]!.ToJsonString()));
        return runs.All(x => x!["ok"]!.GetValue<bool>()) ? 0 : 1;
    }

    static JsonNode? FromSamples(JsonObject res, string samplesKey, string summaryKey)
    {
        if (res[samplesKey] is JsonArray arr && arr.Count > 0)
        {
            var s = Stats.Summary(arr.Select(x => x!.D()));
            s["source"] = "driver percentiles over the app's raw " + samplesKey;
            return s;
        }
        return res[summaryKey]?.DeepClone();
    }

    /// <summary>Summary of one numeric field of the GPX_FRAME lines after the first <paramref name="skip"/> lines (nulls skipped;
    /// n_null and the first *_reason recorded). Both renderers print gpu_ms (Metal: command buffer GPU time; wgpu: TIMESTAMP_QUERY
    /// pass timestamps) and cpu_ms (Metal: encode; wgpu: Draw start to submit), so this is a same-source comparison between lanes.</summary>
    public static JsonObject TraceField(List<OutLine> lines, int skip, string field)
    {
        var v = new List<double>(); int seen = 0, nulls = 0; string? reason = null;
        foreach (var l in lines)
        {
            if (!l.TryTag("GPX_FRAME", out var f)) continue;
            if (seen++ < skip) continue;
            if (f![field] is JsonValue jv && jv.TryGetValue<double>(out var d)) v.Add(d);
            else { nulls++; reason ??= f[field + "_reason"]?.ToString(); }
        }
        var o = v.Count > 0 ? Stats.Summary(v) : new JsonObject { ["n"] = 0 };
        o["n_null"] = nulls;
        if (reason is not null) o["null_reason"] = reason;
        o["source"] = "GPX_FRAME " + field + " (post-warmup lines)";
        return o;
    }

    public static JsonObject PresentStats(List<OutLine> lines, int skip)
    {
        var ts = new List<long>(); var nominal = new List<double>();
        // A prints presented_ns in a separate GPX_PRESENTED {"n","presented_ns"} line (drawable presented handler); null when the
        // compositor did not show the drawable (e.g. occluded window). Use it when present, else the commit-side uptime_ns.
        var presented = new Dictionary<long, long>();
        foreach (var l in lines)
            if (l.TryTag("GPX_PRESENTED", out var pp) && pp!["n"] is JsonNode pn && pp["presented_ns"] is JsonValue pv0 && pv0.TryGetValue<long>(out var pr0) && pr0 > 0)
                presented[pn.L()] = pr0;
        // One timestamp source per run: mixing presented_ns and commit-side uptime_ns gives bogus (even negative) intervals.
        // presented_ns is used when at least 90 % of the measured frames have it; frames without one were not shown, so they are
        // left out and the gap shows up as a longer interval between the frames that were shown. Otherwise commit-side for all.
        var commit = new List<long>(); var pres = new List<long?>();
        foreach (var l in lines)
        {
            if (!l.TryTag("GPX_FRAME", out var f)) continue;
            commit.Add(f!["uptime_ns"]?.L() ?? l.RecvNs);
            pres.Add(f["n"] is JsonNode fn && presented.TryGetValue(fn.L(), out var pr) ? pr : null);
            if (f["interval_ns"] is JsonValue iv && iv.TryGetValue<double>(out var n) && n > 0) nominal.Add(n);
        }
        int measured = Math.Max(0, commit.Count - skip), presentedUsed = pres.Skip(skip).Count(p => p is not null);
        bool usePresented = measured > 0 && presentedUsed >= 0.9 * measured;
        for (int i = skip; i < commit.Count; i++)
            if (!usePresented) ts.Add(commit[i]); else if (pres[i] is long pv) ts.Add(pv);
        var o = new JsonObject
        {
            ["frames_traced"] = commit.Count,
            ["timestamps"] = usePresented ? $"presented_ns (GPX_PRESENTED; {presentedUsed}/{measured} measured frames had one)" : $"commit-side uptime_ns ({presentedUsed}/{measured} measured frames had presented_ns)",
            ["frames_without_presented_ns"] = measured - presentedUsed,
        };
        if (ts.Count < 3) { o["note"] = "too few GPX_FRAME lines (A's per-frame trace missing?)"; return o; }
        var iv2 = new List<double>();
        for (int i = 1; i < ts.Count; i++) iv2.Add((ts[i] - ts[i - 1]) / 1e6);
        double nom = nominal.Count > 0 ? nominal.OrderBy(x => x).ElementAt(nominal.Count / 2) / 1e6 : iv2.OrderBy(x => x).ElementAt(iv2.Count / 2);
        o["nominal_interval_ms"] = Stats.R(nom);
        o["nominal_source"] = nominal.Count > 0 ? "GPX_FRAME interval_ns" : "median observed interval (no interval_ns reported)";
        o["interval_ms"] = Stats.Summary(iv2);
        o["dropped"] = iv2.Count(x => x > 1.5 * nom);
        o["missed_vsyncs"] = iv2.Sum(x => Math.Max(0, (int)Math.Round(x / nom) - 1));
        o["measured_intervals"] = iv2.Count;
        return o;
    }

    // ---------------------------------------------------------------- baselines + misc
    public static int Baseline(Ctx c)
    {
        var raw = c.RawDir("baseline");
        var r = c.NewResult("baseline", "reference floors on the same machine: (1) gpx-hello = a Native AOT .NET console app that prints GPX_READY with its uptime_ns and exits or sleeps (runtime floor); (2) metal-objc = a minimal Objective-C AppKit app (bench/baseline-native, built with Xcode clang) that opens one window with a CAMetalLayer, clears it and prints GPX_FIRST_PRESENT in the same format (AppKit+Metal floor). Same startup/idle endpoints as the startup/idle suites.");
        var list = new JsonArray();
        foreach (var (name, exe, what) in Baselines.Executables(c))
        {
            if (!File.Exists(exe)) { list.Push(new JsonObject { ["name"] = name, ["missing"] = c.Rel(exe) }); continue; }
            string tag = name == "gpx-hello" ? "GPX_READY" : "GPX_FIRST_PRESENT";
            var startup = new JsonArray();
            StartupRun(c, exe, name == "gpx-hello" ? ["--exit"] : [], tag, Path.Combine(raw, $"{name}-startup-discarded.log")); // discarded warm-up
            for (int i = 0; i < c.Opt.Runs; i++)
                startup.Push(StartupRun(c, exe, name == "gpx-hello" ? ["--exit"] : [], tag, Path.Combine(raw, $"{name}-startup-{i}.log")));
            var idle = new JsonArray();
            for (int i = 0; i < Math.Min(c.Opt.IdleRuns, 3); i++)
                idle.Push(IdleRun(c, exe, name == "gpx-hello" ? ["--sleep"] : [], tag, Path.Combine(raw, $"{name}-idle-{i}.log")));
            double[] fp = startup.Where(x => x!["first_present_ms"] is not null).Select(x => x!["first_present_ms"]!.D()).ToArray();
            list.Push(new JsonObject
            {
                ["name"] = name, ["what"] = what, ["exe"] = c.Rel(exe), ["exe_bytes"] = new FileInfo(exe).Length,
                ["startup_ms"] = Stats.Summary(fp), ["idle"] = SummarizeIdle(idle), ["startup_runs"] = startup, ["idle_runs"] = idle,
            });
        }
        r["baselines"] = list;
        c.Save("baseline", r);
        foreach (var b in list) Console.WriteLine($"{b!["name"]}: startup {b["startup_ms"]?.ToJsonString()} idle {b["idle"]?.ToJsonString()}");
        return 0;
    }

    public static int ClockCheck(Ctx c)
    {
        Console.WriteLine($"Stopwatch.Frequency={System.Diagnostics.Stopwatch.Frequency} skew_ns={Clock.StopwatchSkewNs()} uptime_ns={Clock.UptimeNs()}");
        return 0;
    }

    public static int All(Ctx c)
    {
        int rc = 0;
        rc |= Size(c);
        c.Opt.Package = false;
        rc |= Startup(c);
        rc |= Idle(c);
        rc |= Scroll(c);
        rc |= Baseline(c);
        rc |= DevLoop.Run(c);
        return rc;
    }
}

static class Baselines
{
    public static IEnumerable<(string Name, string Exe, string What)> Executables(Ctx c)
    {
        yield return ("gpx-hello", Path.Combine(c.Root, "artifacts/gx/publish/Gpx.BaselineHello/Gpx.BaselineHello"), "Native AOT .NET 11 console app, no UI");
        yield return ("metal-objc", Path.Combine(c.Root, "artifacts/gx/baseline-native/GpxMetalBaseline.app/Contents/MacOS/GpxMetalBaseline"), "Objective-C AppKit window + CAMetalLayer clear, no .NET");
    }
}
