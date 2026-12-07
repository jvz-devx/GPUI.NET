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
        if (!request.UsesWgpu)
        {
            reason = request.UsesCpu ? "software renderer requested"
                : $"renderer '{request.Choice}' is not available on Linux (wgpu or software only)";
            return null;
        }

        factory = request.ResolveFactory(factory, surface, out reason);
        return factory is null ? null : request.TryCreate(factory, create, out reason, out _);
    }
}
