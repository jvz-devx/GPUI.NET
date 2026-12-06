// In-memory sprite atlas (GPUI: TestAtlas): shelf packing into 1024×1024 pages per texture kind; pixels kept for readback.
namespace Gpx.Headless;

/// <summary>In-memory sprite atlas for tests: keeps every tile and counts builds.</summary>
public sealed class HeadlessAtlas : IPlatformAtlas
{
    const int PageSize = 1024;
    readonly Dictionary<AtlasKey, AtlasTile> _tiles = new();
    readonly Dictionary<uint, (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)> _pixels = new();
    readonly int[] _shelfX = new int[2], _shelfY = new int[2], _shelfH = new int[2];
    readonly uint[] _page = new uint[2];
    uint _nextTile;

    /// <summary>Number of tiles stored.</summary>
    public int TileCount => _tiles.Count;
    /// <summary>Number of times a tile had to be built (cache misses).</summary>
    public int BuildCount { get; private set; }

    /// <inheritdoc/>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build)
    {
        if (_tiles.TryGetValue(key, out var t)) return t;
        var built = build();
        BuildCount++;
        if (built is not { } b) return null;
        int k = (int)key.Kind;
        if (_shelfX[k] + b.Size.Width > PageSize) { _shelfX[k] = 0; _shelfY[k] += _shelfH[k]; _shelfH[k] = 0; }
        if (_shelfY[k] + b.Size.Height > PageSize) { _page[k]++; _shelfX[k] = 0; _shelfY[k] = 0; _shelfH[k] = 0; }
        var tile = new AtlasTile(new AtlasTextureId(_page[k], key.Kind), _nextTile++, 0, new IntBounds(_shelfX[k], _shelfY[k], b.Size.Width, b.Size.Height));
        _shelfX[k] += b.Size.Width; _shelfH[k] = Math.Max(_shelfH[k], b.Size.Height);
        _tiles[key] = tile;
        _pixels[tile.TileId] = (b.Size, b.Pixels, key.Kind);
        return tile;
    }

    /// <summary>Pixels uploaded for a tile (A8 or BGRA8).</summary>
    public (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(uint tileId) => _pixels.TryGetValue(tileId, out var p) ? p : null;
}
