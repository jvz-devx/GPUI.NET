namespace Gpx;

/// <summary>Admission and residency for GPU-backed atlases. Backends own their operation
/// leases, page placement and uploads. The caller holds Gate while committing a built tile.</summary>
internal abstract class NativeAtlas : IPlatformAtlas
{
    protected const int Gap = 1; // Transparent texel between tiles for linear sampling.
    protected readonly object Gate = new();
    protected readonly AtlasPageBudget PageBudget = new();
    protected readonly AtlasResidency.CommitTile Commit;
    protected uint NextTileId;

    internal AtlasResidency Residency { get; }
    internal FrameAtlasImages FrameImages { get; }
    public int MaxTileSize { get; }
    public int Count { get { lock (Gate) return Residency.KeyCount; } }

    protected NativeAtlas(int maxTextureSize)
    {
        MaxTileSize = maxTextureSize - Gap;
        Residency = new(ReleaseTile, Collect);
        Commit = CommitBuilt;
        FrameImages = new(AcquireFrameImage, ReleaseFrameImage);
        AtlasMaintenance.Register(this, Collect, images: FrameImages);
    }

    public abstract AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build);
    internal abstract void Collect();
    protected abstract AtlasTile Place(AtlasTextureKind kind, IntSize size, byte[] pixels, int bpp);
    protected abstract void ReleaseTile(AtlasTile tile);
    protected abstract AtlasTile UploadFrameImage(IntSize size, byte[] pixels);
    protected abstract void ReleaseFrameImage(AtlasTile tile);

    AtlasTile? CommitBuilt(AtlasKey key, (IntSize Size, byte[] Pixels)? built)
    {
        Residency.Collect();
        if (built is { } bitmap && bitmap.Size.Width > 0 && bitmap.Size.Height > 0)
            return InsertLocked(key.Kind, bitmap.Size, bitmap.Pixels, key);
        Residency.Remember(key, null, 0);
        return null;
    }

    AtlasTile AcquireFrameImage(IntSize size, byte[] pixels)
    {
        Validate(size, pixels, 4);
        var profile = FrameProfiler.Begin();
        try { return UploadFrameImage(size, pixels); }
        finally
        {
            FrameProfiler.End(FrameProfilePhase.Atlas, profile);
            FrameProfiler.Count(FrameCounter.AtlasTiles);
            FrameProfiler.Count(FrameCounter.AtlasBytes, (long)size.Width * size.Height * 4);
        }
    }

    long Validate(IntSize size, byte[] pixels, int bpp)
    {
        // Check the edges before adding Gap or multiplying. Either can overflow for rejected input.
        if (size.Width <= 0 || size.Height <= 0 || size.Width > MaxTileSize || size.Height > MaxTileSize)
            throw new ArgumentException($"invalid atlas tile size: {size.Width}x{size.Height} (max {MaxTileSize})");
        long bytes = (long)size.Width * size.Height * bpp;
        if (pixels.LongLength < bytes)
            throw new ArgumentException($"atlas tile {size.Width}x{size.Height} needs {bytes} bytes, got {pixels.Length}");
        return bytes;
    }

    protected AtlasTile InsertLocked(AtlasTextureKind kind, IntSize size, byte[] pixels, AtlasKey? key = null)
    {
        int bpp = kind == AtlasTextureKind.Monochrome ? 1 : 4;
        long bytes = Validate(size, pixels, bpp);
        var tile = Residency.Track(Place(kind, size, pixels, bpp));
        if (key is { } cacheKey) Residency.Remember(cacheKey, tile, bytes);
        return tile;
    }
}
