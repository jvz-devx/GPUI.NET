using Gpx.Headless;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;

namespace Gpx.Linux.Tests;

static class WaylandRendererContractTests
{
    sealed class Renderer : IRenderer, IPresentationResult, ISurfaceTransparency, ISurfaceCrop
    {
        public Action<IntSize, IntSize>? Crop { get; private set; }
        public void EnableCrop(Action<IntSize, IntSize> crop) => Crop = crop;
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

    public static void Register(TestRegistry tests) => tests.Group("wayland-renderer", group =>
    {
        group.SocketTest("skipped draw schedules a retry without a compositor callback",
            Env.IsLinux ? Cases.CheckRetry : null);
        group.SocketTest("GPU frames: one in flight until refreshes are missed, then two; none without done; resize and close in flight",
            Env.IsLinux ? Cases.CheckFramesInFlight : null);
        group.SocketTest("GPU frames started on done wait for the pacing's start delay; input starts a waiting frame at once",
            Env.IsLinux ? Cases.CheckLateStart : null);
        group.SocketTest("forwards opaque and transparent surface requests",
            Env.IsLinux ? Cases.CheckTransparency : null);
        group.SocketTest("a cropping renderer shows the client part of a larger buffer through wp_viewport.set_source",
            Env.IsLinux ? Cases.CheckCrop : null);
    });

    [SupportedOSPlatform("linux")]
    static class Cases
    {
        internal static void CheckRetry() => WithWindow(test => test.CheckRetry());
        internal static void CheckFramesInFlight() => WithWindow(test => test.CheckFramesInFlight());
        internal static void CheckLateStart() => WithWindow(test => test.CheckLateStart());
        internal static void CheckTransparency() => WithWindow(test => test.CheckTransparency());
        internal static void CheckCrop() => WithWindow(test => test.CheckCrop());
    }

    [SupportedOSPlatform("linux")]
    sealed class Frames(MockWaylandServer server, WaylandConnection connection)
    {
        readonly uint _surface = server.Created("wl_compositor", WlCompositorOp.CreateSurface);
        readonly HashSet<uint> _done = [];

        internal uint[] Waiting() => server.Requests(_surface, WlSurfaceOp.Frame)
            .Select(r => r.Word()).Where(c => !_done.Contains(c)).ToArray();

        internal void Done(uint? callback = null)
        {
            uint id = callback ?? Waiting()[0];
            _done.Add(id);
            server.SendEvent(id, WlCallbackEvt.Done, 0);
            Assert.True(connection.Roundtrip() >= 0);
        }
    }

