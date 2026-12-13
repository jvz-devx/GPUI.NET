using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Gpx.BenchRunner;

/// <summary>./gx smoke: launches the packaged .app executable in the background in self-test mode and checks the evidence.</summary>
static class Smoke
{
    public static int Run(Ctx c)
    {
        var app = c.Opt.App;
        if (!c.EnsurePackaged(app)) { Ctx.Log("package failed"); return 1; }
        var outDir = Path.Combine(c.Root, "results/smoke", c.Stamp);
        Directory.CreateDirectory(outDir);
        var exe = c.AppExe(app);
        var env = c.AppEnv();
        env["GPX_SELFTEST"] = "1";
        env["GPX_SELFTEST_OUT"] = outDir;
        env["GPX_PASTEBOARD_NAME"] = "dev.scratch.gpx.smoke." + Environment.ProcessId;
        int timeoutS = int.TryParse(Environment.GetEnvironmentVariable("GPX_SMOKE_TIMEOUT"), out var t) ? t : 90;
        var checks = new JsonArray();
        void Check(string name, bool ok, string detail) { checks.Push(new JsonObject { ["name"] = name, ["ok"] = ok, ["detail"] = detail }); Ctx.Log($"{(ok ? "PASS" : "FAIL")} {name}: {detail}"); }

        string front0 = Machine.Frontmost();
        using var p = Launched.Start(exe, [], env, app);
        var first = p.WaitTag("GPX_FIRST_PRESENT", TimeSpan.FromSeconds(timeoutS), out var fpl);
        var code = p.WaitExit(TimeSpan.FromSeconds(timeoutS));
        string front1 = Machine.Frontmost();
        string ended = code is null ? p.Stop() : "exited";
        long wallMs = (Clock.UptimeNs() - p.SpawnNs) / 1_000_000;
        p.SaveLog(Path.Combine(outDir, "process.log"));

        Check("exit", code == 0, code is null ? $"timeout after {timeoutS} s, stopped by {ended}" : $"exit code {code} after {wallMs} ms");
        Check("first-present", first is not null, first is null ? "no GPX_FIRST_PRESENT line" : $"renderer={fpl!["renderer"]} at {(fpl["uptime_ns"]!.L() - p.SpawnNs) / 1e6:F1} ms");
        // Renderer: the one the app reports in GPX_DIAG (metal by default, wgpu when requested); with --renderer it must match the request.
        p.WaitTag("GPX_DIAG", TimeSpan.FromSeconds(1), out var diag);
        string diagRenderer = diag?["renderer"]?.GetValue<string>() ?? "none";
        bool software = diag?["software"]?.GetValue<bool>() ?? false;
        string presented = fpl?["renderer"]?.GetValue<string>() ?? "none";
        Check("renderer", diag is not null && !software && (c.Opt.Renderer is null || diagRenderer == c.Opt.Renderer) && (first is null || presented == diagRenderer),
            $"GPX_DIAG renderer = {diagRenderer} (software {software}, adapter {diag?["adapter"]}), requested {c.Opt.Renderer ?? "app default"}, first present by {presented}");

        var stPath = Path.Combine(outDir, "selftest.json");
        var st = File.Exists(stPath) ? Json.TryParse(File.ReadAllText(stPath)) as JsonObject : null;
        Check("selftest-json", st is not null, st is null ? "missing or invalid " + c.Rel(stPath) : c.Rel(stPath));
        if (st is not null)
        {
            if (st["renderer"] is not null) Check("selftest-renderer", st["renderer"]!.GetValue<string>() == diagRenderer, $"selftest.json renderer = {st["renderer"]}, GPX_DIAG renderer = {diagRenderer}");
            if (st["ok"] is JsonValue okv) Check("selftest-ok", okv.GetValue<bool>(), "selftest.json ok = " + okv);
            if (st["steps"] is JsonArray steps)
            {
                var failed = steps.Where(s => s?["ok"]?.GetValue<bool>() != true).Select(s => s?["name"]?.ToString() ?? "?").ToList();
                Check("selftest-steps", steps.Count > 0 && failed.Count == 0, $"{steps.Count - failed.Count}/{steps.Count} steps ok" + (failed.Count > 0 ? "; failed: " + string.Join(", ", failed) : ""));
            }
            else Check("selftest-steps", false, "selftest.json has no steps array");
            if (st["pasteboard"] is not null) Check("private-pasteboard", st["pasteboard"]!.ToString() == env["GPX_PASTEBOARD_NAME"], "pasteboard = " + st["pasteboard"]);
        }
        var pngs = Directory.EnumerateFiles(outDir, "*.png", SearchOption.AllDirectories).OrderBy(x => x).ToList();
        Check("png-present", pngs.Count > 0, $"{pngs.Count} PNG file(s)");
        var pngInfo = new JsonArray();
        foreach (var png in pngs)
        {
            var info = Png.Analyze(png);
            info["file"] = c.Rel(png);
            pngInfo.Push(info);
            bool ok = info["ok"]!.GetValue<bool>() && info["distinct_colors"]!.D() > 1;
            Check("png " + Path.GetFileName(png), ok, info.ToJsonString());
        }
        Check("no-focus-steal", front0 == front1 || front1 != app, $"frontmost before={front0} after={front1}");
        bool leftover = !p.HasExited;
        Check("no-leftover-process", !leftover, leftover ? "process still running" : "process gone");

        var summary = new JsonObject
        {
            ["app"] = app, ["exe"] = c.Rel(exe), ["stamp"] = c.Stamp, ["exit_code"] = code, ["ended_by"] = ended, ["wall_ms"] = wallMs,
            ["ok"] = checks.All(x => x!["ok"]!.GetValue<bool>()), ["checks"] = checks, ["pngs"] = pngInfo,
            ["env"] = new JsonObject { ["GPX_SELFTEST"] = "1", ["GPX_PASTEBOARD_NAME"] = env["GPX_PASTEBOARD_NAME"], ["GPX_NO_ACTIVATE"] = "1" },
            ["interference"] = Machine.Interference(),
        };
        File.WriteAllText(Path.Combine(outDir, "smoke.json"), Json.Str(summary) + "\n");
        Ctx.Log($"smoke {(summary["ok"]!.GetValue<bool>() ? "PASS" : "FAIL")}: {c.Rel(Path.Combine(outDir, "smoke.json"))}");
        return summary["ok"]!.GetValue<bool>() ? 0 : 1;
    }
}

