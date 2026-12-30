#!/usr/bin/env dotnet
#:property PublishAot=false
#:property InvariantGlobalization=true
// packaging/first-hour.cs — the new-user walkthrough, timed: from an empty directory to a running, tested Gpx app through the
// packages and the gpx-app template only (no checkout, no project references). Runs on Windows, macOS and Linux with only the SDK.
//   dotnet run --file packaging/first-hour.cs -- (--feed DIR | --pack) [--work DIR] [--name NAME] [--window auto|on|off] [--aot]
//        [--lang C#|F#] [--version V] [--warm-cache] [--dotnet PATH]
// --feed DIR  a folder of Gpx*.nupkg with Gpx.Templates (packaging/pack.sh output, or a release's packages).
// --lang F#   walks through the F# template instead of the C# one (default C#).
// --version V  require that exact template version instead of choosing one from the feed.
// --pack      packs that folder from this checkout first (Linux or Windows; dotnet pack of src/ with -p:GpxPack=true) into WORK/feed.
//             The macOS shim is left out (only packaging/pack.sh on a Mac builds it) and wgpu-native is included only if
//             native/wgpu/fetch.sh ran, so the windows draw with the platform's CPU renderer otherwise. On macOS use pack.sh and
//             --feed. The pack is not part of the user's time.
// Steps, each timed, in a fresh WORK directory (default: a new temp directory) with a private template hive (DOTNET_CLI_HOME), a
// private NuGet package folder and, unless --warm-cache, a private NuGet HTTP cache, so every run starts like a new machine:
//   1. dotnet new install <feed>/Gpx.Templates.<version>.nupkg
//   2. dotnet new gpx-app -n NAME --feed <feed>       (writes nuget.config: Gpx* from the feed, the rest from nuget.org; F# adds -lang F#)
//   3. dotnet build -warnaserror                      (the app and its tests, in C# with the Gpx analyzers; 0 warnings required)
//   4. dotnet test                                    (the template's headless UI tests; all must pass)
//   5. dotnet run -- --smoke                          (the real window draws 3 frames, then quits; skipped without a desktop)
//   6. --aot: dotnet publish -r <rid> (Native AOT), check that the output holds only this OS's backend and native files, run --smoke.
// No global.json is written: the template does not pin an SDK, so this uses whichever .NET 11 SDK `dotnet` resolves to.
// Output: WORK/first-hour.txt (step table) and WORK/first-hour.json; per-step logs in WORK/logs/. Exit 0 when every step that ran
// passed, 1 when one failed, 2 on a usage error.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

return FirstHour.Run(args);

static class FirstHour
{
    static string dotnet = "dotnet", work = "", feed = "", name = "HelloGpx", window = "auto", logs = "", lang = "C#";
    static bool pack, aot, warmCache;
    static readonly List<(string Step, double Seconds, string Status, string Detail)> steps = [];
    static readonly Dictionary<string, string> env = [];

