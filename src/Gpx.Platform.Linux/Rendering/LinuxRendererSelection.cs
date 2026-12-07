[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gpx.Windows.Tests")]

namespace Gpx.Platform.Linux.Rendering;

internal static class LinuxRendererSelection
{
    public static IRenderer Create(string? environmentOverride, RendererPreference preference, SurfaceKind surface,
        IRendererFactory? factory, Func<IRendererFactory, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason)
    {
        var request = DesktopRendererRequest.Parse(environmentOverride, preference);
        return TryCreate(request, surface, factory, create, out reason) ?? request.CreateFallback(reason, createFallback);
    }

    static IRenderer? TryCreate(DesktopRendererRequest request, SurfaceKind surface, IRendererFactory? factory,
        Func<IRendererFactory, IRenderer> create, out string? reason)
    {
        if (request.Choice == "d3d11")
            throw new PlatformNotSupportedException("Direct3D11 is not implemented. On Linux use Auto, Wgpu or software rendering.");

        if (request.UsesCpu || request.Choice == "metal")
        {
            reason = request.UsesCpu ? "software renderer requested"
                : "renderer 'metal' is not available on Linux";
            return null;
        }

        if (!request.UsesWgpu && !string.Equals(factory?.Name, request.FactoryName, StringComparison.OrdinalIgnoreCase))
            factory = Renderers.Find(request.FactoryName);
        factory = request.ResolveFactory(factory, surface, out reason);
        return factory is null ? null : request.TryCreate(factory, create, out reason, out _);
    }
}
