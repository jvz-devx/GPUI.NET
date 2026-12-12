using Gpx.Testing;
using Gpx.TestShared;

namespace Gpx.Core.Tests;

static class DesktopRendererSelectionTests
{
    static readonly SurfaceKind[] Surfaces = [SurfaceKind.MetalLayer, SurfaceKind.Win32Hwnd, SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface];

    public static void Register(TestRegistry tests)
    {
        tests.Test("desktop renderer matrix: explicit failures report the actual fallback", () =>
        {
            foreach (var surface in Surfaces)
            foreach (var (factory, cause) in new (StubFactory?, string)[]
            {
                (null, "IRendererFactory registered"),
                (new StubFactory(SurfaceKind.None), $"does not support {surface}"),
                (new StubFactory(surface, "startup error"), "startup error"),
            })
            {
                var output = CaptureError(() => Assert.Null(Select(surface, "wgpu", RendererPreference.Auto,
                    factory, out _)));
                AssertWarning(output, cause, FallbackName(surface));
            }
        });

        tests.Test("desktop renderer matrix: explicit Metal fallback reports the renderer", () =>
        {
            foreach (var surface in Surfaces)
            {
                var factory = new StubFactory(surface);
                var output = CaptureError(() => Assert.Null(Select(surface, null, RendererPreference.Metal,
                    factory, out _)));
                AssertWarning(output, "not available", FallbackName(surface), "metal");
                Assert.Equal(0, factory.SupportChecks, surface.ToString());
            }
        });

        tests.Test("desktop renderer matrix: auto overrides explicit wgpu", () =>
        {
            foreach (var surface in Surfaces)
            {
                var factory = new StubFactory(surface, "startup error");
                string? reason = null;
                var output = CaptureError(() => Assert.Null(Select(surface, " AuTo ", RendererPreference.Wgpu, factory, out reason)));
                Assert.True(reason?.Contains("startup error") == true, surface.ToString());
                Assert.Equal(1, factory.Created);
                Assert.Equal("", output);
            }
        });

        tests.Test("desktop renderer matrix: missing explicit wgpu falls back", () =>
        {
            foreach (var surface in Surfaces)
            {
                Assert.Null(Select(surface, "wgpu", RendererPreference.Auto, null, out var envReason));
                Assert.Null(Select(surface, null, RendererPreference.Wgpu, null, out var optionReason));
                Assert.True(envReason?.Contains("IRendererFactory registered") == true, surface.ToString());
                Assert.Equal(envReason, optionReason);
            }
        });

        tests.Test("desktop renderer matrix: supported factory starts; unsupported and broken factories fall back", () =>
        {
            foreach (var surface in Surfaces)
            foreach (var preference in new[] { RendererPreference.Auto, RendererPreference.Wgpu })
            {
                var supported = new StubFactory(surface);
                using var renderer = Select(surface, null, preference, supported, out var success);
                Assert.Equal(supported.Renderer, renderer);
                Assert.Null(success);
                Assert.Equal(1, supported.Created);

                var unsupported = new StubFactory(SurfaceKind.None);
                Assert.Null(Select(surface, null, preference, unsupported, out var unsupportedReason));
                Assert.True(unsupportedReason?.Contains($"does not support {surface}") == true, surface.ToString());
                Assert.Equal(0, unsupported.Created);

                var broken = new StubFactory(surface, "startup error");
                Assert.Null(Select(surface, null, preference, broken, out var failure));
                Assert.True(failure?.Contains("startup error") == true, surface.ToString());
                Assert.Equal(1, broken.Created);
            }
        });

        tests.Test("desktop renderer matrix: CPU aliases bypass the factory", () =>
        {
            foreach (var surface in Surfaces)
            foreach (var choice in new[] { " cg ", "COREGRAPHICS", "software", "CPU" })
            {
                var factory = new StubFactory(surface);
                Assert.Equal("", CaptureError(() =>
                {
                    Assert.Null(Select(surface, choice, RendererPreference.Wgpu, factory, out var reason));
                    Assert.Null(reason);
                }));
                Assert.Equal(0, factory.SupportChecks);
            }

            var named = DesktopRendererRequest.Parse("unregistered-custom", RendererPreference.Auto);
            Assert.Throws<InvalidOperationException>(() => named.Select(SurfaceKind.MetalLayer, null, find: _ => null));
        });

        // 7440895 (Software mapped to auto) and bed8a8e (an explicit CPU choice reported as a fallback)
        tests.Test("regress/renderer: a CPU choice never looks up a factory or probes wgpu and reports no fallback", () =>
        {
            // The example this property replaced runs first: Software with no environment value, on every surface.
            foreach (var surface in Surfaces) CpuChoice((RendererPreference.Software, null, surface));
            Prop.ForAll(g => (Preference: g.Pick(Enum.GetValues<RendererPreference>()), Env: g.Pick<string?>(null, "", "  ", "software", " Software ",
                "CPU", "cg", "CoreGraphics", "wgpu", "AUTO", "metal"), Surface: g.Pick(Surfaces)), CpuChoice);

            static void CpuChoice((RendererPreference Preference, string? Env, SurfaceKind Surface) c)
            {
                string? env = c.Env?.Trim().ToLowerInvariant();
                bool cpu = string.IsNullOrEmpty(env)
                    ? c.Preference is RendererPreference.Software or RendererPreference.CoreGraphics
                    : env is "software" or "cpu" or "cg" or "coregraphics";
                var request = DesktopRendererRequest.Parse(c.Env, c.Preference);
                Assert.Equal(cpu, request.UsesCpu, $"choice {request.Choice}");
                if (!cpu) return;
                var selection = request.Select(c.Surface, null,
                    find: _ => throw new Exception("queried factory"), preflight: () => throw new Exception("probed surface"));
                Assert.Null(selection.Factory);
                Assert.Null(selection.Reason, "an explicit CPU choice is not a fallback");
            }
        });

        tests.Test("desktop renderer: Direct3D11 is built into Windows and rejected on other surfaces before factory lookup", () =>
        {
            foreach (var request in new[] { DesktopRendererRequest.Parse(null, RendererPreference.Direct3D11),
                DesktopRendererRequest.Parse(" D3D11 ", RendererPreference.Wgpu) })
            {
                Assert.True(request.UsesDirect3D11);
                foreach (var surface in Enum.GetValues<SurfaceKind>())
                {
                    if (surface == SurfaceKind.Win32Hwnd) continue;
                    Assert.Throws<PlatformNotSupportedException>(() => request.Select(surface, null,
                        find: _ => throw new Exception("queried factory"), preflight: () => throw new Exception("probed surface")));
                }
                var selection = request.Select(SurfaceKind.Win32Hwnd, null, find: _ => throw new Exception("queried factory"),
                    preflight: () => "blocked");
                Assert.Null(selection.Factory);
                Assert.Equal("blocked", selection.Reason);
            }
        });
    }

