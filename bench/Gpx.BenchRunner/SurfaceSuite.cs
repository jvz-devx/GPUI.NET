using System.Globalization;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>DX13: surface frame pacing (bench/Gpx.SurfaceBench, GPX_BENCH=surface). Per renderer (metal and wgpu unless --renderer)
/// path (GPX_SURFACE_PATHS, default "cpu,gpu": CPU upload or a native GPU target) and producer rate (GPX_SURFACE_RATES, default
/// "60,0"; 0 = as fast as possible), c.Opt.ScrollRuns runs.</summary>
static class SurfaceSuite
{
    const string App = "Gpx.SurfaceBench";
    const string Endpoints = "A background producer thread fills a 640x360 pt SurfaceSource (CPU upload path, SurfaceFrame.Submit) at the requested rate. Latency = producer time just before Submit -> end of the first window frame that drew that generation (IWindowInspector.OnFrame, after the frame was handed to the platform). Update interval = time between consecutive window frames showing a new generation. skipped_generations = submitted generations never drawn (overtaken). Presents/GPU/CPU per window frame from GPX_FRAME lines (same source for both renderers). A run is ok only if the app reports ok (all measured updates reached a frame) and exits 0 within 90 s.";

    public static int Run(Ctx c)
    {
        if (!c.EnsurePackaged(App)) { Ctx.Log("package failed"); return 1; }
        var raw = c.RawDir("surface");
        var r = c.NewResult("surface", Endpoints);
        r["app"] = App;
        string[] renderers = c.Opt.Renderer is null ? ["metal", "wgpu"] : [c.Opt.Renderer];
        string[] rates = (Environment.GetEnvironmentVariable("GPX_SURFACE_RATES") ?? "60,0").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var runs = new JsonArray();
        string[] paths = (Environment.GetEnvironmentVariable("GPX_SURFACE_PATHS") ?? "cpu,gpu").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var renderer in renderers)
        foreach (var path in paths)
        foreach (var rate in rates)
        for (int i = 0; i < c.Opt.ScrollRuns; i++)
        {
            string tag = $"{renderer}-{path}-hz{rate}-run-{i}";
            var outFile = Path.Combine(raw, tag + ".json");
            var env = c.AppEnv(frames: true);
            env["GPX_RENDERER"] = renderer;
            env["GPX_BENCH"] = "surface"; env["GPX_SURFACE_HZ"] = rate; env["GPX_SURFACE_PATH"] = path; env["GPX_BENCH_OUT"] = outFile;
            env["GPX_BENCH_FRAMES"] = c.Opt.Frames.ToString(CultureInfo.InvariantCulture);
            using var p = Launched.Start(c.AppExe(App), [], env, App);
            var code = p.WaitExit(TimeSpan.FromSeconds(90));
            var stop = code is null ? p.Stop() : "exited";
            p.SaveLog(Path.Combine(raw, tag + ".log"));
            JsonObject? res = null;
            foreach (var l in p.Lines()) if (l.TryTag("GPX_BENCH_RESULT", out var pl)) res = pl;
            if (res is null && File.Exists(outFile)) res = Json.TryParse(File.ReadAllText(outFile)) as JsonObject;
            bool appOk = res?["ok"] is JsonValue okv && okv.TryGetValue<bool>(out var okb) && okb;
            var run = new JsonObject { ["requested_renderer"] = renderer, ["requested_path"] = path, ["producer_hz"] = rate, ["exit_code"] = code, ["ended_by"] = stop, ["ok"] = code == 0 && appOk };
            if (res is not null)
            {
                foreach (var k in new[] { "renderer", "window", "surface", "producer_hz_requested", "warmup", "frames", "shown_updates", "produced", "begin_frame_null", "dropped_overtaken", "skipped_generations", "window_frames", "frames_presented", "wall_s", "shown_rate_hz", "fail_reason", "latency_definition", "interval_definition" })
                    if (res[k] is not null) run[k] = res[k]!.DeepClone();
                run["latency_ms"] = Summ(res, "latency_samples_ms");
                run["update_interval_ms"] = Summ(res, "update_interval_samples_ms");
                run["fill_ms"] = Summ(res, "fill_samples_ms");
            }
            int skip = 30;
            run["presents"] = Suites.PresentStats(p.Lines(), skip);
            run["gpu_frame_ms_trace"] = Suites.TraceField(p.Lines(), skip, "gpu_ms");
            run["renderer_cpu_ms_trace"] = Suites.TraceField(p.Lines(), skip, "cpu_ms");
            run["renderer_info"] = Suites.RendererInfo(p);
            runs.Push(run);
            Console.WriteLine($"surface run ({renderer}, {path}, {rate} Hz, ok {run["ok"]}): shown {run["shown_updates"]} rate {run["shown_rate_hz"]} Hz latency {run["latency_ms"]?.ToJsonString()} interval {run["update_interval_ms"]?.ToJsonString()} skipped {run["skipped_generations"]} gpu_trace {run["gpu_frame_ms_trace"]?.ToJsonString()}{(run["fail_reason"] is JsonNode fr ? " FAIL " + fr : "")}");
            Thread.Sleep(500);
        }
        r["runs"] = runs;
        r["raw"] = c.Rel(raw);
        c.Save("surface", r);
        return runs.All(x => x!["ok"]!.GetValue<bool>()) ? 0 : 1;
    }

    static JsonNode Summ(JsonObject res, string key)
    {
        if (res[key] is JsonArray a && a.Count > 0) { var s = Stats.Summary(a.Select(x => x!.D())); s["source"] = "driver percentiles over the app's " + key; return s; }
        return new JsonObject { ["n"] = 0 };
    }
}
