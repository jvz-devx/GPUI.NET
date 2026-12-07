using System.Collections.Concurrent;
using System.Runtime;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Gpx.Renderer.Wgpu")]
[assembly: InternalsVisibleTo("Gpx.Wgpu.Tests")]

namespace Gpx;

internal static class AtlasMaintenance
{
    static readonly ConditionalWeakTable<IPlatformAtlas, Action> s_collectors = new();

    internal static void Register(IPlatformAtlas atlas, Action collect) => s_collectors.Add(atlas, collect);

    internal static void Collect(IPlatformAtlas? atlas)
    {
        if (atlas is not null && s_collectors.TryGetValue(atlas, out var collect)) collect();
    }
}

internal sealed class AtlasPressure(long minimumBackoff)
{
    long _nextAttempt;
    long _retiredAtFailure;

    internal long Retired { get; set; }
    internal bool IsDue(long extent) => extent >= _nextAttempt || Retired != _retiredAtFailure;

    internal void Record(long extent, long retiredBefore)
    {
        _retiredAtFailure = Retired;
        _nextAttempt = Retired != retiredBefore ? 0 : extent + Math.Max(minimumBackoff, extent);
    }
}

internal sealed class AtlasTileLease(AtlasTile tile, AtlasRetirements retired, object? payload)
{
    internal AtlasTile Tile => tile with { Lease = this };
    internal object? Payload { get; } = payload;

    ~AtlasTileLease() => retired.Enqueue(tile);
}

internal sealed class AtlasRetirements(AtlasResidency? owner)
{
    ConcurrentQueue<AtlasTile>? _queue = new();
    readonly WeakReference<AtlasResidency>? _owner = owner is null ? null : new(owner);
    int _scheduled;

    internal void Enqueue(AtlasTile tile)
    {
        if (Volatile.Read(ref _queue) is not { } queue) return;
        queue.Enqueue(tile);
        if (_owner is not null && Interlocked.Exchange(ref _scheduled, 1) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static retirements => retirements.Drain(), this, preferLocal: false);
    }

    internal bool TryDequeue(out AtlasTile tile)
    {
        tile = default;
        return Volatile.Read(ref _queue) is { } queue && queue.TryDequeue(out tile);
    }

    internal void Close() => Interlocked.Exchange(ref _queue, null);

    void Drain()
    {
        Volatile.Write(ref _scheduled, 0);
        if (_owner!.TryGetTarget(out var atlas)) atlas.CollectFromIdle();
    }
}

internal sealed class AtlasResidency
{
    [ThreadStatic] static int s_buildDepth;

    sealed class Entry
    {
        internal AtlasTile? Tile;
        internal WeakReference<AtlasTileLease>? Weak;
        internal uint? TileId;
        internal LinkedListNode<AtlasKey>? Node;
        internal long Bytes;
    }

    readonly Action<AtlasTile> _release;
    readonly Action? _collect;
    readonly AtlasRetirements _retired;
    readonly Dictionary<uint, (AtlasTile Tile, WeakReference<AtlasTileLease> Lease)> _live = new();
    readonly Dictionary<AtlasKey, Entry> _keys = new();
    readonly Dictionary<uint, AtlasKey> _trackedKeys = new();
    readonly LinkedList<AtlasKey> _warm = new();
    readonly Dictionary<AtlasTextureId, int> _warmPages = new();
    readonly AtlasPressure _tilePressure = new(128);
    long _warmBytes;
    bool _reclaiming;
    internal Action? PressureCollection { get; set; }
    internal int EntryBudget { get; set; } = 1024;
    internal long ByteBudget { get; set; } = 8 * 1024 * 1024;
    internal int PageBudget { get; set; } = 8;
    internal int LiveCount => _live.Count;
    internal int KeyCount => _keys.Count;

    internal AtlasResidency(Action<AtlasTile> release, Action? collect = null)
    {
        _release = release;
        _collect = collect;
        _retired = new(collect is null ? null : this);
    }

    internal void CollectFromIdle() => _collect?.Invoke();

    internal static (IntSize Size, byte[] Pixels)? Build(Func<(IntSize Size, byte[] Pixels)?> build)
    {
        s_buildDepth++;
        try { return build(); }
        finally { s_buildDepth--; }
    }

    internal AtlasTile Track(AtlasTile tile, object? payload = null)
    {
        var lease = new AtlasTileLease(tile, _retired, payload);
        _live.Add(tile.TileId, (tile, new(lease)));
        return lease.Tile;
    }

