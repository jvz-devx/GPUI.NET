using System.Runtime;

namespace Gpx.HeadlessBench;

/// <summary>
/// One named benchmark. <see cref="Setup"/> builds a fresh, deterministic instance for every round, so rounds are independent
/// samples and nothing a scenario caches leaks into the next one.
/// </summary>
sealed class Scenario(string suite, string name, Func<ScenarioRun> setup, int divisor = 1)
{
    public string Suite { get; } = suite;
    public string Name { get; } = name;
    public string Id { get; } = suite + "/" + name;
    public Func<ScenarioRun> Setup { get; } = setup;
    /// <summary>Scenarios slower than about 30 ms per step on the base commit (a 2560x1600 software raster takes 80 to 430 ms)
    /// run --warmup and --iters divided by this, so the default run stays short. Both sides of a comparison use the same count.</summary>
    public int Divisor { get; } = divisor;
}

/// <summary>A scenario instance for one round.</summary>
sealed class ScenarioRun : IDisposable
{
    /// <summary>One measured iteration. Must not allocate on the harness side: capture delegates at setup.</summary>
    public required Action Step { get; init; }
    /// <summary>Checksum of the output after exactly <see cref="CanonicalSteps"/> steps on the fresh instance. It is taken before
    /// warmup, outside the timed region, so it does not depend on --warmup, --iters or --rounds.</summary>
    public required Func<ulong> Checksum { get; init; }
    public int CanonicalSteps { get; init; } = 2;
    /// <summary>Counters behind the checksum (primitive counts, the scene and pixel halves), for the jsonl detail field.</summary>
    public Func<string>? Detail { get; init; }
    /// <summary>The picture behind the checksum, for --dump. Null for scenarios whose output is not an image.</summary>
    public Func<RgbaImage?>? Picture { get; init; }
    public Action? Cleanup { get; init; }

    public void Dispose() => Cleanup?.Invoke();
}

/// <summary>Thrown by Setup when the host cannot run a scenario (for example no fontconfig for the real text shaper).</summary>
sealed class SkipException(string reason) : Exception(reason);

/// <summary>Thrown when a scenario is not the size its name promises (a clipped tree, a too-small glyph set). The checks are
/// lower bounds: the checksum already reports any change in what a frame contains, and a count that only went up is not an error.</summary>
sealed class ScenarioShapeException(string message) : Exception(message);

static class Expect
{
    public static void Equal(long actual, long expected, string what)
    {
        if (actual != expected) throw new ScenarioShapeException($"{what}: expected {expected}, got {actual}");
    }

    public static void AtLeast(long actual, long minimum, string what)
    {
        if (actual < minimum) throw new ScenarioShapeException($"{what}: expected at least {minimum}, got {actual}");
    }
}

static class RuntimeInfo
{
    /// <summary>True when a JIT compiled this process. RuntimeFeature.IsDynamicCodeSupported cannot tell: PublishAot=true
    /// turns that switch off in the runtimeconfig of the JIT build too. A Native AOT process has compiled no method.</summary>
    public static readonly bool IsJit = JitInfo.GetCompiledMethodCount() > 0;
    public static readonly string Name = IsJit ? "jit" : "aot";
}

/// <summary>Accumulated measurements of one scenario over all rounds.</summary>
sealed class Result(Scenario scenario)
{
    public Scenario Scenario { get; } = scenario;
    public string Status = "ok";            // ok | skipped | error
    public string Message = "";
    public readonly List<double> SamplesMs = new();
    public readonly List<double> RoundP50Ms = new();
    public long Bytes, Iterations;
    public int Gc0, Gc1, Gc2, Rounds;
    public ulong Checksum;
    public bool ChecksumStable = true;
    public string Detail = "";

    public double P50, P95, Mean, Min;
    public long BytesPerIter => Iterations == 0 ? 0 : Bytes / Iterations;

    public void Finish()
    {
        if (SamplesMs.Count == 0) return;
        var sorted = SamplesMs.ToArray();
        Array.Sort(sorted);
        P50 = Stats.Percentile(sorted, 0.50);
        P95 = Stats.Percentile(sorted, 0.95);
        Min = sorted[0];
        double sum = 0;
        foreach (double v in sorted) sum += v;
        Mean = sum / sorted.Length;
    }
}

static class Stats
{
    /// <summary>Nearest-rank percentile of an ascending array.</summary>
    public static double Percentile(double[] sorted, double p) =>
        sorted.Length == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
}

/// <summary>xorshift64*: the same sequence on every runtime, independent of System.Random's implementation.</summary>
struct Rng(ulong seed)
{
    ulong _s = seed * 0x9E3779B97F4A7C15UL + 1;

    public ulong Next()
    {
        _s ^= _s >> 12; _s ^= _s << 25; _s ^= _s >> 27;
        return _s * 0x2545F4914F6CDD1DUL;
    }

    public int Int(int max) => (int)((Next() >> 33) % (ulong)max);
    /// <summary>A float in [0, 1) with 24 random bits.</summary>
    public float Unit() => (Next() >> 40) / 16777216f;
}
