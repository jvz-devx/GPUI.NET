using System.Collections.Concurrent;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace Gpx;

internal static class AtlasMaintenance
{
    internal sealed record Collector(Action Collect, Rendering.SoftwareAtlas? Software, FrameAtlasImages? Images);
    static readonly ConditionalWeakTable<IPlatformAtlas, Collector> s_collectors = new();

    internal static void Register(IPlatformAtlas atlas, Action collect, Rendering.SoftwareAtlas? software = null, FrameAtlasImages? images = null) =>
        s_collectors.Add(atlas, new(collect, software, images));

    internal static FrameAtlasImages? FrameImages(IPlatformAtlas atlas) =>
        s_collectors.TryGetValue(atlas, out var collector) ? collector.Images : null;

    internal static void Collect(IPlatformAtlas? atlas, Scene? scene = null, ImageTileCache? cache = null, WindowImages? owner = null)
    {
        if (atlas is null || !s_collectors.TryGetValue(atlas, out var collector))
        {
            if (owner is not null) cache?.Detach(owner);
            return;
        }
        if (scene is not null && collector.Software is { } software) software.Present(scene, cache);
        else collector.Collect();
        if (scene is not null && owner is not null) cache?.Present(owner, scene, collector);
    }
}

internal class AtlasTileLease(AtlasTile tile)
{
    protected AtlasTile BareTile { get; } = tile;
    internal AtlasTile Tile => BareTile with { Lease = this };
    internal ulong ImageId { get; set; }
}

internal sealed class FrameAtlasImageLease(IntSize size, byte[] pixels) : AtlasTileLease(
    new(new AtlasTextureId(TextureIndex, AtlasTextureKind.Polychrome), 0, 0, new IntBounds(0, 0, size.Width, size.Height)))
{
    internal const uint TextureIndex = uint.MaxValue;
    internal IntSize Size { get; } = size;
    internal byte[] Pixels { get; } = pixels;
}

/// <summary>Scene copies keep pixel snapshots; prepared renderer frames and the image tile cache pin GPU pages.</summary>
internal sealed class FrameAtlasImages(Func<IntSize, byte[], AtlasTile> upload, Action<AtlasTile> release)
{
    readonly Dictionary<ulong, WeakReference<FrameAtlasImageLease>> _sources = new();
    readonly Dictionary<FrameAtlasImageLease, (AtlasTile Tile, int References)> _resident = new();
    const int SourceSweepInterval = 256;
    int _nextSourceSweep = SourceSweepInterval;

    internal const int MinimumPixels = 512 * 512;

    internal AtlasTile GetSource(ulong id, RgbaImage image, int maxTileSize)
    {
        lock (_sources)
        {
            if (_sources.TryGetValue(id, out var existing) && existing.TryGetTarget(out var source))
                return source.Tile;
            var (size, pixels) = Window.BuildImageTile(image, maxTileSize);
            source = new(size, pixels) { ImageId = id };
            if (existing is null)
            {
                if (_sources.Count >= _nextSourceSweep)
                {
                    foreach (var (key, weak) in _sources)
                        if (!weak.TryGetTarget(out _)) _sources.Remove(key);
                    _nextSourceSweep = _sources.Count + SourceSweepInterval;
                }
                _sources.Add(id, new(source));
            }
            else existing.SetTarget(source);
            return source.Tile;
        }
    }

    internal AtlasTile Acquire(FrameAtlasImageLease source)
    {
        lock (_resident)
        {
            if (!_resident.TryGetValue(source, out var entry)) entry.Tile = upload(source.Size, source.Pixels);
            entry.References++;
            _resident[source] = entry;
            return entry.Tile;
        }
    }

    // Pin only pages the renderer actually prepared. A skipped draw must never cause an upload.
    internal bool TryRetain(FrameAtlasImageLease source)
    {
        lock (_resident)
        {
            if (!_resident.TryGetValue(source, out var entry)) return false;
            entry.References++;
            _resident[source] = entry;
            return true;
        }
    }

    internal void Release(FrameAtlasImageLease source)
    {
        lock (_resident)
        {
            var entry = _resident[source];
            if (--entry.References > 0) _resident[source] = entry;
            else
            {
                _resident.Remove(source);
                release(entry.Tile);
            }
        }
    }
}

