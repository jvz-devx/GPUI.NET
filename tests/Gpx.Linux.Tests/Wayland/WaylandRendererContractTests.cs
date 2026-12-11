using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class WaylandRendererContractTests
{
    sealed class Renderer : IRenderer, IPresentationResult, ISurfaceTransparency
    {
        public int Attempts { get; private set; }
        public bool AlwaysPresents { get; set; }
        public List<IntSize> Sizes { get; } = [];
        public bool LastDrawPresented => AlwaysPresents || Attempts > 1;
        public List<bool> TransparencyRequests { get; } = [];
        public void RequestTransparency(bool transparent) => TransparencyRequests.Add(transparent);
        public RendererInfo Info { get; } = new("test", "None", "", "Unknown", true, "");
        public IPlatformAtlas Atlas { get; } = new HeadlessAtlas();
        public void Resize(IntSize devicePixels, float scaleFactor) => Sizes.Add(devicePixels);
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
        group.Test("GPU frames: one in flight until refreshes are missed, then two; none without done; resize and close in flight", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable) throw new TestSkippedException("requires Linux libwayland-client");
            WithWindow(CheckFramesInFlight, keepServer: true);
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
    static void CheckFramesInFlight(WaylandWindow window, Renderer renderer, HeadlessDispatcher dispatcher)
    {
        var (server, connection) = s_current!.Value;
        renderer.AlwaysPresents = true;
        uint surface = BitConverter.ToUInt32(server.ReceivedRequests.Last(r => r.Interface == "wl_compositor" && r.Opcode == WlCompositorOp.CreateSurface).Payload);
        uint[] Callbacks() => server.ReceivedRequests.Where(r => r.ObjectId == surface && r.Opcode == WlSurfaceOp.Frame)
            .Select(r => BitConverter.ToUInt32(r.Payload)).ToArray();
        void Done(uint callback)
        {
            server.SendEvent(callback, (ushort)WlCallbackEvt.Done, w => w.WriteUInt(0));
            Assert.True(connection.Roundtrip() >= 0);
            dispatcher.RunQueued();
            Assert.True(connection.Roundtrip() >= 0); // the server has seen the new frame's requests
        }
        var done = new HashSet<uint>();
        uint[] Waiting() => Callbacks().Where(c => !done.Contains(c)).ToArray();
        void Shown() { uint c = Waiting()[0]; done.Add(c); Done(c); }
        // A continuous animation: every frame asks for the next one (Window.RequestAnimationFrame).
        window.OnRequestFrame = _ => { window.Draw(new Scene()); window.RequestFrame(); };
        dispatcher.RunQueued();
        Assert.True(connection.Roundtrip() >= 0);
        Assert.Equal(1, window.Pacing.Depth, "frame pacing starts at one frame in flight");
        Assert.Equal(1L, window.DrawCount);
        // Short done intervals give the refresh estimate (no wl_output here); one frame in flight each.
        for (int i = 0; i < 6; i++) { Thread.Sleep(5); Shown(); }
        Assert.True(Waiting().Length >= 1);
        // Frames that keep missing the next refresh (done arrives two or more refreshes apart) move to two in flight. The
        // controller's own rules are covered by the wayland-pacing properties; this checks the window feeds it.
        for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) { Thread.Sleep(100); Shown(); }
        Assert.Equal(2, window.Pacing.Depth);
        Assert.Equal(2, Waiting().Length, "the next frame starts while the previous one waits for the compositor");
        Assert.Equal(2, Waiting().Distinct().Count(), "each presented frame carries its own frame callback");
        long drawn = window.DrawCount;
        // No done (hidden: Wayland's App.Hide minimizes; occluded; another workspace): the loop parks; no timer, no busy loop.
        for (int i = 0; i < 20; i++) dispatcher.RunQueued();
        Assert.Equal(drawn, window.DrawCount);
        Assert.Equal(0, dispatcher.PendingTimers);
        Assert.False(window.IdleDrawCheck);
        Shown();
        Assert.Equal(drawn + 1, window.DrawCount);
        Assert.Equal(2, Waiting().Length);
        // Resize with two frames in flight: the next frame renders at the new size, still one per done.
        window.Resize(new(6, 4));
        dispatcher.RunQueued();
        Assert.Equal(drawn + 1, window.DrawCount, "a resize does not bypass the frames in flight");
        Shown();
        Assert.Equal(drawn + 2, window.DrawCount);
        Assert.Equal(new IntSize(6, 4), renderer.Sizes[^1]);
        // Done events arriving in another order still count once each.
        var waiting = Waiting();
        done.Add(waiting[1]); Done(waiting[1]);
        done.Add(waiting[0]); Done(waiting[0]);
        Assert.Equal(drawn + 4, window.DrawCount);
        Assert.Equal(2, Waiting().Length);
        // Close with two frames in flight: their callbacks are destroyed with the window, and a late done is ignored.
        uint late = Waiting()[^1];
        var inFlight = window.FrameCallbacks.ToArray();
        Assert.Equal(2, inFlight.Length);
        window.Dispose();
        Assert.True(inFlight.All(c => !c.IsAlive), "closing destroys the frame callbacks still in flight");
        Assert.Equal(0, window.FrameCallbacks.Count);
        server.SendEvent(late, (ushort)WlCallbackEvt.Done, w => w.WriteUInt(0));
        Assert.True(connection.Roundtrip() >= 0);
        dispatcher.RunQueued();
        Assert.Equal(drawn + 4, window.DrawCount);
        Assert.Equal(0, dispatcher.PendingTimers);
    }

    [SupportedOSPlatform("linux")]
    static void CheckTransparency(WaylandWindow window, Renderer renderer, HeadlessDispatcher dispatcher)
    {
        window.SetBackgroundAppearance(WindowBackgroundAppearance.Transparent);
        Assert.SequenceEqual(new[] { false, true }, renderer.TransparencyRequests);
    }

    [SupportedOSPlatform("linux")]
    static (MockWaylandServer Server, WaylandConnection Connection)? s_current;

    [SupportedOSPlatform("linux")]
    static void WithWindow(Action<WaylandWindow, Renderer, HeadlessDispatcher> check, bool keepServer = false)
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
                s_current = keepServer ? (server, connection) : null;
                try { check(window, renderer, dispatcher); } finally { s_current = null; }
            }, "wgpu");
        }
        finally { Renderers.Register(original); }
    }
}
