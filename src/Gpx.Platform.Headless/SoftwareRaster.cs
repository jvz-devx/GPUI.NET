namespace Gpx.Headless;

/// <summary>Rasterizes a scene on the CPU for screenshot tests (quads, borders, shadows, sprites, surfaces).</summary>
internal static class SoftwareRaster
{
    /// <summary>A surface image uploaded through ISurfaceHost (straight RGBA8).</summary>
    public readonly record struct SurfaceImage(ulong Generation, IntSize Size, byte[] Pixels);

    /// <summary>Rasterizes the scene to an RGBA image.</summary>
    public static RgbaImage Render(Scene scene, HeadlessAtlas atlas) => Rendering.SoftwareRaster.Render(scene, atlas.Software);

    /// <summary>Rasterizes the scene to an RGBA image, drawing surface sprites from the given images.</summary>
    public static RgbaImage Render(Scene scene, HeadlessAtlas atlas, IReadOnlyDictionary<SurfaceId, SurfaceImage>? surfaces)
    {
        if (surfaces is null) return Render(scene, atlas);
        return Rendering.SoftwareRaster.Render(scene, atlas.Software, surfaces,
            static (images, id) => images.TryGetValue(id, out var image) ? (image.Size, image.Pixels) : null);
    }
}
