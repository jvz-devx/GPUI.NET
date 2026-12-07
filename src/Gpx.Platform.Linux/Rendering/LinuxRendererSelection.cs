[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Gpx.Windows.Tests")]

namespace Gpx.Platform.Linux.Rendering;

internal static class LinuxRendererSelection
{
    public static IRenderer Create(string? environmentOverride, RendererPreference preference, SurfaceKind surface,
        IRendererFactory? factory, Func<IRendererFactory, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason) =>
        Resolve(environmentOverride, preference, surface, factory).Create(create, createFallback, out reason);

    internal static Selection Resolve(string? environmentOverride, RendererPreference preference, SurfaceKind surface, IRendererFactory? factory)
    {
        var request = DesktopRendererRequest.Parse(environmentOverride, preference);
        if (request.Choice == "d3d11")
            throw new PlatformNotSupportedException("Direct3D11 is not implemented. On Linux use Auto, Wgpu or software rendering.");

        if (request.UsesCpu || request.Choice == "metal")
            return new(request, null, request.UsesCpu ? "software renderer requested" : "renderer 'metal' is not available on Linux");

        if (!request.UsesWgpu && !string.Equals(factory?.Name, request.FactoryName, StringComparison.OrdinalIgnoreCase))
            factory = Renderers.Find(request.FactoryName);
        factory = request.ResolveFactory(factory, surface, out var reason);
        return new(request, factory, reason);
    }

    internal readonly record struct Selection(DesktopRendererRequest Request, IRendererFactory? Factory, string? Reason)
    {
        internal IRenderer Create(Func<IRendererFactory, IRenderer> create, Func<string?, IRenderer> createFallback, out string? reason)
        {
            reason = Reason;
            var renderer = Factory is {} factory ? Request.TryCreate(factory, create, out reason, out _) : null;
            return renderer ?? Request.CreateFallback(reason, createFallback);
        }
    }
}
