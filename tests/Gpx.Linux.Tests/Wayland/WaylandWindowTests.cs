using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Rendering;
using Microsoft.Win32.SafeHandles;

namespace Gpx.Linux.Tests;

internal static class WaylandWindowTests
{
    internal static void Register(TestRegistry t) => t.Group("wayland-window", t =>
    {
        t.Test("configure states are versioned and replace the previous tiling", () =>
        {
            uint[] states = [1, 2, 3, 4, 5, 6, 7, 8, 9, 123];
            var s = WaylandWindowState.Decode(states, 6);
            Assert.True(s.Activated && s.Maximized && s.Resizing && s.Fullscreen);
            Assert.Equal(new Tiling(true, true, true, true), s.Tiling);
            Assert.Equal(WindowVisibility.Hidden, s.Visibility);
            Assert.Equal(WindowVisibility.Visible, WaylandWindowState.Decode(states, 5).Visibility);
            Assert.Equal(default(Tiling), WaylandWindowState.Decode(states, 1).Tiling);
            Assert.Equal(default(WaylandWindowState), WaylandWindowState.Decode([], 6));
            Assert.Equal(new Tiling(Left: true), WaylandWindowState.Decode([5], 6).Tiling);
            Assert.Equal(new Tiling(Right: true), WaylandWindowState.Decode([6], 6).Tiling);
            Assert.Equal(new Tiling(Top: true), WaylandWindowState.Decode([7], 6).Tiling);
            Assert.Equal(new Tiling(Bottom: true), WaylandWindowState.Decode([8], 6).Tiling);
        });
        t.Test("wm capabilities map each control independently", () =>
        {
            Assert.Equal(new(false, false, false, true), WaylandWindowState.Controls([1, 42]));
            Assert.Equal(new(false, true, false, false), WaylandWindowState.Controls([2]));
            Assert.Equal(new(true, false, false, false), WaylandWindowState.Controls([3]));
            Assert.Equal(new(false, false, true, false), WaylandWindowState.Controls([4]));
            Assert.Equal(new(false, false, false, false), WaylandWindowState.Controls([]));
        });
        t.Test("decoration manager negotiates server or client tiling", () =>
        {
            var s = WaylandWindowState.Decode([5, 7], 6);
            Assert.Equal(Decorations.Client(new(Top: true, Left: true)), s.Chrome(false, WindowDecorations.Server));
            Assert.Equal(Decorations.Client(s.Tiling), s.Chrome(true, WindowDecorations.Client));
            Assert.Equal(Decorations.Server, s.Chrome(true, WindowDecorations.Server));
        });
        t.Test("scale priority and rounded device pixel dimensions", () =>
        {
            Assert.Equal(1.25f, WaylandWindowState.Scale(150, 3, 4));
            Assert.Equal(2f, WaylandWindowState.Scale(240, 1, 1));
            Assert.Equal(3f, WaylandWindowState.Scale(0, 3, 4));
            Assert.Equal(4f, WaylandWindowState.Scale(0, 0, 4));
            Assert.Equal(1f, WaylandWindowState.Scale(0, 0, 0));
            Assert.Equal(new WaylandBufferGeometry(new(13, 5), 1, new(10, 4)),
                WaylandBufferGeometry.For(new(10, 4), 1.25f, true, true));
            Assert.Equal(new WaylandBufferGeometry(new(8190, 12), 3, null),
                WaylandBufferGeometry.For(new(4000, 4), 3, false, false));
            Assert.Equal(new IntSize(4, 13), WaylandWindowState.Pixels(new(3, 10), 1.25f));
            Assert.Equal(new IntSize(1, 2048), WaylandWindowState.Pixels(new(0, 6000), 2, 2048));
        });
        t.Test("popup coordinates translate to parent geometry and clip on each edge", () =>
        {
            var p = new PopupOptions(null!, new(16, 8, 9, 6), Offset: new(-4, 5));
            var geometry = new Bounds(12, 10, 40, 30);
            Assert.Equal(new PopupPosition(4, 0, 9, 4, 0, 0, 0, -4, 5), PopupPosition.From(p, geometry));
            var edge = PopupPosition.From(p with { AnchorRect = new(80, 90, 0, -2) }, geometry);
            Assert.Equal(new PopupPosition(39, 29, 1, 1, 0, 0, 0, -4, 5), edge);
            PopupAnchor[] anchors = [PopupAnchor.Center, PopupAnchor.Top, PopupAnchor.Bottom, PopupAnchor.Left,
                PopupAnchor.Right, PopupAnchor.TopLeft, PopupAnchor.BottomLeft, PopupAnchor.TopRight, PopupAnchor.BottomRight];
            PopupGravity[] gravities = [PopupGravity.Center, PopupGravity.Top, PopupGravity.Bottom, PopupGravity.Left,
                PopupGravity.Right, PopupGravity.TopLeft, PopupGravity.BottomLeft, PopupGravity.TopRight, PopupGravity.BottomRight];
            for (int i = 0; i < anchors.Length; i++)
            {
                var mapped = PopupPosition.From(p with { Anchor = anchors[i], Gravity = gravities[8 - i] }, geometry);
                Assert.Equal((uint)i, mapped.Anchor);
                Assert.Equal((uint)(8 - i), mapped.Gravity);
            }
            for (int bits = 0; bits < 64; bits++)
                Assert.Equal((uint)bits, PopupPosition.From(p with { ConstraintAdjustment = (PopupConstraintAdjustment)bits }, geometry).Adjust);
        });
        t.Test("frame loop parks, coalesces, waits for done and backs off on failure", () =>
        {
            int schedules = 0, retries = 0;
            var loop = new WaylandFrameLoop(() => schedules++, () => retries++);
            loop.Request();
            Assert.Equal(0, schedules);
            Assert.False(loop.BeginTick());
            loop.Configure();
            Assert.Equal(FrameState.Scheduled, loop.State);
            loop.Request();
            Assert.Equal(1, schedules);
            Assert.True(loop.BeginTick());
            Assert.Equal(FrameState.Ticking, loop.State);
            loop.Presented(true);
            loop.EndTick();
            Assert.Equal(FrameState.AwaitingCallback, loop.State);
            loop.CallbackDone();
            Assert.Equal(FrameState.Parked, loop.State);
            for (int i = 0; i < 100; i++) Assert.False(loop.BeginTick());
            Assert.Equal(1, schedules);
            loop.Request();
            Assert.True(loop.BeginTick());
            loop.Request();
            Assert.Equal(FrameState.RescheduleRequested, loop.State);
            loop.Presented(true);
            loop.EndTick();
            loop.Request();
            Assert.Equal(2, schedules);
            loop.CallbackDone();
            Assert.Equal(3, schedules);
            Assert.True(loop.BeginTick());
            loop.Presented(false);
            Assert.Equal(FrameState.PresentationFailed, loop.State);
            loop.EndTick();
            for (int i = 0; i < 100; i++) loop.Request();
            Assert.Equal(FrameState.RetryScheduled, loop.State);
            Assert.Equal(1, retries);
            Assert.Equal(3, schedules);
            Assert.False(loop.BeginTick());
            Assert.True(loop.BeginTick(retry: true));
            loop.Presented(true);
            loop.EndTick();
            loop.CallbackDone();
            Assert.Equal(FrameState.Parked, loop.State);
            loop.Stop();
            loop.Request();
            Assert.False(loop.BeginTick());
        });
        t.Test("frame loop keeps at most Depth presented frames waiting for done and parks without done", () =>
        {
            int schedules = 0, retries = 0;
            var loop = new WaylandFrameLoop(() => schedules++, () => retries++) { Depth = 2 };
            loop.Configure();
            void Tick(bool presented, bool again)
            {
                Assert.True(loop.BeginTick(loop.State == FrameState.RetryScheduled));
                if (again) loop.Request();
                loop.Presented(presented);
                loop.EndTick();
            }
            // A continuous animation: every frame requests the next one.
            Tick(true, again: true);
            Assert.Equal(1, loop.InFlight);
            Assert.Equal(FrameState.Scheduled, loop.State, "one frame in flight: the next starts without waiting for done");
            Assert.Equal(2, schedules);
            Tick(true, again: true);
            Assert.Equal(2, loop.InFlight);
            Assert.Equal(FrameState.AwaitingCallback, loop.State, "two frames in flight: wait for done");
            // The compositor stops sending done (minimized, occluded, other workspace): nothing more runs.
            for (int i = 0; i < 100; i++) { loop.Request(); Assert.False(loop.BeginTick()); }
            Assert.Equal(2, schedules);
            Assert.Equal(0, retries);
            loop.CallbackDone();
            Assert.Equal(1, loop.InFlight);
            Assert.Equal(FrameState.Scheduled, loop.State);
            Assert.Equal(3, schedules);
            // A failed present adds nothing in flight and backs off on the retry timer.
            Tick(false, again: true);
            Assert.Equal(FrameState.RetryScheduled, loop.State);
            Assert.Equal(1, loop.InFlight);
            Assert.Equal(1, retries);
            Tick(true, again: false);
            Assert.Equal(2, loop.InFlight);
            Assert.Equal(FrameState.AwaitingCallback, loop.State);
            // A callback that rode a commit without a presented frame does not count against the frames in flight.
            loop.CallbackDone(presentedFrame: false);
            Assert.Equal(2, loop.InFlight);
            Assert.Equal(FrameState.Parked, loop.State);
            loop.CallbackDone();
            loop.CallbackDone();
            Assert.Equal(0, loop.InFlight);
            Assert.Equal(FrameState.Parked, loop.State, "idle: no frame was requested");
            for (int i = 0; i < 100; i++) loop.CallbackDone();
            Assert.Equal(0, loop.InFlight);
            // Depth dropping to 1 (fallback to the software renderer) with two frames in flight waits for both.
            loop.Request();
            Tick(true, again: true);
            Tick(true, again: true);
            loop.Depth = 1;
            loop.CallbackDone();
            Assert.Equal(FrameState.AwaitingCallback, loop.State);
            loop.CallbackDone();
            Assert.Equal(FrameState.Scheduled, loop.State);
        });
        t.Test("SHM pixels premultiply ARGB and preserve opaque RGB", () =>
        {
            byte[] rgba = [255, 19, 84, 0, 200, 101, 51, 128, 27, 38, 49, 255];
            uint[] packed = new uint[3];
            SoftwarePixels.PackPremultipliedBgra(rgba, packed);
            Assert.SequenceEqual(new uint[] { 0, 0x8064331a, 0xff1b2631 }, packed);
            SoftwarePixels.PackBgrx(rgba, packed, 0xFF);
            Assert.SequenceEqual(new uint[] { 0xffff1354, 0xffc86533, 0xff1b2631 }, packed);
        });
        t.Test("two busy buffers wait for the corresponding release", () =>
        {
            var slots = new WaylandBufferSlots();
            Assert.Equal(0, slots.Acquire());
            Assert.Equal(1, slots.Acquire());
            Assert.Equal(-1, slots.Acquire());
            slots.Release(1);
            Assert.Equal(1, slots.Acquire());
            Assert.Equal(-1, slots.Acquire());
            slots.Release(0);
            Assert.Equal(0, slots.Acquire());
        });
        t.Test("multiple dialogs block the parent and children close topmost first", () =>
        {
            var children = new WaylandChildren<string>();
            children.Add("dialog", true);
            children.Add("popup", false);
            children.Add("second dialog", true);
            children.Remove("dialog");
            Assert.True(children.Blocked);
            var order = new List<string>();
            children.CloseAll(c => { order.Add(c); children.Remove(c); });
            Assert.SequenceEqual(new[] { "second dialog", "popup" }, order);
            Assert.False(children.Blocked);
        });
        t.SocketTest("socketpair/toplevel configure, SHM presentation, resize, close veto and teardown",
            Env.IsLinux ? Scenario(Toplevel) : null);
        t.SocketTest("socketpair/anchored popup grab, constrained resize and compositor dismissal",
            Env.IsLinux ? Scenario(Popup) : null);
        t.SocketTest("socketpair/modal dialog, fractional scale and ordered parent close",
            Env.IsLinux ? Scenario(Dialog) : null);
    });

