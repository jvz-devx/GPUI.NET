using System.Runtime.InteropServices;

namespace Gpx;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct AtlasTileData(AtlasTextureId TextureId, uint TileId, int Padding, IntBounds Bounds)
{
    internal AtlasTileData(in AtlasTile tile) : this(tile.TextureId, tile.TileId, tile.Padding, tile.Bounds) { }
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MonochromeSpriteData(uint Order, uint Padding0, Bounds Bounds, Bounds ContentMask, Rgba Color, AtlasTileData Tile);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PolychromeSpriteData(uint Order, uint Grayscale, float Opacity, float Padding0,
    Bounds Bounds, Bounds ContentMask, Corners CornerRadii, AtlasTileData Tile);

internal sealed class AtlasFrame
{
    MonochromeSpriteData[] _monos = [];
    PolychromeSpriteData[] _polys = [];
    AtlasTileLease?[] _leases = [];
    FrameAtlasImageLease?[] _images = [], _nextImages = [];
    FrameAtlasImages? _imageCache;
    int _monoCount, _polyCount, _leaseCount;
    int _imageCount;

    internal Span<MonochromeSpriteData> Monos => _monos.AsSpan(0, _monoCount);
    internal Span<PolychromeSpriteData> Polys => _polys.AsSpan(0, _polyCount);

    internal void Update(Scene scene, FrameAtlasImages? imageCache = null)
    {
        scene.Finish();   // settle the draw order first: renderers that merge by Order (Mac SceneSubmit) read the lists after this
        var monos = scene.MonochromeSprites.AsSpan();
        var polys = scene.PolychromeSprites.AsSpan();
        _monoCount = monos.Length;
        _polyCount = polys.Length;
        int count = _monoCount + _polyCount;
        Ensure(ref _monos, _monoCount);
        Ensure(ref _polys, _polyCount);
        Ensure(ref _leases, count);
        for (int index = 0; index < _monoCount; index++)
        {
            ref readonly var sprite = ref monos[index];
            _monos[index] = new(sprite.Order, sprite.Padding0, sprite.Bounds, sprite.ContentMask, sprite.Color, new(sprite.Tile));
            _leases[index] = sprite.Tile.Lease;
        }
        int acquired = 0;
        try
        {
            for (int index = 0; index < _polyCount; index++)
            {
                ref readonly var sprite = ref polys[index];
                var tile = sprite.Tile;
                if (imageCache is not null && tile.Lease is FrameAtlasImageLease image)
                {
                    Ensure(ref _nextImages, acquired + 1);
                    tile = imageCache.Acquire(image);
                    _nextImages[acquired++] = image;
                }
                _polys[index] = new(sprite.Order, sprite.Grayscale, sprite.Opacity, sprite.Padding0, sprite.Bounds,
                    sprite.ContentMask, sprite.CornerRadii, new(tile));
                _leases[_monoCount + index] = tile.Lease;
            }
        }
        catch
        {
            ReleaseImages(imageCache, _nextImages.AsSpan(0, acquired));
            _leaseCount = Math.Max(_leaseCount, count);
            Clear();
            throw;
        }
        if (_leaseCount > count) _leases.AsSpan(count, _leaseCount - count).Clear();
        _leaseCount = count;
        ReleaseImages(_imageCache, _images.AsSpan(0, _imageCount));
        (_images, _nextImages) = (_nextImages, _images);
        _imageCache = imageCache;
        _imageCount = acquired;
    }

    internal void Clear()
    {
        _leases.AsSpan(0, _leaseCount).Clear();
        ReleaseImages(_imageCache, _images.AsSpan(0, _imageCount));
        _imageCache = null;
        _imageCount = 0;
        _monoCount = _polyCount = _leaseCount = 0;
    }

    /// <summary>The scene's batches (<see cref="Scene.CollectBatches"/>) with sprites read from this frame, so a frame photo batch names
    /// the page <see cref="Update"/> acquired for it, not the shared placeholder. Call after Update. The wgpu and Metal renderers
    /// draw these batches.</summary>
    internal int CollectBatches(Scene scene, ref PrimitiveBatch[] batches)
    {
        var profile = FrameProfiler.Begin();
        try { return scene.CollectBatches<MonochromeSpriteData, MonoKey, PolychromeSpriteData, PolyKey>(Monos, Polys, ref batches); }
        finally { FrameProfiler.End(FrameProfilePhase.Scene, profile); }
    }

    readonly struct MonoKey : ISpriteKey<MonochromeSpriteData>
    {
        public static uint Order(in MonochromeSpriteData p) => p.Order;
        public static AtlasTextureId Texture(in MonochromeSpriteData p) => p.Tile.TextureId;
    }

    readonly struct PolyKey : ISpriteKey<PolychromeSpriteData>
    {
        public static uint Order(in PolychromeSpriteData p) => p.Order;
        public static AtlasTextureId Texture(in PolychromeSpriteData p) => p.Tile.TextureId;
    }

    static void ReleaseImages(FrameAtlasImages? cache, Span<FrameAtlasImageLease?> images)
    {
        foreach (ref var image in images)
        {
            cache!.Release(image!);
            image = null;
        }
    }

    static void Ensure<T>(ref T[] buffer, int count)
    {
        if (buffer.Length < count) Array.Resize(ref buffer, Math.Max(count, buffer.Length * 2));
    }
}
