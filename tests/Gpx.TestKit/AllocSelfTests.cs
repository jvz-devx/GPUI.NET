using System.Diagnostics;

namespace Gpx.Testing;

/// <summary>Self-tests of <see cref="Alloc"/>: it counts what a body allocates, and under background GCs it reports 0 for an
/// allocation-free window where the raw per-thread counter over-counts (the runtime bug <see cref="Alloc"/> describes).
/// Registered with the "testkit" group by <see cref="TestKitSelfTests"/>.</summary>
static class AllocSelfTests
{
    static object? s_sink;
    static readonly Action s_spin = Spin;

    public static void Register(TestRegistry t)
    {
        t.Test("alloc: Measure counts what the body allocates", () =>
        {
            Action body = () => s_sink = new byte[1000];
            body();
            long bytes = Alloc.Measure(body);
            Assert.True(bytes >= 1000 && bytes < 2000, $"a 1,000-byte array counted as {bytes} B");
            Assert.Equal(0L, Alloc.Measure(s_spin), "an allocation-free body");
        });

        // Each window starts a background gen2 collection, allocates a small object so the thread holds an allocation context
        // with unused space, then spins without allocating while the collection marks. When the mark phase ends inside a raw
        // window the runtime adds the unused space to the counter. Measure's region waits for the collection to finish before
        // it counts, so its windows stay at 0; without the region they over-count as the raw windows do.
        t.Test("alloc: under background GCs the raw counter over-counts an allocation-free window and Measure reports 0", () =>
        {
            // About 25 MB of small objects that stay live, so marking lasts long enough to end inside a window.
            var live = new object[300_000];
            for (int i = 0; i < live.Length; i++) live[i] = new byte[64];
            var raw = new List<long>(16);
            var measured = new List<long>(16);
            int windows = 0;
            var clock = Stopwatch.StartNew();
            while (windows < 40 && raw.Count < 8)
            {
                windows++;
                GC.Collect(2, GCCollectionMode.Forced, blocking: false);
                s_sink = new object();
                long start = GC.GetAllocatedBytesForCurrentThread();
                Spin();
                long rawBytes = GC.GetAllocatedBytesForCurrentThread() - start;
                if (rawBytes != 0) raw.Add(rawBytes);
                GC.Collect(2, GCCollectionMode.Forced, blocking: false);
                s_sink = new object();
                long bytes = Alloc.Measure(s_spin);
                if (bytes != 0) measured.Add(bytes);
            }
            GC.KeepAlive(live);
            Console.WriteLine($"alloc self-test: in {windows} windows ({clock.ElapsedMilliseconds} ms) the raw counter over-counted {raw.Count} " +
                $"times [{string.Join(", ", raw)}] and Measure {measured.Count} times [{string.Join(", ", measured)}]");
            Assert.True(measured.Count == 0, $"Measure counted bytes for an allocation-free body in {measured.Count} of {windows} windows: " +
                string.Join(", ", measured));
            if (raw.Count == 0)
                throw new TestSkippedException($"the raw counter did not over-count in {windows} windows: background GC is off, or the runtime " +
                    "has the fix (dotnet/runtime#134855) and Alloc's no-GC region may no longer be needed");
        });
    }

    // 20 ms of work that allocates nothing.
    static void Spin()
    {
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).Ticks < 20 * TimeSpan.TicksPerMillisecond) { }
    }
}
