using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Rendering;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class WaylandRendererStartupTests
{
    sealed class Factory(string name, bool compatible, IRenderer? renderer = null) : IRendererFactory
    {
        public string Name => name;
        public int Attempts { get; private set; }
        public bool Supports(SurfaceKind kind) => compatible && kind == SurfaceKind.WaylandSurface;
        public IRenderer CreateForSurface(PlatformSurface surface, IntSize devicePixels, float scaleFactor)
        {
            Attempts++;
            return renderer ?? throw new InvalidOperationException("Test Wayland renderer startup failure");
        }
        public IRenderer CreateOffscreen(IntSize devicePixels, float scaleFactor) => throw new NotSupportedException();
    }

    sealed class GatedRenderer : IRenderer, IPresentGatedRenderer
    {
        public int Disposals { get; private set; }
        public RendererInfo Info => new("fake", "None", "", "Unknown", false, "");
        public IPlatformAtlas Atlas { get; } = new HeadlessAtlas();
        public Func<string?>? PresentPrecondition { get; set; }
        public string? PresentBlockedReason => "test device loss";
        public event Action<string>? FallbackRequested;
        public void Resize(IntSize devicePixels, float scaleFactor) { }
        public RgbaImage? Capture() => null;
        public void Draw(Scene scene) => RequestFallback();
        public void RequestFallback() => FallbackRequested?.Invoke(PresentBlockedReason!);
        public void Dispose() => Disposals++;
    }

    public static void Register(TestRegistry tests) => tests.Group("wayland-renderer-startup", group =>
    {
        group.Test("rejects d3d11 before creating a surface", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            Reject<PlatformNotSupportedException>("d3d11", "Direct3D11");
        });
        group.Test("rejects unregistered factory before creating a surface", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            Reject<InvalidOperationException>("wayland-test-unregistered", "IRendererFactory registered");
        });
        group.Test("rejects incompatible factory before creating a surface", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            var factory = new Factory("wayland-test-incompatible", compatible: false);
            Renderers.Register(factory);
            Reject<InvalidOperationException>(factory.Name, "does not support WaylandSurface");
            Assert.Equal(0, factory.Attempts);
        });
        group.Test("first configure closes and notifies when explicit factory throws", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            CheckFailingFactory();
        });
        group.Test("reports a fallback reason only when the requested GPU renderer fails", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            CheckSoftwareRenderer(null, RendererPreference.Software, null);
            CheckSoftwareRenderer("software", RendererPreference.Wgpu, null);
            CheckSoftwareRenderer(null, RendererPreference.Wgpu, "wgpu CreateForSurface failed: Test Wayland renderer startup failure");
        });
        group.Test("missing SHM during deferred fallback closes once", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            CheckFailingFallback();
        });
    });

    [SupportedOSPlatform("linux")]
    static void CheckSoftwareRenderer(string? environmentOverride, RendererPreference preference, string? expectedReason)
    {
        WaylandWindowTests.WithServer((server, connection, dispatcher) =>
        {
            var factory = new Factory("wgpu", compatible: true);
            var selection = LinuxRendererSelection.Resolve(environmentOverride, preference, SurfaceKind.WaylandSurface, factory);
            using var window = new WaylandWindow(connection, new(), dispatcher, rendererSelection: selection);
            Assert.True(connection.Roundtrip() >= 0);
            WaylandWindowTests.Configure(server, window, 8, 8);
            Assert.True(connection.Roundtrip() >= 0);
            Assert.True(window.IsConfigured);
            Assert.Equal("software-wayland", window.RendererName);
            Assert.Equal(expectedReason, ((IPlatformWindow)window).FallbackReason);
            Assert.Equal(expectedReason is null ? 0 : 1, factory.Attempts);
        });
    }

    [SupportedOSPlatform("linux")]
    static void CheckFailingFallback()
    {
        var renderer = new GatedRenderer();
        var factory = new Factory("wayland-test-gated", compatible: true, renderer);
        Renderers.Register(factory);
        WithPlatform(factory.Name, (server, connection, platform) =>
        {
            var window = (WaylandWindow)platform.OpenWindow(new());
            var surface = window.WlSurfaceHandle;
            int closes = 0;
            window.OnClose = () => closes++;
            Assert.True(connection.Roundtrip() >= 0);
            WaylandWindowTests.Configure(server, window, 8, 8);
            Assert.True(connection.Roundtrip() >= 0);
            Assert.True(window.IsConfigured);

            var previous = Console.Error;
            using var errors = new StringWriter();
            try
            {
                Console.SetError(errors);
                renderer.RequestFallback();
                renderer.RequestFallback();
                Assert.Equal(0, renderer.Disposals);
                Assert.Equal(0, closes);
                var dispatcher = (LinuxDispatcher)platform.Dispatcher;
                dispatcher.Drain();
                renderer.RequestFallback();
                dispatcher.Drain();
            }
            finally { Console.SetError(previous); }

            Assert.Equal(1, closes, errors.ToString());
            Assert.Equal(1, renderer.Disposals);
            Assert.True(window.Disposed);
            Assert.Equal("test device loss", ((IPlatformWindow)window).FallbackReason);
            Assert.False(Assert.NotNull(platform.Wayland).IsSurfaceAlive(surface));
            Assert.True(platform.LastOpenedPlatformWindow is null);
            Assert.True(errors.ToString().Contains("test device loss", StringComparison.Ordinal), errors.ToString());
            Assert.True(errors.ToString().Contains("requires wl_shm", StringComparison.Ordinal), errors.ToString());
            window.Close();
            Assert.Equal(1, closes);
        }, advertiseShm: false);
    }

    [SupportedOSPlatform("linux")]
    static void Reject<TException>(string renderer, string message) where TException : Exception
    {
        WithPlatform(renderer, (server, connection, platform) =>
        {
            var error = Assert.Throws<TException>(() => platform.OpenWindow(new()));
            Assert.True(error.Message.Contains(message, StringComparison.Ordinal), error.Message);
            Assert.True(platform.LastOpenedPlatformWindow is null);
            Assert.True(connection.Roundtrip() >= 0);
            Assert.False(server.ReceivedRequests.Any(request => request.Interface == "wl_compositor"
                && request.Opcode == WlCompositorOp.CreateSurface));
        });
    }

    [SupportedOSPlatform("linux")]
    static void CheckFailingFactory()
    {
        var factory = new Factory("wayland-test-throwing", compatible: true);
        Renderers.Register(factory);
        WithPlatform(factory.Name, (server, connection, platform) =>
        {
            var window = (WaylandWindow)platform.OpenWindow(new());
            var surface = window.WlSurfaceHandle;
            int closes = 0, frames = 0;
            window.OnClose = () => closes++;
            window.OnRequestFrame = _ => frames++;
            Assert.Equal(0, factory.Attempts);
            Assert.False(window.IsConfigured);
            Assert.True(ReferenceEquals(window, platform.LastOpenedPlatformWindow));
            Assert.True(connection.Roundtrip() >= 0);
            WaylandWindowTests.Configure(server, window, 8, 8);
            WaylandWindowTests.Configure(server, window, 8, 8);
            Assert.True(connection.Roundtrip() >= 0);
            ((LinuxDispatcher)platform.Dispatcher).Drain();
            Assert.Equal(1, factory.Attempts);
            Assert.Equal(1, closes, $"configured={window.IsConfigured}, renderer={window.RendererName}, frames={frames}");
            Assert.Equal(0, frames);
            Assert.False(window.IsConfigured);
            Assert.True(window.Disposed);
            Assert.False(Assert.NotNull(platform.Wayland).IsSurfaceAlive(surface));
            Assert.True(platform.LastOpenedPlatformWindow is null);
        });
    }

    [SupportedOSPlatform("linux")]
    static void WithPlatform(string renderer, Action<MockWaylandServer, WaylandConnection, LinuxPlatform> test, bool advertiseShm = true)
    {
        string? previous = Environment.GetEnvironmentVariable("GPX_RENDERER");
        var previousSink = WaylandDispatch.OnException;
        var dispatchErrors = new List<Exception>();
        int handles = WaylandDispatch.ActiveHandleCount;
        using var server = new MockWaylandServer();
        server.AddGlobal("wl_compositor", 6);
        if (advertiseShm) server.AddGlobal("wl_shm", 1);
        server.AddGlobal("xdg_wm_base", 6);
        server.Start();
        try
        {
            Environment.SetEnvironmentVariable("GPX_RENDERER", renderer);
            WaylandDispatch.OnException = (_, error) => dispatchErrors.Add(error);
            using var connection = WaylandConnection.ConnectToFd(server.TakeClientFd());
            using var platform = LinuxPlatform.CreateWaylandForTesting(connection);
            test(server, connection, platform);
            Assert.Equal(0, connection.GetError());
            Assert.Equal(0, dispatchErrors.Count, string.Join("\n", dispatchErrors));
        }
        finally
        {
            WaylandDispatch.OnException = previousSink;
            Environment.SetEnvironmentVariable("GPX_RENDERER", previous);
        }
        Assert.Equal(handles, WaylandDispatch.ActiveHandleCount);
    }
}