    public static int Run(string[] args)
    {
        string? expectedVersion = null;
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--feed": feed = Path.GetFullPath(Next()); break;
                case "--lang": lang = Next(); break;
                case "--version": expectedVersion = Next(); break;
                case "--pack": pack = true; break;
                case "--work": work = Path.GetFullPath(Next()); break;
                case "--name": name = Next(); break;
                case "--window": window = Next(); break;
                case "--aot": aot = true; break;
                case "--warm-cache": warmCache = true; break;
                case "--dotnet": dotnet = Next(); break;
                default: return Usage($"unknown option {args[i]}");
            }
        }
        if (pack == (feed != "")) return Usage("pass --feed DIR or --pack");
        if (window is not ("auto" or "on" or "off")) return Usage("--window takes auto, on or off");
        if (lang is not ("C#" or "F#")) return Usage("--lang takes C# or F#");
        string? checkout = pack ? FindCheckout() : null;
        if (pack && checkout is null) return Usage("--pack runs from a GPUI.NET checkout (no src/Gpx.Templates above the current directory)");
        if (pack && OperatingSystem.IsMacOS()) return Usage("--pack leaves out the macOS shim; on a Mac run packaging/pack.sh and pass --feed artifacts/packages");
        if (work == "") work = Path.Combine(Path.GetTempPath(), "gpx-first-hour-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ"));
        if (Directory.Exists(work) && Directory.EnumerateFileSystemEntries(work).Any()) return Usage($"--work {work} is not empty");
        if (checkout is not null && (work + Path.DirectorySeparatorChar).StartsWith(checkout + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return Usage("--work must be outside the checkout (its Directory.Build.props would change the build)");
        logs = Path.Combine(work, "logs");
        Directory.CreateDirectory(logs);

        env["DOTNET_CLI_HOME"] = Path.Combine(work, "cli-home");
        env["NUGET_PACKAGES"] = Path.Combine(work, "nuget-packages");
        if (!warmCache) env["NUGET_HTTP_CACHE_PATH"] = Path.Combine(work, "nuget-http-cache");
        env["DOTNET_NOLOGO"] = "1";
        env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        env["MSBUILDDISABLENODEREUSE"] = "1";

        Console.WriteLine($"first-hour: work {work}");
        Console.WriteLine($"first-hour: {Capture(dotnet, "--version").Trim()} SDK, {RuntimeInformation.OSDescription}, {HostRid()}");
        if (pack && !Pack(checkout!)) return Finish(1);
        string? version = TemplateVersion(expectedVersion);
        if (version is null) { Fail("feed", $"no Gpx.Templates.{expectedVersion ?? "<version>"}.nupkg in {feed}"); return Finish(1); }
        Console.WriteLine($"first-hour: feed {feed}, Gpx {version}, {lang}");

        string app = Path.Combine(work, name), appProject = Path.Combine(app, name);
        var t0 = Stopwatch.StartNew();
        bool ok = Step("template install", work, ["new", "install", Path.Combine(feed, $"Gpx.Templates.{version}.nupkg")])
            && Step("dotnet new gpx-app", work, ["new", "gpx-app", "-n", name, "--feed", feed, .. (lang == "C#" ? Array.Empty<string>() : ["-lang", lang])])
            && Step("build -warnaserror", app, ["build", "-warnaserror"], CheckBuild)
            && Step("test", app, ["test"], CheckTest);
        double testedAt = t0.Elapsed.TotalSeconds;
        double? runningAt = null;
        if (ok)
        {
            string? noDesktop = NoDesktop();
            if (noDesktop is not null) Skip("run --smoke (window)", noDesktop);
            else if (ok = Step("run --smoke (window)", app, ["run", "--project", appProject, "--", "--smoke"], CheckSmoke)) runningAt = t0.Elapsed.TotalSeconds;
        }
        if (ok && aot) ok = Aot(app, appProject, version);

        var summary = new StringBuilder();
        summary.AppendLine($"{"step",-28} {"seconds",8}  result");
        foreach (var s in steps) summary.AppendLine($"{s.Step,-28} {s.Seconds,8:F1}  {s.Status}{(s.Detail == "" ? "" : ": " + s.Detail)}");
        summary.AppendLine($"empty directory to passing UI tests: {testedAt:F1} s");
        summary.AppendLine(runningAt is { } r ? $"empty directory to the running window: {r:F1} s" : "empty directory to the running window: not measured (no window run)");
        File.WriteAllText(Path.Combine(work, "first-hour.txt"), summary.ToString());
        using (var json = File.Create(Path.Combine(work, "first-hour.json")))
        using (var w = new Utf8JsonWriter(json, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", ok && steps.TrueForAll(s => s.Status != "FAIL"));
            w.WriteString("os", RuntimeInformation.OSDescription);
            w.WriteString("rid", HostRid());
            w.WriteString("language", lang);
            w.WriteString("gpxVersion", version);
            w.WriteNumber("secondsToTestsPassing", Math.Round(testedAt, 1));
            if (runningAt is { } rr) w.WriteNumber("secondsToRunningWindow", Math.Round(rr, 1));
            w.WriteStartArray("steps");
            foreach (var s in steps)
            {
                w.WriteStartObject();
                w.WriteString("step", s.Step); w.WriteNumber("seconds", Math.Round(s.Seconds, 1)); w.WriteString("status", s.Status); w.WriteString("detail", s.Detail);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        Console.Write(summary);
        return Finish(ok ? 0 : 1);
    }

    static int Usage(string message)
    {
        Console.Error.WriteLine("first-hour: " + message);
        Console.Error.WriteLine("usage: dotnet run --file packaging/first-hour.cs -- (--feed DIR | --pack) [--version V] [--work DIR] [--name NAME] [--window auto|on|off] [--aot] [--lang C#|F#] [--warm-cache] [--dotnet PATH]");
        return 2;
    }

    static int Finish(int code)
    {
        Console.WriteLine($"first-hour: {(code == 0 ? "PASS" : "FAIL")} (logs: {logs})");
        return code;
    }

    // --- steps ------------------------------------------------------------------------------------------------------------------

    /// <summary>Runs dotnet with ARGS in DIR, logs to logs/NN-step.log, then CHECK (exit 0 required first); records the time.</summary>
    static bool Step(string step, string dir, string[] args, Func<string, (bool Ok, string Detail)>? check = null, string? exe = null)
    {
        Console.WriteLine($"first-hour: {step} ...");
        string log = Path.Combine(logs, $"{steps.Count + 1:D2}-{Regex.Replace(step, "[^A-Za-z0-9]+", "-").Trim('-')}.log");
        var sw = Stopwatch.StartNew();
        int code = Run(exe ?? dotnet, args, dir, log);
        double secs = sw.Elapsed.TotalSeconds;
        // The checks read plain text: drop terminal colour codes (dotnet test colours its summary on CI runners, e.g. "\e[32m  succeeded").
        string output = Regex.Replace(File.ReadAllText(log), @"\x1B\[[0-9;?]*[A-Za-z]", "");
        var (ok, detail) = code != 0 ? (false, $"exit {code}") : check?.Invoke(output) ?? (true, "");
        steps.Add((step, secs, ok ? "ok" : "FAIL", detail));
        if (!ok)
        {
            Console.WriteLine($"first-hour: {step} FAILED ({detail}); last lines of {log}:");
            foreach (var line in output.Split('\n').TakeLast(30)) Console.WriteLine("  " + line.TrimEnd());
        }
        return ok;
    }

    static void Skip(string step, string why) { steps.Add((step, 0, "skipped", why)); Console.WriteLine($"first-hour: {step} skipped: {why}"); }
    static void Fail(string step, string why) { steps.Add((step, 0, "FAIL", why)); Console.WriteLine($"first-hour: {step} FAILED: {why}"); }

    static (bool, string) CheckBuild(string log)
    {
        // MSBuild's summary: "N Warning(s)" / "N Error(s)", or the terminal logger's "succeeded with N warning(s)".
        int warnings = Regex.Matches(log, @": warning [A-Z]+[0-9]+").Count;
        return (warnings == 0, $"{warnings} coded warnings");
    }

    static (bool, string) CheckTest(string log)
    {
        // VSTest: "Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3"
        // or Microsoft.Testing.Platform's "Test run summary: Passed!" block with total:, failed:, succeeded: lines.
        var m = Regex.Match(log, @"Failed:\s*(?<f>\d+),\s*Passed:\s*(?<p>\d+),\s*Skipped:\s*\d+,\s*Total:\s*\d+");
        if (!m.Success) m = Regex.Match(log, @"total:\s*\d+[,\s]*failed:\s*(?<f>\d+)[,\s]*succeeded:\s*(?<p>\d+)", RegexOptions.IgnoreCase);
        if (!m.Success) return (false, "no test summary line in the output");
        int failed = int.Parse(m.Groups["f"].Value), passed = int.Parse(m.Groups["p"].Value);
        return (failed == 0 && passed > 0, $"{passed} passed, {failed} failed");
    }

    static (bool, string) CheckSmoke(string log)
    {
        var m = Regex.Match(log, @"smoke: (\d)/3 frames drawn by (\S+)");
        return m.Success ? (m.Groups[1].Value == "3", m.Value) : (false, "no smoke line in the output");
    }

    static bool Pack(string checkout)
    {
        string[] projects = ["Gpx", "Gpx.Components", "Gpx.Kit", "Gpx.Platform.Headless", "Gpx.Platform.Mac", "Gpx.Renderer.Wgpu",
            "Gpx.Platform.Windows", "Gpx.Platform.Linux", "Gpx.Desktop", "Gpx.FSharp", "Gpx.Testing", "Gpx.Templates", "Gpx.Analyzers", "Gpx.Analyzers.CodeFixes"];
        feed = Path.Combine(work, "feed");
        string packDir = Path.Combine(work, "pack");
        Directory.CreateDirectory(packDir);
        string slnx = Path.Combine(packDir, "FirstHour.slnx");
        File.WriteAllLines(slnx, ["<Solution>", .. projects.Select(p => $"  <Project Path=\"{Path.Combine(checkout, "src", p, p + (p == "Gpx.FSharp" ? ".fsproj" : ".csproj"))}\" />"),
            $"  <Project Path=\"{Path.Combine(checkout, "tools", "Gpx.Architecture.Analyzers", "Gpx.Architecture.Analyzers.csproj")}\" />", "</Solution>"]);
        string noNative = Path.Combine(packDir, "no-mac-shim") + Path.DirectorySeparatorChar;
        return Step("pack feed from checkout", packDir, ["pack", slnx, "-c", "Release", "-p:GpxPack=true", "-p:GpxMacNative=false",
            $"-p:GpxPackNativeDir={noNative}", $"-p:ArtifactsPath={Path.Combine(packDir, "msbuild")}{Path.DirectorySeparatorChar}", "-o", feed],
            CheckBuild);
    }

    static string? TemplateVersion(string? expectedVersion) =>
        Directory.Exists(feed) ? Directory.EnumerateFiles(feed, "Gpx.Templates.*.nupkg").Select(Path.GetFileNameWithoutExtension)
            .Select(f => f!["Gpx.Templates.".Length..]).Where(v => expectedVersion is null || v == expectedVersion)
            .OrderBy(v => v, StringComparer.Ordinal).LastOrDefault() : null;

    static bool Aot(string app, string appProject, string version)
    {
        string rid = HostRid(), output = Path.Combine(work, "publish");
        if (!Step($"publish Native AOT {rid}", app, ["publish", appProject, "-r", rid, "-o", output], CheckBuild)) return false;
        string exe = Path.Combine(output, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var files = Directory.EnumerateFiles(output).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        // Native files of another OS (or, on macOS, any dylib: the shim and wgpu-native are linked statically).
        var foreign = files.Where(f => f!.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !OperatingSystem.IsWindows()
            || f.EndsWith(".so", StringComparison.Ordinal) && !OperatingSystem.IsLinux() || f.EndsWith(".dylib", StringComparison.Ordinal)).ToArray();
        steps.Add(("publish: only this OS's files", 0, foreign.Length == 0 && File.Exists(exe) ? "ok" : "FAIL",
            $"{string.Join(", ", files)}{(foreign.Length == 0 ? "" : "; foreign: " + string.Join(", ", foreign))}"));
        // Check retained UTF-8 type names, not the UTF-16 error message which names all three platforms.
        byte[] bin = File.Exists(exe) ? File.ReadAllBytes(exe) : [];
        // Check the installed template, including its smoke path, not a smaller hand-written stand-in.
        if (rid == "linux-x64")
        {
            // F# adds code from FSharp.Core: about 0.5 MB more than C# when both were measured with SDK 11.0.100.
            int limit = lang == "F#" ? 6_550_000 : 6_000_000;
            steps.Add(("AOT executable size", 0, bin.Length <= limit ? "ok" : "FAIL",
                $"{rid}: {bin.Length} bytes, limit {limit} (excluding native libraries and symbols)"));
            if (bin.Length > limit) return false;
        }
        string own = OperatingSystem.IsWindows() ? "WindowsPlatform" : OperatingSystem.IsMacOS() ? "MacPlatform" : "LinuxPlatform";
        var present = new[] { "WindowsPlatform", "MacPlatform", "LinuxPlatform" }
            .Where(m => bin.AsSpan().IndexOf(Encoding.UTF8.GetBytes(m)) >= 0).ToArray();
        bool backendsOk = present.Contains(own) && present.Length == 1;
        steps.Add(("AOT binary: one backend", 0, backendsOk ? "ok" : "FAIL", $"backend names in {Path.GetFileName(exe)}: {string.Join(", ", present)} (want only {own})"));
        if (!backendsOk || foreign.Length != 0) return false;
        string? noDesktop = NoDesktop();
        if (noDesktop is not null) { Skip("AOT run --smoke (window)", noDesktop); return true; }
        return Step("AOT run --smoke (window)", output, ["--smoke"], CheckSmoke, exe);
    }

    // --- host ---------------------------------------------------------------------------------------------------------------------

    static string HostRid() =>
        (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux") + "-" + RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

    static string? NoDesktop()
    {
        if (window == "off") return "--window off";
        if (window == "on") return null;
        if (OperatingSystem.IsWindows() && Process.GetCurrentProcess().SessionId == 0)
            return "Windows session 0 (SSH or a service) has no desktop; run from the logged-on session or pass --window on";
        if (OperatingSystem.IsLinux() && new[] { "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "DISPLAY" }.All(k => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(k))))
            return "neither WAYLAND_DISPLAY nor DISPLAY is set (run under a desktop session or xvfb-run, or pass --window on)";
        // Over SSH, AppKit windows open when the same user is logged in at the console (it owns /dev/console); otherwise skip.
        if (OperatingSystem.IsMacOS() && Capture("/usr/bin/stat", "-f %Su /dev/console").Trim() != Environment.UserName)
            return "this user has no logged-in macOS desktop session; log in at the Mac or pass --window on";
        return null;
    }

    static string? FindCheckout()
    {
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Gpx.Templates", "Gpx.Templates.csproj"))) return d.FullName;
        return null;
    }

    static int Run(string exe, string[] args, string dir, string log)
    {
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var (k, v) in env) psi.Environment[k] = v;
        using var writer = new StreamWriter(log) { AutoFlush = true };
        writer.WriteLine($"$ {exe} {string.Join(' ', args)}   (in {dir})");
        var gate = new Lock();
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (gate) writer.WriteLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (gate) writer.WriteLine(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(TimeSpan.FromMinutes(20))) { p.Kill(true); lock (gate) writer.WriteLine("first-hour: timed out after 20 minutes"); return 124; }
        p.WaitForExit();
        return p.ExitCode;
    }

    static string Capture(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        string s = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return s;
    }
}
