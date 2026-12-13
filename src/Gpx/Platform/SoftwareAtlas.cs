namespace Gpx.Rendering;

internal sealed class SoftwareAtlas : IPlatformAtlas
{
    internal const int PageSize = 1024;
    internal const int ImageByteBudget = 8 * 1024 * 1024;
    readonly object _lock;
    readonly AtlasResidency _residency;
    readonly AtlasResidency.CommitTile _commit;
    readonly long _emergencyTileLimit = AtlasPageBudget.EmergencyLimit("Gpx.Atlas.ManagedEmergencyTileLimit", 65_536, 8192);
    readonly int[] _shelfX = new int[2], _shelfY = new int[2], _shelfH = new int[2];
    readonly uint[] _page = new uint[2];
    // Leases of the tiles of the last presented scene, and of earlier ones still warm, by tile id. The window clears its scene
    // before it paints the next one, and the residency holds tiles past its warm budget only weakly: without these leases a GC
    // between two frames, or during paint, dropped tiles the next frame draws again, which then rasterized them anew.
    Dictionary<uint, AtlasTileLease> _presented = new(), _nextPresented = new();
    uint _nextTile;

    internal SoftwareAtlas() : this(new()) { }

    internal SoftwareAtlas(object gate, IPlatformAtlas? owner = null)
    {
        _lock = gate;
        _residency = new(null, Collect);
        _commit = CommitBuilt;
        AtlasMaintenance.Register(owner ?? this, Collect, this);
    }

    internal AtlasResidency Residency => _residency;
    public int MaxTileSize { get; internal set; } = int.MaxValue;
    bool IPlatformAtlas.UsesSoftwareImageBudget => MaxTileSize == int.MaxValue;

    internal int TileCount { get { lock (_lock) return _residency.LiveCount; } }
    internal int BuildCount { get; private set; }

    /// <inheritdoc/>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build) =>
        _residency.GetOrBuild(_lock, key, build, _commit);

    AtlasTile? CommitBuilt(AtlasKey key, (IntSize Size, byte[] Pixels)? built)
    {
        _residency.Collect();
        BuildCount++;
        if (built is not { } bitmap) return null;
        _residency.EnsureManagedRoom(_emergencyTileLimit);
        int kind = (int)key.Kind;
        if (_shelfX[kind] + bitmap.Size.Width > PageSize) { _shelfX[kind] = 0; _shelfY[kind] += _shelfH[kind]; _shelfH[kind] = 0; }
        if (_shelfY[kind] + bitmap.Size.Height > PageSize) { _page[kind]++; FrameProfiler.Count(FrameCounter.AtlasTextures); _shelfX[kind] = 0; _shelfY[kind] = 0; _shelfH[kind] = 0; }
        var tile = new AtlasTile(new AtlasTextureId(_page[kind], key.Kind), _nextTile++, 0, new IntBounds(_shelfX[kind], _shelfY[kind], bitmap.Size.Width, bitmap.Size.Height));
        _shelfX[kind] += bitmap.Size.Width; _shelfH[kind] = Math.Max(_shelfH[kind], bitmap.Size.Height);
        tile = _residency.Track(tile, bitmap.Pixels);
        _residency.Remember(key, tile, bitmap.Pixels.LongLength);
        _residency.RequestManagedCollection();
        return tile;
    }

    internal (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(uint tileId)
    {
        lock (_lock) return _residency.TilePixels(tileId);
    }

    internal (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(in AtlasTile tile) => tile.Lease switch
    {
        SoftwareAtlasTileLease software => software.Pixels,
        FrameAtlasImageLease image => (image.Size, image.Pixels, AtlasTextureKind.Polychrome),
        _ => TilePixels(tile.TileId),
    };

    internal void ForgetImage(uint id)
    {
        lock (_lock)
            if (!_presented.ContainsKey(id)) _residency.TryRetireSoftwareTile(id);
    }

    internal void Present(Scene scene, ImageTileCache? cache)
    {
        lock (_lock)
        {
            _residency.Collect();
            foreach (ref readonly var sprite in scene.MonochromeSprites.AsSpan())
                if (_residency.IsTracked(sprite.Tile)) _nextPresented.TryAdd(sprite.Tile.TileId, sprite.Tile.Lease!);
            foreach (ref readonly var sprite in scene.PolychromeSprites.AsSpan())
                if (_residency.IsTracked(sprite.Tile)) _nextPresented.TryAdd(sprite.Tile.TileId, sprite.Tile.Lease!);
            foreach (var (id, lease) in _presented)
            {
                if (_nextPresented.ContainsKey(id)) continue;
                if (lease.ImageId != 0 && cache?.Contains(lease) == true) continue; // The cache now owns the lease.
                if (!_residency.TryRetireSoftwareTile(id)) _nextPresented.Add(id, lease);
            }
            (_presented, _nextPresented) = (_nextPresented, _presented);
            _nextPresented.Clear();
        }
    }

    internal void ClearCache()
    {
        lock (_lock)
        {
            _presented.Clear();
            _nextPresented.Clear();
            _residency.Clear();
        }
    }
    void Collect() { lock (_lock) _residency.Collect(); }
}
