using System.Runtime;

namespace Gpx;

/// <summary>Accounts for every atlas-owned backing texture, including unused texels. Submitted commands can retain textures
/// after the atlas releases them. A page needed by a live tile may exceed the budget.</summary>
internal sealed class AtlasPageBudget(long limit = 16 * 1024 * 1024)
{
    internal const int WgpuMaxPageSize = 4096;
    const long LargestWgpuPageBytes = (long)WgpuMaxPageSize * WgpuMaxPageSize * 4;
    const string NativeCeilingSetting = "Gpx.Atlas.NativeEmergencyBudgetBytes";
    // Native growth, in emergency steps (4 × limit each), that young sweeps may leave unreclaimed before a full collection
    // runs again. A permanently leased set this far past the ceiling costs one full collection.
    const int FullCollectionSteps = 16;
    static readonly Lazy<AtlasCollection> s_nativeCollection = new(static () => new(50, 50, 50));
    readonly long _emergencyCeiling = NativeCeiling(LargestWgpuPageBytes + limit);
    long _emergencyFloor = -1, _fullCollectionFloor = -1;

    internal long Bytes { get; private set; }
    internal int Count { get; private set; }
    internal long EmergencyCeiling => _emergencyCeiling;
    internal static int NativeCollectionRequests => s_nativeCollection.IsValueCreated ? s_nativeCollection.Value.Requests : 0;

    internal bool Fits(AtlasTextureKind kind, int side) => Fits(kind, new IntSize(side, side));

    bool Fits(AtlasTextureKind kind, IntSize size) => Bytes + Size(kind, size) <= limit;

    internal void MakeRoom(AtlasTextureKind kind, int side, AtlasResidency residency, bool nativePage = false) =>
        MakeRoom(kind, new IntSize(side, side), residency, nativePage);

    internal void MakeRoom(AtlasTextureKind kind, IntSize size, AtlasResidency residency, bool nativePage = false)
    {
        if (Fits(kind, size)) return;
        residency.ShedWarm();
        residency.Collect();
        if (!nativePage) return;
        // Past a floor established by a full collection, sweep young leases under unpaced churn.
        // OnNativePageAdded signals background collection for older leases. A lease promoted before it was
        // dropped needs a full collection, so one runs again once growth outpaces the background collector.
        if (_emergencyFloor >= 0)
        {
            _emergencyFloor = Math.Min(_emergencyFloor, Bytes);
            _fullCollectionFloor = Math.Min(_fullCollectionFloor, Bytes);
            if (Bytes - _emergencyFloor < 4 * limit) return;
        }
        if (Bytes <= EmergencyCeiling) return;
        bool full = _emergencyFloor <= EmergencyCeiling || Bytes - _fullCollectionFloor >= FullCollectionSteps * 4 * limit;
        // A sweep deferred by a running background GC is retried on later admissions only while the page fits within the
        // ceiling above the floor.
        bool wait = Bytes + Size(kind, size) - _emergencyFloor > EmergencyCeiling;
        if (!(full ? residency.EmergencyCollect() : residency.CollectYoungLeases(wait))) return;
        _emergencyFloor = Bytes;
        if (full) _fullCollectionFloor = Bytes;
    }

    static long NativeCeiling(long minimum) =>
        long.TryParse(AppContext.GetData(NativeCeilingSetting)?.ToString(), out long ceiling) ? Math.Max(ceiling, minimum) : minimum;

    internal static long EmergencyLimit(string name, long fallback, long minimum) =>
        long.TryParse(AppContext.GetData(name)?.ToString(), out long ceiling) && ceiling >= minimum ? ceiling : fallback;

    internal void Add(AtlasTextureKind kind, int side) => Add(kind, new IntSize(side, side));

    internal void Add(AtlasTextureKind kind, IntSize size)
    {
        Bytes += Size(kind, size);
        Count++;
    }

    // Native bytes do not create managed allocation pressure. AddMemoryPressure may collect on this thread,
    // so native admission only signals the separate worker. The limit is soft: live leases cannot be evicted.
    internal void OnNativePageAdded()
    {
        bool overBudget = Bytes > limit;
        if (overBudget || s_nativeCollection.IsValueCreated) s_nativeCollection.Value.Notify(overBudget);
    }

    internal void Remove(AtlasTextureKind kind, int side) => Remove(kind, new IntSize(side, side));

    internal void Remove(AtlasTextureKind kind, IntSize size)
    {
        Bytes -= Size(kind, size);
        Count--;
    }

    static long Size(AtlasTextureKind kind, IntSize size) => (long)size.Width * size.Height * (kind == AtlasTextureKind.Monochrome ? 1 : 4);
}

/// <summary>Coalesces pressure without retaining an atlas or waiting for the GC on the admitting thread.
/// A trailing sweep covers leases dropped during the preceding sweep. Pinned leases do not drive the timer.</summary>
internal sealed class AtlasCollection
{
    readonly object _gate = new();
    readonly Timer _timer;
    readonly int _firstDelay, _interval, _trailingDelay;
    bool _active, _pending;
    int _requests;

    internal AtlasCollection(int firstDelay, int interval, int trailingDelay)
    {
        _firstDelay = firstDelay;
        _interval = interval;
        _trailingDelay = trailingDelay;
        if (ExecutionContext.IsFlowSuppressed()) _timer = CreateTimer();
        else
        {
            using var flow = ExecutionContext.SuppressFlow();
            _timer = CreateTimer();
        }
    }

    Timer CreateTimer() => new(static state => ((AtlasCollection)state!).Collect(), this, Timeout.Infinite, Timeout.Infinite);
    internal int Requests => Volatile.Read(ref _requests);

    internal void Notify(bool overBudget)
    {
        lock (_gate)
        {
            if (_active) _pending = true;
            else if (overBudget)
            {
                _active = _pending = true;
                _timer.Change(_firstDelay, Timeout.Infinite);
            }
        }
    }

    void Collect()
    {
        bool repeat;
        lock (_gate)
        {
            repeat = _pending;
            _pending = false;
        }
        try
        {
            if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion)
            {
                Interlocked.Increment(ref _requests);
                // Request background GC. The runtime can still choose a stop-the-world collection on this worker.
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Default, blocking: false);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (_pending) _timer.Change(_interval, Timeout.Infinite);
                else if (repeat) _timer.Change(_trailingDelay, Timeout.Infinite);
                else _active = false;
            }
        }
    }
}
