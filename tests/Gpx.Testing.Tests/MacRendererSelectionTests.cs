using Gpx.Headless;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Testing.Tests;

static class MacRendererSelectionTests
{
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

        tests.Test("mac renderer: Mac without Metal rejects built-in window construction", () =>
        {
            var platform = new MacPlatform(new MacDispatcher(post: _ => { }), () => { }, _ => 0);
            var error = Assert.Throws<PlatformNotSupportedException>(() => platform.OpenWindow(new WindowOptions { Renderer = RendererPreference.CoreGraphics }));
            Assert.True(error.Message.Contains("requires Metal", StringComparison.Ordinal));
            Assert.Equal("none", platform.RendererName);
        });

        tests.Test("mac renderer: Mac renderer precedence is environment then explicit window then platform default", () =>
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

        tests.Test("mac renderer: Mac device loss defers one Metal switch or closes once", () =>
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
                }, reason =>
                {
                    Assert.True(reason.Contains("device lost", StringComparison.Ordinal), reason);
                    frames++;
                }, error =>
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

        tests.Test("mac renderer: Mac ignores queued device loss from a renderer no longer current", () =>
        {
            using var lifetime = new GatedRendererLifetime();
            var source = new FakeRenderer("old");
            var replacement = new FakeRenderer("new");
            var queued = new Queue<Action>();
            lifetime.Replace(source);
            MacWindow.WatchExternalFallback(lifetime, queued.Enqueue, () => throw new Exception("stale renderer switched the window"),
                _ => throw new Exception("unexpected redraw"), error => throw error, () => throw new Exception("unexpected close"));
            source.Draw(new Scene());
            lifetime.Replace(replacement);
            queued.Dequeue()();
            Assert.Equal(1, source.Disposals);
            Assert.Equal(0, replacement.Disposals);
            Assert.Equal(replacement, lifetime.Current);
        });

        tests.Test("mac renderer: Mac honors a registered explicit renderer and rejects an unknown name", () =>
        {
            const string name = "r4-external-renderer";
            var factory = new NamedFactory(name);
            Renderers.Register(factory);
            using var renderer = SelectNamed(" R4-EXTERNAL-RENDERER ");
            Assert.Equal(name, renderer.Info.Renderer);
            var error = Assert.Throws<InvalidOperationException>(() => SelectNamed("r4-not-registered"));
            Assert.True(error.Message.Contains("IRendererFactory registered", StringComparison.Ordinal));
        });

        tests.Test("mac renderer: Direct3D11 rejects selection before Mac factory lookup", () =>
        {
            var request = DesktopRendererRequest.Parse(null, RendererPreference.Direct3D11);
            Assert.Throws<PlatformNotSupportedException>(() => MacWindow.ChooseLane(false, true, request,
                _ => throw new Exception("queried factory"), out _, out _));
        });

        tests.Test("desktop renderer matrix: Mac Auto respects a software default", () =>
        {
            var request = DesktopRendererRequest.Parse("auto", RendererPreference.Wgpu);
            Assert.Equal(MacWindow.Lane.CoreGraphics, MacWindow.ChooseLane(true, true, request,
                _ => throw new Exception("Auto should honor the platform's CoreGraphics default"), out _, out _));
        });
    }

    static Func<IRendererFactory, IRenderer> CreateFor(SurfaceKind surface) =>
        factory => factory.CreateForSurface(new PlatformSurface(surface, 0, 0), new IntSize(4, 4), 1);

    static IRenderer SelectNamed(string name)
    {
        var request = DesktopRendererRequest.Parse(name, RendererPreference.Auto);
        Assert.Equal(MacWindow.Lane.External, MacWindow.SelectWindowRenderer(false, request, Renderers.Find, out var factory, out _));
        return MacWindow.StartRenderer(request, factory, null, null, CreateFor(SurfaceKind.MetalLayer),
            () => throw new Exception("unexpected fallback"), out _)!;
    }

    static string CaptureError(Action action)
    {
        var previous = Console.Error;
        using var output = new StringWriter();
        try { Console.SetError(output); action(); }
        finally { Console.SetError(previous); }
        return output.ToString();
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

    sealed class FakeFactory(SurfaceKind supportedSurface, string? failure = null) : IRendererFactory
    {
        public string Name => "wgpu";
        public readonly IRenderer Renderer = new MatrixRenderer();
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

    sealed class MatrixRenderer(string name = "wgpu", bool software = false) : IRenderer
    {
        public RendererInfo Info { get; } = new(name, "Fake", "Fake", "Unknown", software, "");
        public IPlatformAtlas Atlas => throw new NotSupportedException();
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) { }
        public RgbaImage? Capture() => null;
        public void Dispose() { }
    }
}
