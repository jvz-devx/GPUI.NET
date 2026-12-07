using System.Runtime;

namespace Gpx;

/// <summary>Accounts for every atlas-owned backing texture, including unused texels. Submitted commands can retain textures
/// after the atlas releases them. A page needed by a live tile may exceed the budget.</summary>
internal sealed class AtlasPageBudget(long limit = 16 * 1024 * 1024)
{
    static readonly Lazy<AtlasCollection> s_nativeCollection = new(static () => new(50, 50, 50));
    readonly long _emergencyCeiling = EmergencyLimit("Gpx.Atlas.NativeEmergencyBudgetBytes", limit * 4, limit);
    long _emergencyRetry;

    internal long Bytes { get; private set; }
    internal int Count { get; private set; }

    internal bool Fits(AtlasTextureKind kind, int side) => Bytes + Size(kind, side) <= limit;

    internal void MakeRoom(AtlasTextureKind kind, int side, AtlasResidency residency, bool nativePage = false)
    {
        if (Fits(kind, side)) return;
        residency.ShedWarm();
        residency.Collect();
        if (!nativePage) return;
        long extent = Bytes + Size(kind, side);
        if (extent <= _emergencyCeiling)
        {
            _emergencyRetry = 0;
            return;
        }
        if (extent < _emergencyRetry || !residency.EmergencyCollect()) return;
        _emergencyRetry = Bytes + Size(kind, side) > _emergencyCeiling ? extent + limit : 0;
    }

    internal static long EmergencyLimit(string name, long fallback, long minimum) =>
        long.TryParse(AppContext.GetData(name)?.ToString(), out long ceiling) && ceiling >= minimum ? ceiling : fallback;

    internal void Add(AtlasTextureKind kind, int side)
    {
        Bytes += Size(kind, side);
        Count++;
    }

    // Native bytes do not create managed allocation pressure. AddMemoryPressure may collect on this thread,
    // so native admission only signals the separate worker. The limit is soft: live leases cannot be evicted.
    internal void OnNativePageAdded()
    {
        bool overBudget = Bytes > limit;
        if (overBudget || s_nativeCollection.IsValueCreated) s_nativeCollection.Value.Notify(overBudget);
    }

    internal void Remove(AtlasTextureKind kind, int side)
    {
        Bytes -= Size(kind, side);
        Count--;
    }

    static long Size(AtlasTextureKind kind, int side) => (long)side * side * (kind == AtlasTextureKind.Monochrome ? 1 : 4);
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