internal sealed class RetiringAtlasTileLease(AtlasTile tile, AtlasRetirements retired) : AtlasTileLease(tile)
{
    ~RetiringAtlasTileLease() => retired.Enqueue(BareTile);
}

internal sealed class SoftwareAtlasTileLease(AtlasTile tile, AtlasRetirements retired, byte[] pixels) : AtlasTileLease(tile)
{
    readonly RetiringAtlasTileLease _retirement = new(tile, retired);

    internal (IntSize Size, byte[] Pixels, AtlasTextureKind Kind) Pixels =>
        (new(BareTile.Bounds.Width, BareTile.Bounds.Height), pixels, BareTile.TextureId.Kind);
    internal void Detach()
    {
        ImageId = 0; // A saved scene can still draw the pixels, but the tile is no longer in the atlas lookup.
        GC.SuppressFinalize(_retirement);
    }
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
    const int ManagedHighWaterTiles = 8192, ManagedGrowthTiles = 2048;
    static readonly Lazy<AtlasCollection> s_managedCollection = new(static () => new(1, 25, 25));
    static readonly bool s_diag = Environment.GetEnvironmentVariable("GPX_DIAG") == "1";
    [ThreadStatic] static int s_buildDepth;

    internal delegate AtlasTile? CommitTile(AtlasKey key, (IntSize Size, byte[] Pixels)? built);
    internal delegate AtlasTile? CommitBuild(ulong ticket, AtlasKey key, (IntSize Size, byte[] Pixels)? built);

    readonly record struct Reservation(ulong Ticket, TaskCompletionSource<(bool Completed, AtlasTile? Tile)>? Result = null);

    sealed class Entry
    {
        internal AtlasTile? Tile;
        internal WeakReference<AtlasTileLease>? Weak;
        internal uint? TileId;
        internal LinkedListNode<AtlasKey>? Node;
        // The warm-list node of this entry, kept while cold so warming it again allocates nothing.
        internal LinkedListNode<AtlasKey>? Link;
        // _stamp when this entry last moved to the warm list's end.
        internal int Stamp;
        internal long Bytes;
    }

    readonly Action<AtlasTile>? _release;
    readonly Action? _collect;
    readonly AtlasRetirements _retired;
    readonly Dictionary<uint, (AtlasTile Tile, WeakReference<AtlasTileLease> Lease)> _live = new();
    readonly Dictionary<AtlasKey, Entry> _keys = new();
    readonly Dictionary<AtlasKey, Reservation> _builds = new();
    readonly Dictionary<uint, AtlasKey> _trackedKeys = new();
    readonly LinkedList<AtlasKey> _warm = new();
    readonly Dictionary<AtlasTextureId, int> _warmPages = new();
    ulong _nextTicket;
    // Advances on each Collect (every presented frame): a warm entry moves to the end of the warm list once per stamp, not on
    // every lookup of a glyph that a frame draws many times.
    int _stamp;
    long _warmBytes;
    int _nextManagedExtent;
    long _managedEmergencyRetry;
    int _emergencyCollections;
    internal int EntryBudget { get; set; } = 1024;
    internal long ByteBudget { get; set; } = 8 * 1024 * 1024;
    internal int PageBudget { get; set; } = 8;
    internal int LiveCount => _live.Count;
    internal int KeyCount => _keys.Count;
    internal int EmergencyCollections => Volatile.Read(ref _emergencyCollections);

    internal AtlasResidency(Action<AtlasTile>? release, Action? collect = null)
    {
        _release = release;
        _collect = collect;
        _retired = new(collect is null ? null : this);
    }

    internal void CollectFromIdle() => _collect?.Invoke();

