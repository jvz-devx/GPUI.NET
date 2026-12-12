using System.Diagnostics;
using Gpx.Headless;

namespace Gpx.HeadlessBench;

sealed class Options
{
    public int Warmup = 10, Iters = 50, Rounds = 3;
    public string Format = "table";
    /// <summary>Wall-time floor of the first warmup of each scenario. Tiered JIT promotes a method only after 30 calls and a
    /// 100 ms quiet period, so a count alone would measure tier-0 code for cheap steps. Native AOT needs none.</summary>
    public double MinWarmupMs = RuntimeInfo.IsJit ? 300 : 0;
    public readonly List<string> Suites = new();
    public string? Filter;
    /// <summary>Directory for one PNG per scenario that has a picture: the frame its checksum was taken from.</summary>
    public string? DumpDir;
    public bool List, Quiet;
}

static class Runner
{
    /// <summary>Runs every scenario once per round, round by round, so the rounds of one scenario are spread over the run and
    /// slow drift (thermal, a noisy neighbour) lands on all scenarios alike.</summary>
    public static List<Result> Run(IReadOnlyList<Scenario> scenarios, Options options)
    {
        var results = new List<Result>(scenarios.Count);
        foreach (var scenario in scenarios) results.Add(new Result(scenario));
        for (int round = 0; round < options.Rounds; round++)
        {
            foreach (var result in results)
            {
                if (result.Status != "ok") continue;
                if (!options.Quiet) Console.Error.WriteLine($"# round {round + 1}/{options.Rounds} {result.Scenario.Id}");
                RunRound(result, options, round);
            }
        }
        foreach (var result in results) result.Finish();
        return results;
    }

    static void RunRound(Result result, Options options, int round)
    {
        var scenario = result.Scenario;
        Settle();
        ScenarioRun run;
        try { run = scenario.Setup(); }
        catch (SkipException skip) { result.Status = "skipped"; result.Message = skip.Message; return; }
        catch (Exception error) { Fail(result, "setup", error); return; }

        try
        {
            var step = run.Step;
            for (int i = 0; i < run.CanonicalSteps; i++) step();
            ulong checksum = run.Checksum();
            if (round == 0)
            {
                result.Checksum = checksum;
                result.Detail = run.Detail?.Invoke() ?? "";
                if (options.DumpDir is { } dir && run.Picture?.Invoke() is { } picture)
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(Path.Combine(dir, scenario.Id.Replace('/', '-') + ".png"), HeadlessPng.Encode(picture));
                }
            }
            else if (checksum != result.Checksum) result.ChecksumStable = false;

            int warmup = options.Warmup <= 0 ? 0 : Math.Max(1, options.Warmup / scenario.Divisor);
            int iters = Math.Max(Math.Min(options.Iters, 3), options.Iters / scenario.Divisor);
            double floorMs = round == 0 ? options.MinWarmupMs : 0;
            long warmStart = Stopwatch.GetTimestamp();
            for (int i = 0; i < warmup || Stopwatch.GetElapsedTime(warmStart).TotalMilliseconds < floorMs; i++) step();

            var ticks = new long[iters];
            Settle();
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < ticks.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                step();
                ticks[i] = Stopwatch.GetTimestamp() - start;
            }
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            gc0 = GC.CollectionCount(0) - gc0; gc1 = GC.CollectionCount(1) - gc1; gc2 = GC.CollectionCount(2) - gc2;

            var ms = new double[iters];
            for (int i = 0; i < iters; i++) ms[i] = ticks[i] * 1000.0 / Stopwatch.Frequency;
            result.SamplesMs.AddRange(ms);
            Array.Sort(ms);
            result.RoundP50Ms.Add(Examples.Summary.Percentile(ms, 0.50));
            result.Bytes += bytes; result.Iterations += iters;
            result.Gc0 += gc0; result.Gc1 += gc1; result.Gc2 += gc2;
            result.Rounds++;
        }
        catch (Exception error) { Fail(result, "run", error); }
        finally
        {
            try { run.Dispose(); }
            catch (Exception error) { if (result.Status == "ok") Fail(result, "cleanup", error); }
        }
    }

    static void Fail(Result result, string phase, Exception error)
    {
        result.Status = "error";
        result.Message = $"{phase}: {error.GetType().Name}: {error.Message}";
        Console.Error.WriteLine($"# ERROR {result.Scenario.Id} {result.Message}");
        Console.Error.WriteLine(error.ToString());
    }

    /// <summary>A full blocking collection, so every measurement starts from the same heap and the gc columns count only
    /// collections the measured iterations caused.</summary>
    static void Settle()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
