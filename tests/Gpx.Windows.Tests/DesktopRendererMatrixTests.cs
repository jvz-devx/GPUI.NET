using Gpx.Platform.Linux.Rendering;
using Gpx.Platform.Mac;
using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

static class DesktopRendererMatrixTests
{
    static readonly SurfaceKind[] Surfaces = [SurfaceKind.MetalLayer, SurfaceKind.Win32Hwnd, SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface];

    public static void Register(TestRegistry tests)
    {
        tests.Test("desktop renderer matrix: explicit Mac wgpu does not need the built-in Metal context", () =>
        {
            var factory = new FakeFactory(SurfaceKind.MetalLayer);
            var request = DesktopRendererRequest.Parse("wgpu", RendererPreference.Auto);
            Assert.Equal(MacWindow.Lane.External, MacWindow.ChooseLane(true, false, request,
                _ => factory, out var selected, out var reason));
            Assert.Equal(factory, selected);
            Assert.Null(reason);
            Assert.Equal(1, factory.SupportChecks);
            using var renderer = MacWindow.StartRenderer(request, selected, MacWindow.Lane.CoreGraphics, reason,
                CreateFor(SurfaceKind.MetalLayer), () => throw new Exception("Unexpected switch to Metal"), out reason);
            Assert.Equal(factory.Renderer, renderer);
            Assert.Equal(1, factory.Created);
        });

        foreach (var surface in Surfaces)
            tests.Test($"desktop renderer matrix: explicit failures report the actual fallback on {surface}", () =>
            {
                var preflight = SurfacePreflight.Fail("no desktop", SurfacePreflight.DxgiNotCurrentlyAvailable);
                foreach (var (factory, cause) in new (FakeFactory?, string)[]
                {
                    (null, "IRendererFactory registered"),
                    (new FakeFactory(SurfaceKind.None), $"does not support {surface}"),
                    (new FakeFactory(surface, "startup error"), "startup error"),
                })
                {
                    var noMetal = surface == SurfaceKind.MetalLayer && cause != "startup error";
                    var output = CaptureError(() => Assert.Null(Select(surface, "wgpu", RendererPreference.Auto,
                        factory, out _, macMetalAvailable: !noMetal)));
                    AssertWarning(output, cause, noMetal ? "coregraphics" : FallbackName(surface));
                }

                if (surface != SurfaceKind.Win32Hwnd) return;
                var rejected = new FakeFactory(surface);
                var rejectedOutput = CaptureError(() => Assert.Null(Select(surface, null, RendererPreference.Wgpu,
                    rejected, out _, preflight: preflight)));
                AssertWarning(rejectedOutput, "no desktop (HRESULT 0x887A0022)", "software-gdi");
                Assert.Equal(0, rejected.Created);
            });

        foreach (var surface in Surfaces)
            tests.Test($"desktop renderer matrix: explicit Metal fallback reports the renderer on {surface}", () =>
            {
                var metal = surface == SurfaceKind.MetalLayer;
                var factory = new FakeFactory(surface);
                var output = CaptureError(() => Assert.Null(Select(surface, null, RendererPreference.Metal,
                    factory, out _, macMetalAvailable: false)));
                AssertWarning(output, metal ? "Metal device unavailable" : "not available",
                    metal ? "coregraphics" : FallbackName(surface), "metal");
                Assert.Equal(0, factory.SupportChecks);
            });

        tests.Test("desktop renderer matrix: Mac preserves the original factory error if switching fails", () =>
        {
            var request = DesktopRendererRequest.Parse(null, RendererPreference.Wgpu);
            foreach (var (fallback, install) in new (MacWindow.Lane, Func<bool>)[]
            {
                (MacWindow.Lane.CoreGraphics, () => throw new Exception("Unexpected switch to Metal")),
                (MacWindow.Lane.Metal, () => false),
                (MacWindow.Lane.Metal, () => throw new InvalidOperationException("switch failed")),
            })
            {
                var original = new NotSupportedException("original adapter error");
                var factory = new FakeFactory(SurfaceKind.MetalLayer) { StartupFailure = original };
                var output = CaptureError(() =>
                {
                    var error = Assert.Throws<NotSupportedException>(() => MacWindow.StartRenderer(request, factory,
                        fallback, null, CreateFor(SurfaceKind.MetalLayer), install, out _));
                    Assert.True(ReferenceEquals(original, error));
                    Assert.True(error.StackTrace?.Contains(nameof(FakeFactory.CreateForSurface)) == true);
                });
                Assert.Equal("", output);
                Assert.Equal(1, factory.Created);
            }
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

            var request = DesktopRendererRequest.Parse("auto", RendererPreference.Wgpu);
            Assert.Equal(MacWindow.Lane.CoreGraphics, MacWindow.ChooseLane(true, true, request,
                _ => throw new Exception("Auto should honor the platform's CoreGraphics default"), out _, out _));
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
                Assert.Equal("", CaptureError(() => Assert.Null(Select(surface, choice, RendererPreference.Wgpu, factory, out _))));
                Assert.Equal(0, factory.SupportChecks);
            }

            var named = DesktopRendererRequest.Parse("unregistered-custom", RendererPreference.Auto);
            Assert.Throws<InvalidOperationException>(() => MacWindow.ChooseLane(false, true, named, _ => null, out _, out _));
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
        out string? reason, bool macMetalAvailable = true, SurfacePreflight? preflight = null)
    {
        var request = DesktopRendererRequest.Parse(environmentOverride, preference);
        if (surface == SurfaceKind.MetalLayer)
        {
            var lane = MacWindow.ChooseLane(false, macMetalAvailable, request, name => name == factory?.Name ? factory : null,
                out var selected, out var selectionReason);
            var fallback = lane == MacWindow.Lane.External ? MacWindow.BuiltInLane(false, macMetalAvailable) : lane;
            return MacWindow.StartRenderer(request, selected, fallback, selectionReason, CreateFor(surface), () => true, out reason);
        }

        IRenderer CreateFallback(string? _) => new FakeRenderer(FallbackName(surface), true);
        var renderer = surface == SurfaceKind.Win32Hwnd
            ? RendererSelection.Create(request, factory, () => preflight ?? SurfacePreflight.Passed(), CreateFor(surface), CreateFallback, out reason)
            : LinuxRendererSelection.Create(environmentOverride, preference, surface, factory, CreateFor(surface), CreateFallback, out reason);
        if (!renderer.Info.IsSoftware) return renderer;
        renderer.Dispose();
        return null;
    }

    sealed class FakeFactory(SurfaceKind supportedSurface, string? failure = null) : IRendererFactory
    {
        public string Name => "wgpu";
        public readonly IRenderer Renderer = new FakeRenderer();
        public int SupportChecks, Created;
        public Exception? StartupFailure { get; init; }
        public bool Supports(SurfaceKind kind) { SupportChecks++; return kind == supportedSurface; }
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        {
            Assert.Equal(supportedSurface, surface.Kind);
            Created++;
            if (StartupFailure is not null) throw StartupFailure;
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
