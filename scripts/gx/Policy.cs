// The side-effect-free part of the gx driver: argument parsing, the suite catalog, statuses, exit codes and the exact-ID check.
// scripts/gx.cs includes it; Gpx.Core.Tests links it for the regress/gx property tests.
using System.Text.Json.Serialization;

namespace Gx;

internal sealed class Options
{
    public string Command = "help", Caller = "", Baselines = "api";
    public string? Suite, Group, Host, Only, Filter, Results, RunnerResults, ApiReport;
    public string? ExampleProject;
    public bool Headless;
    public bool Wrapper, UpdateApi, List, ListSuites, SkipWgpu, Rebuild;
    public List<string> RunnerArgs = [];
    public Suite[] Suites = [];
}

internal sealed record Example(string Name, string Description, bool PlatformHosts = false, string MacSuffix = "")
{
    public static readonly Example[] Catalog =
    [
        new("ActionsTodo", "Edit a shared to-do list in two windows."),
        new("Canvas", "Draw paths, images and an interactive chart."),
        new("Counter", "Click buttons or use the arrow keys to change a count."),
        new("Gpx.Testing.Sample", "Test a sign-up form headless, without a window."),
        new("Inbox", "Browse messages, photos and menus in a virtual list.", true, "Mac"),
        new("KitGallery", "Explore Kit controls and switch themes.", true),
        new("Notes", "Search 10,000 notes and edit them in a text area.", true, "Mac"),
        new("StyleGallery", "Try layout, typography and theme controls."),
        new("Workbench", "Edit a 100,000-row grid and explore a live surface.", true)
    ];

    public string Project(string host)
    {
        string suffix = !PlatformHosts ? "" : host switch
        {
            "linux" => "Linux", "windows" => "Win", "macos" => MacSuffix,
            _ => throw new ArgumentException($"Unsupported example host '{host}'.")
        };
        return $"examples/{Name}{suffix}/{Name}{suffix}.csproj";
    }
}

