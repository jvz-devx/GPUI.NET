using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class WaylandRendererContractTests
{
    sealed class Renderer : IRenderer, IPresentationResult, ISurfaceTransparency
    {
        public int Attempts { get; private set; }
        public bool LastDrawPresented => Attempts > 1;
        public List<bool> TransparencyRequests { get; } = [];
        public void RequestTransparency(bool transparent) => TransparencyRequests.Add(transparent);
        public RendererInfo Info { get; } = new("test", "None", "", "Unknown", true, "");
        public IPlatformAtlas Atlas { get; } = new HeadlessAtlas();
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public void Draw(Scene scene) => Attempts++;
        public RgbaImage? Capture() => null;
        public void Dispose() { }
    }

    sealed class Factory(Renderer renderer) : IRendererFactoryBackend
    {
        public string Name => "wgpu";
        public bool Supports(SurfaceKind kind) => kind == SurfaceKind.WaylandSurface;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor) => renderer;
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    public static void Register(TestRegistry tests) => tests.Group("wayland-renderer", group =>
    {
        group.Test("skipped draw schedules a retry without a compositor callback", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            WithWindow(CheckRetry);
        });
        group.Test("forwards opaque and transparent surface requests", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            WithWindow(CheckTransparency);
        });
    });

    [SupportedOSPlatform("linux")]
    static void CheckRetry(WaylandWindow window, Renderer renderer, HeadlessDispatcher dispatcher)
    {
        window.OnRequestFrame = _ => window.Draw(new Scene());
        dispatcher.RunQueued();
        Assert.Equal(1, renderer.Attempts);
        Assert.Equal(1, dispatcher.PendingTimers, "a skipped draw must enter RetryScheduled, not AwaitingCallback");
        Assert.Equal(0L, window.DrawCount);
        dispatcher.AdvanceToNextTimer();
        dispatcher.RunQueued();
        Assert.Equal(2, renderer.Attempts);
        Assert.Equal(1L, window.DrawCount);
        Assert.Equal(0, dispatcher.PendingTimers);
    }

    [SupportedOSPlatform("linux")]
    static void CheckTransparency(WaylandWindow window, Renderer renderer, HeadlessDispatcher dispatcher)
    {
        window.SetBackgroundAppearance(WindowBackgroundAppearance.Transparent);
        Assert.SequenceEqual(new[] { false, true }, renderer.TransparencyRequests);
    }

    [SupportedOSPlatform("linux")]
    static void WithWindow(Action<WaylandWindow, Renderer, HeadlessDispatcher> check)
    {
        var original = Assert.NotNull(Renderers.FindBackend("wgpu"));
        var renderer = new Renderer();
        Renderers.Register(new Factory(renderer));
        try
        {
            WaylandWindowTests.WithServer((server, connection, _) =>
            {
                var dispatcher = new HeadlessDispatcher();
                using var window = new WaylandWindow(connection, new() { Decorations = WindowDecorations.Server }, dispatcher);
                Assert.True(connection.Roundtrip() >= 0);
                WaylandWindowTests.Configure(server, window, 8, 8);
                Assert.True(connection.Roundtrip() >= 0);
                Assert.Equal("test", window.RendererName);
                check(window, renderer, dispatcher);
            }, "wgpu");
        }
        finally { Renderers.Register(original); }
    }
}