    [SupportedOSPlatform("linux")]
    internal static Action Scenario(Action<MockWaylandServer, WaylandConnection, LinuxDispatcher> test) => () => WithServer(test);

    [SupportedOSPlatform("linux")]
    internal static void WithServer(Action<MockWaylandServer, WaylandConnection, LinuxDispatcher> test, string renderer = "software")
    {
        using var server = MockWaylandServer.ForWindows();
        server.AddGlobal("wl_seat", 7);
        server.AddGlobal("zxdg_decoration_manager_v1", 1);
        server.AddGlobal("xdg_wm_dialog_v1", 1);
        server.AddGlobal("wp_fractional_scale_manager_v1", 1);
        server.AddGlobal("wp_viewporter", 1);
        server.AddGlobal("xdg_system_bell_v1", 1);
        server.Run(renderer, _ => new LinuxDispatcher(), test);
    }

    [SupportedOSPlatform("linux")]
    internal static void Sync(WaylandConnection connection) => Assert.True(connection.Roundtrip() >= 0);
    [SupportedOSPlatform("linux")]
    internal static void Configure(MockWaylandServer server, WaylandWindow window, int w, int h, params uint[] states)
    {
        if (window.XdgToplevelProxy is {} top)
            server.SendEvent(top.ObjectId, XdgToplevelEvt.Configure, w, h, states);
        server.SendEvent(window.XdgSurfaceProxy.ObjectId, XdgSurfaceEvt.Configure, 712);
    }
    [SupportedOSPlatform("linux")]
    static void CheckOrder(MockWaylandServer server, int start, params (uint Id, uint Op)[] expected)
    {
        var requests = server.ReceivedRequests;
        foreach (var step in expected)
        {
            int index = Array.FindIndex(requests, start, r => r.ObjectId == step.Id && r.Opcode == step.Op);
            Assert.True(index >= 0, $"missing or out of order: {step.Id} opcode {step.Op}");
            start = index + 1;
        }
    }

