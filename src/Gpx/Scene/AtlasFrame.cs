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
    int _monoCount, _polyCount, _leaseCount;

    internal Span<MonochromeSpriteData> Monos => _monos.AsSpan(0, _monoCount);
    internal Span<PolychromeSpriteData> Polys => _polys.AsSpan(0, _polyCount);

    internal void Update(Scene scene)
    {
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
        for (int index = 0; index < _polyCount; index++)
        {
            ref readonly var sprite = ref polys[index];
            _polys[index] = new(sprite.Order, sprite.Grayscale, sprite.Opacity, sprite.Padding0, sprite.Bounds,
                sprite.ContentMask, sprite.CornerRadii, new(sprite.Tile));
            _leases[_monoCount + index] = sprite.Tile.Lease;
        }
        if (_leaseCount > count) _leases.AsSpan(count, _leaseCount - count).Clear();
        _leaseCount = count;
    }

    internal void Clear()
    {
        _leases.AsSpan(0, _leaseCount).Clear();
        _monoCount = _polyCount = _leaseCount = 0;
    }

    static void Ensure<T>(ref T[] buffer, int count)
    {
        if (buffer.Length < count) Array.Resize(ref buffer, Math.Max(count, buffer.Length * 2));
    }
}
