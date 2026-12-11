// Shared by bench/compare/gpx and bench/compare/avalonia: the data set, the filter, the scripted workloads and the stderr markers.
// Both apps compile this file unchanged, so the data, the filter predicate and the workload timing are identical. SPEC.md has the
// definitions; analysis scripts parse the CMP_* lines.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Compare;

/// <summary>100,000 deterministic synthetic orders (the same xorshift generator as examples/Workbench).</summary>
public sealed class Orders
{
    public const int Count = 100_000;
    static readonly string[] s_names = ["Northwind", "Contoso", "Fabrikam", "Tailspin", "Woodgrove", "Litware", "Proseware", "Adatum", "Wingtip", "Fourth Coffee"];
    static readonly string[] s_kinds = ["Traders", "Labs", "Foods", "Systems", "Supply", "Studio", "Partners", "Retail"];
    public static readonly string[] Regions = ["EMEA", "APAC", "AMER", "LATAM"];
    public static readonly string[] Statuses = ["open", "paid", "shipped", "returned"];

    public readonly string[] Customer = new string[Count];
    public readonly int[] Region = new int[Count];
    public readonly int[] Qty = new int[Count];
    public readonly int[] PriceCents = new int[Count];
    public readonly int[] Status = new int[Count];

    public Orders()
    {
        uint x = 2463534242;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        for (int i = 0; i < Count; i++)
        {
            Customer[i] = $"{s_names[Next() % s_names.Length]} {s_kinds[Next() % s_kinds.Length]} {i % 997 + 1}";
            Region[i] = (int)(Next() % Regions.Length);
            Qty[i] = 1 + (int)(Next() % 250);
            PriceCents[i] = 199 + (int)(Next() % 99_800);
            Status[i] = (int)(Next() % Statuses.Length);
        }
    }

    public string Number(int k) => (k + 1).ToString("N0", CultureInfo.InvariantCulture);
    public string Price(int k) => Money(PriceCents[k]);
    public string Total(int k) => Money((long)PriceCents[k] * Qty[k]);
    public static string Money(long cents) => (cents / 100m).ToString("#,0.00", CultureInfo.InvariantCulture);

    /// <summary>Row indices whose customer contains filter (ordinal, ignore case), in order. Empty filter: every row.</summary>
    public List<int> Filter(string filter)
    {
        filter = filter.Trim();
        var keys = new List<int>(filter.Length == 0 ? Count : 1024);
        for (int i = 0; i < Count; i++)
            if (filter.Length == 0 || Customer[i].Contains(filter, StringComparison.OrdinalIgnoreCase)) keys.Add(i);
        return keys;
    }
}

/// <summary>Scripted workloads (CMP_WORKLOAD) and the CMP_* stderr markers.</summary>
public static class Bench
{
    public const int WindowWidth = 1280, WindowHeight = 820, RowHeight = 28;
    /// <summary>Scroll speed for the scroll workload, logical px per second (16 px per 60 Hz frame).</summary>
    public const double ScrollPxPerSecond = 960;
    /// <summary>Typing cadence for the type workload: one edit every 150 ms.</summary>
    public const double TypeIntervalSeconds = 0.150;
    /// <summary>Typed then erased one character at a time, over and over.</summary>
    public const string Typed = "fabrikam labs 4";

    /// <summary>none (interactive), idle, scroll, type or resize.</summary>
    public static readonly string Workload = Environment.GetEnvironmentVariable("CMP_WORKLOAD") ?? "none";
    /// <summary>Seconds the workload runs before the app quits (default 20).</summary>
    public static readonly double Seconds = EnvDouble("CMP_SECONDS", 20);
    /// <summary>Seconds between the first frame and the workload start (default 2).</summary>
    public static readonly double SettleSeconds = EnvDouble("CMP_SETTLE", 2);
    /// <summary>CMP_ANIM=0 starts with the progress animation stopped.</summary>
    public static readonly bool AnimateAtStart = Environment.GetEnvironmentVariable("CMP_ANIM") != "0";
    /// <summary>CMP_EXIT_AFTER_FIRST_FRAME=1: quit right after the first frame marker (startup runs).</summary>
    public static readonly bool ExitAfterFirstFrame = Environment.GetEnvironmentVariable("CMP_EXIT_AFTER_FIRST_FRAME") == "1";
    /// <summary>CMP_TRACE_FRAMES=1: Avalonia logs each frame's render completion (CMP_FRAMES); Gpx uses GPX_TRACE_FRAMES=1 instead.</summary>
    public static readonly bool TraceFrames = Environment.GetEnvironmentVariable("CMP_TRACE_FRAMES") == "1";
    /// <summary>CMP_TRACE_SAMPLES=1: both apps record the time each frame step samples the workload (scroll offset, text, size),
    /// written as CMP_SAMPLES at the end. With the present hook's presentation feedback this gives sample-to-photon latency.</summary>
    public static readonly bool TraceSamples = Environment.GetEnvironmentVariable("CMP_TRACE_SAMPLES") == "1";
    public static bool Scripted => Workload != "none";
    static readonly List<long> s_samples = new(TraceSamples ? 16384 : 0);