    internal AtlasTile? GetOrBuild(object gate, AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build,
        CommitTile commit, Action? ensureAvailable = null, CommitBuild? commitOutsideGate = null)
    {
        ulong ticket;
        while (true)
        {
            bool canWait = s_buildDepth == 0 && !Monitor.IsEntered(gate);
            Task<(bool Completed, AtlasTile? Tile)> wait;
            lock (gate)
            {
                ensureAvailable?.Invoke();
                if (TryGet(key, out var cached)) return cached;
                if (!_builds.TryGetValue(key, out var pending))
                {
                    ticket = ++_nextTicket;
                    _builds.Add(key, new(ticket));
                    break;
                }
                if (!canWait) throw new InvalidOperationException("An atlas builder cannot wait for another in-flight tile.");
                if (pending.Result is null)
                {
                    pending = pending with { Result = new(TaskCreationOptions.RunContinuationsAsynchronously) };
                    _builds[key] = pending;
                }
                wait = pending.Result.Task;
            }
            var result = wait.GetAwaiter().GetResult();
            if (result.Completed) return result.Tile;
        }

        var profile = FrameProfiler.Begin();
        try
        {
            (IntSize Size, byte[] Pixels)? built;
            s_buildDepth++;
            try { built = build(); }
            finally { s_buildDepth--; }
            if (built is { } tile)
            {
                FrameProfiler.Count(FrameCounter.AtlasTiles);
                FrameProfiler.Count(FrameCounter.AtlasBytes, tile.Pixels.LongLength);
            }
            return commitOutsideGate is null
                ? CompleteBuild(gate, ticket, key, built, commit, ensureAvailable)
                : commitOutsideGate(ticket, key, built);
        }
        catch
        {
            lock (gate)
            {
                if (_builds.TryGetValue(key, out var pending) && pending.Ticket == ticket)
                {
                    _builds.Remove(key);
                    pending.Result?.TrySetResult((false, null));
                }
            }
            throw;
        }
        finally { FrameProfiler.End(FrameProfilePhase.Atlas, profile); }
    }

    internal AtlasTile? CompleteBuild(object gate, ulong ticket, AtlasKey key, (IntSize Size, byte[] Pixels)? built,
        CommitTile commit, Action? ensureAvailable)
    {
        lock (gate)
        {
            ensureAvailable?.Invoke();
            if (!_builds.TryGetValue(key, out var pending) || pending.Ticket != ticket) return null;
            var tile = commit(key, built);
            _builds.Remove(key);
            pending.Result?.TrySetResult((true, tile));
            return tile;
        }
    }

    internal AtlasTile Track(AtlasTile tile, byte[]? pixels = null)
    {
        AtlasTileLease lease = pixels is null ? new RetiringAtlasTileLease(tile, _retired) : new SoftwareAtlasTileLease(tile, _retired, pixels);
        _live.Add(tile.TileId, (tile, new(lease)));
        return lease.Tile;
    }