    [SupportedOSPlatform("linux")]
    sealed class WindowCheck(MockWaylandServer server, WaylandConnection connection, WaylandWindow window,
        Renderer renderer, HeadlessDispatcher dispatcher)
    {
        void Roundtrip() => Assert.True(connection.Roundtrip() >= 0);

        internal void CheckRetry()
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

        internal void CheckLateStart()
        {
            renderer.AlwaysPresents = true;
            window.LateStart = true;
            window.Pacing.OutputRefreshNs = 16_666_667;
            var frames = new Frames(server, connection);
            TimeSpan due = default, drawnAt = default;
            // The compositor shows the waiting frame. Done intervals stay well under a refresh and a half unless asked, so no
            // latch counts as missed.
            void Shown(int sleepMs = 2)
            {
                Thread.Sleep(sleepMs);
                frames.Done();
                due = dispatcher.Now + TimeSpan.FromTicks(window.Pacing.StartDelayNs / 100);
                dispatcher.RunQueued();
            }
            // Runs timers (virtual time) until the frame draws; a timer left from an earlier wait must not start it early.
            void RunToDraw()
            {
                long before = window.DrawCount;
                while (window.DrawCount == before)
                {
                    Assert.True(dispatcher.AdvanceToNextTimer(), "a waiting frame has a timer");
                    dispatcher.RunQueued();
                }
                Assert.Equal(due, drawnAt, "the frame started when its own wait ended, not on an earlier wait's timer");
                Roundtrip();
            }
            window.OnRequestFrame = _ => { drawnAt = dispatcher.Now; window.Draw(new Scene()); window.RequestFrame(); };
            dispatcher.RunQueued();
            Roundtrip();
            // Until the pacing has seen enough frames, done starts the next frame at once.
            for (int i = 1; i < WaylandFramePacing.CostFrames; i++) // the first frame drew on configure
            {
                long before = window.DrawCount;
                Shown();
                Assert.Equal(before + 1, window.DrawCount, "no prediction yet: the frame starts on done");
                Roundtrip();
            }
            // Then it waits, the delay growing by at most a step per frame.
            long previous = 0;
            for (int i = 0; i < 20; i++)
            {
                long before = window.DrawCount;
                Shown();
                Assert.Equal(before, window.DrawCount, "the frame waits for its start delay");
                Assert.Equal(1, dispatcher.PendingTimers);
                long delay = window.Pacing.StartDelayNs;
                Assert.True(delay > 0 && delay <= previous + WaylandFramePacing.DelayStepNs, $"delay {delay} after {previous}");
                previous = delay;
                RunToDraw();
            }
            // Input while a frame waits starts it at once, and the old timer does not cut a later frame's wait short.
            for (int round = 0; round < 3; round++)
            {
                long before = window.DrawCount;
                Shown();
                Assert.Equal(before, window.DrawCount);
                window.DispatchInput(new MouseMoveEvent(new Point(2, 3), null, Modifiers.None));
                dispatcher.RunQueued();
                Assert.Equal(before + 1, window.DrawCount, "input starts the waiting frame");
                Roundtrip();
                for (int i = 0; i < 12; i++) { Shown(); RunToDraw(); }
            }
            // The animation stops; a frame requested later, not unblocked by done, starts at once.
            window.OnRequestFrame = _ => { drawnAt = dispatcher.Now; window.Draw(new Scene()); };
            Shown();
            RunToDraw();
            Shown();
            Assert.Equal(0, dispatcher.PendingTimers, "idle after the last done");
            long idle = window.DrawCount;
            window.RequestFrame();
            dispatcher.RunQueued();
            Assert.Equal(idle + 1, window.DrawCount, "a requested frame on an idle window starts without a delay");
            Assert.Equal(0, dispatcher.PendingTimers);
            Roundtrip();
            window.OnRequestFrame = _ => { drawnAt = dispatcher.Now; window.Draw(new Scene()); window.RequestFrame(); };
            window.RequestFrame();
            for (int i = 0; i < 12; i++) { Shown(); RunToDraw(); }
            // The dones of delayed frames arrive a refresh and a half late: one or two missed latches keep the delay, the third in
            // 60 delayed frames turns it off, so frames start on done again.
            for (int miss = 1; miss < WaylandFramePacing.DelayMissesToBackOff; miss++)
            {
                Shown(sleepMs: 40);
                Assert.Equal(1, dispatcher.PendingTimers, $"{miss} missed latch(es) keep the delay");
                RunToDraw();
            }
            for (int i = 0; i < 5; i++)
            {
                long before = window.DrawCount;
                Shown(sleepMs: i == 0 ? 40 : 2);
                Assert.Equal(before + 1, window.DrawCount, "after a delayed frame missed, the next frames start on done");
                Assert.Equal(0, dispatcher.PendingTimers);
                Roundtrip();
            }
        }

        internal void CheckFramesInFlight()
        {
            renderer.AlwaysPresents = true;
            window.LateStart = false; // the start delay has its own test; here every frame starts on done
            var frames = new Frames(server, connection);
            void Shown(uint? callback = null)
            {
                frames.Done(callback);
                dispatcher.RunQueued();
                Roundtrip(); // the server has seen the new frame's requests
            }
            // A continuous animation: every frame asks for the next one (Window.RequestAnimationFrame).
            window.OnRequestFrame = _ => { window.Draw(new Scene()); window.RequestFrame(); };
            dispatcher.RunQueued();
            Roundtrip();
            Assert.Equal(1, window.Pacing.Depth, "frame pacing starts at one frame in flight");
            Assert.Equal(1L, window.DrawCount);
            // Short done intervals give the refresh estimate (no wl_output here); one frame in flight each.
            for (int i = 0; i < 6; i++) { Thread.Sleep(5); Shown(); }
            Assert.True(frames.Waiting().Length >= 1);
            // Frames that keep missing the next refresh (done arrives two or more refreshes apart) move to two in flight. The
            // controller's own rules are covered by the wayland-pacing properties; this checks the window feeds it.
            for (int i = 0; i < WaylandFramePacing.MissesToGoAhead; i++) { Thread.Sleep(100); Shown(); }
            Assert.Equal(2, window.Pacing.Depth);
            Assert.Equal(2, frames.Waiting().Length, "the next frame starts while the previous one waits for the compositor");
            Assert.Equal(2, frames.Waiting().Distinct().Count(), "each presented frame carries its own frame callback");
            long drawn = window.DrawCount;
            // No done (hidden: Wayland's App.Hide minimizes; occluded; another workspace): the loop parks; no timer, no busy loop.
            for (int i = 0; i < 20; i++) dispatcher.RunQueued();
            Assert.Equal(drawn, window.DrawCount);
            Assert.Equal(0, dispatcher.PendingTimers);
            Assert.False(window.IdleDrawCheck);
            Shown();
            Assert.Equal(drawn + 1, window.DrawCount);
            Assert.Equal(2, frames.Waiting().Length);
            // Resize with two frames in flight: the next frame renders at the new size, still one per done.
            window.Resize(new(6, 4));
            dispatcher.RunQueued();
            Assert.Equal(drawn + 1, window.DrawCount, "a resize does not bypass the frames in flight");
            Shown();
            Assert.Equal(drawn + 2, window.DrawCount);
            Assert.Equal(new IntSize(6, 4), renderer.Sizes[^1]);
            // Done events arriving in another order still count once each.
            var waiting = frames.Waiting();
            Shown(waiting[1]);
            Shown(waiting[0]);
            Assert.Equal(drawn + 4, window.DrawCount);
            Assert.Equal(2, frames.Waiting().Length);
            // Close with two frames in flight: their callbacks are destroyed with the window, and a late done is ignored.
            uint late = frames.Waiting()[^1];
            var inFlight = window.FrameCallbacks.ToArray();
            Assert.Equal(2, inFlight.Length);
            window.Dispose();
            Assert.True(inFlight.All(c => !c.IsAlive), "closing destroys the frame callbacks still in flight");
            Assert.Equal(0, window.FrameCallbacks.Count);
            frames.Done(late);
            dispatcher.RunQueued();
            Assert.Equal(drawn + 4, window.DrawCount);
            Assert.Equal(0, dispatcher.PendingTimers);
        }

        // R16-RESIZE: with a viewport and fractional scaling the window lets the GPU renderer keep an oversized swapchain through
        // a live resize; the compositor must then show only the client part of each buffer (set_source in 24.8 fixed point).
        internal void CheckCrop()
        {
            var crop = Assert.NotNull(renderer.Crop, "the window must enable cropping when it has a viewport and fractional scaling");
            uint viewport = server.Created("wp_viewporter", WpViewporterOp.GetViewport);
            crop(new IntSize(8, 6), new IntSize(256, 192));
            Roundtrip();
            var source = server.Last(viewport, WpViewportOp.SetSource);
            Assert.SequenceEqual(new uint[] { 0, 0, 8 * 256, 6 * 256 }, new[] { source.Word(), source.Word(1), source.Word(2), source.Word(3) });
            crop(new IntSize(256, 192), new IntSize(256, 192));
            Roundtrip();
            source = server.Last(viewport, WpViewportOp.SetSource);
            Assert.SequenceEqual(new uint[] { unchecked((uint)-256), unchecked((uint)-256), unchecked((uint)-256), unchecked((uint)-256) },
                new[] { source.Word(), source.Word(1), source.Word(2), source.Word(3) }, "equal sizes unset the source rectangle");
        }

        internal void CheckTransparency()
        {
            window.SetBackgroundAppearance(WindowBackgroundAppearance.Transparent);
            Assert.SequenceEqual(new[] { false, true }, renderer.TransparencyRequests);
        }
    }

    [SupportedOSPlatform("linux")]
    static void WithWindow(Action<WindowCheck> check)
    {
        var original = Assert.NotNull(Renderers.FindBackend("wgpu"));
        var renderer = new Renderer();
        Renderers.Register(new WaylandTestFactory("wgpu", compatible: true, renderer));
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
                check(new WindowCheck(server, connection, window, renderer, dispatcher));
            }, "wgpu");
        }
        finally { Renderers.Register(original); }
    }
}