    [SupportedOSPlatform("linux")]
    static void Toplevel(MockWaylandServer server, WaylandConnection conn, LinuxDispatcher dispatcher)
    {
        using var window = new WaylandWindow(conn, new() { Title = "WL2", AppId = "gpx.wl2", Bounds = new(20, 90, 6, 4) }, dispatcher);
        uint xdg = window.XdgSurfaceProxy.ObjectId, top = window.XdgToplevelProxy!.ObjectId;
        Sync(conn);
        uint surface = server.Created("wl_compositor", WlCompositorOp.CreateSurface);
        var scene = new Scene { ClearColor = new(1, 0, 0, 1), ViewportSize = new(6, 4) };
        window.OnRequestFrame = _ => window.Draw(scene);
        window.RequestFrame();
        window.Draw(scene);
        dispatcher.Drain();
        Assert.False(window.IsConfigured);
        Assert.Equal(0L, window.DrawCount);
        Assert.False(server.ReceivedRequests.Any(r => r.ObjectId == surface && r.Opcode == WlSurfaceOp.Attach));
        CheckOrder(server, 0, (xdg, XdgSurfaceOp.GetToplevel), (top, XdgToplevelOp.SetTitle), (surface, WlSurfaceOp.Commit));
        uint deco = server.Created("zxdg_decoration_manager_v1", ZxdgDecorationManagerV1Op.GetToplevelDecoration);
        uint frac = server.Created("wp_fractional_scale_manager_v1", WpFractionalScaleManagerV1Op.GetFractionalScale);
        uint viewport = server.Created("wp_viewporter", WpViewporterOp.GetViewport);
        server.SendEvent(deco, ZxdgToplevelDecorationV1Evt.Configure, 2);
        server.SendEvent(top, XdgToplevelEvt.WmCapabilities, new uint[] { 1, 2 });
        Configure(server, window, 8, 5, 1, 4, 5, 9);
        Sync(conn);
        Assert.True(window.IsConfigured && window.IsActive && window.IsMaximized);
        Assert.Equal(new Bounds(0, 0, 8, 5), window.ScreenBounds);
        Assert.Equal(WindowVisibility.Hidden, window.Visibility);
        Assert.Equal(new WindowControls(false, true, false, true), window.WindowControls);
        Assert.Equal(Decorations.Server, window.Decorations);
        dispatcher.Drain();
        Sync(conn);
        Assert.True(window.RendererInfo.IsSoftware);
        Assert.Equal("software-wayland", window.RendererName);
        Assert.Equal(1L, window.DrawCount);
        CheckOrder(server, 0, (xdg, XdgSurfaceOp.AckConfigure), (xdg, XdgSurfaceOp.SetWindowGeometry),
            (surface, WlSurfaceOp.Frame), (surface, WlSurfaceOp.Attach), (surface, WlSurfaceOp.DamageBuffer), (surface, WlSurfaceOp.Commit));
        Assert.Equal(712u, server.Last(xdg, XdgSurfaceOp.AckConfigure).Word());
        Assert.NotEqual(0u, server.Last(surface, WlSurfaceOp.SetOpaqueRegion).Word());
        Assert.Equal(8u, server.Last(xdg, XdgSurfaceOp.SetWindowGeometry).Word(2));
        var image = Assert.NotNull(window.CaptureFrame());
        Assert.Equal(8, image.Width);
        Assert.Equal(5, image.Height);
        Assert.SequenceEqual(new byte[] { 255, 0, 0, 255 }, image.Pixels.Take(4));
        var pool = server.Created("wl_shm", WlShmOp.CreatePool);
        var buffers = server.Requests(pool, WlShmPoolOp.CreateBuffer);
        Assert.Equal(2, buffers.Length);
        Assert.Equal(1u, buffers[0].Word(5)); // XRGB8888
        var fds = server.ReceivedRequests.SelectMany(r => r.Fds).ToArray();
        Assert.Equal(1, fds.Length);
        using var fd = new SafeFileHandle((nint)fds[0], ownsHandle: false);
        byte[] firstPixel = new byte[4];
        Assert.Equal(4, RandomAccess.Read(fd, firstPixel, buffers[0].Word(1)));
        Assert.Equal(0xffff0000u, BitConverter.ToUInt32(firstPixel));
        uint frame = server.Last(surface, WlSurfaceOp.Frame).Word();
        server.SendEvent(frame, WlCallbackEvt.Done, 16);
        Sync(conn);
        dispatcher.Drain();
        Assert.True(window.IdleDrawCheck);
        Assert.Equal(1L, window.DrawCount);
        window.RequestFrame();
        dispatcher.Drain();
        Sync(conn);
        Assert.Equal(buffers[1].Word(), server.Last(surface, WlSurfaceOp.Attach).Word());
        Assert.Equal(2L, window.DrawCount);
        server.SendEvent(server.Last(surface, WlSurfaceOp.Frame).Word(), WlCallbackEvt.Done, 32);
        server.SendEvent(buffers[0].Word(), WlBufferEvt.Release);
        Sync(conn);
        window.RequestFrame();
        dispatcher.Drain();
        Sync(conn);
        Assert.Equal(buffers[0].Word(), server.Last(surface, WlSurfaceOp.Attach).Word());
        Assert.Equal(3L, window.DrawCount);
        server.SendEvent(server.Last(surface, WlSurfaceOp.Frame).Word(), WlCallbackEvt.Done, 48);
        Sync(conn);
        window.Resize(new(10, 7));
        dispatcher.Drain();
        Sync(conn);
        Assert.Equal(10, Assert.NotNull(window.CaptureFrame()).Width);
        window.PlaySystemBell();
        Sync(conn);
        Assert.Equal(surface, server.Created("xdg_system_bell_v1", 1));
        uint resizedPool = server.Created("wl_shm", WlShmOp.CreatePool);
        var resizedBuffers = server.Requests(resizedPool, WlShmPoolOp.CreateBuffer);
        Assert.Equal(2, resizedBuffers.Length);
        int closed = 0;
        window.OnClose = () => closed++;
        window.OnShouldClose = () => false;
        server.SendEvent(top, XdgToplevelEvt.Close);
        Sync(conn);
        Assert.Equal(0, closed);
        window.OnShouldClose = () => true;
        int start = server.ReceivedRequests.Length;
        server.SendEvent(top, XdgToplevelEvt.Close);
        Sync(conn); Sync(conn);
        Assert.Equal(1, closed);
        window.Close();
        Assert.Equal(1, closed);
        CheckOrder(server, start, (resizedBuffers[0].Word(), WlBufferOp.Destroy), (resizedBuffers[1].Word(), WlBufferOp.Destroy),
            (deco, 0), (top, 0), (xdg, 0), (frac, 0), (viewport, 0), (surface, 0));
    }

