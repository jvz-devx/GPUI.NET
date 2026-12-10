namespace Gpx.Platform.Linux.Rendering;

internal static class LinuxRendererSelection
{
    public static IRenderer Create(string? environmentOverride, RendererPreference preference, SurfaceKind surface,
        IRendererFactoryBackend? factory, Func<IRendererFactoryBackend, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason) =>
        Resolve(environmentOverride, preference, surface, factory).Create(create, createFallback, out reason);

    internal static DesktopRendererRequest.Selection Resolve(string? environmentOverride, RendererPreference preference,
        SurfaceKind surface, IRendererFactoryBackend? factory) => DesktopRendererRequest.Parse(environmentOverride, preference)
        .Select(surface, "renderer 'metal' is not available on Linux", factory);
}
