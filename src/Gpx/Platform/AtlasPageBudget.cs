namespace Gpx;

/// <summary>Accounts for every atlas-owned backing texture, including unused texels. Submitted commands can retain textures
/// after the atlas releases them. A page needed by a live tile may exceed the budget.</summary>
internal sealed class AtlasPageBudget(long limit = 16 * 1024 * 1024)
{
    readonly AtlasPressure _pressure = new(2 * limit);

    internal long Bytes { get; private set; }
    internal int Count { get; private set; }

    internal bool Fits(AtlasTextureKind kind, int side) => Bytes + Size(kind, side) <= limit;

    internal bool TryMakeRoom(AtlasTextureKind kind, int side, AtlasResidency residency, object gate, bool allowPressure)
    {
        if (Fits(kind, side)) return false;
        residency.ShedWarm();
        residency.Collect();
        return !Fits(kind, side) && residency.TryReclaim(gate, _pressure, Bytes, allowPressure);
    }

    internal void Add(AtlasTextureKind kind, int side)
    {
        Bytes += Size(kind, side);
        Count++;
    }

    internal void Remove(AtlasTextureKind kind, int side)
    {
        Bytes -= Size(kind, side);
        Count--;
        _pressure.Retired++;
    }

    static long Size(AtlasTextureKind kind, int side) => (long)side * side * (kind == AtlasTextureKind.Monochrome ? 1 : 4);
}
