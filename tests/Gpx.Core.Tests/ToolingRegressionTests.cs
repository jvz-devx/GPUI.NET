using Gpx.Testing;
using GpxApiTool;
using GpxPackaging;
using Gx;

namespace Gpx.Core.Tests;

/// <summary>Probe surface for the api-tool test: the dump of this assembly must show each parameter modifier as declared.</summary>
public class ApiDumpProbe
{
    public void InstanceIn(in long value) { }
    public static void StaticIn(in Guid value) { }
    public virtual void VirtualIn(in decimal value) { }
    public void InstanceRef(ref long value) { }
    public static void StaticOut(out long value) => value = 0;
    public void InstanceRefReadonly(ref readonly long value) { }
}

/// <summary>Regression properties for the dev tooling: scripts/gx/Policy.cs (the gx test driver), packaging/api-tool and the package
/// version rules (packaging/VersionRules.cs). Each test names the commit whose fix it pins.</summary>
static class ToolingRegressionTests
{
    static readonly string[] ValueOptions = ["--suite", "--group", "--results", "--filter", "--only", "--host"];
    static readonly string[] RunnerValueOptions = ["--filter", "--only", "--results", "--env-json", "--evidence"];
    static readonly string[] Statuses = ["pass", "fail", "skip"];

    static string Temp(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "gpx-tooling-" + Environment.ProcessId, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    static SuiteResult Result(string status, int exit = 0) => new("S", status, exit, 0, "", "");

    /// <summary>The checkout for tests that run its shell scripts; those run on Linux only (pr-check's host).</summary>
    static string ScriptRoot() => OperatingSystem.IsLinux() && TestFiles.SourceRoot() is { } root ? root
        : throw new TestSkippedException("runs the checkout's bash scripts on Linux");

    static string Executable(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", new[] { "#!/usr/bin/env bash" }.Concat(lines)) + "\n");
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(path, (UnixFileMode)0b111_101_101);
        return path;
    }

    static (int Code, string Out, string Err) Bash(string cwd, IReadOnlyDictionary<string, string> env, params string[] args)
    {
        var info = new System.Diagnostics.ProcessStartInfo("bash") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        foreach (var (key, value) in env) info.Environment[key] = value;
        using var process = System.Diagnostics.Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        string stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(30_000)) { process.Kill(true); throw new TimeoutException(string.Join(' ', args)); }
        return (process.ExitCode, stdout.Result, stderr);
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", t =>
    {
        // 61bf388
        t.Test("gx: an option value that is missing, blank or another option is a usage error", () =>
        {
            string root = Temp("parse-root");
            Prop.ForAll(g =>
            {
                bool wrapper = g.Bool();
                string option = wrapper && g.Bool() ? g.Pick(RunnerValueOptions) : g.Pick(ValueOptions);
                if (wrapper && option == "--host") option = "--results-dir";
                string[] value = g.Pick<string[]>([], [""], ["  "], ["\t"], ["--list"], ["--" + g.String(1, 5, "abcxyz")]);
                string[] head = wrapper ? ["wrapper-test", root] : ["test"];
                return (string[])[.. head, option, .. value];
            }, args =>
            {
                var error = Assert.Throws<ArgumentException>(() => Policy.Parse(args, Temp("parse-root"), "linux"));
                string option = args[args[0] == "wrapper-test" ? 2 : 1];
                Assert.Equal($"Missing value for {option}.", error.Message);
            });
        });

        // 61bf388
        t.Test("gx: the wrapper rejects repeated or foreign runner options and accepts the allowed ones", () =>
        {
            string root = Temp("runner"), only = Path.Combine(root, "one.only");
            File.WriteAllText(only, "x\n");
            string[] foreign = ["--real-window", "--env-json", "--evidence", "--verbose"];
            Prop.ForAll(g =>
            {
                var suite = g.Pick(Suite.Catalog);
                List<string[]> allowed = [["--list"], ["--results", "r.json"], g.Bool() ? ["--filter", "a"] : ["--only", only]];
                if (suite.Name == "Gpx.Testing.Validation") allowed.Add(["--real-window"]);
                if (suite.Name is "Gpx.Linux.Tests" or "Gpx.Windows.Tests") allowed.Add(["--env-json", "e.json"]);
                if (suite.Name == "Gpx.Windows.Tests") allowed.Add(["--evidence", "ev"]);
                var chosen = allowed.Where(_ => g.Bool()).ToList();
                bool bad = false;
                if (g.Chance(0.3) && chosen.Count > 0) { chosen.Insert(g.Int(0, chosen.Count), chosen[g.Int(0, chosen.Count - 1)]); bad = true; }
                if (g.Chance(0.3))
                {
                    string option = g.Pick(foreign.Where(f => !allowed.Any(a => a[0] == f)).ToArray());
                    chosen.Insert(g.Int(0, chosen.Count), option is "--env-json" or "--evidence" ? [option, "x"] : [option]);
                    bad = true;
                }
                return (suite.Name, Host: suite.Host ?? "linux", Args: chosen.SelectMany(a => a).ToArray(), Bad: bad);
            }, x =>
            {
                string[] args = ["wrapper-test", root, "--suite", x.Name, .. x.Args];
                if (x.Bad) Assert.Throws<ArgumentException>(() => Policy.Parse(args, root, x.Host));
                else
                {
                    var o = Policy.Parse(args, root, x.Host);
                    Assert.Equal(x.Args.Contains("--list"), o.List);
                    Assert.Equal(x.Args.Contains("--filter") ? "a" : null, o.Filter);
                }
            });
        });

        // 61bf388
        t.Test("gx: a runner that skipped everything or rejected its arguments stays skipped or invalid in the summary", () =>
        {
            Prop.ForAll(g => (Rc: g.Pick(0, 1, 2, 3, 4, 124, 5, -1, 137), Filter: g.Bool() ? "f" : null), x =>
            {
                string status = Policy.SuiteStatus(0, x.Rc, x.Filter);
                string expected = x.Rc switch { 0 => "pass", 2 => "invalid", 3 when x.Filter != null => "no_matches", 4 => "skipped", 124 => "timeout", _ => "fail" };
                Assert.Equal(expected, status, $"rc {x.Rc}");
                Assert.Equal("build_failed", Policy.SuiteStatus(1, x.Rc, x.Filter));
                // A runner that ran writes its results file, which the wrapper copies into the evidence directory.
                if (status is "pass" or "skipped" or "no_matches" || x.Rc is 1 or 3) Assert.True(Policy.RanTests(x.Rc), $"rc {x.Rc} keeps its results");
                var (overall, ok, exit) = Policy.Outcome([Result(status, x.Rc)], list: false, required: false);
                if (status == "skipped") Assert.Equal(("skipped", false, 4), (overall, ok, exit));
                if (status == "invalid") Assert.Equal(("fail", false, 2), (overall, ok, exit));
            });
        });

        // ae43c9c
        t.Test("gx: a run in which no suite passed never succeeds", () =>
        {
            Prop.ForAll(g => (Statuses: g.List(1, 6, h => h.Pick("skipped", "no_matches", "fail", "timeout", "build_failed", "invalid")),
                List: g.Bool(), Required: g.Bool()), x =>
            {
                var (overall, ok, exit) = Policy.Outcome(x.Statuses.Select(s => Result(s, s == "skipped" ? 4 : 1)).ToList(), x.List, x.Required);
                Assert.False(ok, overall);
                Assert.NotEqual(0, exit, overall);
                if (!x.Required && x.Statuses.Contains("skipped") && x.Statuses.All(s => s is "skipped" or "no_matches"))
                    Assert.Equal(("skipped", 4), (overall, exit));
            });
        });

        // 1fdcfb6
        t.Test("gx: a filter that matches in only some suites passes when one suite passed and none failed", () =>
        {
            Prop.ForAll(g =>
            {
                var statuses = g.List(0, 6, h => h.Pick("pass", "no_matches", "skipped"));
                statuses.Insert(g.Int(0, statuses.Count), "pass");
                bool failure = g.Bool();
                if (failure) statuses.Insert(g.Int(0, statuses.Count), g.Pick("fail", "timeout", "build_failed"));
                return (statuses, List: g.Bool());
            }, x =>
            {
                var (overall, ok, exit) = Policy.Outcome(x.statuses.Select(s => Result(s, s == "pass" ? 0 : 3)).ToList(), x.List, required: false);
                bool failed = x.statuses.Any(s => s is not ("pass" or "no_matches" or "skipped"));
                Assert.Equal(!failed, ok, overall);
                Assert.Equal(failed ? 1 : 0, exit, overall);
                if (!failed) Assert.Equal(x.List ? "listed" : "pass", overall);
            });
        });

        // 392a075 (duplicate ids) and b4aa51d (unlisted tests of any status in portable suites)
        t.Test("gx: the exact-ID check reports duplicate, missing and unlisted ids without throwing", () =>
        {
            string[] pool = ["a", "b", "c", "d", "e", "f"];
            Prop.ForAll(g =>
            {
                var required = pool.Where(_ => g.Chance(0.5)).ToList();
                if (required.Count == 0) required.Add(g.Pick(pool));
                // Mostly one result per id and mostly passing, so missing, unlisted and duplicate ids each decide some cases alone.
                var results = pool.Where(id => required.Contains(id) ? g.Chance(0.9) : g.Chance(0.3))
                    .Select(id => (id, g.Chance(0.6) ? "pass" : g.Pick(Statuses), g.Bool() ? "boom" : null)).ToList();
                if (g.Chance(0.2) && results.Count > 0) results.Insert(g.Int(0, results.Count), results[g.Int(0, results.Count - 1)]);
                return (Required: required, Results: results, AllowSkipped: g.Bool());
            }, x =>
            {
                var errors = new StringWriter();
                int code = Policy.CheckContract("S", "list.only", ["# comment", "", .. x.Required], x.Results.Select(r => ((string, string, string?))r).ToList(), x.AllowSkipped, errors);
                var names = x.Results.Select(r => r.Item1).ToList();
                bool duplicate = names.Count != names.Distinct().Count();
                bool missing = x.Required.Any(id => !x.Results.Any(r => r.Item1 == id && r.Item2 == "pass"));
                bool unlisted = x.Results.Any(r => !x.Required.Contains(r.Item1) && (!x.AllowSkipped || r.Item2 == "pass"));
                Assert.Equal(duplicate ? 1 : missing ? 4 : unlisted ? 1 : 0, code, errors.ToString());
                Assert.Equal(code != 0, errors.ToString().Length > 0, errors.ToString());
            });
        });

        // 3fefd97
        t.Test("gx: wrapper file arguments resolve from the caller's directory", () =>
        {
            string root = Temp("wrapper-root");
            Prop.ForAll(g =>
            {
                static string Segment(Gen h) => h.String(1, 6, "abcdefgh0123456789-_");
                string caller = Path.Combine(Temp("callers"), Segment(g), Segment(g));
                string onlyName = Path.Combine(g.List(0, 2, Segment).Append(Segment(g) + ".only").ToArray());
                return (Caller: caller, Results: Segment(g) + ".json", Dir: Path.Combine(Segment(g), Segment(g)), Only: g.Bool() ? onlyName : null);
            }, x =>
            {
                if (x.Only != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(x.Caller, x.Only))!);
                    File.WriteAllText(Path.Combine(x.Caller, x.Only), "id\n");
                }
                else Directory.CreateDirectory(x.Caller);
                string[] runner = x.Only != null ? ["--only", x.Only] : ["--filter", x.Results];
                var o = Policy.Parse(["wrapper-test", x.Caller, "--suite", "CounterTests", "--results-dir", x.Dir, "--results", x.Results, .. runner], root, "linux");
                Assert.Equal(Path.GetFullPath(x.Dir, x.Caller), o.Results);
                Assert.Equal(Path.GetFullPath(x.Results, x.Caller), o.RunnerResults);
                string[] expected = x.Only != null
                    ? ["--results", Path.GetFullPath(x.Results, x.Caller), "--only", Path.GetFullPath(x.Only, x.Caller)]
                    : ["--results", Path.GetFullPath(x.Results, x.Caller), "--filter", x.Results];
                Assert.SequenceEqual(expected, o.RunnerArgs);
            }, cases: 100);
        });

