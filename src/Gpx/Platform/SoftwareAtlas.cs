namespace Gpx.Rendering;

internal sealed class SoftwareAtlas : IPlatformAtlas
{
    const int PageSize = 1024;
    readonly object _lock;
    readonly AtlasResidency _residency;
    readonly Dictionary<uint, WeakReference<AtlasTileLease>> _pixels = new();
    readonly int[] _shelfX = new int[2], _shelfY = new int[2], _shelfH = new int[2];
    readonly uint[] _page = new uint[2];
    uint _nextTile;

    internal SoftwareAtlas() : this(new()) { }

    internal SoftwareAtlas(object gate, IPlatformAtlas? owner = null)
    {
        _lock = gate;
        _residency = new(tile => _pixels.Remove(tile.TileId), Collect);
        AtlasMaintenance.Register(owner ?? this, Collect);
    }

    internal AtlasResidency Residency => _residency;

    internal int TileCount { get { lock (_lock) return _residency.LiveCount; } }
    internal int BuildCount { get; private set; }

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

    internal (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(uint tileId)
    {
        lock (_lock) return _pixels.TryGetValue(tileId, out var weak) && weak.TryGetTarget(out var lease)
            ? ((IntSize, byte[], AtlasTextureKind))lease.Payload! : null;
    }

    internal void ClearCache() { lock (_lock) _residency.Clear(); }
    void Collect() { lock (_lock) _residency.Collect(); }
}