    static string CaptureError(Action action)
    {
        var previous = Console.Error;
        using var output = new StringWriter();
        try { Console.SetError(output); action(); }
        finally { Console.SetError(previous); }
        return output.ToString();
    }

    static void AssertWarning(string output, string cause, string actual, string request = "wgpu")
    {
        Assert.True(output.Contains($"renderer '{request}' requested"), output);
        Assert.True(output.Contains(cause), output);
        Assert.True(output.Contains($"falling back to '{actual}'"), output);
        Assert.Equal(1, output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    static string FallbackName(SurfaceKind surface) => surface switch
    {
        SurfaceKind.MetalLayer => "metal",
        SurfaceKind.Win32Hwnd => "software-gdi",
        SurfaceKind.XlibWindow => "software-x11",
        SurfaceKind.WaylandSurface => "software-wayland",
        _ => throw new ArgumentOutOfRangeException(nameof(surface)),
    };

    static Func<IRendererFactoryBackend, IRenderer> CreateFor(SurfaceKind surface) =>
        selected => selected.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(8, 8), 1);

    static IRenderer? Select(SurfaceKind surface, string? environmentOverride, RendererPreference preference, StubFactory? factory,
        out string? reason)
    {
        var request = DesktopRendererRequest.Parse(environmentOverride, preference);
        var selection = request.Select(surface, "Metal not available", factory);
        var renderer = selection.Create(CreateFor(surface), _ => new StubRenderer(FallbackName(surface), true), out reason);
        if (!renderer.Info.IsSoftware) return renderer;
        renderer.Dispose();
        return null;
    }
}