        // e6077b3 (IBus) and 1d11b83 (system bus)
        t.Test("gx: pr-check leaves no host display, session, accessibility, IBus or system bus address", () =>
        {
            string[] host = ["DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "XDG_RUNTIME_DIR", "DBUS_SESSION_BUS_ADDRESS",
                "AT_SPI_BUS_ADDRESS", "IBUS_ADDRESS", "IBUS_ADDRESS_FILE", "DBUS_SYSTEM_BUS_ADDRESS"];
            var saved = host.ToDictionary(key => key, Environment.GetEnvironmentVariable);
            try
            {
                Prop.ForAll(g => host.Where(_ => g.Bool()).Select(key => (key, "unix:path=/run/" + g.String(1, 8, "abc123"))).ToList(), set =>
                {
                    foreach (var (key, value) in set) Environment.SetEnvironmentVariable(key, value);
                    Policy.IsolateFromHostSession(linux: true);
                    foreach (string key in host[..^1]) Assert.Null(Environment.GetEnvironmentVariable(key), key);
                    // The system bus goes to a socket that does not exist, never to the host's bus.
                    string bus = Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS") ?? "";
                    Assert.True(bus.StartsWith("unix:path=", StringComparison.Ordinal) && !File.Exists(bus["unix:path=".Length..]), bus);
                    Assert.False(set.Any(entry => entry.Item2 == bus), bus);
                }, cases: 50);
            }
            finally { foreach (var (key, value) in saved) Environment.SetEnvironmentVariable(key, value); }
        });

