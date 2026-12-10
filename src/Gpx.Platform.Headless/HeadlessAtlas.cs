using Gpx.Rendering;

namespace Gpx.Headless;

/// <summary>In-memory sprite atlas for tests: counts builds and retains pixels for live tiles.</summary>
internal sealed class HeadlessAtlas : IPlatformAtlas
{
    readonly object _lock = new();
    /// <summary>Creates an empty atlas.</summary>
    public HeadlessAtlas() => Software = new(_lock, this);

    internal SoftwareAtlas Software { get; }
    internal AtlasResidency Residency => Software.Residency;
    int IPlatformAtlas.MaxTileSize => Software.MaxTileSize;
    bool IPlatformAtlas.UsesSoftwareImageBudget => Software.MaxTileSize == int.MaxValue;

    /// <summary>Number of tiles stored.</summary>
    public int TileCount => Software.TileCount;
    /// <summary>Number of times a tile had to be built (cache misses).</summary>
    public int BuildCount => Software.BuildCount;

    /// <inheritdoc/>
    public AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build)
        => Software.GetOrInsertWith(in key, build);

    /// <summary>Pixels uploaded for a tile (A8 or BGRA8).</summary>
    public (IntSize Size, byte[] Pixels, AtlasTextureKind Kind)? TilePixels(uint tileId) => Software.TilePixels(tileId);

    internal void ClearCache() => Software.ClearCache();
}
