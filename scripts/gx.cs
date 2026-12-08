#:property PublishAot=false
// Cross-platform developer commands. Run from the checkout root, or use gx.cmd on Windows.
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

return await DevLoop.Run(args);

internal static class DevLoop
{
    const string ManagedSolution = "scripts/gx/managed.slnx";
    const string WgpuTag = "v29.0.1.1";
    const string WindowsWgpuHash = "7e67d7445c42aeb85e30f88930fd8d7d83ee769e3390aeb1ada75ebf3cf78132";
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
            string command = args.FirstOrDefault() ?? "help";
            if (command == "api-projects" && args.Length == 1)
            {
                foreach (string project in PublicApiProjects()) Console.WriteLine(project);
                return 0;
            }
            if (command == "negative-compile" && args.Length == 1)
                return await CheckNegativeCompile();
            if (command == "catalog-check" && args.Length == 1) return Suite.CheckCompleteness();
            if (command == "run-suite" && args.Length >= 2)
            {
                var entry = Suite.ForHost(Host).SingleOrDefault(entry => entry.Name == args[1])
                    ?? throw new ArgumentException($"Suite '{args[1]}' is not available on {Host}. Use --list-suites to see each group.");
                string[] runner = args[2..];
                var (listOnly, _) = ValidateRunnerArguments(runner, [entry]);
                if (!listOnly) CheckTestSpace(null, runner);
                var build = await Execute(TestBuild(entry.Project, entry.BuildProperties(runner)), capture: true, captureErrors: true);
                Console.Error.Write(build.Output);
                return build.Code != 0 ? build.Code : (await Execute(TestRun(entry.Project, runner), timeout: TestTimeout())).Code;
            }
            bool wrapper = command == "wrapper-test";
            // scripts/gx/test.sh passes the caller's directory first, so runner file arguments resolve from there.
            string caller = Root;
            int first = 1;
            if (wrapper)
            {
                command = "test";
                if (args.Length < 2) throw new ArgumentException("wrapper-test needs the caller's directory.");
                caller = Path.GetFullPath(args[1]);
                first = 2;
            }
            if (command is "help" or "--help" or "-h")
            {
                Console.WriteLine("gx bootstrap [--no-wgpu] | doctor | build [--no-incremental] | pr-check | api-check [--update] [--baselines DIR] [--report DIR]\ngx test [--group portable|desktop|soak | --suite NAME] [--only FILE | --filter TEXT] [--list] [--results DIR]\ngx test --list-suites [--group GROUP] [--host linux|windows|macos]");
                return 0;
            }
            if (command is not ("doctor" or "bootstrap" or "build" or "pr-check" or "api-check" or "test")) throw new ArgumentException($"Unknown command '{command}'.");
            string? suite = null, group = null, host = null, only = null, filter = null, results = null;
            string baselines = "api", apiReport = Path.Combine(Artifacts, "apicheck");
            bool updateApi = false;
            string? runnerResults = null;
            var runnerArgs = new List<string>();
            bool list = false, listSuites = false, skipWgpu = false, rebuild = false;
            var seen = new HashSet<string>();
            bool runnerOnly = false;
            for (int i = first; i < args.Length; i++)
            {
                if (wrapper && !runnerOnly && args[i] == "--") { runnerOnly = true; continue; }
                if (wrapper && (runnerOnly || args[i] is not ("--suite" or "--group" or "--list-suites" or "--host" or "--results-dir")))
                {
                    string option = args[i];
                    runnerArgs.Add(option);
                    if (RunnerOptionTakesValue(option))
                    {
                        string value = OptionValue(args, ref i);
                        if (option != "--filter") value = Path.GetFullPath(value, caller);
                        runnerArgs.Add(value);
                        if (option == "--results") runnerResults = value;
                    }
                    continue;
                }
                if (!seen.Add(args[i])) throw new ArgumentException($"Repeated option {args[i]}.");
                string Value() => OptionValue(args, ref i);
                switch (command, args[i])
                {
                    case ("test", "--suite"): suite = Value(); break;
                    case ("test", "--group"): group = Value(); break;
                    case ("test", "--list-suites"): listSuites = true; break;
                    case ("test", "--host"): host = Value(); break;
                    case ("test", "--results"): results = Value(); break;
                    case ("test", "--results-dir") when wrapper: results = Path.GetFullPath(Value(), caller); break;
                    case ("test", "--only"): only = Path.GetFullPath(Value()); break;
                    case ("test", "--filter"): filter = Value(); break;
                    case ("test", "--list"): list = true; break;
                    case ("build", "--no-incremental"): rebuild = true; break;
                    case ("bootstrap", "--no-wgpu"): skipWgpu = true; break;
                    case ("api-check", "--update"): updateApi = true; break;
                    case ("api-check", "--baselines"): baselines = Value(); break;
                    case ("api-check", "--report"): apiReport = Value(); break;
                    default: throw new ArgumentException($"Unknown {command} option '{args[i]}'.");
                }
            }
            if (only != null && (suite == null || filter != null || !File.Exists(only)))
                throw new ArgumentException("--only needs one --suite and an existing allowlist. It cannot be combined with --filter.");
            if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
                throw new PlatformNotSupportedException($"Unsupported development host: {Rid}");
            if (host != null && !listSuites) throw new ArgumentException("--host is only for --list-suites.");
            if (suite != null && group != null) throw new ArgumentException("Choose either --suite or --group.");
            if (listSuites && (suite != null || only != null || filter != null || list || results != null || runnerArgs.Count > 0))
                throw new ArgumentException("--list-suites takes only --group and --host.");
            var suites = Suite.ForHost(host ?? Host);
            if (command == "test")
            {
                if (group != null && group is not ("portable" or "desktop" or "soak"))
                    throw new ArgumentException($"Unknown group '{group}'. Choose portable, desktop or soak.");
                suites = suites.Where(entry => suite != null ? entry.Name == suite :
                    group != null ? entry.Group == group : entry.Group != "soak").ToArray();
                if (suites.Length == 0) throw new ArgumentException($"Suite '{suite}' is not available on {host ?? Host}. Use --list-suites to see each group.");
                if (listSuites)
                {
                    foreach (var entry in suites) Console.WriteLine(entry.Name);
                    return 0;
                }
                if (wrapper) (list, filter) = ValidateRunnerArguments(runnerArgs, suites);
            }
            if (command == "test" && !list) CheckTestSpace(results ?? "results/tests", runnerArgs);
            else if (command is "build" or "pr-check" or "bootstrap")
            {
                int minimum = TestSetting("GPX_MIN_FREE_GIB", 30, 10);
                CheckSpace("artifacts", Artifacts, minimum);
                if (command == "bootstrap" && !skipWgpu) CheckSpace("native tools", ".tools", minimum);
            }
            using var pins = JsonDocument.Parse(File.ReadAllText("global.json"));
            string pin = pins.RootElement.GetProperty("sdk").GetProperty("version").GetString()!;
            var version = await Execute(["--version"], capture: true);
            string nativeLib = Path.Combine(".tools", "wgpu-native", WgpuTag, Rid, "lib", OperatingSystem.IsWindows() ?
                "wgpu_native.dll" : OperatingSystem.IsLinux() ? "libwgpu_native.so" : "libwgpu_native.dylib");
            string gallery = OperatingSystem.IsWindows() ? "KitGalleryWin" : OperatingSystem.IsLinux() ? "KitGalleryLinux" : "KitGallery";
            Console.WriteLine($"Host {Rid}, SDK {version.Output.Trim()} (pin {pin}), checkout {Root}");
            if (version.Code != 0 || version.Output.Trim() != pin)
            {
                string hint = Host switch
                {
                    "windows" => "Run gx.cmd bootstrap.",
                    "macos" => "Run ./gx bootstrap.",
                    _ => $"Enter nix develop or install SDK {pin} and put it on PATH."
                };
                throw new InvalidOperationException($"SDK {pin} required. {hint}");
            }
            if (command == "doctor")
            {
                CheckSpace("checkout", Root, TestSetting("GPX_MIN_FREE_GIB", 30, 10));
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
            }
            if (command == "doctor") return 0;
            using var windowsLock = OperatingSystem.IsWindows() ? LockWindowsCheckout() : null;
            if (command == "pr-check") return await CheckPullRequest();
            if (command == "api-check") return await CheckPublicApi(baselines, apiReport, updateApi);
            if (command == "bootstrap")
            {
                if (!skipWgpu)
                {
                    if (OperatingSystem.IsWindows()) await FetchWindowsWgpu(nativeLib);
                    else if ((await Execute([Rid], "native/wgpu/fetch.sh")).Code != 0) return 1;
                }
                string project = $"examples/{gallery}/{gallery}.csproj";
                if ((await Execute(["restore", project, "-r", Rid, .. BuildFlags])).Code != 0) return 1;
                return (await Execute(["build", project, "-r", Rid, "--no-restore", .. BuildFlags])).Code;
            }

