using Gpx.Testing;
using Gpx.TestShared;
using Gpx.Platform.Windows.Rendering;

namespace Gpx.Windows.Tests;

static class WindowsRendererSelectionTests
{
    public static void Register(TestRegistry tests)
    {
        const SurfaceKind surface = SurfaceKind.Win32Hwnd;
        IRenderer Create(IRendererFactoryBackend factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
        IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
        IRenderer NoDirect3D11() => throw new Exception("unexpected D3D11 startup");

        tests.Test("windows renderer: Windows honors a registered explicit renderer and rejects an unknown name", () =>
            RendererSelectionConformance.HonorsExplicit("r6", name => new RendererSelection.Startup(
                RendererSelection.Choice(name, RendererPreference.Direct3D11),
                () => throw new Exception("unexpected preflight"), Create, NoDirect3D11).Create(NoFallback, out _)));

        tests.Test("windows renderer: Auto, wgpu and CPU overrides win over Direct3D11", () =>
        {
            foreach (string name in new[] { "auto", "wgpu", "cpu" })
            {
                var factory = new StubFactory(surface);
                var startup = new RendererSelection.Startup(RendererSelection.Choice(name, RendererPreference.Direct3D11),
                    () => SurfacePreflight.Passed(), Create, NoDirect3D11, key => key == "wgpu" ? factory : null);
                using var renderer = startup.Create(_ => new StubRenderer("software-gdi", true), out var reason);
                Assert.Null(reason);
                Assert.Equal(name == "cpu" ? "software-gdi" : "wgpu", renderer.Info.Renderer);
                Assert.Equal(name == "cpu" ? 0 : 1, factory.Created);
            }
        });

        tests.Test("windows renderer: Direct3D11 reports session 0 and startup failures on software-gdi", () =>
        {
            foreach (bool session0 in new[] { true, false })
            {
                int creates = 0;
                var startup = new RendererSelection.Startup(RendererSelection.Choice(" D3D11 ", RendererPreference.Wgpu),
                    () => RendererSelection.Decide(null, !session0, session0 ? 0u : 1u, null),
                    Create, () => { creates++; throw new InvalidOperationException("CreateDevice HRESULT 0x887A0004"); },
                    _ => throw new Exception("unexpected factory lookup"));
                var previous = Console.Error;
                using var output = new StringWriter();
                try
                {
                    Console.SetError(output);
                    using var renderer = startup.Create(_ => new StubRenderer("software-gdi", true), out var reason);
                    Assert.Equal("software-gdi", renderer.Info.Renderer);
                    Assert.Equal(session0 ? 0 : 1, creates);
                    if (session0)
                    {
                        Assert.True(reason?.Contains("session 0") == true, reason);
                        Assert.True(reason?.Contains("HRESULT 0x887A0022") == true, reason);
                        Assert.False(reason!.Contains("wgpu"), reason);
                    }
                    else Assert.Equal("d3d11 startup failed: CreateDevice HRESULT 0x887A0004", reason);
                    Assert.Equal($"[gpx] renderer 'd3d11' requested; {reason}; falling back to 'software-gdi'.", output.ToString().Trim());
                }
                finally { Console.SetError(previous); }
            }
        });
    }
}