internal static class Policy
{
    /// <summary>Parses a gx command line. <c>wrapper-test CALLER ...</c> (scripts/gx/test.sh) passes unknown options through to the
    /// runners and resolves their file arguments from CALLER. Throws <see cref="ArgumentException"/> (exit 2) before any build.</summary>
    public static Options Parse(string[] args, string root, string currentHost)
    {
        var o = new Options { Command = args.FirstOrDefault() ?? "help", Caller = root };
        int first = 1;
        if (o.Command == "wrapper-test")
        {
            if (args.Length < 2) throw new ArgumentException("wrapper-test needs the caller's directory.");
            (o.Command, o.Wrapper, o.Caller, first) = ("test", true, Path.GetFullPath(args[1]), 2);
        }
        if (o.Command is "help" or "--help" or "-h") return o;
        if (o.Command == "run")
        {
            if (args.Length == 1) return o;
            var example = Example.Catalog.SingleOrDefault(e => e.Name.Equals(args[1], StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"Unknown example '{args[1]}'. Use 'gx run' to list examples.");
            o.ExampleProject = example.Project(currentHost);
            if (args.Length > 2 && args[2] != "--")
                throw new ArgumentException("Usage: gx run <example> [-- args...]");
            o.RunnerArgs.AddRange(args.Skip(3));
            o.Headless = example.Name == "Gpx.Testing.Sample" ||
                (example.Name == "KitGallery" && currentHost != "macos" && o.RunnerArgs is ["--list"]);
            return o;
        }
        if (o.Command is not ("doctor" or "bootstrap" or "build" or "pr-check" or "api-check" or "test"))
            throw new ArgumentException($"Unknown command '{o.Command}'.");
        var seen = new HashSet<string>();
        bool runnerOnly = false;
        for (int i = first; i < args.Length; i++)
        {
            if (o.Wrapper && !runnerOnly && args[i] == "--") { runnerOnly = true; continue; }
            if (o.Wrapper && (runnerOnly || args[i] is not ("--suite" or "--group" or "--list-suites" or "--host" or "--results-dir")))
            {
                string option = args[i];
                o.RunnerArgs.Add(option);
                if (!RunnerOptionTakesValue(option)) continue;
                string value = OptionValue(args, ref i);
                if (option != "--filter") value = Path.GetFullPath(value, o.Caller);
                o.RunnerArgs.Add(value);
                if (option == "--results") o.RunnerResults = value;
                continue;
            }
            if (!seen.Add(args[i])) throw new ArgumentException($"Repeated option {args[i]}.");
            string Value() => OptionValue(args, ref i);
            switch (o.Command, args[i])
            {
                case ("test", "--suite"): o.Suite = Value(); break;
                case ("test", "--group"): o.Group = Value(); break;
                case ("test", "--list-suites"): o.ListSuites = true; break;
                case ("test", "--host"): o.Host = Value(); break;
                case ("test", "--results"): o.Results = Value(); break;
                case ("test", "--results-dir") when o.Wrapper: o.Results = Path.GetFullPath(Value(), o.Caller); break;
                case ("test", "--only"): o.Only = Path.GetFullPath(Value(), root); break;
                case ("test", "--filter"): o.Filter = Value(); break;
                case ("test", "--list"): o.List = true; break;
                case ("build", "--no-incremental"): o.Rebuild = true; break;
                case ("bootstrap", "--no-wgpu"): o.SkipWgpu = true; break;
                case ("api-check", "--update"): o.UpdateApi = true; break;
                case ("api-check", "--baselines"): o.Baselines = Value(); break;
                case ("api-check", "--report"): o.ApiReport = Value(); break;
                default: throw new ArgumentException($"Unknown {o.Command} option '{args[i]}'.");
            }
        }
        if (o.Only != null && (o.Suite == null || o.Filter != null || !File.Exists(o.Only)))
            throw new ArgumentException("--only needs one --suite and an existing allowlist. It cannot be combined with --filter.");
        if (o.Host != null && !o.ListSuites) throw new ArgumentException("--host is only for --list-suites.");
        if (o.Suite != null && o.Group != null) throw new ArgumentException("Choose either --suite or --group.");
        if (o.ListSuites && (o.Suite != null || o.Only != null || o.Filter != null || o.List || o.Results != null || o.RunnerArgs.Count > 0))
            throw new ArgumentException("--list-suites takes only --group and --host.");
        o.Suites = Suite.ForHost(o.Host ?? currentHost);
        if (o.Command != "test") return o;
        if (o.Group is not (null or "portable" or "desktop" or "soak"))
            throw new ArgumentException($"Unknown group '{o.Group}'. Choose portable, desktop or soak.");
        o.Suites = o.Suites.Where(entry => o.Suite != null ? entry.Name == o.Suite :
            o.Group != null ? entry.Group == o.Group : entry.Group != "soak").ToArray();
        if (o.Suites.Length == 0)
            throw new ArgumentException($"Suite '{o.Suite}' is not available on {o.Host ?? currentHost}. Use --list-suites to see each group.");
        if (o.Wrapper && !o.ListSuites) (o.List, o.Filter) = ValidateRunnerArguments(o.RunnerArgs, o.Suites);
        return o;
    }

    public static string OptionValue(IReadOnlyList<string> args, ref int index)
    {
        string option = args[index++];
        if (index >= args.Count || string.IsNullOrWhiteSpace(args[index]) || args[index].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Missing value for {option}.");
        return args[index];
    }

    public static bool RunnerOptionTakesValue(string option) => option is "--filter" or "--only" or "--results" or "--env-json" or "--evidence";

    /// <summary>Checks the arguments passed through to the selected suites' runners.</summary>
    public static (bool List, string? Filter) ValidateRunnerArguments(IReadOnlyList<string> args, Suite[] suites)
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

    /// <summary>An integer setting such as GPX_MIN_FREE_GIB: unset or empty gives the fallback, anything else must be an integer of at
    /// least <paramref name="minimum"/>.</summary>
    public static int Setting(string key, string? text, int fallback, int minimum) => text switch
    {
        null or "" => fallback,
        _ when int.TryParse(text, out int value) && value >= minimum => value,
        _ => throw new ArgumentException($"{key} must be an integer of at least {minimum}.")
    };

    /// <summary>The outputs a test run writes, each to be disk-checked on its own volume: artifacts, the results folder, and the
    /// folder of every --results, --env-json or --evidence file the runner gets.</summary>
    public static List<(string Output, string Path)> TestSpaceTargets(string artifacts, string? results, IReadOnlyList<string> runner)
    {
        List<(string, string)> targets = [("artifacts", artifacts)];
        if (results != null) targets.Add(("results", results));
        for (int index = 0; index < runner.Count; index++)
        {
            string option = runner[index];
            if (!RunnerOptionTakesValue(option)) continue;
            string value = OptionValue(runner, ref index);
            if (option is "--results" or "--env-json" or "--evidence") targets.Add(("results", Path.GetDirectoryName(Path.GetFullPath(value))!));
        }
        return targets;
    }

    /// <summary>The nearest existing folder at or above <paramref name="path"/>: the volume an output not created yet will land on.</summary>
    public static string ExistingAncestor(string output, string path, Func<string, bool> exists)
    {
        string existing = Path.GetFullPath(path);
        while (!exists(existing))
            existing = Path.GetDirectoryName(existing) ?? throw new IOException($"Cannot find the {output} volume for '{path}'.");
        return existing;
    }

    /// <summary>Runner exit codes that mean the runner ran and wrote its results: pass, a failure, an empty selection, all skipped.</summary>
    public static bool RanTests(int rc) => rc is 0 or 1 or 3 or 4;

    public static string SuiteStatus(int buildCode, int rc, string? filter) => buildCode != 0 ? "build_failed" : rc switch
    {
        0 => "pass", 2 => "invalid", 3 when filter != null => "no_matches", 4 => "skipped", 124 => "timeout", _ => "fail"
    };

    /// <summary>The summary.json status of a whole run and the driver's exit code. A run passes when no suite failed and one passed;
    /// all-skipped exits 4 and a rejected runner argument 2. pr-check (<paramref name="required"/>) needs every suite to pass.</summary>
    public static (string Status, bool Ok, int Exit) Outcome(IReadOnlyList<SuiteResult> suites, bool list, bool required)
    {
        string status = required && suites.All(result => result.Status == "skipped") ? "skipped"
            : suites.Any(result => required ? result.Status != "pass" : result.Status is not ("pass" or "skipped" or "no_matches")) ? "fail"
            : suites.Any(result => result.Status == "pass") ? (list ? "listed" : "pass")
            : suites.Any(result => result.Status == "skipped") ? "skipped"
            : "fail";
        bool ok = status is "pass" or "listed";
        int exit = required ? suites.FirstOrDefault(result => result.ExitCode != 0)?.ExitCode ?? (ok ? 0 : 1)
            : ok ? 0 : status == "skipped" ? 4 : suites.Any(result => result.Status == "invalid") ? 2 : 1;
        return (status, ok, exit);
    }

    /// <summary>The exact-ID check of a suite's results against its <c>scripts/gx/pr-*.only</c> list: 4 when a listed test did not
    /// pass, 1 for a duplicate result id or a test missing from the list, else 0. With <paramref name="allowUnlistedSkipped"/> only
    /// unlisted passing tests count.</summary>
    public static int CheckContract(string suite, string contract, IEnumerable<string> lines,
        IReadOnlyList<(string Name, string Status, string? Error)> results, bool allowUnlistedSkipped, TextWriter errors)
    {
        var required = lines.Where(line => line.Length > 0 && !line.StartsWith('#')).ToArray();
        var requiredIds = required.ToHashSet(StringComparer.Ordinal);
        if (required.Length == 0 || requiredIds.Count != required.Length)
            throw new InvalidDataException($"{contract} must list distinct required test ids and cannot be empty.");
        var groups = results.GroupBy(test => test.Name, StringComparer.Ordinal).ToArray();
        var duplicates = groups.Where(group => group.Skip(1).Any()).ToArray();
        foreach (var duplicate in duplicates) errors.WriteLine($"{suite}: duplicate test id '{duplicate.Key}' in results");
        if (duplicates.Length != 0) return 1;
        var tests = groups.ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var unlisted = tests.Values.Where(test => !requiredIds.Contains(test.Name) && (!allowUnlistedSkipped || test.Status == "pass")).ToArray();
        var nonPassing = required.Where(id => !tests.TryGetValue(id, out var test) || test.Status != "pass").ToArray();
        foreach (string id in nonPassing)
        {
            string detail = !tests.TryGetValue(id, out var test) ? " (not registered)" : test.Error is { } error ? $" ({error})" : "";
            errors.WriteLine($"{suite}: required test did not pass: {id}{detail}");
        }
        foreach (var test in unlisted)
            errors.WriteLine($"{suite}: {(allowUnlistedSkipped ? "headless PASS id" : "portable test id")} missing from {contract}: {test.Name}");
        return nonPassing.Length != 0 ? 4 : unlisted.Length != 0 ? 1 : 0;
    }

    /// <summary>Variables that connect a process to the host's display, session bus, accessibility bus or IBus. pr-check clears them
    /// (and on Linux points the system bus at a socket that does not exist) so the gate never talks to the host session.</summary>
    public static readonly string[] HostSessionVariables = ["DISPLAY", "WAYLAND_DISPLAY", "WAYLAND_SOCKET", "XDG_RUNTIME_DIR",
        "DBUS_SESSION_BUS_ADDRESS", "AT_SPI_BUS_ADDRESS", "IBUS_ADDRESS", "IBUS_ADDRESS_FILE"];

    public static void IsolateFromHostSession(bool linux)
    {
        foreach (string key in HostSessionVariables) Environment.SetEnvironmentVariable(key, null);
        if (linux) Environment.SetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS", $"unix:path=/tmp/gpx-pr-check-{Guid.NewGuid():N}");
    }

    public static string SdkHint(string host, string pin) => host switch
    {
        "windows" => "Run gx.cmd bootstrap.",
        "macos" => "Run ./gx bootstrap.",
        _ => $"Enter nix develop or install SDK {pin} and put it on PATH."
    };
}

internal record Suite(string Name, string Group, string? Host = null, string Folder = "tests", bool MacShimForRealWindowOnly = false,
    string? PrContract = null, bool PrLinuxOnly = false, string Extension = "csproj")
{
    public string Project => $"{Folder}/{Name}/{Name}.{Extension}";
    public string? RequiredIds => Group == "portable" ? $"scripts/gx/pr-{Name.ToLowerInvariant()}.only" : PrContract;
    public string[] BuildProperties(IEnumerable<string> args) =>
        MacShimForRealWindowOnly && !args.Contains("--real-window") ? ["-p:GpxMacNative=false"] : [];

    public static readonly Suite[] Catalog = [
        new("Gpx.Core.Tests", "portable"), new("Gpx.Input.Tests", "portable"), new("Gpx.Kit.Tests", "portable"),
        new("Gpx.Testing.Tests", "portable", MacShimForRealWindowOnly: true),
        new("Gpx.Testing.Validation", "portable", MacShimForRealWindowOnly: true),
        new("Gpx.Style.Managed.Tests", "portable"), new("Gpx.DevTools.Managed.Tests", "portable"),
        new("CounterTests", "portable", Folder: "examples"), new("NotesUiTests", "portable", Folder: "examples"),
        new("InboxUiTests", "portable", Folder: "examples"),
        new("Gpx.Analyzers.Tests", "portable", MacShimForRealWindowOnly: true),
        new("Gpx.FSharp.Tests", "portable", Extension: "fsproj"),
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
}

internal record SuiteResult(string Suite, string Status, int ExitCode, long Seconds, string Summary, string Results);
internal record TestSummary(string Stamp, string Status, bool Ok, bool List, List<SuiteResult> Suites);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(TestSummary))]
internal partial class SummaryJson : JsonSerializerContext;