    internal bool TryGet(in AtlasKey key, out AtlasTile? tile)
    {
        tile = null;
        if (!_keys.TryGetValue(key, out var entry)) return false;
        if (entry.Node is { } node)
        {
            _warm.Remove(node);
            _warm.AddLast(node);
            tile = entry.Tile;
        }
        else if (entry.Weak is { } weak)
        {
            if (!weak.TryGetTarget(out var lease)) return false;
            tile = lease.Tile;
            Warm(key, entry, tile);
        }
        return true;
    }

    internal void Remember(in AtlasKey key, AtlasTile? tile, long bytes)
    {
        if (tile is null && (IsImage(key) || EntryBudget <= 0)) return;
        if (_keys.TryGetValue(key, out var previous)) Cool(key, previous);
        var entry = new Entry { Bytes = bytes };
        if (tile is { } placed)
        {
            entry.Weak = _live[placed.TileId].Lease;
            entry.TileId = placed.TileId;
            _trackedKeys.Add(placed.TileId, key);
        }
        _keys[key] = entry;
        Warm(key, entry, tile);
    }

    void Warm(in AtlasKey key, Entry entry, AtlasTile? tile)
    {
        if (IsImage(key) || entry.Bytes > ByteBudget || EntryBudget <= 0) return;
        entry.Tile = tile;
        entry.Node = _warm.AddLast(key);
        _warmBytes += entry.Bytes;
        if (tile is { } glyph) _warmPages[glyph.TextureId] = _warmPages.GetValueOrDefault(glyph.TextureId) + 1;
        Trim();
    }

    static bool IsImage(in AtlasKey key) => key.Kind == AtlasTextureKind.Polychrome && key.ImageId != 0;

    internal void Collect()
    {
        Trim();
        while (_retired.TryDequeue(out var tile)) Retire(tile);
    }

    internal void ShedWarm()
    {
        while (_warm.First is { } first) Cool(first.Value, _keys[first.Value]);
    }

    internal bool TrySweepTiles(object gate, bool allowPressure) =>
        LiveCount >= Math.Max(128, 2L * EntryBudget) && TryReclaim(gate, _tilePressure, LiveCount, allowPressure);

    /// <summary>Temporarily drops the caller's single lock acquisition. Call before reserving any tile or page slot,
    /// and recheck cache and packing state when this returns true. Never waits for finalizers.</summary>
    internal bool TryReclaim(object gate, AtlasPressure pressure, long extent, bool allowPressure)
    {
        if (!allowPressure || s_buildDepth != 0 || _reclaiming || !pressure.IsDue(extent) ||
            GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return false;

        var retiredBefore = pressure.Retired;
        _reclaiming = true;
        Monitor.Exit(gate);
        try
        {
            if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return true;
            if (PressureCollection is { } collect) collect();
            else GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        }
        finally
        {
            Monitor.Enter(gate);
            _reclaiming = false;
        }

        Collect();
        foreach (var (_, record) in _live)
            if (!record.Lease.TryGetTarget(out _)) Retire(record.Tile);
        pressure.Record(extent, retiredBefore);
        return true;
    }

    void Retire(AtlasTile tile)
    {
        if (!_live.Remove(tile.TileId)) return;
        _tilePressure.Retired++;
        if (_trackedKeys.Remove(tile.TileId, out var key) && _keys.TryGetValue(key, out var entry) && entry.TileId == tile.TileId)
            _keys.Remove(key);
        _release(tile);
    }

    internal void Clear()
    {
        _keys.Clear();
        _trackedKeys.Clear();
        _warm.Clear();
        _warmPages.Clear();
        _warmBytes = 0;
    }

    internal void Close()
    {
        _retired.Close();
        Clear();
        _live.Clear();
    }

    void Trim()
    {
        while (_warm.First is { } first && (_warm.Count > EntryBudget || _warmBytes > ByteBudget || _warmPages.Count > PageBudget))
            Cool(first.Value, _keys[first.Value]);
    }

    void Cool(in AtlasKey key, Entry entry)
    {
        if (entry.Node is not { } node) return;
        _warm.Remove(node);
        entry.Node = null;
        _warmBytes -= entry.Bytes;
        if (entry.Tile is { } tile)
        {
            var remaining = _warmPages[tile.TextureId] - 1;
            if (remaining == 0) _warmPages.Remove(tile.TextureId);
            else _warmPages[tile.TextureId] = remaining;
        }
        else _keys.Remove(key);
        entry.Tile = null;
    }
}
