using Gpx.Testing;
using Gpx.TestShared;
using Gpx.Platform.Linux.Rendering;

namespace Gpx.Linux.Tests;

static class LinuxRendererSelectionTests
{
    public static void Register(TestRegistry tests) => tests.Test("linux renderer: Linux honors a registered explicit renderer and rejects an unknown name", () =>
    {
        foreach (var surface in new[] { SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface })
        {
            IRenderer Create(IRendererFactoryBackend factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
            IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
            RendererSelectionConformance.HonorsExplicit("r6", name => LinuxRendererSelection.Create(name, RendererPreference.Auto, surface, null, Create, NoFallback, out _));
        }
    });
}
