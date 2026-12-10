using Gpx.Testing;
using Gpx.TestShared;
using Gpx.Platform.Windows.Rendering;

namespace Gpx.Windows.Tests;

static class WindowsRendererSelectionTests
{
    public static void Register(TestRegistry tests) => tests.Test("windows renderer: Windows honors a registered explicit renderer and rejects an unknown name", () =>
    {
        const SurfaceKind surface = SurfaceKind.Win32Hwnd;
        IRenderer Create(IRendererFactoryBackend factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
        IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
        RendererSelectionConformance.HonorsExplicit("r6", name => RendererSelection.Create(DesktopRendererRequest.Parse(name, RendererPreference.Auto), null,
            () => throw new Exception("unexpected wgpu preflight"), Create, NoFallback, out _));
    });
}
