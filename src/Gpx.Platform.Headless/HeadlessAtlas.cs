// In-memory sprite atlas (GPUI: TestAtlas): shelf packing into 1024×1024 pages per texture kind; pixels kept for readback.
namespace Gpx.Headless;

/// <summary>In-memory sprite atlas for tests: counts builds and retains pixels for live tiles.</summary>
public sealed class HeadlessAtlas : IPlatformAtlas
{
    const int PageSize = 1024;
    readonly object _lock = new();
    readonly AtlasResidency _residency;
    readonly Dictionary<uint, WeakReference<AtlasTileLease>> _pixels = new();
    readonly int[] _shelfX = new int[2], _shelfY = new int[2], _shelfH = new int[2];
    readonly uint[] _page = new uint[2];
    uint _nextTile;

    /// <summary>Creates an empty atlas.</summary>
    public HeadlessAtlas()
    {
        _residency = new(tile => _pixels.Remove(tile.TileId), Collect);
        AtlasMaintenance.Register(this, Collect);
    }

    internal AtlasResidency Residency => _residency;

    /// <summary>Number of tiles stored.</summary>
    public int TileCount { get { lock (_lock) return _residency.LiveCount; } }
    /// <summary>Number of times a tile had to be built (cache misses).</summary>
    public int BuildCount { get; private set; }

    /// <inheritdoc/>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build)
    {
        bool allowPressure = !Monitor.IsEntered(_lock);
        lock (_lock)
        {
            _residency.Collect();
            if (_residency.TryGet(key, out var cached)) return cached;
            if (_residency.TrySweepTiles(_lock, allowPressure) && _residency.TryGet(key, out cached)) return cached;
            var built = AtlasResidency.Build(build);
            BuildCount++;
            if (built is not { } b) return null;
            int kind = (int)key.Kind;
            if (_shelfX[kind] + b.Size.Width > PageSize) { _shelfX[kind] = 0; _shelfY[kind] += _shelfH[kind]; _shelfH[kind] = 0; }
            if (_shelfY[kind] + b.Size.Height > PageSize) { _page[kind]++; _shelfX[kind] = 0; _shelfY[kind] = 0; _shelfH[kind] = 0; }
            var tile = new AtlasTile(new AtlasTextureId(_page[kind], key.Kind), _nextTile++, 0, new IntBounds(_shelfX[kind], _shelfY[kind], b.Size.Width, b.Size.Height));
            _shelfX[kind] += b.Size.Width; _shelfH[kind] = Math.Max(_shelfH[kind], b.Size.Height);
            tile = _residency.Track(tile, (b.Size, b.Pixels, key.Kind));
            _pixels[tile.TileId] = new(tile.Lease!);
            _residency.Remember(key, tile, b.Pixels.LongLength);
            return tile;
        }
    }

    /// <summary>Pixels uploaded for a tile (A8 or BGRA8).</summary>
    public (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(uint tileId)
    {
        lock (_lock) return _pixels.TryGetValue(tileId, out var weak) && weak.TryGetTarget(out var lease)
            ? ((IntSize, byte[], AtlasTextureKind))lease.Payload! : null;
    }

    internal void ClearCache() { lock (_lock) _residency.Clear(); }
    void Collect() { lock (_lock) _residency.Collect(); }
}