    [SupportedOSPlatform("linux")]
    static void Popup(MockWaylandServer server, WaylandConnection conn, LinuxDispatcher dispatcher)
    {
        using var parent = new WaylandWindow(conn, new() { Bounds = new(0, 0, 20, 10) }, dispatcher);
        parent.OnRequestFrame = _ => parent.Draw(new Scene { ClearColor = Rgba.White });
        Configure(server, parent, 20, 10);
        Sync(conn);
        dispatcher.Drain();
        Assert.Equal(1L, parent.DrawCount);
        conn.Serials.Update(WaylandSerialKind.MousePress, 0, parent.WlSurfaceHandle);
        using var child = new WaylandWindow(conn, new() { Kind = WindowKind.AnchoredPopup, Bounds = new(0, 0, 4, 3),
            Popup = new(null!, new(80, 20, 0, 0), PopupAnchor.BottomRight, PopupGravity.TopLeft,
                PopupConstraintAdjustment.FlipY | PopupConstraintAdjustment.SlideX, new(-1, 2), Grab: true) }, dispatcher, parent);
        Sync(conn);
        uint xdg = child.XdgSurfaceProxy.ObjectId;
        var getPopup = server.Last(xdg, XdgSurfaceOp.GetPopup);
        uint popup = getPopup.Word(), positioner = getPopup.Word(2);
        Assert.Equal(parent.XdgSurfaceProxy.ObjectId, getPopup.Word(1));
        var rect = server.Last(positioner, XdgPositionerOp.SetAnchorRect);
        Assert.SequenceEqual(new uint[] { 19, 9, 1, 1 }, Enumerable.Range(0, 4).Select(i => rect.Word(i)));
        Assert.Equal(0u, server.Last(popup, XdgPopupOp.Grab).Word(1));
        CheckOrder(server, 0, (positioner, XdgPositionerOp.SetReactive), (xdg, XdgSurfaceOp.GetPopup), (popup, XdgPopupOp.Grab));
        server.SendEvent(popup, XdgPopupEvt.Configure, 2, 3, 4, 3);
        Configure(server, child, 4, 3);
        Sync(conn);
        child.Resize(new(9, 8));
        Sync(conn);
        var reposition = server.Last(popup, XdgPopupOp.Reposition);
        Assert.True(reposition.Word(1) > 0);
        Assert.Equal(9u, server.Last(reposition.Word(), XdgPositionerOp.SetSize).Word());
        Assert.Equal(new Size(4, 3), child.ContentSize);
        server.SendEvent(popup, XdgPopupEvt.Configure, 1, 2, 7, 6);
        Configure(server, child, 7, 6);
        Sync(conn);
        Assert.Equal(new Size(7, 6), child.ContentSize);
        server.SendEvent(popup, XdgPopupEvt.PopupDone);
        Sync(conn);
        Assert.True(child.Disposed);
        Assert.False(parent.Disposed);
    }

