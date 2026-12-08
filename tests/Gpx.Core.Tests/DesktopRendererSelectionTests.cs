using Gpx.Testing;

namespace Gpx.Core.Tests;

static class DesktopRendererSelectionTests
{
    static readonly SurfaceKind[] Surfaces = [SurfaceKind.MetalLayer, SurfaceKind.Win32Hwnd, SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface];

    public static void Register(TestRegistry tests)
    {
        foreach (var surface in Surfaces)
            tests.Test($"desktop renderer matrix: explicit failures report the actual fallback on {surface}", () =>
            {
                foreach (var (factory, cause) in new (FakeFactory?, string)[]
                {
                    (null, "IRendererFactory registered"),
                    (new FakeFactory(SurfaceKind.None), $"does not support {surface}"),
                    (new FakeFactory(surface, "startup error"), "startup error"),
                })
                {
                    var output = CaptureError(() => Assert.Null(Select(surface, "wgpu", RendererPreference.Auto,
                        factory, out _)));
                    AssertWarning(output, cause, FallbackName(surface));
                }

            });

        foreach (var surface in Surfaces)
            tests.Test($"desktop renderer matrix: explicit Metal fallback reports the renderer on {surface}", () =>
            {
                var factory = new FakeFactory(surface);
                var output = CaptureError(() => Assert.Null(Select(surface, null, RendererPreference.Metal,
                    factory, out _)));
                AssertWarning(output, "not available", FallbackName(surface), "metal");
                Assert.Equal(0, factory.SupportChecks);
            });

        tests.Test("desktop renderer matrix: auto overrides explicit wgpu", () =>
        {
            foreach (var surface in Surfaces)
            {
                var factory = new FakeFactory(surface, "startup error");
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
                var supported = new FakeFactory(surface);
                using var renderer = Select(surface, null, preference, supported, out var success);
                Assert.Equal(supported.Renderer, renderer);
                Assert.Null(success);
                Assert.Equal(1, supported.Created);

                var unsupported = new FakeFactory(SurfaceKind.None);
                Assert.Null(Select(surface, null, preference, unsupported, out var unsupportedReason));
                Assert.True(unsupportedReason?.Contains($"does not support {surface}") == true, surface.ToString());
                Assert.Equal(0, unsupported.Created);

                var broken = new FakeFactory(surface, "startup error");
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
                var factory = new FakeFactory(surface);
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

        tests.Test("desktop renderer: Software preference bypasses wgpu lookup and preflight", () =>
        {
            var request = DesktopRendererRequest.Parse(null, RendererPreference.Software);
            Assert.True(request.UsesCpu);
            foreach (var surface in Surfaces)
            {
                var selection = request.Select(surface, null,
                    find: _ => throw new Exception("queried factory"), preflight: () => throw new Exception("probed surface"));
                Assert.Null(selection.Factory);
                Assert.Null(selection.Reason);
            }
        });

        tests.Test("desktop renderer: typed Direct3D11 rejects every desktop before factory lookup", () =>
        {
            var request = DesktopRendererRequest.Parse(null, RendererPreference.Direct3D11);
            foreach (var surface in Surfaces)
                Assert.Throws<PlatformNotSupportedException>(() => request.Select(surface, null,
                    find: _ => throw new Exception("queried factory"), preflight: () => throw new Exception("probed surface")));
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

    static Func<IRendererFactory, IRenderer> CreateFor(SurfaceKind surface) =>
        selected => selected.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(8, 8), 1);

    static IRenderer? Select(SurfaceKind surface, string? environmentOverride, RendererPreference preference, FakeFactory? factory,
        out string? reason)
    {
        var request = DesktopRendererRequest.Parse(environmentOverride, preference);
        var selection = request.Select(surface, "Metal not available", factory);
        var renderer = selection.Create(CreateFor(surface), _ => new FakeRenderer(FallbackName(surface), true), out reason);
        if (!renderer.Info.IsSoftware) return renderer;
        renderer.Dispose();
        return null;
    }

    sealed class FakeFactory(SurfaceKind supportedSurface, string? failure = null) : IRendererFactory
    {
        public string Name => "wgpu";
        public readonly IRenderer Renderer = new FakeRenderer();
        public int SupportChecks, Created;
        public bool Supports(SurfaceKind kind) { SupportChecks++; return kind == supportedSurface; }
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        {
            Assert.Equal(supportedSurface, surface.Kind);
            Created++;
            return failure is null ? Renderer : throw new InvalidOperationException(failure);
        }
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    sealed class FakeRenderer(string name = "wgpu", bool software = false) : IRenderer
    {
        public RendererInfo Info { get; } = new(name, "Fake", "Fake", "Unknown", software, "");
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) { }
        public RgbaImage? Capture() => null;
        public void Dispose() { }
    }
}
