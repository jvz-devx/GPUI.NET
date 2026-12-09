using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using Gpx.HeadlessBench.Suites;

namespace Gpx.HeadlessBench;

static class Program
{
    /// <summary>Suites in run order. Each lane's work maps to one name, so a review runs only what it touched.</summary>
    static readonly (string Name, Func<IEnumerable<Scenario>> Scenarios)[] SuiteTable =
    [
        ("raster", RasterSuite.Scenarios),
        ("text", TextSuite.Scenarios),
        ("div", DivSuite.Scenarios),
        ("layout", LayoutSuite.Scenarios),
        ("scene", SceneSuite.Scenarios),
        ("input", InputSuite.Scenarios),
        ("kit", KitSuite.Scenarios),
        ("img", ImgSuite.Scenarios),
        ("headless", HeadlessSuite.Scenarios),
    ];

    const string Usage = """
        Gpx.HeadlessBench: headless performance scenarios with output checksums.

          --suite <all|raster|text|div|layout|scene|input|kit|img|headless>   comma-separated, default all
          --warmup <N>          warmup iterations per round, default 10
          --iters <N>           measured iterations per round, default 50
          --rounds <N>          rounds; every scenario is rebuilt each round, default 3
          --format <table|jsonl>  default table (stdout); progress and errors go to stderr
          --filter <text>       only scenarios whose id contains text
          --min-warmup-ms <N>   wall-time floor of each scenario's first warmup, default 300 under JIT and 0 under AOT
          --dump <dir>          write the frame behind each checksum as <suite>-<name>.png (to look at a mismatch)
          --list                print the scenario ids and exit
          --quiet               no progress lines on stderr

        Exit code: 0 ok, 1 a scenario failed or its checksum changed between rounds, 2 bad arguments.
        Scenarios slower than about 30 ms per step (the raster suite, the two 10,000-line text rows, layout/deep-dirty-5461
        and the two capture rows) divide --warmup and --iters by a fixed factor; the iters field of the jsonl output is what
        ran. Compare two builds with bench/run-headless-bench.sh.
        """;

    static int Main(string[] args)
    {
        var options = new Options();
        if (!Parse(args, options, out string? problem))
        {
            if (problem is not null) Console.Error.WriteLine("error: " + problem);
            Console.Error.WriteLine(Usage);
            return problem is null ? 0 : 2;
        }

        var scenarios = new List<Scenario>();
        foreach (var (name, build) in SuiteTable)
        {
            if (!options.Suites.Contains("all") && !options.Suites.Contains(name)) continue;
            foreach (var scenario in build())
                if (options.Filter is null || scenario.Id.Contains(options.Filter, StringComparison.Ordinal)) scenarios.Add(scenario);
        }
        if (options.List)
        {
            foreach (var scenario in scenarios) Console.WriteLine(scenario.Id);
            return 0;
        }
        if (scenarios.Count == 0)
        {
            Console.Error.WriteLine("error: no scenario matches --suite/--filter");
            return 2;
        }

        Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"# Gpx.HeadlessBench rt={RuntimeInfo.Name} {RuntimeInformation.FrameworkDescription} {RuntimeInformation.RuntimeIdentifier} cpus={Environment.ProcessorCount} " +
            $"gc={(GCSettings.IsServerGC ? "server" : "workstation")} latency={GCSettings.LatencyMode} " +
            $"tiered={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "default"} pgo={Environment.GetEnvironmentVariable("DOTNET_TieredPGO") ?? "default"} " +
            $"scenarios={scenarios.Count} warmup={options.Warmup} iters={options.Iters} rounds={options.Rounds} min_warmup_ms={options.MinWarmupMs}"));

        var results = Runner.Run(scenarios, options);
        if (options.Format == "jsonl") Output.Jsonl(results, Console.Out);
        else Output.Table(results, Console.Out);
        Console.Out.Flush();

        int failed = 0, unstable = 0, skipped = 0;
        foreach (var r in results)
        {
            if (r.Status == "error") failed++;
            else if (r.Status == "skipped") skipped++;
            else if (!r.ChecksumStable) unstable++;
        }
        if (failed + unstable + skipped > 0)
            Console.Error.WriteLine($"# {failed} failed, {unstable} with a checksum that changed between rounds, {skipped} skipped");
        return failed + unstable > 0 ? 1 : 0;
    }

    static bool Parse(string[] args, Options options, out string? problem)
    {
        problem = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--help" or "-h": return false;
                case "--list": options.List = true; continue;
                case "--quiet": options.Quiet = true; continue;
            }
            if (i + 1 >= args.Length) { problem = $"{arg} needs a value"; return false; }
            string value = args[++i];
            switch (arg)
            {
                case "--suite":
                    foreach (string name in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (name != "all" && !Array.Exists(SuiteTable, s => s.Name == name)) { problem = $"unknown suite '{name}'"; return false; }
                        options.Suites.Add(name);
                    }
                    break;
                case "--warmup": if (!Count(value, 0, out options.Warmup)) { problem = "--warmup needs an integer >= 0"; return false; } break;
                case "--iters": if (!Count(value, 1, out options.Iters)) { problem = "--iters needs an integer >= 1"; return false; } break;
                case "--rounds": if (!Count(value, 1, out options.Rounds)) { problem = "--rounds needs an integer >= 1"; return false; } break;
                case "--min-warmup-ms":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out options.MinWarmupMs) || options.MinWarmupMs < 0)
                    { problem = "--min-warmup-ms needs a number >= 0"; return false; }
                    break;
                case "--format":
                    if (value is not ("table" or "jsonl")) { problem = "--format is table or jsonl"; return false; }
                    options.Format = value;
                    break;
                case "--filter": options.Filter = value; break;
                case "--dump": options.DumpDir = value; break;
                default: problem = $"unknown option '{arg}'"; return false;
            }
        }
        if (options.Suites.Count == 0) options.Suites.Add("all");
        return true;
    }

    static bool Count(string text, int minimum, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= minimum;
}
