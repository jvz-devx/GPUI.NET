using Gpx.Testing;
using Gpx.TestShared;
using Gpx.Platform.Linux.Rendering;

namespace Gpx.Linux.Tests;

static class LinuxRendererSelectionTests
{
    public static void Register(TestRegistry tests)
    {
        // bed8a8e
        tests.Test("regress/renderer: a CPU request in any spelling tries no GPU factory and reports no fallback; a GPU request reports one only when the GPU fails",
            CpuRequestsReportNoFallback);
        tests.Test("linux renderer: Linux honors a registered explicit renderer and rejects an unknown name", HonorsExplicit);
    }

    static void CpuRequestsReportNoFallback()
    {
        var previous = Console.Error;
        try
        {
            Console.SetError(TextWriter.Null);
            Prop.ForAll(g => (Choice: g.Pick<string?>(null, "", "software", "cpu", "cg", "coregraphics", "wgpu", "auto", "metal"), Upper: g.Bool(),
                Pad: g.Pick("", " ", "\t "), Preference: g.Pick(RendererPreference.Auto, RendererPreference.Wgpu, RendererPreference.Metal,
                RendererPreference.CoreGraphics, RendererPreference.Software), Surface: g.Pick(SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface),
                Factory: g.Int(0, 3)), x =>
            {
                string? env = x.Choice is null ? null : x.Pad + (x.Upper ? x.Choice.ToUpperInvariant() : x.Choice) + x.Pad;
                var other = x.Surface == SurfaceKind.XlibWindow ? SurfaceKind.WaylandSurface : SurfaceKind.XlibWindow;
                // 0: no factory, 1: one for the other surface kind, 2: one that fails to start, 3: one that works.
                var factory = x.Factory switch { 0 => null, 1 => new StubFactory(other), 2 => new StubFactory(x.Surface, "no adapter"), _ => new StubFactory(x.Surface) };
                var fallback = new StubRenderer("software", software: true);
                var renderer = LinuxRendererSelection.Create(env, x.Preference, x.Surface, factory,
                    f => f.CreateForSurface(new PlatformSurface(x.Surface, 0, 0), new IntSize(4, 4), 1), _ => fallback, out var reason);
                bool byPreference = string.IsNullOrEmpty(x.Choice);
                bool cpu = byPreference ? x.Preference is RendererPreference.Software or RendererPreference.CoreGraphics : x.Choice is "software" or "cpu" or "cg" or "coregraphics";
                bool gpu = !cpu && (byPreference ? x.Preference != RendererPreference.Metal : x.Choice != "metal");
                Assert.True(ReferenceEquals(gpu && x.Factory == 3 ? factory!.Renderer : fallback, renderer), "selected renderer");
                Assert.Equal(cpu || gpu && x.Factory == 3, reason is null, "reason: " + reason);
                Assert.Equal(gpu && x.Factory >= 2 ? 1 : 0, factory?.Created ?? 0);
            });
        }
        finally { Console.SetError(previous); }
    }

    static void HonorsExplicit()
    {
        foreach (var surface in new[] { SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface })
        {
            IRenderer Create(IRendererFactoryBackend factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
            IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
            RendererSelectionConformance.HonorsExplicit("r6", name => LinuxRendererSelection.Create(name, RendererPreference.Auto, surface, null, Create, NoFallback, out _));
        }
    }
}