            if (command == "build")
            {
                string[] extra = rebuild ? ["--no-incremental"] : [];
                if (OperatingSystem.IsMacOS()) return (await Execute(["build", "Gpx.slnx", .. BuildFlags, .. extra])).Code;
                if (OperatingSystem.IsLinux()) return (await Execute(["build", "scripts/gx/linux.slnf", .. BuildFlags, .. extra])).Code;
                foreach (string project in suites.Where(entry => entry.Group != "soak").Select(entry => entry.Project)
                             .Append("examples/WorkbenchWin/WorkbenchWin.csproj").Append($"examples/{gallery}/{gallery}.csproj"))
                    if ((await Execute(["build", project, "-r", Rid, .. BuildFlags, .. extra])).Code != 0) return 1;
                return 0;
            }

            return await RunTests(suites, results, wrapper, runnerArgs, runnerResults, list, filter, only);
        }
        catch (Exception ex) { Console.Error.WriteLine($"gx: {ex.Message}"); return ex is ArgumentException ? 2 : 1; }
    }

    static IEnumerable<string> PublicApiProjects() =>
        XDocument.Load(ManagedSolution).Root!.Elements("Folder").Single(folder => (string?)folder.Attribute("Name") == "/Public API/")
            .Elements("Project").Select(project => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ManagedSolution)!, (string)project.Attribute("Path")!)));

    static async Task<int> CheckPullRequest()
    {
        int apiExit = await CheckPublicApi("api", Path.Combine(Artifacts, "pr-check"));

        foreach (string key in new[] { "DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "XDG_RUNTIME_DIR", "DBUS_SESSION_BUS_ADDRESS", "AT_SPI_BUS_ADDRESS", "IBUS_ADDRESS", "IBUS_ADDRESS_FILE" })
            Environment.SetEnvironmentVariable(key, null);
        if (OperatingSystem.IsLinux())
            Environment.SetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS", $"unix:path=/tmp/gpx-pr-check-{Guid.NewGuid():N}");
        var required = Suite.ForPullRequest(Host);
        int testsExit = await RunTests(required, null, false, [], null, false, null, null, required: true);
        int buildExit = await CheckBuildOnlySuites();
        int compileExit = await CheckNegativeCompile();
        int catalogExit = Suite.CheckCompleteness();
        int docsExit = (await Execute(["scripts/qa/doc-links.py"], OperatingSystem.IsWindows() ? "python" : "python3")).Code;
        return new[] { apiExit, testsExit, buildExit, compileExit, catalogExit, docsExit }.FirstOrDefault(code => code != 0);
    }

    static async Task<int> CheckBuildOnlySuites()
    {
        if (!OperatingSystem.IsLinux()) return 0;
        string directory = Path.Combine(Artifacts, "pr-check", "build-only");
        Directory.CreateDirectory(directory);
        int firstFailure = 0;
        foreach (var entry in Suite.BuildOnlyForLinuxPullRequest())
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

    static async Task<int> CheckNegativeCompile()
    {
        const string directory = "tests/Gpx.Core.Tests/NegativeCompile";
        string[] required = ["Listener", "EntityUpdate", "OnClick", "OnAction", "Observe", "Subscribe", "Defer", "WindowHandleUpdate",
            "ComponentsButtonClick", "KitButtonClick", "KitSwitchChange", "TextInputSubmit", "ContextSpawnArguments",
            "ContextSpawnResultArguments", "TypedWindowUpdateArguments", "WindowActionListeners", "WindowInputListeners",
            "WindowObservers", "PointerCallbacks", "OptionalControls"];
        string project = Path.Combine(directory, "NegativeCompile.csproj");
        if (!File.Exists(project))
        {
            Console.Error.WriteLine($"Missing negative-compile project: {project}");
            return 1;
        }
        const string suffix = ".cs.txt";
        var files = Directory.EnumerateFiles(directory, "*" + suffix)
            .ToDictionary(file => Path.GetFileName(file)[..^suffix.Length], StringComparer.Ordinal);
        var missing = required.Where(name => !files.ContainsKey(name)).ToArray();
        foreach (string name in missing) Console.Error.WriteLine($"Missing negative-compile case: {name}");

        string output = Path.Combine(Artifacts, "pr-check", "negative-compile");
        Directory.CreateDirectory(output);
        var compilerDiagnostic = new Regex(@"^(.+)\(\d+,\d+\): error CS0619: (.+)$");
        int failed = missing.Length;
        foreach (var (name, file) in files.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            string source = Path.GetFullPath(file);
            var build = await Execute(["build", project, "-c", "Release", "--no-incremental", $"-p:NegativeCompileCase={name}",
                "-p:PreferredUILang=en-US", "-p:GpxMacNative=false", "-p:GpxWgpu=false", CheckBuildWorkers, .. SharedBuildFlags],
                capture: true, captureErrors: true);
            string log = Path.Combine(output, name + ".log");
            await File.WriteAllTextAsync(log, build.Output);
            var errors = build.Output.Split('\n').Select(line => line.Trim()).Where(line =>
                line.Contains(": error ", StringComparison.Ordinal) || line.StartsWith("error ", StringComparison.Ordinal)).ToArray();
            bool entitySpawn = name is "ContextSpawnArguments" or "ContextSpawnResultArguments";
            if (build.Code != 0 && errors.Length != 0 && errors.All(line =>
                compilerDiagnostic.Match(line) is { Success: true } match &&
                HasGuidance(match.Groups[2].Value) &&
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

    static async Task<int> RunTests(Suite[] suites, string? results, bool wrapper, IReadOnlyList<string> runnerArgs,
        string? runnerResults, bool list, string? filter, string? only, bool required = false)
    {
        string stamp = DateTime.UtcNow.ToString(wrapper ? "yyyyMMddTHHmmssZ" : "yyyyMMddTHHmmssfffffffZ");
        string dir = Path.GetFullPath(results ?? Path.Combine(required ? Path.Combine(Artifacts, "pr-check", "tests") : "results/tests", stamp));
        Directory.CreateDirectory(dir);
        if (Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException($"Choose an empty --results directory: {dir}");
        var summaries = new List<SuiteResult>();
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
            string? contract = required ? entry.RequiredIds : null;
            string[] properties = required ? PrBuildProperties : entry.BuildProperties(runnerArgs);
            var build = await Execute(TestBuild(project, properties), capture: true, captureErrors: true);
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
                    string? allowlist = required && !OperatingSystem.IsLinux() ? entry.PrContract : only;
                    if (allowlist != null) run.AddRange(["--only", allowlist]);
                }
                var outcome = await Execute(TestRun(project, run), capture: true, timeout: timeout, captureErrors: wrapper || required);
                rc = outcome.Code;
                string log = Path.Combine(dir, name + (list ? ".list.txt" : ".log"));
                await File.WriteAllTextAsync(log, outcome.Output);
                if (wrapper && list) await File.WriteAllTextAsync(Path.Combine(dir, name + ".log"), outcome.Output);
                if (rc is 0 or 1 or 3 or 4 && runnerResults != null && runnerResults != json && File.Exists(runnerResults)) File.Copy(runnerResults, json);
                string[] lines = outcome.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                summary = lines.LastOrDefault(line => line.StartsWith("== ", StringComparison.Ordinal))?.TrimEnd() ?? "";
                if (required && rc != 0)
                {
                    if (rc == 2) Console.Error.Write(outcome.Stderr);
                    var failures = lines.Where(line => line.StartsWith("FAIL ", StringComparison.Ordinal)).Take(21).ToArray();
                    foreach (string failure in failures.Take(20)) Console.Error.WriteLine(failure.TrimEnd());
                    if (failures.Length > 20) Console.Error.WriteLine($"More failures in {log}.");
                }
                if (list) Console.Write(outcome.Output);
                else if (summary.Length > 0) Console.WriteLine(summary);
                else if (!(required && rc == 2)) Console.WriteLine(outcome.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault());
                if (rc == 0 && !list && !File.Exists(json)) rc = 1;
                if (contract != null && rc is 0 or 1 or 3 or 4 && File.Exists(json))
                {
                    using var report = JsonDocument.Parse(File.ReadAllText(json));
                    int contractExit = CheckHeadlessContract(name, contract, report.RootElement, allowUnlistedSkipped: entry.PrContract != null);
                    if (rc == 0) rc = contractExit;
                }
                Console.WriteLine($"{name}: exit {rc}, {log}");
            }
            string status = build.Code != 0 ? "build_failed" : rc switch
            {
                0 => "pass", 2 => "invalid", 3 when filter != null => "no_matches", 4 => "skipped", 124 => "timeout", _ => "fail"
            };
            summaries.Add(new SuiteResult(name, status, rc, (long)elapsed.Elapsed.TotalSeconds, summary, Path.GetRelativePath(Root, json)));
        }
        string overall = required && summaries.All(result => result.Status == "skipped") ? "skipped"
            : summaries.Any(result => required ? result.Status != "pass" : result.Status is not ("pass" or "skipped" or "no_matches")) ? "fail"
            : summaries.Any(result => result.Status == "pass") ? (list ? "listed" : "pass")
            : summaries.Any(result => result.Status == "skipped") ? "skipped"
            : "fail";
        bool ok = overall is "pass" or "listed";
        if (summaries.All(result => result.Status == "no_matches")) Console.Error.WriteLine($"No tests matched --filter '{filter}' in the selected suites.");
        await File.WriteAllTextAsync(Path.Combine(dir, "summary.json"), JsonSerializer.Serialize(new TestSummary(stamp, overall, ok, list, summaries), SummaryJson.Default.TestSummary));
        Console.Error.WriteLine($"summary: {Path.Combine(dir, "summary.json")} (overall {(ok ? "PASS" : overall.ToUpperInvariant())})");
        if (required) return summaries.FirstOrDefault(result => result.ExitCode != 0)?.ExitCode ?? (ok ? 0 : 1);
        return ok ? 0 : overall == "skipped" ? 4 : summaries.Any(result => result.Status == "invalid") ? 2 : 1;
    }

    static int CheckHeadlessContract(string suite, string contract, JsonElement report, bool allowUnlistedSkipped)
    {
        var required = File.ReadLines(contract).Where(line => line.Length > 0 && !line.StartsWith('#')).ToArray();
        var requiredIds = required.ToHashSet(StringComparer.Ordinal);
        if (required.Length == 0 || requiredIds.Count != required.Length)
            throw new InvalidDataException($"{contract} must list distinct required test ids and cannot be empty.");
        var groups = report.EnumerateArray().GroupBy(test => test.GetProperty("name").GetString()!, StringComparer.Ordinal).ToArray();
        var duplicates = groups.Where(group => group.Skip(1).Any()).ToArray();
        if (duplicates.Length != 0)
        {
            foreach (var duplicate in duplicates) Console.Error.WriteLine($"{suite}: duplicate test id '{duplicate.Key}' in results");
            return 1;
        }
        var tests = groups.ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var unlisted = tests.Where(test => !requiredIds.Contains(test.Key) &&
            (!allowUnlistedSkipped || test.Value.GetProperty("status").GetString() == "pass")).ToArray();
        var nonPassing = required.Where(id => !tests.TryGetValue(id, out var test) || test.GetProperty("status").GetString() != "pass").ToArray();
        foreach (string id in nonPassing)
        {
            string detail = !tests.TryGetValue(id, out var test) ? " (not registered)"
                : test.TryGetProperty("error", out var error) ? $" ({error.GetString()})" : "";
            Console.Error.WriteLine($"{suite}: required test did not pass: {id}{detail}");
        }
        foreach (var test in unlisted)
            Console.Error.WriteLine($"{suite}: {(allowUnlistedSkipped ? "headless PASS id" : "portable test id")} missing from {contract}: {test.Key}");
        return nonPassing.Length != 0 ? 4 : unlisted.Length != 0 ? 1 : 0;
    }

    static string OptionValue(IReadOnlyList<string> args, ref int index)
    {
        string option = args[index++];
        if (index >= args.Count || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Missing value for {option}.");
        return args[index];
    }

    static bool RunnerOptionTakesValue(string option) => option is "--filter" or "--only" or "--results" or "--env-json" or "--evidence";

    static (bool List, string? Filter) ValidateRunnerArguments(IReadOnlyList<string> args, Suite[] suites)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? only = null, filter = null;
        for (int index = 0; index < args.Count; index++)
        {
            string option = args[index];
            if (!seen.Add(option)) throw new ArgumentException($"Repeated option {option}.");
            switch (option)
            {
                case "--list": break;
                case "--filter": filter = OptionValue(args, ref index); break;
                case "--only": only = OptionValue(args, ref index); break;
                case "--results": _ = OptionValue(args, ref index); break;
                case "--real-window" when suites.All(entry => entry.Name == "Gpx.Testing.Validation"): break;
                case "--env-json" when suites.All(entry => entry.Name is "Gpx.Linux.Tests" or "Gpx.Windows.Tests"):
                case "--evidence" when suites.All(entry => entry.Name == "Gpx.Windows.Tests"):
                    _ = OptionValue(args, ref index); break;
                default: throw new ArgumentException($"Unknown runner option '{option}' for the selected suites.");
            }
        }
        if (only != null && (suites.Length != 1 || filter != null || !File.Exists(only)))
            throw new ArgumentException("--only needs one suite and an existing allowlist. It cannot be combined with --filter.");
        return (seen.Contains("--list"), filter);
    }

    static void CheckTestSpace(string? resultsDirectory, IReadOnlyList<string> runner)
    {
        int minimum = TestSetting("GPX_MIN_FREE_GIB", 30, 10);
        CheckSpace("artifacts", Artifacts, minimum);
        if (resultsDirectory != null) CheckSpace("results", resultsDirectory, minimum);
        for (int index = 0; index < runner.Count; index++)
        {
            string option = runner[index];
            if (!RunnerOptionTakesValue(option)) continue;
            string value = OptionValue(runner, ref index);
            if (option is "--results" or "--env-json" or "--evidence")
                CheckSpace("results", Path.GetDirectoryName(Path.GetFullPath(value))!, minimum);
        }
    }

    static void CheckSpace(string output, string path, int minimum)
    {
        string existing = Path.GetFullPath(path);
        while (!Directory.Exists(existing))
            existing = Path.GetDirectoryName(existing) ?? throw new IOException($"Cannot find the {output} volume for '{path}'.");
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

    static int TestSetting(string key, int fallback, int minimum) => Environment.GetEnvironmentVariable(key) switch
    {
        null or "" => fallback,
        var text when int.TryParse(text, out int value) && value >= minimum => value,
        _ => throw new ArgumentException($"{key} must be an integer of at least {minimum}.")
    };

    static string CheckBuildWorkers => $"-m:{TestSetting("GPX_MAXCPU", 4, 1)}";
    static string[] TestBuild(string project, string[] properties, string? rid = null) =>
        ["build", project, "-r", rid ?? Rid, "-warnaserror", CheckBuildWorkers, .. properties, .. SharedBuildFlags];
    static string[] TestRun(string project, IEnumerable<string> runner) => ["run", "--project", project, "-r", Rid, "--no-build", "--", .. runner];
    static TimeSpan TestTimeout() => TimeSpan.FromSeconds(TestSetting("GPX_TEST_TIMEOUT", 600, 0));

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

    static async Task FetchWindowsWgpu(string library)
    {
        if (Rid != "win-x64") throw new PlatformNotSupportedException("The Windows wgpu archive is pinned for win-x64.");
        string parent = Path.Combine(".tools", "wgpu-native", WgpuTag);
        string dest = Path.Combine(parent, Rid);
        string receipt = Path.Combine(dest, ".verified");
        if (File.Exists(library) && File.Exists(receipt) && File.ReadAllText(receipt).Trim() == WindowsWgpuHash) return;
        if (Directory.Exists(dest)) throw new IOException($"Incomplete wgpu files in {dest}. Move them aside and rerun bootstrap.");
        string stage = Path.Combine(parent, $"stage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        try
        {
            using var http = new HttpClient();
            string url = $"https://github.com/gfx-rs/wgpu-native/releases/download/{WgpuTag}/wgpu-windows-x86_64-msvc-release.zip";
            string zip = Path.Combine(stage, "wgpu.zip");
            await using (var input = await http.GetStreamAsync(url))
            await using (var file = File.Create(zip)) await input.CopyToAsync(file);
            using (var file = File.OpenRead(zip))
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(file)) != WindowsWgpuHash)
                    throw new InvalidDataException("wgpu archive SHA-256 mismatch.");
            string extracted = Path.Combine(stage, "expanded");
            ZipFile.ExtractToDirectory(zip, extracted);
            if (!File.Exists(Path.Combine(extracted, "lib", "wgpu_native.dll"))) throw new InvalidDataException("wgpu_native.dll missing from archive.");
            File.WriteAllText(Path.Combine(extracted, ".verified"), WindowsWgpuHash);
            Directory.Move(extracted, dest);
        }
        finally { Directory.Delete(stage, recursive: true); }
    }
}

internal record Suite(string Name, string Group, string? Host = null, string Folder = "tests", bool MacShimForRealWindowOnly = false,
    string? PrContract = null, bool PrLinuxOnly = false)
{
    public string Project => $"{Folder}/{Name}/{Name}.csproj";
    public string? RequiredIds => Group == "portable" ? $"scripts/gx/pr-{Name.ToLowerInvariant()}.only" : PrContract;
    public string[] BuildProperties(IEnumerable<string> args) =>
        MacShimForRealWindowOnly && !args.Contains("--real-window") ? ["-p:GpxMacNative=false"] : [];

    static readonly Suite[] Catalog = [
        new("Gpx.Core.Tests", "portable"), new("Gpx.Input.Tests", "portable"), new("Gpx.Kit.Tests", "portable"),
        new("Gpx.Testing.Tests", "portable", MacShimForRealWindowOnly: true),
        new("Gpx.Testing.Validation", "portable", MacShimForRealWindowOnly: true),
        new("Gpx.Style.Managed.Tests", "portable"), new("Gpx.DevTools.Managed.Tests", "portable"),
        new("CounterTests", "portable", Folder: "examples"),
        new("Gpx.Style.Tests", "desktop", PrContract: "scripts/gx/pr-style-linux.only", PrLinuxOnly: true),
        new("Gpx.DevTools.Tests", "desktop"), new("Gpx.Wgpu.Tests", "desktop", PrContract: "scripts/gx/pr-wgpu.only"),
        new("Gpx.Linux.Tests", "desktop", "linux", PrContract: "scripts/gx/pr-linux.only"),
        new("Gpx.Windows.Tests", "desktop", "windows", PrContract: "scripts/gx/pr-windows-linux.only"), new("Gpx.Render.Tests", "desktop", "macos"),
        new("Gpx.Reliability", "soak")
    ];

    public static Suite[] ForHost(string host) => host is "linux" or "windows" or "macos"
        ? Catalog.Where(entry => entry.Host == null || entry.Host == host).ToArray()
        : throw new ArgumentException($"Unknown host '{host}'. Choose linux, windows or macos.");

    public static Suite[] ForPullRequest(string host) => Catalog.Where(entry => entry.Group == "portable" ||
        entry.PrContract != null && (host == "linux" || entry.Host == null && !entry.PrLinuxOnly)).ToArray();

    public static IEnumerable<Suite> BuildOnlyForLinuxPullRequest() => Catalog.Except(ForPullRequest("linux"));

    public static int CheckCompleteness()
    {
        string[] excluded = ["tests/Gpx.TestKit/Gpx.TestKit.csproj", "examples/WorkbenchUiTests/WorkbenchUiTests.csproj"];
        var registered = Catalog.Select(entry => entry.Project).ToHashSet(StringComparer.Ordinal);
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
}

internal record SuiteResult(string Suite, string Status, int ExitCode, long Seconds, string Summary, string Results);
internal record TestSummary(string Stamp, string Status, bool Ok, bool List, List<SuiteResult> Suites);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(TestSummary))]
internal partial class SummaryJson : JsonSerializerContext;