    /// <summary>Records a workload sample time (frame step) when CMP_TRACE_SAMPLES=1.</summary>
    public static void NoteSample(long nowNs) { if (TraceSamples) s_samples.Add(nowNs); }

    static long s_workloadStart;
    static TimeSpan s_cpuStart;
    static int s_gc0, s_gc1, s_gc2;
    static long s_alloc;

    public static long NowNs() => (long)(Stopwatch.GetTimestamp() * (1e9 / Stopwatch.Frequency));

    /// <summary>Scroll offset (logical px) at t seconds into the scroll workload.</summary>
    public static double ScrollY(double t) => ScrollPxPerSecond * t;

    /// <summary>Filter text at t seconds into the type workload: types Typed, erases it, repeats.</summary>
    public static string TypedText(double t)
    {
        int step = (int)(t / TypeIntervalSeconds), n = Typed.Length;
        int phase = step % (2 * n);
        return Typed[..(phase <= n ? phase : 2 * n - phase)];
    }

    /// <summary>Window content size at t seconds into the resize workload: 70%..100% of the start size on a 4 s sine.</summary>
    public static (int Width, int Height) SizeAt(double t)
    {
        double k = 0.85 + 0.15 * Math.Sin(t * Math.Tau / 4);
        return ((int)Math.Round(WindowWidth * k), (int)Math.Round(WindowHeight * k));
    }

    public static double WorkloadSeconds(long nowNs) => (nowNs - s_workloadStart) / 1e9;

    public static void Mark(string tag, string? body = null)
    {
        var sb = new StringBuilder("CMP_").Append(tag).Append(" {\"t_ns\":").Append(NowNs());
        if (!string.IsNullOrEmpty(body)) sb.Append(',').Append(body);
        sb.Append('}');
        Console.Error.WriteLine(sb.ToString());
        Console.Error.Flush();
    }

    public static void MarkFirstFrame(string framework, string renderer)
    {
        using var self = Process.GetCurrentProcess();
        double sinceStart = (DateTime.Now - self.StartTime).TotalMilliseconds;
        Mark("FIRST_FRAME", Inv($"\"framework\":\"{framework}\",\"renderer\":\"{renderer}\",\"since_process_start_ms\":{sinceStart:F1},\"working_set\":{Environment.WorkingSet}"));
    }

    public static void StartWorkload()
    {
        s_workloadStart = NowNs();
        using var self = Process.GetCurrentProcess();
        s_cpuStart = self.TotalProcessorTime;
        (s_gc0, s_gc1, s_gc2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        s_alloc = GC.GetTotalAllocatedBytes();
        AllocTrace.Start();
        Mark("WORKLOAD_START", Inv($"\"workload\":\"{Workload}\",\"seconds\":{Seconds},\"animate\":{(AnimateAtStart ? "true" : "false")},\"working_set\":{Environment.WorkingSet}"));
    }

    public static bool WorkloadFinished(long nowNs) => WorkloadSeconds(nowNs) >= Seconds;

    public static void MarkDone(string extra)
    {
        AllocTrace.Report();
        long now = NowNs();
        using var self = Process.GetCurrentProcess();
        double elapsed = (now - s_workloadStart) / 1e9;
        double cpu = (self.TotalProcessorTime - s_cpuStart).TotalSeconds;
        var gc = GC.GetGCMemoryInfo();
        Mark("DONE", Inv($"\"workload\":\"{Workload}\",\"elapsed_s\":{elapsed:F3},\"cpu_s\":{cpu:F3},\"cpu_pct\":{100 * cpu / elapsed:F2},") +
            Inv($"\"working_set\":{Environment.WorkingSet},\"peak_working_set\":{self.PeakWorkingSet64},\"private_bytes\":{self.PrivateMemorySize64},") +
            Inv($"\"managed_heap\":{gc.HeapSizeBytes},\"allocated\":{GC.GetTotalAllocatedBytes() - s_alloc},") +
            Inv($"\"gc0\":{GC.CollectionCount(0) - s_gc0},\"gc1\":{GC.CollectionCount(1) - s_gc1},\"gc2\":{GC.CollectionCount(2) - s_gc2}")
            + (extra.Length > 0 ? "," + extra : ""));
        if (TraceSamples) Mark("SAMPLES", "\"sample_ns\":[" + string.Join(",", s_samples) + "]");
    }

    public static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    static double EnvDouble(string name, double fallback) =>
        double.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}
