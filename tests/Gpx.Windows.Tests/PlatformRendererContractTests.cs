using Gpx.Headless;
using Gpx.Platform.Linux.Rendering;
using Gpx.Platform.Mac;
using Gpx.Platform.Windows.Rendering;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

static class PlatformRendererContractTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("r4-plat: Mac without Metal rejects built-in window construction", () =>
        {
            var platform = new MacPlatform(new MacDispatcher(post: _ => { }), () => { }, _ => 0);
            var error = Assert.Throws<PlatformNotSupportedException>(() => platform.OpenWindow(new WindowOptions { Renderer = RendererPreference.CoreGraphics }));
            Assert.True(error.Message.Contains("requires Metal", StringComparison.Ordinal));
            Assert.Equal("none", platform.RendererName);
        });

        tests.Test("r4-plat: Direct3D11 rejects selection before any fallback on every desktop", () =>
        {
            var request = new DesktopRendererRequest("d3d11");
            Assert.Throws<PlatformNotSupportedException>(() => MacWindow.ChooseLane(false, true, request,
                _ => throw new Exception("queried factory"), out _, out _));
            Assert.Throws<PlatformNotSupportedException>(() => RendererSelection.TryCreateWgpu(request, null,
                () => throw new Exception("probed swap chain"), _ => throw new Exception("created renderer"), out _));
            foreach (var surface in new[] { SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface })
                Assert.Throws<PlatformNotSupportedException>(() => LinuxRendererSelection.Create("d3d11", RendererPreference.Auto,
                    surface, null, _ => throw new Exception("created renderer"), _ => throw new Exception("created fallback"), out _));
        });

        tests.Test("r4-plat: Mac renderer precedence is environment then explicit window then platform default", () =>
        {
            var factory = new NamedFactory("wgpu");
            var request = MacPlatform.RendererRequest(null, RendererPreference.Auto, " METAL ");
            Assert.Equal(MacWindow.Lane.Metal, MacWindow.SelectWindowRenderer(true, request,
                _ => throw new Exception("explicit Metal must bypass wgpu"), out _, out _));
            Assert.Equal("wgpu", MacPlatform.RendererRequest(" ", RendererPreference.Wgpu, "metal").Choice);
            Assert.Equal("cg", MacPlatform.RendererRequest(" COREGRAPHICS ", RendererPreference.Wgpu, "metal").Choice);
            Assert.Equal("auto", MacPlatform.RendererRequest("auto", RendererPreference.Metal, "cg").Choice);
            Assert.Equal("auto", MacPlatform.RendererRequest(null, RendererPreference.Auto, null).Choice);
            Assert.Equal(MacWindow.Lane.External, MacWindow.SelectWindowRenderer(false,
                MacPlatform.RendererRequest(null, RendererPreference.Wgpu, "cg"), _ => factory, out _, out _));
        });

        tests.Test("r4-plat: every desktop honors a registered explicit renderer and rejects an unknown name", () =>
        {
            const string name = "r4-external-renderer";
            var factory = new NamedFactory(name);
            Renderers.Register(factory);
            foreach (var surface in new[] { SurfaceKind.MetalLayer, SurfaceKind.Win32Hwnd, SurfaceKind.XlibWindow, SurfaceKind.WaylandSurface })
            {
                using var renderer = SelectNamed(surface, " R4-EXTERNAL-RENDERER ");
                Assert.Equal(name, renderer.Info.Renderer);
                var error = Assert.Throws<InvalidOperationException>(() => SelectNamed(surface, "r4-not-registered"));
                Assert.True(error.Message.Contains("IRendererFactory registered", StringComparison.Ordinal));
            }
        });

        tests.Test("r5-arch-3: Mac device loss defers one Metal switch or closes once", () =>
        {
            foreach (string outcome in new[] { "installed", "unavailable", "throws" })
            {
                bool metalAvailable = outcome == "installed";
                using var lifetime = new GatedRendererLifetime();
                var fake = new FakeRenderer("device-lost");
                lifetime.Replace(fake);
                var queued = new Queue<Action>();
                int switches = 0, frames = 0, failures = 0, closes = 0;
                MacWindow.WatchExternalFallback(lifetime, queued.Enqueue, () =>
                {
                    Assert.Equal(1, fake.Disposals);
                    switches++;
                    if (outcome == "throws") throw new InvalidOperationException("Metal failed to attach");
                    return metalAvailable;
                }, () => frames++, error =>
                {
                    Assert.True(error.Message.Contains("device lost", StringComparison.Ordinal));
                    Assert.True(error.Message.Contains("closing the window", StringComparison.Ordinal));
                    if (outcome == "throws") Assert.Equal("Metal failed to attach", error.InnerException?.Message);
                    failures++;
                }, () => closes++);
                lifetime.Current!.Draw(new Scene());
                Assert.Equal(0, fake.Disposals);
                Assert.Equal(0, closes);
                Assert.Equal(1, queued.Count);
                var transition = queued.Dequeue();
                transition();
                transition();
                fake.RaiseFallback();
                Assert.Equal(0, queued.Count);
                Assert.Equal(1, switches);
                Assert.Equal(metalAvailable ? 1 : 0, frames);
                Assert.Equal(metalAvailable ? 0 : 1, failures);
                Assert.Equal(metalAvailable ? 0 : 1, closes);
                Assert.Null(lifetime.Current);
            }
        });

        tests.Test("r4-plat: Mac ignores queued device loss from a renderer no longer current", () =>
        {
            using var lifetime = new GatedRendererLifetime();
            var source = new FakeRenderer("old");
            var replacement = new FakeRenderer("new");
            var queued = new Queue<Action>();
            lifetime.Replace(source);
            MacWindow.WatchExternalFallback(lifetime, queued.Enqueue, () => throw new Exception("stale renderer switched the window"),
                () => throw new Exception("unexpected redraw"), error => throw error, () => throw new Exception("unexpected close"));
            source.Draw(new Scene());
            lifetime.Replace(replacement);
            queued.Dequeue()();
            Assert.Equal(1, source.Disposals);
            Assert.Equal(0, replacement.Disposals);
            Assert.Equal(replacement, lifetime.Current);
        });
    }

    static IRenderer SelectNamed(SurfaceKind surface, string name)
    {
        var request = DesktopRendererRequest.Parse(name, RendererPreference.Auto);
        IRenderer Create(IRendererFactory factory) => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);
        if (surface == SurfaceKind.MetalLayer)
        {
            Assert.Equal(MacWindow.Lane.External, MacWindow.SelectWindowRenderer(false, request, Renderers.Find, out var factory, out _));
            return MacWindow.StartRenderer(request, factory, null, null, Create, () => throw new Exception("unexpected fallback"), out _)!;
        }
        IRenderer NoFallback(string? reason) => throw new Exception("unexpected fallback: " + reason);
        var wgpu = new NamedFactory("wgpu");
        return surface == SurfaceKind.Win32Hwnd
            ? RendererSelection.Create(request, wgpu, () => throw new Exception("unexpected wgpu preflight"), Create, NoFallback, out _)
            : LinuxRendererSelection.Create(name, RendererPreference.Auto, surface, wgpu, Create, NoFallback, out _);
    }

    sealed class NamedFactory(string name) : IRendererFactory
    {
        public string Name => name;
        public bool Supports(SurfaceKind kind) => true;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => new FakeRenderer(name);
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    sealed class FakeRenderer(string name) : IRenderer, IPresentGatedRenderer
    {
        bool _drawing;
        public int Disposals { get; private set; }
        public RendererInfo Info => new(name, "None", "", "Unknown", false, "");
        public IPlatformAtlas Atlas { get; } = new HeadlessAtlas();
        public Func<string?>? PresentPrecondition { get; set; }
        public string? PresentBlockedReason => "device lost";
        public event Action<string>? FallbackRequested;
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public RgbaImage? Capture() => null;

        public void Draw(Scene scene)
        {
            _drawing = true;
            try { RaiseFallback(); RaiseFallback(); }
            finally { _drawing = false; }
        }

        public void RaiseFallback() => FallbackRequested?.Invoke("device lost");

        public void Dispose()
        {
            Assert.False(_drawing, "renderer disposed inside Draw");
            Disposals++;
        }
    }
}
