using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Regression properties that run the checkout's bash scripts (scripts/dev.sh, bench/run-headless-bench.sh). They
/// moved here from Gpx.Core.Tests, IDs and bodies unchanged: Core is a portable suite whose required list applies on every
/// host, and these need Linux and bash, so on macOS and Windows they skipped and failed that list. pr-linux.only requires
/// them on Linux, the host where pr-check runs them.</summary>
static class ScriptToolingTests
{
    static string Temp(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "gpx-scripts-" + Environment.ProcessId, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>The checkout whose scripts the tests run.</summary>
    static string ScriptRoot() => TestFiles.SourceRoot() ?? throw new TestSkippedException("needs the source checkout");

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
        // 9fd8ded (paths from the caller) and 0769e37 (the named suite's own runner, not the aggregate wrapper)
        t.LinuxTest("dev.sh: test SUITE runs that suite's runner with file arguments resolved from the caller's directory", () =>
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
        t.LinuxTest("dev.sh: on Linux every macOS command stops with the Linux pointer before it touches a macOS tool", () =>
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
        t.LinuxTest("bench: the compare script runs bare binary names from the current directory, not from PATH", () =>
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