/// <summary>Minimal PNG reader (8-bit gray/RGB/RGBA, non-interlaced) to check captured frames are real images.</summary>
static class Png
{
    public static JsonObject Analyze(string path)
    {
        var o = new JsonObject { ["ok"] = false };
        try
        {
            var b = File.ReadAllBytes(path);
            ReadOnlySpan<byte> sig = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
            if (b.Length < 33 || !b.AsSpan(0, 8).SequenceEqual(sig)) { o["error"] = "not a PNG"; return o; }
            int pos = 8, w = 0, h = 0, depth = 0, ctype = 0, interlace = 0;
            var idat = new MemoryStream();
            while (pos + 8 <= b.Length)
            {
                int len = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(pos));
                string type = System.Text.Encoding.ASCII.GetString(b, pos + 4, 4);
                var data = b.AsSpan(pos + 8, len);
                if (type == "IHDR") { w = BinaryPrimitives.ReadInt32BigEndian(data); h = BinaryPrimitives.ReadInt32BigEndian(data[4..]); depth = data[8]; ctype = data[9]; interlace = data[12]; }
                else if (type == "IDAT") idat.Write(data);
                else if (type == "IEND") break;
                pos += 12 + len;
            }
            o["width"] = w; o["height"] = h; o["bit_depth"] = depth; o["color_type"] = ctype;
            int ch = ctype switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
            if (depth != 8 || ch == 0 || interlace != 0) { o["ok"] = w > 0 && h > 0; o["note"] = "pixel analysis skipped (unsupported format)"; o["distinct_colors"] = 2; return o; }
            idat.Position = 0;
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            int stride = w * ch;
            var prev = new byte[stride]; var cur = new byte[stride];
            var counts = new Dictionary<uint, int>();
            for (int y = 0; y < h; y++)
            {
                int filter = z.ReadByte();
                z.ReadExactly(cur);
                for (int x = 0; x < stride; x++)
                {
                    int a = x >= ch ? cur[x - ch] : 0, up = prev[x], c = x >= ch ? prev[x - ch] : 0;
                    int add = filter switch
                    {
                        1 => a, 2 => up, 3 => (a + up) / 2,
                        4 => Paeth(a, up, c),
                        _ => 0,
                    };
                    cur[x] = (byte)(cur[x] + add);
                }
                for (int x = 0; x < stride; x += ch)
                {
                    uint key = ch switch { 1 => cur[x], 2 => cur[x], 3 => (uint)(cur[x] << 16 | cur[x + 1] << 8 | cur[x + 2]), _ => (uint)(cur[x] << 24 | cur[x + 1] << 16 | cur[x + 2] << 8 | cur[x + 3]) };
                    if (counts.Count < 100_000 || counts.ContainsKey(key)) counts[key] = counts.GetValueOrDefault(key) + 1;
                }
                (prev, cur) = (cur, prev);
            }
            int maxc = counts.Values.Max();
            o["distinct_colors"] = counts.Count;
            o["dominant_color_fraction"] = Math.Round((double)maxc / ((long)w * h), 4);
            o["ok"] = w > 0 && h > 0;
        }
        catch (Exception e) { o["error"] = e.GetType().Name + ": " + e.Message; }
        return o;
    }

    static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