    internal (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(uint id) =>
        _live.TryGetValue(id, out var record) && record.Lease.TryGetTarget(out var lease) && lease is SoftwareAtlasTileLease software
            ? software.Pixels : null;

    internal bool IsTracked(in AtlasTile tile) => _live.TryGetValue(tile.TileId, out var record)
        && record.Lease.TryGetTarget(out var lease) && ReferenceEquals(tile.Lease, lease);

    internal bool TryRetireSoftwareTile(uint id)
    {
        if (!_live.TryGetValue(id, out var record)) return true;
        if (_trackedKeys.TryGetValue(id, out var key) && _keys.TryGetValue(key, out var entry)
            && entry.TileId == id && entry.Node is not null) return false;
        if (record.Lease.TryGetTarget(out var lease) && lease is SoftwareAtlasTileLease software) software.Detach();
        Retire(record.Tile);
        return true;
    }

    internal bool TryGet(in AtlasKey key, out AtlasTile? tile)
    {
        tile = null;
        if (!_keys.TryGetValue(key, out var entry)) return false;
        if (entry.Node is { } node)
        {
            if (entry.Stamp != _stamp)
            {
                entry.Stamp = _stamp;
                _warm.Remove(node);
                _warm.AddLast(node);
            }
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
            if (IsImage(key)) placed.Lease!.ImageId = key.ImageId;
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
        var node = entry.Link ??= new(key);
        _warm.AddLast(node);
        entry.Node = node;
        entry.Stamp = _stamp;
        _warmBytes += entry.Bytes;
        if (tile is { } glyph) _warmPages[glyph.TextureId] = _warmPages.GetValueOrDefault(glyph.TextureId) + 1;
        Trim();
    }

    static bool IsImage(in AtlasKey key) => key.Kind == AtlasTextureKind.Polychrome && key.ImageId != 0;

    internal void Collect()
    {
        _stamp++;
        Trim();
        int previous = LiveCount;
        while (_retired.TryDequeue(out var tile)) Retire(tile);
        if (previous != LiveCount && _nextManagedExtent != 0)
            _nextManagedExtent = Math.Min(_nextManagedExtent, NextManagedExtent(LiveCount));
    }

    internal void ShedWarm()
    {
        while (_warm.First is { } first) Cool(first.Value, _keys[first.Value]);
    }

    // Headless pixels are already GC-accounted. Sustained tile churn can still promote old frame leases;
    // use a separate high-water backstop with growth hysteresis, never the native page pressure path.
    internal void RequestManagedCollection()
    {
        int extent = LiveCount;
        if (extent < Math.Max(ManagedHighWaterTiles, 2L * EntryBudget) || extent < _nextManagedExtent) return;
        _nextManagedExtent = NextManagedExtent(extent);
        s_managedCollection.Value.Notify(overBudget: true);
    }

    static int NextManagedExtent(int extent) => (int)Math.Min(int.MaxValue, (long)extent + ManagedGrowthTiles);

    internal void EnsureManagedRoom(long ceiling)
    {
        long extent = LiveCount + 1L;
        if (extent <= ceiling)
        {
            _managedEmergencyRetry = 0;
            return;
        }
        if (extent < _managedEmergencyRetry || !EmergencyCollect()) return;
        _managedEmergencyRetry = LiveCount >= ceiling ? LiveCount + (long)ManagedHighWaterTiles : 0;
    }

    // At the emergency ceiling only, collect synchronously and reclaim cleared weak references without
    // waiting for finalizers. A lease that is still live can override the ceiling; don't collect on every such admission.
    internal bool EmergencyCollect()
    {
        if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return false;
        ShedWarm();
        int count = Interlocked.Increment(ref _emergencyCollections);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        ReclaimCollectedLeases();
        if (s_diag) Console.Error.WriteLine($"[gpx] atlas: emergency full GC #{count} ({_live.Count} live tiles remain)");
        return true;
    }

    // Collects the generations below the oldest: frees leases dropped before they were promoted, without a full GC.
    // Returns false when no such collection ran, so the caller tries again on its next admission. A non-blocking request
    // returns at once while a background GC runs. Once the oldest generation's budget is spent, the runtime turns either
    // kind of request into a background GC, which frees nothing until it finishes.
    internal bool CollectYoungLeases(bool wait)
    {
        if (_live.Count == 0) return true;
        if (GC.MaxGeneration == 0 || GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return false;
        bool swept = SweepYoung(blocking: false);
        // A blocking request first waits for the running background GC; the second waits for one the first started.
        for (int attempt = 0; wait && !swept && attempt < 2; attempt++) swept = SweepYoung(blocking: true);
        ReclaimCollectedLeases();
        return swept;
    }

    // True when a young or blocking full collection finished. Starting a background GC also counts as a collection of every
    // generation.
    static bool SweepYoung(bool blocking)
    {
        int young = GC.MaxGeneration - 1, sweeps = GC.CollectionCount(young), full = GC.CollectionCount(GC.MaxGeneration);
        long blockingFull = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
        GC.Collect(young, GCCollectionMode.Forced, blocking);
        return GC.CollectionCount(young) != sweeps
            && (GC.CollectionCount(GC.MaxGeneration) == full || GC.GetGCMemoryInfo(GCKind.FullBlocking).Index != blockingFull);
    }

    void ReclaimCollectedLeases()
    {
        Collect();
        foreach (var record in _live.Values)
            if (!record.Lease.TryGetTarget(out _)) Retire(record.Tile);
    }

    void Retire(AtlasTile tile)
    {
        if (!_live.Remove(tile.TileId)) return;
        if (_trackedKeys.Remove(tile.TileId, out var key) && _keys.TryGetValue(key, out var entry) && entry.TileId == tile.TileId)
            _keys.Remove(key);
        _release?.Invoke(tile);
    }


    internal void Clear() => Clear(cancelBuilds: true);

    void Clear(bool cancelBuilds)
    {
        foreach (var reservation in _builds.Values) reservation.Result?.TrySetResult((cancelBuilds, null));
        _builds.Clear();
        _keys.Clear();
        _trackedKeys.Clear();
        _warm.Clear();
        _warmPages.Clear();
        _warmBytes = 0;
    }

    internal void Close()
    {
        _retired.Close();
        Clear(cancelBuilds: false);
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
