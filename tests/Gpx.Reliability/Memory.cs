using System.Globalization;
using System.Runtime.InteropServices;
using Gpx.Testing;

namespace Gpx.Reliability;

/// <summary>Process memory as macOS accounts it: phys_footprint (what Activity Monitor and footprint(1) report) and resident
/// size, from proc_pid_rusage(RUSAGE_INFO_V2) on our own pid. No entitlement or permission involved.</summary>
static unsafe class Mem
{
    [DllImport("/usr/lib/libSystem.B.dylib")]
    static extern int proc_pid_rusage(int pid, int flavor, byte* buffer);

    // struct rusage_info_v2: uuid[16], then u64 user_time, system_time, pkg_idle_wkups, interrupt_wkups, pageins, wired_size,
    // resident_size (offset 64), phys_footprint (offset 72), ...
    public static (double FootprintMiB, double ResidentMiB) Process()
    {
        if (!OperatingSystem.IsMacOS()) return (Environment.WorkingSet / 1048576.0, Environment.WorkingSet / 1048576.0);
        byte* buf = stackalloc byte[512];
        if (proc_pid_rusage(Environment.ProcessId, 2, buf) != 0) return (double.NaN, double.NaN);
        return (*(ulong*)(buf + 72) / 1048576.0, *(ulong*)(buf + 64) / 1048576.0);
    }

    public static double ManagedMiB() => GC.GetTotalMemory(forceFullCollection: true) / 1048576.0;

    public static int Scaled(int cycles) =>
        Math.Max(4, (int)(cycles * (double.TryParse(Environment.GetEnvironmentVariable("QA_SCALE"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 1)));
}

/// <summary>A memory series over cycles. Bounded = after a warm-up (first quarter of the cycles), the median of the last quarter
/// of samples is at most <c>limit</c> MiB above the median of the second quarter, for both footprint and managed heap, and no
/// single footprint sample after warm-up exceeds the baseline by more than <c>peakLimit</c> MiB (default 2 x limit; transient
/// spikes such as window-server/IOSurface buffers during NSWindow churn get their own, wider peak limit).</summary>
sealed class Series(string name)
{
    readonly List<(int Cycle, double Fp, double Rss, double Managed)> _s = [];

    public void Sample(int cycle)
    {
        var managed = Mem.ManagedMiB();
        var (fp, rss) = Mem.Process();
        _s.Add((cycle, fp, rss, managed));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"QA-SAMPLE {name} {cycle} {fp:F2} {managed:F2} {rss:F2}"));
    }

    static double Median(IEnumerable<double> xs) { var a = xs.OrderBy(x => x).ToArray(); return a.Length == 0 ? double.NaN : a[a.Length / 2]; }

    public void AssertBounded(double footprintLimitMiB, double managedLimitMiB, double? peakLimitMiB = null)
    {
        double peakLimit = peakLimitMiB ?? 2 * footprintLimitMiB;
        Assert.True(_s.Count >= 8, $"{name}: need at least 8 samples, have {_s.Count}");
        int n = _s.Count;
        var q2 = _s.Skip(n / 4).Take(n / 4).ToArray();
        var q4 = _s.Skip(n - n / 4).ToArray();
        var afterWarm = _s.Skip(n / 4).ToArray();
        double fpBase = Median(q2.Select(x => x.Fp)), fpTail = Median(q4.Select(x => x.Fp)), fpPeak = afterWarm.Max(x => x.Fp);
        double mBase = Median(q2.Select(x => x.Managed)), mTail = Median(q4.Select(x => x.Managed)), mPeak = afterWarm.Max(x => x.Managed);
        var line = string.Create(CultureInfo.InvariantCulture,
            $"QA-BOUND {name} samples={n} cycles={_s[^1].Cycle} footprint base={fpBase:F2} tail={fpTail:F2} peak={fpPeak:F2} growth={fpTail - fpBase:F2} limit={footprintLimitMiB} peak-limit={peakLimit} | managed base={mBase:F2} tail={mTail:F2} peak={mPeak:F2} growth={mTail - mBase:F2} limit={managedLimitMiB} | first={_s[0].Fp:F2}");
        Console.WriteLine(line);
        Assert.True(fpTail - fpBase <= footprintLimitMiB, $"{name}: footprint grew {fpTail - fpBase:F2} MiB (> {footprintLimitMiB}) — {line}");
        Assert.True(fpPeak - fpBase <= peakLimit, $"{name}: footprint peak {fpPeak - fpBase:F2} MiB over base (> {peakLimit}) — {line}");
        Assert.True(mTail - mBase <= managedLimitMiB, $"{name}: managed heap grew {mTail - mBase:F2} MiB (> {managedLimitMiB}) — {line}");
    }
}