        // 0899aaf
        t.Test("gx: the missing-SDK hint names the current host's setup command only", () =>
        {
            Prop.ForAll(g => (Host: g.Pick("linux", "windows", "macos"), Pin: $"{g.Int(8, 12)}.0.{g.Int(100, 400)}"), x =>
            {
                string hint = Policy.SdkHint(x.Host, x.Pin);
                Assert.Equal(x.Host == "windows", hint.Contains("gx.cmd", StringComparison.Ordinal), hint);
                Assert.Equal(x.Host == "macos", hint.Contains("./gx", StringComparison.Ordinal), hint);
                Assert.Equal(x.Host == "linux", hint.Contains(x.Pin, StringComparison.Ordinal), hint);
            }, cases: 50);
        });

        // 0767174
        t.Test("gx: a test run checks free space on the volume of every output it writes, including folders not created yet", () =>
        {
            string base_ = Path.Combine(Path.GetTempPath(), "gx-space");
            Prop.ForAll(g =>
            {
                static string Segment(Gen h) => h.String(1, 5, "abcdef0123_");
                var runner = new List<string>();
                foreach (string option in g.List(0, 5, h => h.Pick("--results", "--env-json", "--evidence", "--only", "--filter", "--list")))
                {
                    runner.Add(option);
                    if (option == "--list") continue;
                    string relative = Path.Combine([.. g.List(1, 3, Segment)]);
                    runner.Add(g.Bool() ? relative : Path.Combine(base_, relative));
                }
                string? results = g.Bool() ? null : Path.Combine(base_, Segment(g));
                string[] segments = [.. g.List(1, 5, Segment)];
                return (Artifacts: Path.Combine(base_, "artifacts"), Results: results, Runner: runner.ToArray(), Segments: segments, Existing: g.Int(0, segments.Length));
            }, x =>
            {
                List<(string, string)> expected = [("artifacts", x.Artifacts)];
                if (x.Results != null) expected.Add(("results", x.Results));
                for (int i = 0; i + 1 < x.Runner.Length; i++)
                    if (x.Runner[i] is "--results" or "--env-json" or "--evidence")
                        expected.Add(("results", Path.GetDirectoryName(Path.GetFullPath(x.Runner[i + 1]))!));
                Assert.SequenceEqual(expected, Policy.TestSpaceTargets(x.Artifacts, x.Results, x.Runner));

                string existing = Path.GetFullPath(Path.Combine([base_, .. x.Segments.Take(x.Existing)]));
                string target = Path.Combine([base_, .. x.Segments]);
                bool Exists(string p) => p == existing || existing.StartsWith(p.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
                Assert.Equal(existing, Policy.ExistingAncestor("results", target, Exists), target);
            }, cases: 60);
        });

        // 304d8f1
        t.Test("api-tool: in, ref, out and ref readonly parameters dump with their own modifier", () =>
        {
            var probe = ApiDump.Load(Path.Combine(AppContext.BaseDirectory, "Gpx.Core.Tests.dll")).Types["Gpx.Core.Tests.ApiDumpProbe"];
            (string Method, string Modifier)[] expected = [("InstanceIn", "in"), ("StaticIn", "in"), ("VirtualIn", "in"), ("InstanceRef", "ref"),
                ("StaticOut", "out"), ("InstanceRefReadonly", "ref readonly")];
            Prop.ForAll(g => g.Pick(expected), x =>
            {
                string line = probe.Members.Single(member => member.Contains(" " + x.Method + "(", StringComparison.Ordinal));
                string parameter = line[(line.IndexOf('(') + 1)..];
                Assert.Equal(x.Modifier, parameter.StartsWith("ref readonly ", StringComparison.Ordinal) ? "ref readonly" : parameter.Split(' ')[0], line);
            }, cases: 30);
        });

        // a561a87
        t.Test("api-tool: a type declaration names no interface its declaring assembly keeps internal", () =>
        {
            var core = ApiDump.Load(Path.Combine(AppContext.BaseDirectory, "Gpx.dll"));
            var publicNames = core.Types.Keys.Select(name => name.Split('<')[0]).ToHashSet(StringComparer.Ordinal);
            var headless = ApiDump.Load(Path.Combine(AppContext.BaseDirectory, "Gpx.Platform.Headless.dll"));
            var declared = headless.Types.Values.Where(type => type.Declaration.Contains(" : ", StringComparison.Ordinal)).ToArray();
            Assert.True(declared.Any(type => type.Declaration.Contains("Gpx.IPlatform", StringComparison.Ordinal)), "HeadlessPlatform lists Gpx.IPlatform");
            Prop.ForAll(g => g.Pick(declared), type =>
            {
                foreach (string name in type.Declaration.Split(" : ", 2)[1].Split(" where ")[0].Split(", ").Select(part => part.Split('<')[0].Trim()))
                    if (name.StartsWith("Gpx.", StringComparison.Ordinal)) Assert.True(publicNames.Contains(name), $"{type.Name}: {name} in '{type.Declaration}'");
            }, cases: 60);
        });

        // 25f5e12
        t.Test("packaging: a package file name splits into its id and any valid version", () =>
        {
            string[] ids = ["Gpx", "Gpx.Kit", "Gpx.Components", "Gpx.Platform.Windows", "Gpx.Platform.Linux", "Gpx.Platform.Mac",
                "Gpx.Platform.Headless", "Gpx.Renderer.Wgpu", "Gpx.Testing", "Gpx.DevTools"];
            Prop.ForAll(g =>
            {
                static string Number(Gen h) => h.Int(0, 12).ToString(System.Globalization.CultureInfo.InvariantCulture);
                string label = g.Pick("", "-local", "-local." + Number(g), "-preview." + Number(g), "-rc." + Number(g), "-alpha", "-beta.2.x-y");
                return (Id: g.Pick(ids), Version: $"{Number(g)}.{Number(g)}.{Number(g)}{label}");
            }, x =>
            {
                string file = $"{x.Id}.{x.Version}.nupkg";
                Assert.True(VersionRules.PackageVersion.IsMatch(x.Version), x.Version);
                Assert.Equal(x.Id, VersionRules.PackageFileVersion.Replace(file, ""), file);
                var core = VersionRules.GpxCoreFile.Match(file);
                Assert.Equal(x.Id == "Gpx", core.Success, file);
                if (core.Success) Assert.Equal(x.Version, core.Groups[1].Value, file);
                Assert.Equal(x.Version.Contains("-local", StringComparison.Ordinal), VersionRules.IsLocalVersion(x.Version), x.Version);
            });
        });

        // 9fd8ded (paths from the caller) and 0769e37 (the named suite's own runner, not the aggregate wrapper)
        t.Test("dev.sh: test SUITE runs that suite's runner with file arguments resolved from the caller's directory", () =>
        {
            string root = ScriptRoot(), work = Bash(Temp("devsh-test"), new Dictionary<string, string>(), "-c", "pwd -P").Out.Trim();
            string fake = Executable(Path.Combine(work, "fake-dotnet"), "printf '%s\\n' \"$@\"");
            Prop.ForAll(g =>
            {
                static string Segment(Gen h) => h.String(1, 6, "abcdefgh0123456789_");
                var args = new List<string>();
                foreach (string option in new[] { "--results", "--only", "--env-json", "--filter", "--list" }.Where(_ => g.Bool()))
                {
                    args.Add(option);
                    if (option != "--list") args.Add(g.Bool() ? Path.Combine(Segment(g), Segment(g)) : Segment(g) + ".x");
                }
                return (Caller: Path.Combine(work, "caller-" + Segment(g)), Suite: g.Pick("CounterTests", "Gpx.Core.Tests", "Gpx.Linux.Tests"), Args: args.ToArray());
            }, x =>
            {
                Directory.CreateDirectory(x.Caller);
                var (code, output, error) = Bash(x.Caller, new Dictionary<string, string> { ["DOTNET"] = fake }, [Path.Combine(root, "scripts/dev.sh"), "test", x.Suite, .. x.Args]);
                Assert.Equal(0, code, error);
                var expected = new List<string> { "run", "--file", "scripts/gx.cs", "--", "run-suite", x.Suite };
                for (int i = 0; i < x.Args.Length; i++)
                    expected.Add(i > 0 && x.Args[i - 1] is "--results" or "--only" or "--env-json" ? Path.Combine(x.Caller, x.Args[i]) : x.Args[i]);
                Assert.SequenceEqual(expected, output.TrimEnd('\n').Split('\n'));
            }, cases: 40);
        });

        // 2717a83
        t.Test("dev.sh: on Linux every macOS command stops with the Linux pointer before it touches a macOS tool", () =>
        {
            string root = ScriptRoot(), work = Temp("devsh-host");
            string log = Path.Combine(work, "calls.log"), tools = Path.Combine(work, "tools");
            foreach (string tool in new[] { "sw_vers", "xcrun", "xcode-select", "dotnet" }) Executable(Path.Combine(tools, tool), $"echo {tool} >> '{log}'");
            var env = new Dictionary<string, string> { ["PATH"] = tools + ":" + Environment.GetEnvironmentVariable("PATH"), ["DOTNET"] = Path.Combine(tools, "dotnet") };
            Prop.ForAll(g => (Command: g.Pick("doctor", "fetch-wgpu", "build", "run", "watch", "publish", "selftest"),
                Args: g.List(0, 2, h => h.Pick("Counter", "Workbench", "--no-wgpu", "--background", "x"))), x =>
            {
                File.Delete(log);
                var (code, output, error) = Bash(work, env, [Path.Combine(root, "scripts/dev.sh"), x.Command, .. x.Args]);
                Assert.Equal(1, code, output + error);
                Assert.False(File.Exists(log), $"called {(File.Exists(log) ? File.ReadAllText(log) : "")}");
                Assert.True(x.Command == "doctor" ? output.Contains("dotnet run --file scripts/gx.cs -- doctor", StringComparison.Ordinal)
                    : error.Contains("docs/DEV-LOOP.md#linux-commands", StringComparison.Ordinal), output + error);
            }, cases: 40);
        });

        // 32013e3
        t.Test("bench: the compare script runs bare binary names from the current directory, not from PATH", () =>
        {
            string root = ScriptRoot(), work = Temp("bench-bare");
            string decoys = Path.Combine(work, "path");
            Prop.ForAll(g => (Base: "b" + g.String(0, 6, "abcxyz0123_-"), Head: "h" + g.String(0, 6, "abcxyz0123_-"), Dir: "run" + g.Int(0, 999)), x =>
            {
                string cwd = Path.Combine(work, x.Dir);
                foreach (string name in new[] { x.Base, x.Head })
                {
                    Executable(Path.Combine(cwd, name), "echo '# Gpx.HeadlessBench jit scenarios=1' >&2",
                        "echo '{\"scenario\":\"s/one\",\"suite\":\"s\",\"runtime\":\"jit\",\"status\":\"ok\",\"p50_ms\":1.5,\"alloc_bytes_per_iter\":8,\"checksum\":\"c0ffee\",\"detail\":\"\"}'");
                    Executable(Path.Combine(decoys, name), "exit 7");
                }
                var env = new Dictionary<string, string> { ["PATH"] = decoys + ":" + Environment.GetEnvironmentVariable("PATH") };
                var (code, output, error) = Bash(cwd, env, Path.Combine(root, "bench/run-headless-bench.sh"), "--base", x.Base, "--head", x.Head, "--rounds", "1");
                Assert.Equal(0, code, error);
                Assert.True(output.Contains("| s/one |", StringComparison.Ordinal) && output.Contains("ok c0ffee", StringComparison.Ordinal), output);
            }, cases: 20);
        });
    });
}
