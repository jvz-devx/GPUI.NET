using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>Dev-loop benchmark on bench/Gpx.DevLoopApp (E's own small Gpx app, so edits never touch other agents' files).
/// Edits only bench/Gpx.DevLoopApp/Edit.cs (restored afterwards).</summary>
static class DevLoop
{
    const string App = "Gpx.DevLoopApp";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(Ctx c)
    {
        var proj = Path.Combine(c.Root, "bench", App, App + ".csproj");
        var editFile = Path.Combine(c.Root, "bench", App, "Edit.cs");
        if (!File.Exists(proj)) { Ctx.Log("missing " + c.Rel(proj)); return 1; }
        var original = File.ReadAllText(editFile);
        var raw = c.RawDir("devloop");
        var dotnet = Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!, "dotnet");
        var r = c.NewResult("devloop", "clean build = dotnet build (Debug, JIT) into a fresh ArtifactsPath with the Roslyn compiler server shut down first (NuGet package cache warm, no network); warm build = one-line edit of bench/Gpx.DevLoopApp/Edit.cs then incremental dotnet build into the same ArtifactsPath; start = Process.Start of the built apphost -> GPX_FIRST_PRESENT uptime_ns; edit-to-visible (warm) = build + start, and the app's GPX_DEVLOOP line proves the new label was rendered. Hot reload = dotnet watch: file write -> GPX_HOT_RELOAD (B's MetadataUpdateHandler) -> GPX_DEVLOOP render with the new label -> next GPX_FRAME present. AOT publish clean/warm = dotnet publish -c Release -r osx-arm64 -p:PublishAot=true into a fresh ArtifactsPath, then again after a one-line edit.");
        r["app"] = App;
        int rc = 0;
        int n = 0;
        string Label() => $"devloop edit {c.Stamp} #{++n}";
        string phase = Environment.GetEnvironmentVariable("GPX_DEVLOOP_PHASE") ?? "all";   // jit | hot | aot | all
        r["phase"] = phase;
        try
        {
            if (phase is "all" or "jit") {
            // 1+2: JIT clean and warm
            var art = Path.Combine(c.Root, "artifacts/bench/devloop-" + c.Stamp);
            var jit = new JsonObject();
            Sh.Run(dotnet, "build-server", "shutdown", "--vbcscompiler");
            var lbl0 = Label(); WriteLabel(editFile, original, lbl0);
            string jlbl = lbl0;
            jit["clean"] = BuildAndStart(c, dotnet, proj, art, jlbl, Path.Combine(raw, "jit-clean"), clean: true);
            var warm = new JsonArray();
            for (int i = 0; i < Math.Max(3, Math.Min(c.Opt.Runs, 5)); i++)
            {
                jlbl = Label(); WriteLabel(editFile, original, jlbl);
                warm.Push(BuildAndStart(c, dotnet, proj, art, jlbl, Path.Combine(raw, $"jit-warm-{i}"), clean: false));
            }
            jit["warm_runs"] = warm;
            jit["warm_total_s"] = Stats.Summary(warm.Where(x => x!["total_s"] is not null).Select(x => x!["total_s"]!.D()));
            jit["warm_build_s"] = Stats.Summary(warm.Where(x => x!["build_s"] is not null).Select(x => x!["build_s"]!.D()));
            r["jit"] = jit;
            TryDelete(art);
            SavePartial(c, r, "after JIT clean/warm");
            }
            string lbl;

            if (phase is "all" or "hot") {
            // 3: hot reload
            lbl = Label(); WriteLabel(editFile, original, lbl);
            r["hot_reload"] = HotReload(c, dotnet, proj, editFile, original, Label, Path.Combine(raw, "hot-reload.log"));
            SavePartial(c, r, "after hot reload");
            }

            if (phase is "all" or "aot") {
            // 4: AOT publish clean vs warm
            var aotArt = Path.Combine(c.Root, "artifacts/bench/devloop-aot-" + c.Stamp);
            var aot = new JsonObject();
            lbl = Label(); WriteLabel(editFile, original, lbl);
            aot["clean"] = Publish(c, dotnet, proj, aotArt, lbl, Path.Combine(raw, "aot-clean"));
            lbl = Label(); WriteLabel(editFile, original, lbl);
            aot["warm"] = Publish(c, dotnet, proj, aotArt, lbl, Path.Combine(raw, "aot-warm"));
            r["aot_publish"] = aot;
            TryDelete(aotArt);
            }
        }
        catch (Exception e) { r["error"] = e.ToString(); rc = 1; }
        finally { File.WriteAllText(editFile, original); }
        r["raw"] = c.Rel(raw);
        c.Save("devloop", r);
        Console.WriteLine(Json.Str(new JsonObject
        {
            ["jit_clean"] = r["jit"]?["clean"]?["total_s"]?.DeepClone(),
            ["jit_warm_median"] = r["jit"]?["warm_total_s"]?["median"]?.DeepClone(),
            ["hot_reload"] = r["hot_reload"]?["edit_to_present_ms"]?.DeepClone(),
            ["aot_clean_s"] = r["aot_publish"]?["clean"]?["publish_s"]?.DeepClone(),
            ["aot_warm_s"] = r["aot_publish"]?["warm"]?["publish_s"]?.DeepClone(),
        }));
        return rc;
    }

    /// <summary>Writes the result so far (same file the final Save overwrites), so a killed run still leaves its measurements.</summary>
    static void SavePartial(Ctx c, JsonObject r, string phase)
    {
        var path = Path.Combine(c.Root, "results/bench", $"devloop-{c.Stamp}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        r["partial_after"] = phase;
        File.WriteAllText(path, Json.Str(r) + "\n");
        r.Remove("partial_after");
    }

    static void WriteLabel(string file, string original, string label)
    {
        const string marker = "/*LABEL*/";
        int i = original.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) throw new InvalidOperationException("Edit.cs lacks the /*LABEL*/ marker");
        int q1 = original.IndexOf('"', i), q2 = original.IndexOf('"', q1 + 1);
        File.WriteAllText(file, original[..(q1 + 1)] + label + original[q2..]);
    }

    static void TryDelete(string dir) { try { if (dir.Contains("/artifacts/bench/", StringComparison.Ordinal)) Directory.Delete(dir, true); } catch { } }

    static (int Code, double Seconds) Timed(string file, string[] args, string log)
    {
        var sw = Stopwatch.StartNew();
        var (code, output) = Sh.Run(file, args);
        sw.Stop();
        File.WriteAllText(log, string.Join(' ', args) + "\n" + output);
        return (code, sw.Elapsed.TotalSeconds);
    }

    static JsonObject BuildAndStart(Ctx c, string dotnet, string proj, string art, string label, string logBase, bool clean)
    {
        var o = new JsonObject { ["kind"] = clean ? "clean" : "warm-edit", ["label"] = label };
        var (code, secs) = Timed(dotnet, ["build", proj, "-p:ArtifactsPath=" + art, "-m:" + (Environment.GetEnvironmentVariable("GPX_MAXCPU") ?? "4"), "-nodeReuse:false", "-nologo", "-v:q"], logBase + ".build.log");
        o["build_exit"] = code; o["build_s"] = Stats.R(secs, 2);
        if (code != 0) { o["ok"] = false; return o; }
        var exe = Directory.EnumerateDirectories(Path.Combine(art, "bin", App)).Select(d => Path.Combine(d, App)).FirstOrDefault(File.Exists);
        if (exe is null) { o["ok"] = false; o["error"] = "built apphost not found"; return o; }
        var s = StartAndCheckLabel(c, exe, label, logBase + ".run.log");
        foreach (var kv in s) o[kv.Key] = kv.Value?.DeepClone();
        if (s["first_present_ms"] is JsonNode fp) o["total_s"] = Stats.R(secs + fp.D() / 1000.0, 3);
        return o;
    }

    static JsonObject StartAndCheckLabel(Ctx c, string exe, string label, string log)
    {
        var o = new JsonObject();
        using var p = Launched.Start(exe, [], c.AppEnv(), App);
        var first = p.WaitTag("GPX_FIRST_PRESENT", TimeSpan.FromSeconds(60), out var pl);
        var shown = p.WaitLine(l => l.TryTag("GPX_DEVLOOP", out var d) && d!["label"]?.GetValue<string>() == label, TimeSpan.FromSeconds(5));
        o["ok"] = first is not null && shown is not null;
        if (first is not null) o["first_present_ms"] = Stats.R(((pl!["uptime_ns"]?.L() ?? first.RecvNs) - p.SpawnNs) / 1e6);
        o["label_rendered"] = shown is not null;
        o["renderer"] = pl?["renderer"]?.GetValue<string>();
        p.Stop();
        p.SaveLog(log);
        return o;
    }

    static JsonObject Publish(Ctx c, string dotnet, string proj, string art, string label, string logBase)
    {
        var outDir = Path.Combine(art, "out");
        var (code, secs) = Timed(dotnet, ["publish", proj, "-c", "Release", "-r", "osx-arm64", "-p:PublishAot=true", "-p:ArtifactsPath=" + art, "-o", outDir, "-m:" + (Environment.GetEnvironmentVariable("GPX_MAXCPU") ?? "4"), "-nodeReuse:false", "-nologo"], logBase + ".publish.log");
        var log = File.ReadAllText(logBase + ".publish.log");
        var o = new JsonObject
        {
            ["publish_exit"] = code, ["publish_s"] = Stats.R(secs, 2), ["label"] = label,
            ["ilc_ran"] = log.Contains("Generating native code", StringComparison.Ordinal),
            ["il_aot_warning_lines"] = log.Split('\n').Count(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"warning IL\d{4}")),
        };
        var exe = Path.Combine(outDir, App);
        if (code == 0 && File.Exists(exe))
        {
            o["exe_bytes"] = new FileInfo(exe).Length;
            var s = StartAndCheckLabel(c, exe, label, logBase + ".run.log");
            o["start_ms"] = s["first_present_ms"]?.DeepClone();
            o["label_rendered"] = s["label_rendered"]?.DeepClone();
            o["ok"] = s["ok"]?.DeepClone();
        }
        else o["ok"] = false;
        return o;
    }

    static JsonObject HotReload(Ctx c, string dotnet, string proj, string editFile, string original, Func<string> nextLabel, string log)
    {
        var o = new JsonObject();
        var env = c.AppEnv(frames: true);
        env["DOTNET_WATCH_RESTART_ON_RUDE_EDIT"] = "1";
        env["DOTNET_WATCH_SUPPRESS_EMOJIS"] = "1";
        using var w = Launched.Start(dotnet, ["watch", "--non-interactive", "--project", proj, "run"], env, "dotnet-watch");
        try
        {
            var first = w.WaitTag("GPX_FIRST_PRESENT", TimeSpan.FromSeconds(240), out var fpl);
            if (first is null) { o["ok"] = false; o["error"] = "no first present under dotnet watch"; return o; }
            o["watch_start_to_first_present_s"] = Stats.R(((fpl!["uptime_ns"]?.L() ?? first.RecvNs) - w.SpawnNs) / 1e9, 2);
            Thread.Sleep(4000);
            var runs = new JsonArray();
            for (int i = 0; i < 3; i++)
            {
                var label = nextLabel();
                int idx = w.Lines().Count;
                long editNs = Clock.UptimeNs();
                WriteLabel(editFile, original, label);
                var run = new JsonObject { ["label"] = label };
                var applied = w.WaitTag("GPX_HOT_RELOAD", TimeSpan.FromSeconds(60), out var hpl, idx);
                var shown = w.WaitLine(l => l.TryTag("GPX_DEVLOOP", out var d) && d!["label"]?.GetValue<string>() == label, TimeSpan.FromSeconds(60), idx);
                OutLine? present = null;
                if (shown is not null) present = w.WaitTag("GPX_FRAME", TimeSpan.FromSeconds(10), out _, w.Lines().IndexOf(shown) + 1);
                long T(OutLine l, string tag) { l.TryTag(tag, out var pl); return pl?["uptime_ns"] is JsonValue v && v.TryGetValue<long>(out var t) ? t : l.RecvNs; }
                run["applied"] = applied is not null;
                run["restarted"] = w.Lines().Skip(idx).Any(l => l.TryTag("GPX_FIRST_PRESENT", out _));
                if (applied is not null) run["edit_to_applied_ms"] = Stats.R((T(applied, "GPX_HOT_RELOAD") - editNs) / 1e6);
                if (shown is not null) run["edit_to_rendered_ms"] = Stats.R((T(shown, "GPX_DEVLOOP") - editNs) / 1e6);
                if (present is not null) run["edit_to_present_ms"] = Stats.R((T(present, "GPX_FRAME") - editNs) / 1e6);
                run["ok"] = shown is not null;
                runs.Push(run);
                Thread.Sleep(3000);
            }
            o["runs"] = runs;
            // Rude edit: also change the class modifiers (static -> sealed), which hot reload cannot apply in place; with
            // DOTNET_WATCH_RESTART_ON_RUDE_EDIT=1 dotnet watch rebuilds and restarts the app. Measured: edit -> label visible in the new process.
            {
                var label = nextLabel();
                int idx = w.Lines().Count;
                long editNs = Clock.UptimeNs();
                WriteLabel(editFile, original, label);
                File.WriteAllText(editFile, File.ReadAllText(editFile).Replace("static class Edit", "sealed class Edit"));
                var rude = new JsonObject { ["label"] = label, ["edit"] = "static class Edit -> sealed class Edit (+ label)" };
                var shown = w.WaitLine(l => l.TryTag("GPX_DEVLOOP", out var d) && d!["label"]?.GetValue<string>() == label, TimeSpan.FromSeconds(240), idx);
                // The new process renders (GPX_DEVLOOP) before its first present: wait for that present too.
                var restartedAt = shown is null ? null : w.WaitTag("GPX_FIRST_PRESENT", TimeSpan.FromSeconds(30), out _, idx);
                long T(OutLine l, string tag) { l.TryTag(tag, out var pl); return pl?["uptime_ns"] is JsonValue v && v.TryGetValue<long>(out var t) ? t : l.RecvNs; }
                rude["restarted"] = restartedAt is not null || w.Lines().Skip(idx).Any(l => l.Text.Contains("Exited", StringComparison.Ordinal));
                rude["applied_in_place"] = w.Lines().Skip(idx).Any(l => l.TryTag("GPX_HOT_RELOAD", out _));
                if (shown is not null) rude["edit_to_rendered_ms"] = Stats.R((T(shown, "GPX_DEVLOOP") - editNs) / 1e6);
                if (restartedAt is not null) rude["edit_to_first_present_ms"] = Stats.R((T(restartedAt, "GPX_FIRST_PRESENT") - editNs) / 1e6);
                rude["watch_said"] = Json.Arr(w.Lines().Skip(idx).Where(l => l.Text.Contains("dotnet watch", StringComparison.Ordinal)).Select(l => l.Text.Trim()).Take(8));
                rude["ok"] = shown is not null;
                o["rude_edit"] = rude;
            }
            o["ok"] = runs.All(x => x!["ok"]!.GetValue<bool>()) && o["rude_edit"]!["ok"]!.GetValue<bool>();
            o["edit_to_present_ms"] = Stats.Summary(runs.Where(x => x!["edit_to_present_ms"] is not null).Select(x => x!["edit_to_present_ms"]!.D()));
            o["edit_to_rendered_ms"] = Stats.Summary(runs.Where(x => x!["edit_to_rendered_ms"] is not null).Select(x => x!["edit_to_rendered_ms"]!.D()));
            o["mode"] = runs.Any(x => x!["restarted"]!.GetValue<bool>()) ? "at least one edit restarted the app (rude edit)" : "applied in place";
        }
        finally
        {
            w.Stop(TimeSpan.FromSeconds(5));
            w.SaveLog(log);
            // dotnet watch launches the app as a child; make sure nothing we started survives.
            var left = Sh.Out("/usr/bin/pgrep", "-f", Path.Combine(c.Root, "artifacts/bin", App));
            foreach (var pid in left.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Sh.Run("/bin/kill", "-KILL", pid.Trim());
            o["leftover_killed"] = left.Length > 0;
        }
        return o;
    }
}