    [SupportedOSPlatform("linux")]
    static void Dialog(MockWaylandServer server, WaylandConnection conn, LinuxDispatcher dispatcher)
    {
        using var parent = new WaylandWindow(conn, new(), dispatcher);
        using var dialog = new WaylandWindow(conn, new() { Kind = WindowKind.Dialog, WindowBackground = WindowBackgroundAppearance.Transparent },
            dispatcher, parent);
        Sync(conn);
        uint top = dialog.XdgToplevelProxy!.ObjectId;
        uint role = server.Created("xdg_wm_dialog_v1", XdgWmDialogV1Op.GetXdgDialog);
        Assert.Equal(parent.XdgToplevelProxy!.ObjectId, server.Last(top, XdgToplevelOp.SetParent).Word());
        server.Last(role, XdgDialogV1Op.SetModal);
        Assert.True(dialog.HasDialogRole);
        Assert.True(parent.IsBlockedByModal);
        Assert.Equal(DispatchEventResult.Handled, parent.DispatchInput(new ModifiersChangedEvent(default)));
        uint frac = server.Created("wp_fractional_scale_manager_v1", WpFractionalScaleManagerV1Op.GetFractionalScale);
        uint viewport = server.Created("wp_viewporter", WpViewporterOp.GetViewport);
        server.SendEvent(frac, WpFractionalScaleV1Evt.PreferredScale, 150);
        Configure(server, dialog, 12, 8);
        Sync(conn); Sync(conn);
        Assert.Equal(1.25f, dialog.ScaleFactor);
        Assert.Equal(12u, server.Last(viewport, WpViewportOp.SetDestination).Word());
        Assert.Equal(8u, server.Last(viewport, WpViewportOp.SetDestination).Word(1));
        dialog.OnRequestFrame = _ => dialog.Draw(new Scene { ClearColor = new(0, 0, 1, 0.5f) });
        dispatcher.Drain();
        Assert.Equal(15, Assert.NotNull(dialog.CaptureFrame()).Width);
        Sync(conn);
        uint pool = server.Created("wl_shm", WlShmOp.CreatePool);
        Assert.Equal(0u, server.Last(pool, WlShmPoolOp.CreateBuffer).Word(5)); // ARGB8888
        uint surface = server.Created("wl_compositor", WlCompositorOp.CreateSurface);
        Assert.Equal(0u, server.Last(surface, WlSurfaceOp.SetOpaqueRegion).Word());
        var order = new List<string>();
        parent.OnClose = () => order.Add("parent");
        dialog.OnClose = () => order.Add("dialog");
        int start = server.ReceivedRequests.Length;
        parent.Close();
        Sync(conn);
        Assert.SequenceEqual(new[] { "dialog", "parent" }, order);
        CheckOrder(server, start, (role, 0), (top, 0), (parent.XdgToplevelProxy.ObjectId, 0));
    }
}
