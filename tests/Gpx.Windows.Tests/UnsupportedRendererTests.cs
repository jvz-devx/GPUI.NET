using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

static class UnsupportedRendererTests
{
    public static void Register(TestRegistry tests) => tests.Test("portable/renderer/Direct3D11 rejects selection before GPU or GDI fallback", () =>
    {
        var choice = RendererSelection.Choice(null, RendererPreference.Direct3D11);
        var error = Assert.Throws<PlatformNotSupportedException>(() => RendererSelection.TryCreateWgpu(choice, null,
            () => throw new InvalidOperationException("unexpected GPU preflight"),
            _ => throw new InvalidOperationException("unexpected GPU surface"), out _));
        Assert.True(error.Message.Contains("Direct3D11", StringComparison.Ordinal));
    });
}
