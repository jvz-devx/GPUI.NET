namespace Gpx.Testing;

/// <summary>
/// Counts the bytes the current thread allocates while a body runs, for allocation assertions. Use it instead of reading
/// <see cref="GC.GetAllocatedBytesForCurrentThread"/> around the body.
/// <para>Why: in the .NET 11.0.0 runtime a background GC that ends its mark phase drops every thread's allocation context
/// without subtracting the unused part, so the raw counter rises by up to one allocation quantum (about 8 KB) on a thread
/// that allocated nothing (dotnet/runtime#134724, fixed on runtime main by #134855). Any background GC that ends its mark
/// inside a measured window adds those bytes. <see cref="Measure"/> runs the body inside a no-GC region: entering it waits
/// for any background GC and collects, and no collection starts inside it. The "testkit/alloc" self-tests reproduce the
/// over-count and fail if the region goes.</para>
/// </summary>
public static class Alloc
{
    /// <summary>Default no-GC region budget: bytes every thread together may allocate in the small and the large object heap
    /// while the body runs.</summary>
    public const long DefaultRegionBytes = 32L << 20;

    /// <summary>
    /// Runs <paramref name="body"/> inside a no-GC region and returns the bytes the current thread allocated in it.
    /// Another thread's collection or allocations past <paramref name="regionBytes"/> can end the region early; the window is
    /// then measured again by running the body again, up to <paramref name="attempts"/> runs in all, so the body must be
    /// repeatable (a steady-state loop). <paramref name="setup"/> runs before each run, outside the region: read the baselines
    /// that checks after the measurement compare against there (frame counts, cache misses), not before the call. When the
    /// body itself allocated at least half the region it ended the region itself and its count is returned as it is. Throws
    /// when every run was interrupted, or when a no-GC region is already in effect.
    /// <para>The first call of a delegate runs cold code; run the same delegate once before measuring it when the assertion is
    /// exact.</para>
    /// </summary>
    public static long Measure(Action body, Action? setup = null, int attempts = 3, long regionBytes = DefaultRegionBytes)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            setup?.Invoke();
            if (!GC.TryStartNoGCRegion(regionBytes))
                throw new AssertionException($"could not start a no-GC region of {regionBytes:N0} bytes for an allocation measurement");
            long bytes = 0;
            bool intact = false;
            try
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                body();
                bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            }
            finally
            {
                // EndNoGCRegion throws when a collection already ended the region; it resets the region either way.
                try { GC.EndNoGCRegion(); intact = true; }
                catch (InvalidOperationException) { }
            }
            if (intact || bytes >= regionBytes / 2) return bytes;
        }
        throw new AssertionException($"a collection interrupted all {attempts} allocation measurement windows");
    }
}
