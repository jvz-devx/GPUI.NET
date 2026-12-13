#!/usr/bin/env dotnet
#:property PublishAot=false
#:include gx/Policy.cs
#:include gx/Preview.cs
// Cross-platform developer commands. Run from the checkout root, or use gx.cmd on Windows.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Gx;

return await DevLoop.Run(args);

internal static partial class DevLoop
{
    const string ManagedSolution = "scripts/gx/managed.slnx";
    static string WgpuTag => File.ReadAllText("native/wgpu/revision").Trim();
    static readonly string Root = Directory.GetCurrentDirectory();
    static readonly string Artifacts = Path.GetFullPath(Environment.GetEnvironmentVariable("GPX_ARTIFACTS_PATH") ?? "artifacts");
    static readonly string Rid = RuntimeInformation.RuntimeIdentifier;
    static string Host => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : "linux";
    static readonly string Dotnet = Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
        OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
    static readonly string[] SharedBuildFlags = ["-nodeReuse:false", "-p:UseSharedCompilation=false", "--nologo"];
    static readonly string[] BuildFlags = ["-m:4", .. SharedBuildFlags];
    static readonly string[] PrBuildProperties = ["-p:GpxMacNative=false", "-p:GpxWgpu=false"];

    public static async Task<int> Run(string[] args)
    {
        try
        {
            if (!File.Exists("Gpx.slnx")) throw new ArgumentException("Run the command from the GPUI.NET checkout root.");
            switch (args)
            {
                case ["preview", .. var preview]: return await Preview(preview);
                case [] or ["help" or "--help" or "-h"]:
                    Console.WriteLine(PreviewUsage);
                    break;
                case ["api-projects"]:
                    foreach (string project in PublicApiProjects()) Console.WriteLine(project);
                    return 0;
                case ["negative-compile"]: return await CheckNegativeCompile();
                case ["catalog-check"]: return CheckCatalog();
                case ["run-suite", var name, .. var runner]:
                    var entry = Suite.ForHost(Host).SingleOrDefault(entry => entry.Name == name)
                        ?? throw new ArgumentException($"Suite '{name}' is not available on {Host}. Use --list-suites to see each group.");
                    if (!Policy.ValidateRunnerArguments(runner, [entry]).List) CheckTestSpace(null, runner);
                    var build = await Execute(TestBuild(entry.Project, entry.BuildProperties(runner)), capture: true, captureErrors: true);
                    Console.Error.Write(build.Output);
                    return build.Code != 0 ? build.Code : (await Execute(RunBuilt(entry.Project, runner), timeout: TestTimeout())).Code;
            }
            if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
                throw new PlatformNotSupportedException($"Unsupported development host: {Rid}");
            var o = Policy.Parse(args, Root, Host);
            if (o.Command == "run" && o.ExampleProject is null)
            {
                Console.WriteLine("gx run <example> [-- args...]");
                foreach (var example in Example.Catalog) Console.WriteLine($"  {example.Name,-20} {example.Description}");
                return 0;
            }
            if (o.Command is "help" or "--help" or "-h")
            {
                Console.WriteLine("gx run [example [-- args...]]\ngx bootstrap [--no-wgpu] | doctor | build [--no-incremental] | pr-check | api-check [--update] [--baselines DIR] [--report DIR]\ngx test [--group portable|desktop|soak | --suite NAME] [--only FILE | --filter TEXT] [--list] [--results DIR]\ngx test --list-suites [--group GROUP] [--host linux|windows|macos]");
                return 0;
            }
            if (o.ListSuites)
            {
                foreach (var suite in o.Suites) Console.WriteLine(suite.Name);
                return 0;
            }
            if (o.Command == "test" && !o.List) CheckTestSpace(o.Results ?? "results/tests", o.RunnerArgs);
            else if (o.Command is "build" or "pr-check" or "bootstrap")
            {
                int minimum = Setting("GPX_MIN_FREE_GIB", 30, 10);
                CheckSpace("artifacts", Artifacts, minimum);
                if (o.Command == "bootstrap" && !o.SkipWgpu) CheckSpace("native tools", ".tools", minimum);
            }
            using var pins = JsonDocument.Parse(File.ReadAllText("global.json"));
            string pin = pins.RootElement.GetProperty("sdk").GetProperty("version").GetString()!;
            var version = await Execute(["--version"], capture: true);
            string nativeLib = Path.Combine(".tools", "wgpu-native", WgpuTag, Rid, "lib", OperatingSystem.IsWindows() ?
                "wgpu_native.dll" : OperatingSystem.IsLinux() ? "libwgpu_native.so" : "libwgpu_native.dylib");
            string gallery = OperatingSystem.IsWindows() ? "KitGalleryWin" : OperatingSystem.IsLinux() ? "KitGalleryLinux" : "KitGallery";
            Console.WriteLine($"Host {Rid}, SDK {version.Output.Trim()} (pin {pin}), checkout {Root}");
            if (version.Code != 0 || version.Output.Trim() != pin)
                throw new InvalidOperationException($"SDK {pin} required. {Policy.SdkHint(Host, pin)}");
            if (o.Command == "doctor")
            {
                CheckSpace("checkout", Root, Setting("GPX_MIN_FREE_GIB", 30, 10));
                Console.WriteLine($"wgpu-native {WgpuTag}: {(File.Exists(nativeLib) ? "present" : "missing")} at {nativeLib}. Native AOT requires the host linker.");
                Console.WriteLine($"Renderer request: {Environment.GetEnvironmentVariable("GPX_RENDERER") ?? "platform default"}");
                Console.WriteLine($"NuGet cache: {Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? "SDK default"}");
                if (OperatingSystem.IsWindows())
                {
                    string kits = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "Lib");
                    bool sdkLibs = Directory.Exists(kits) && Directory.EnumerateDirectories(kits)
                        .Any(versionDir => File.Exists(Path.Combine(versionDir, "um", "x64", "kernel32.lib")));
                    Console.WriteLine($"Windows SDK x64 import libraries: {(sdkLibs ? "found" : "not found in " + kits)}");
                    Console.WriteLine($"MSVC developer shell: {Environment.GetEnvironmentVariable("VCToolsInstallDir") ?? "not selected"}");
                }
                return 0;
            }
            using var windowsLock = OperatingSystem.IsWindows() ? LockWindowsCheckout() : null;
            switch (o.Command)
            {
                case "run":
                    if (!o.Headless)
                    {
                        if (Rid is not ("linux-x64" or "win-x64" or "osx-arm64"))
                            throw new PlatformNotSupportedException($"Desktop examples need linux-x64, win-x64 or osx-arm64. Found {Rid}.");
                        if (OperatingSystem.IsLinux() && new[] { "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "DISPLAY" }
                                .All(key => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key))))
                            throw new InvalidOperationException("Run in a Wayland or X11 session, or use 'gx run Gpx.Testing.Sample' headless.");
                        if (!File.Exists(nativeLib) && string.Equals(Environment.GetEnvironmentVariable("GPX_RENDERER"), "wgpu", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine($"Building pinned wgpu-native for {Rid}. Requires Rust, Cargo and libclang. Unset GPX_RENDERER to run without it.");
                            if (await BuildWgpu() != 0) return 1;
                        }
                    }
                    // dotnet run passes MSBuild switches such as -m:4 to the app. Keep build and app arguments separate.
                    var built = await Execute(["build", o.ExampleProject!, "-r", Rid, CheckBuildWorkers, .. SharedBuildFlags]);
                    return built.Code != 0 ? built.Code : (await Execute(RunBuilt(o.ExampleProject!, o.RunnerArgs))).Code;
                case "pr-check": return await CheckPullRequest();
                case "api-check": return await CheckPublicApi(o.Baselines, o.ApiReport ?? Path.Combine(Artifacts, "apicheck"), o.UpdateApi);
                case "bootstrap":
                    if (!o.SkipWgpu && await BuildWgpu() != 0) return 1;
                    string project = $"examples/{gallery}/{gallery}.csproj";
                    if ((await Execute(["restore", project, "-r", Rid, .. BuildFlags])).Code != 0) return 1;
                    return (await Execute(["build", project, "-r", Rid, "--no-restore", .. BuildFlags])).Code;
                case "build":
                    string[] extra = o.Rebuild ? ["--no-incremental"] : [];
                    if (OperatingSystem.IsMacOS()) return (await Execute(["build", "Gpx.slnx", .. BuildFlags, .. extra])).Code;
                    if (OperatingSystem.IsLinux()) return (await Execute(["build", "scripts/gx/linux.slnf", .. BuildFlags, .. extra])).Code;
                    foreach (string target in o.Suites.Where(entry => entry.Group != "soak").Select(entry => entry.Project)
                                 .Append("examples/WorkbenchWin/WorkbenchWin.csproj").Append($"examples/{gallery}/{gallery}.csproj"))
                        if ((await Execute(["build", target, "-r", Rid, .. BuildFlags, .. extra])).Code != 0) return 1;
                    return 0;
                default: return await RunTests(o.Suites, o);
            }
        }
        catch (Exception ex) { Console.Error.WriteLine($"gx: {ex.Message}"); return ex is ArgumentException ? 2 : 1; }
    }

    static IEnumerable<string> PublicApiProjects() =>
        XDocument.Load(ManagedSolution).Root!.Elements("Folder").Single(folder => (string?)folder.Attribute("Name") == "/Public API/")
            .Elements("Project").Select(project => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ManagedSolution)!, (string)project.Attribute("Path")!)));

    static async Task<int> CheckPullRequest()
    {
        int apiExit = await CheckPublicApi("api", Path.Combine(Artifacts, "pr-check"));
        Policy.IsolateFromHostSession(OperatingSystem.IsLinux());
        int testsExit = await RunTests(Suite.ForPullRequest(Host), null);
        int buildExit = await CheckBuildOnlySuites();
        int compileExit = await CheckNegativeCompile();
        int catalogExit = CheckCatalog();
        int docsExit = (await Execute(["scripts/qa/doc-links.py"], OperatingSystem.IsWindows() ? "python" : "python3")).Code;
        int proofsExit = await CheckProofs();
        int mutationExit = await CheckMutationRows();
        return new[] { apiExit, testsExit, buildExit, compileExit, catalogExit, docsExit, proofsExit, mutationExit }.FirstOrDefault(code => code != 0);
    }

    /// <summary>On Linux, pr-check fails when a tools/mutate/equivalent.tsv row names a mutant the current source no longer
    /// generates (code moved or changed) or gives no reason. It only parses the files; nothing is mutated or built.</summary>
    static async Task<int> CheckMutationRows() =>
        OperatingSystem.IsLinux() ? (await Execute(["run", "--file", "tools/mutate/mutate.cs", "--", "--check-equivalent"])).Code : 0;

    /// <summary>On Linux, pr-check verifies the Dafny models (proofs/check.sh) and checks that check.sh still rejects every
    /// escape hatch in proofs/selftest. The models are platform-independent, so one host is enough; the dev shell has Dafny.</summary>
    static async Task<int> CheckProofs()
    {
        if (!OperatingSystem.IsLinux()) return 0;
        int models = (await Execute(["proofs/check.sh"], "bash")).Code;
        int selftest = (await Execute(["proofs/selftest.sh"], "bash")).Code;
        return models != 0 ? models : selftest;
    }

    /// <summary>On Linux, pr-check also compiles the suites it does not run there, so their code cannot rot unnoticed.</summary>
    static async Task<int> CheckBuildOnlySuites()
    {
        if (!OperatingSystem.IsLinux()) return 0;
        string directory = Path.Combine(Artifacts, "pr-check", "build-only");
        Directory.CreateDirectory(directory);
        int firstFailure = 0;
        foreach (var entry in Suite.Catalog.Except(Suite.ForPullRequest("linux")))
        {
            var build = await Execute(TestBuild(entry.Project, PrBuildProperties, "linux-x64"), capture: true, captureErrors: true);
            string log = Path.Combine(directory, entry.Name + ".build.log");
            await File.WriteAllTextAsync(log, build.Output);
            if (build.Code != 0)
            {
                Console.Error.Write(build.Output);
                if (firstFailure == 0) firstFailure = build.Code;
            }
            Console.WriteLine($"{entry.Name}: build-only exit {build.Code}, {log}");
        }
        return firstFailure;
    }

    /// <summary>Each NegativeCompile/*.cs.txt case must fail to build with only CS0619 errors in its own file that name the fix.</summary>
    static async Task<int> CheckNegativeCompile()
    {
        const string directory = "tests/Gpx.Core.Tests/NegativeCompile", suffix = ".cs.txt";
        string[] required = ["Listener", "EntityUpdate", "OnClick", "OnAction", "Observe", "Subscribe", "Defer", "WindowHandleUpdate",
            "KitButtonClick", "KitSwitchChange", "TextInputSubmit", "ContextSpawnArguments",
            "ContextSpawnResultArguments", "TypedWindowUpdateArguments", "WindowActionListeners", "WindowInputListeners",
            "WindowObservers", "PointerCallbacks", "OptionalControls", "OnClickValueTaskExpression"];
        string project = Path.Combine(directory, "NegativeCompile.csproj");
        if (!File.Exists(project))
        {
            Console.Error.WriteLine($"Missing negative-compile project: {project}");
            return 1;
        }
        var files = Directory.EnumerateFiles(directory, "*" + suffix)
            .ToDictionary(file => Path.GetFileName(file)[..^suffix.Length], StringComparer.Ordinal);
        var missing = required.Where(name => !files.ContainsKey(name)).ToArray();
        foreach (string name in missing) Console.Error.WriteLine($"Missing negative-compile case: {name}");

        string output = Path.Combine(Artifacts, "pr-check", "negative-compile");
        Directory.CreateDirectory(output);
        var compilerDiagnostic = new Regex(@"^(.+)\(\d+,\d+\): error CS0619: (.+)$");
        int failed = missing.Length;
        // The case only selects the probe's source file. Restore and rebuild its three
        // references once, but force a fresh compiler invocation for each bad call.
        string[] reuse = [];
        foreach (var (name, file) in files.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            string source = Path.GetFullPath(file);
            var build = await Execute(["build", project, "-c", "Release", "--no-incremental", .. reuse, $"-p:NegativeCompileCase={name}",
                "-p:PreferredUILang=en-US", .. PrBuildProperties, CheckBuildWorkers, .. SharedBuildFlags], capture: true, captureErrors: true);
            reuse = ["--no-dependencies", "--no-restore"];
            string log = Path.Combine(output, name + ".log");
            await File.WriteAllTextAsync(log, build.Output);
            var errors = build.Output.Split('\n').Select(line => line.Trim()).Where(line =>
                line.Contains(": error ", StringComparison.Ordinal) || line.StartsWith("error ", StringComparison.Ordinal)).ToArray();
            bool entitySpawn = name is "ContextSpawnArguments" or "ContextSpawnResultArguments";
            if (build.Code != 0 && errors.Length != 0 && errors.All(line =>
                compilerDiagnostic.Match(line) is { Success: true } match && HasGuidance(match.Groups[2].Value) &&
                string.Equals(match.Groups[1].Value, source, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                Console.WriteLine($"{name}: rejected with CS0619 and callback guidance");
            else
            {
                string hint = entitySpawn ? "the two-argument cx.Spawn overload" : "cx.Spawn and a cast for throw-only lambdas";
                Console.Error.WriteLine($"{name}: expected CS0619 with guidance on {hint}, got build exit {build.Code}. See {log}.");
                Console.Error.Write(build.Output);
                failed++;
            }

            bool HasGuidance(string diagnostic) => entitySpawn
                ? diagnostic.Contains("cx.Spawn(async (weak, app) => ...)", StringComparison.Ordinal) &&
                  !diagnostic.Contains("must be synchronous", StringComparison.OrdinalIgnoreCase) &&
                  !diagnostic.Contains("cast it to the matching Action", StringComparison.OrdinalIgnoreCase)
                : diagnostic.Contains("cx.Spawn", StringComparison.Ordinal) &&
                  diagnostic.Contains("always throws", StringComparison.OrdinalIgnoreCase) &&
                  diagnostic.Contains("cast", StringComparison.OrdinalIgnoreCase);
        }
        return failed == 0 ? 0 : 1;
    }

    static async Task<int> CheckPublicApi(string baselines, string report, bool update = false)
    {
        var build = await Execute(["build", ManagedSolution, "-c", "Release", "--no-incremental", "-warnaserror", "-p:GpxMacNative=false", CheckBuildWorkers, .. SharedBuildFlags]);
        if (build.Code != 0) return build.Code;

        static string AssemblyPath(string name) => Path.Combine(Artifacts, "bin", name, "release", name + ".dll");
        var names = PublicApiProjects().Select(project => Path.GetFileNameWithoutExtension(project)).ToArray();
        var orphans = Directory.Exists(baselines) ? Directory.GetFiles(baselines, "*.txt").Select(Path.GetFileNameWithoutExtension).Except(names).ToArray() : [];
        if (orphans.Length != 0) throw new InvalidDataException($"API baselines without a project: {string.Join(", ", orphans)}.");
        string[] updateArgs = update ? ["--update"] : [];
        return (await Execute([AssemblyPath("GpxApiTool"), "check", "--baselines", baselines, "--report", report, .. updateArgs, .. names.Select(AssemblyPath)])).Code;
    }

    /// <summary>Builds and runs each suite and writes results/tests/&lt;stamp&gt;/summary.json. Without options (pr-check) every
    /// suite must pass and match its exact-ID list.</summary>
    static async Task<int> RunTests(Suite[] suites, Options? o)
    {
        bool required = o == null, wrapper = o?.Wrapper == true, list = o?.List == true;
        string? filter = o?.Filter, runnerResults = o?.RunnerResults;
        IReadOnlyList<string> runnerArgs = o?.RunnerArgs ?? [];
        string stamp = DateTime.UtcNow.ToString(wrapper ? "yyyyMMddTHHmmssZ" : "yyyyMMddTHHmmssfffffffZ");
        string dir = Path.GetFullPath(o?.Results ?? Path.Combine(required ? Path.Combine(Artifacts, "pr-check", "tests") : "results/tests", stamp));
        Directory.CreateDirectory(dir);
        if (Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException($"Choose an empty --results directory: {dir}");
        var summaries = new List<SuiteResult>();
        var failedTests = new List<string>();
        if (!wrapper)
        {
            Environment.SetEnvironmentVariable("GPX_NO_ACTIVATE", "1");
            Environment.SetEnvironmentVariable("GPX_BACKGROUND", "1");
            Environment.SetEnvironmentVariable("GPX_PASTEBOARD_NAME", $"dev.gpx.test.{Environment.ProcessId}");
        }
        TimeSpan timeout = TestTimeout();
        foreach (var entry in suites)
        {
            var elapsed = Stopwatch.StartNew();
            string name = entry.Name, project = entry.Project;
            string json = Path.Combine(dir, name + ".json");
            var build = await Execute(TestBuild(project, required ? PrBuildProperties : entry.BuildProperties(runnerArgs)), capture: true, captureErrors: true);
            await File.WriteAllTextAsync(Path.Combine(dir, name + ".build.log"), build.Output);
            if (build.Code != 0) Console.Error.Write(build.Output);
            int rc = wrapper && build.Code != 0 ? -1 : build.Code;
            string summary = "";
            if (rc == 0)
            {
                List<string> run = [];
                if (runnerResults == null && (wrapper || !list)) run.AddRange(["--results", json]);
                if (wrapper) run.AddRange(runnerArgs);
                else
                {
                    if (list) run.Add("--list");
                    if (filter != null) run.AddRange(["--filter", filter]);
                    string? allowlist = required && !OperatingSystem.IsLinux() ? entry.PrContract : o?.Only;
                    if (allowlist != null) run.AddRange(["--only", allowlist]);
                }
                var outcome = await Execute(RunBuilt(project, run), capture: true, timeout: timeout, captureErrors: wrapper || required);
                rc = outcome.Code;
                string log = Path.Combine(dir, name + (list ? ".list.txt" : ".log"));
                await File.WriteAllTextAsync(log, outcome.Output);
                if (wrapper && list) await File.WriteAllTextAsync(Path.Combine(dir, name + ".log"), outcome.Output);
                if (Policy.RanTests(rc) && runnerResults != null && runnerResults != json && File.Exists(runnerResults)) File.Copy(runnerResults, json);
                string[] lines = outcome.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                summary = lines.LastOrDefault(line => line.StartsWith("== ", StringComparison.Ordinal))?.TrimEnd() ?? "";
                // Failing IDs go to the console for every run, not only pr-check: the per-suite log does not survive a boat run,
                // and a one-off failure in a gate log must name its test.
                if (rc != 0 && !list)
                {
                    if (required && rc == 2) Console.Error.Write(outcome.Stderr);
                    var failures = lines.Where(line => line.StartsWith("FAIL ", StringComparison.Ordinal)).Take(21).ToArray();
                    foreach (string failure in failures.Take(20)) Console.Error.WriteLine(failure.TrimEnd());
                    if (failures.Length > 20) Console.Error.WriteLine($"More failures in {log}.");
                    failedTests.AddRange(failures.Take(20).Select(failure => $"{name}: {failure.TrimEnd()}"));
                }
                if (list) Console.Write(outcome.Output);
                else if (summary.Length > 0) Console.WriteLine(summary);
                else if (!(required && rc == 2)) Console.WriteLine(outcome.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
                if (rc == 0 && !list && !File.Exists(json)) rc = 1;
                if (required && entry.RequiredIds is { } contract && Policy.RanTests(rc) && File.Exists(json))
                {
                    using var report = JsonDocument.Parse(File.ReadAllText(json));
                    var results = report.RootElement.EnumerateArray().Select(test => (test.GetProperty("name").GetString()!,
                        test.GetProperty("status").GetString()!, test.TryGetProperty("error", out var error) ? error.GetString() : null)).ToArray();
                    int contractExit = Policy.CheckContract(name, contract, File.ReadLines(contract), results, entry.PrContract != null, Console.Error);
                    if (rc == 0) rc = contractExit;
                }
                Console.WriteLine($"{name}: exit {rc}, {log}");
            }
            summaries.Add(new SuiteResult(name, Policy.SuiteStatus(build.Code, rc, filter), rc, (long)elapsed.Elapsed.TotalSeconds, summary, Path.GetRelativePath(Root, json)));
        }
        if (summaries.Count > 1 && failedTests.Count > 0)
        {
            Console.Error.WriteLine("Failed tests:");
            foreach (string failure in failedTests) Console.Error.WriteLine("  " + failure);
        }
        var (overall, ok, exit) = Policy.Outcome(summaries, list, required);
        if (summaries.All(result => result.Status == "no_matches")) Console.Error.WriteLine($"No tests matched --filter '{filter}' in the selected suites.");
        await File.WriteAllTextAsync(Path.Combine(dir, "summary.json"), JsonSerializer.Serialize(new TestSummary(stamp, overall, ok, list, summaries), SummaryJson.Default.TestSummary));
        Console.Error.WriteLine($"summary: {Path.Combine(dir, "summary.json")} (overall {(ok ? "PASS" : overall.ToUpperInvariant())})");
        return exit;
    }

    /// <summary>Every test project under tests/ and examples/*Tests*/ must be in Suite.Catalog (TestKit and WorkbenchUiTests aside).</summary>
    static int CheckCatalog()
    {
        // examples-check.sh builds every project under examples/, including all three hosts.
        foreach (var example in Example.Catalog)
            foreach (string host in new[] { "linux", "windows", "macos" })
                if (!File.Exists(example.Project(host)))
                    throw new FileNotFoundException($"gx run {example.Name} on {host}: missing {example.Project(host)}");
        string[] excluded = ["tests/Gpx.TestKit/Gpx.TestKit.csproj", "examples/WorkbenchUiTests/WorkbenchUiTests.csproj"];
        var registered = Suite.Catalog.Select(entry => entry.Project).ToHashSet(StringComparer.Ordinal);
        var discovered = Directory.EnumerateDirectories("tests").Concat(Directory.EnumerateDirectories("examples", "*Tests*"))
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj"))
            .Select(path => path.Replace('\\', '/')).ToHashSet(StringComparer.Ordinal);
        var missing = discovered.Except(registered).Except(excluded).Order(StringComparer.Ordinal).ToArray();
        var stale = registered.Concat(excluded).Except(discovered).Order(StringComparer.Ordinal).ToArray();
        foreach (string project in missing) Console.Error.WriteLine($"Suite project missing from the gx catalog: {project}");
        foreach (string project in stale) Console.Error.WriteLine($"Suite project in the gx catalog or exclusions does not exist: {project}");
        if (missing.Length != 0 || stale.Length != 0) return 1;
        Console.WriteLine("Suite catalog covers all test projects (TestKit is a library; WorkbenchUiTests runs separately).");
        return 0;
    }

    /// <summary>Checks free space on the volumes the build output and every results file will land on.</summary>
    static void CheckTestSpace(string? resultsDirectory, IReadOnlyList<string> runner)
    {
        int minimum = Setting("GPX_MIN_FREE_GIB", 30, 10);
        foreach (var (output, path) in Policy.TestSpaceTargets(Artifacts, resultsDirectory, runner)) CheckSpace(output, path, minimum);
    }

    static void CheckSpace(string output, string path, int minimum)
    {
        string existing = Policy.ExistingAncestor(output, path, Directory.Exists);
        ulong available;
        if (OperatingSystem.IsWindows())
        {
            string directory = Path.EndsInDirectorySeparator(existing) ? existing : existing + Path.DirectorySeparatorChar;
            if (!GetDiskFreeSpaceEx(directory, out available, out _, out _))
                throw new IOException($"Cannot determine free space for {output} at '{existing}': {Marshal.GetLastPInvokeErrorMessage()}");
        }
        else available = (ulong)new DriveInfo(existing).AvailableFreeSpace;
        if ((available >> 30) < (ulong)minimum)
            throw new IOException($"The {output} volume for '{path}' needs at least {minimum} GiB free (has {available >> 30} GiB).");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetDiskFreeSpaceEx(string path, out ulong available, out ulong total, out ulong free);

    static int Setting(string key, int fallback, int minimum) => Policy.Setting(key, Environment.GetEnvironmentVariable(key), fallback, minimum);
    static string CheckBuildWorkers => $"-m:{Setting("GPX_MAXCPU", 4, 1)}";
    static string[] TestBuild(string project, string[] properties, string? rid = null) =>
        ["build", project, "-r", rid ?? Rid, "-warnaserror", CheckBuildWorkers, .. properties, .. SharedBuildFlags];
    static string[] RunBuilt(string project, IEnumerable<string> args) => ["run", "--project", project, "-r", Rid, "--no-build", "--", .. args];
    static TimeSpan TestTimeout() => TimeSpan.FromSeconds(Setting("GPX_TEST_TIMEOUT", 600, 0));

    sealed record ProcessResult(int Code, string Stdout, string Stderr)
    {
        public string Output => Stdout + Stderr;
    }

    static async Task<ProcessResult> Execute(IEnumerable<string> args, string? program = null,
        bool capture = false, TimeSpan? timeout = null, bool captureErrors = false)
    {
        var info = new ProcessStartInfo(program ?? Dotnet) { UseShellExecute = false, RedirectStandardOutput = capture, RedirectStandardError = captureErrors };
        info.Environment.Remove("GPX_UPDATE_FIXTURES");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        if (program == null && info.ArgumentList[0] is "build" or "run" or "restore")
            info.ArgumentList.Insert(1, $"-p:ArtifactsPath={Artifacts}");
        Console.Error.WriteLine($"> {Path.GetFileName(info.FileName)} {string.Join(' ', info.ArgumentList)}");
        if (capture) info.StandardOutputEncoding = System.Text.Encoding.UTF8;
        using var proc = Process.Start(info) ?? throw new IOException($"Could not start {info.FileName}.");
        var output = capture ? proc.StandardOutput.ReadToEndAsync() : Task.FromResult("");
        var errors = captureErrors ? proc.StandardError.ReadToEndAsync() : Task.FromResult("");
        using var timer = new CancellationTokenSource(timeout ?? Timeout.InfiniteTimeSpan);
        try { await proc.WaitForExitAsync(timer.Token); }
        catch (OperationCanceledException) when (timer.IsCancellationRequested)
        {
            proc.Kill(entireProcessTree: true);
            await proc.WaitForExitAsync();
            return new(124, await output, await errors);
        }
        return new(proc.ExitCode, await output, await errors);
    }

    static FileStream LockWindowsCheckout()
    {
        Directory.CreateDirectory(".locks");
        try { return File.Open(Path.Combine(".locks", "gx-windows.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Cannot lock this checkout for gx. Check for another gx build or test and retry.", ex); }
    }

    static async Task<int> BuildWgpu() =>
        (await Execute(["native/wgpu/fetch.sh", Rid], OperatingSystem.IsWindows() ? GitBash() : "bash")).Code;

    // Avoid System32/bash.exe (WSL): wgpu needs the Windows Rust toolchain.
    static string GitBash()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!File.Exists(Path.Combine(dir, "git.exe"))) continue;
            string bash = Path.GetFullPath(Path.Combine(dir, "..", "bin", "bash.exe"));
            if (File.Exists(bash)) return bash;
        }
        throw new FileNotFoundException("Install Git for Windows with git.exe on PATH, unset GPX_RENDERER for run or use bootstrap --no-wgpu.");
    }
}
