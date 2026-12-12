using System.Diagnostics;
using System.Runtime.Versioning;
using Gpx.Headless;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;
using Gpx.Wgpu.Tests;

namespace Gpx.Linux.Tests;

internal static class WaylandIntegrationTests
{
    internal static void Register(TestRegistry t)
    {
        t.Group("wayland-integration", g =>
        {
            g.Test("backend-selection", Selection);
            g.Test("atspi-local-coordinates", AtspiCoordinates);
            g.Test("xdg-open-environment", LaunchEnvironment);
            g.Test("wgpu-alpha", Alpha);
            g.Test("wgpu-skipped-draw-retry", SkippedDraw);
            g.Test("socketpair-inherited-fd", () =>
            {
                if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable)
                    throw new TestSkippedException("requires Linux socketpair and libwayland-client");
                InheritedSocket();
            });
            g.Test("socketpair-counter", () =>
            {
                if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable)
                    throw new TestSkippedException("requires Linux socketpair and libwayland-client");
                MockCounter();
            });
        });
        t.Group("wayland-live", g =>
        {
            string[] ids = ["zero-xwayland", "globals-and-displays", "wgpu-window", "software-window", "anchored-popup", "dialog-modal", "cursor-and-x2"];
            if (!OperatingSystem.IsLinux() ||
                (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_SOCKET"))) ||
                string.Equals(Environment.GetEnvironmentVariable("GPX_LINUX_BACKEND"), "x11", StringComparison.OrdinalIgnoreCase))
            {
                const string reason = "requires a native Linux compositor and WAYLAND_DISPLAY or WAYLAND_SOCKET";
                foreach (var id in ids)
                    if (id == "wgpu-window") g.Test(id, () => WgpuPrerequisite.Unavailable(reason));
                    else g.Skip(id, reason);
                return;
            }
            Action[] tests = [ZeroX, Globals, GpuWindow, SoftwareWindow, Popup, Modal, CursorAndDispatcher];
            for (int i = 0; i < ids.Length; i++) g.Test(ids[i], tests[i]);
        });
    }

    static void Selection()
    {
        var env = new Dictionary<string, string?>();
        bool available = true;
        LinuxBackend Pick(string? mode, string? x = null)
        {
            env["GPX_LINUX_BACKEND"] = mode;
            return LinuxBackendSelection.Select(env.GetValueOrDefault, () => available, x);
        }
        var error = Assert.Throws<InvalidOperationException>(() => Pick(null)).Message;
        Assert.True(error.Contains("WAYLAND_DISPLAY") && error.Contains("DISPLAY for X11"));
        env["DISPLAY"] = ":0";
        Assert.Equal(LinuxBackend.X11, Pick("auto"));
        Assert.Throws<InvalidOperationException>(() => Pick("wayland"));
        env["WAYLAND_DISPLAY"] = "wayland-0";
        Assert.Equal(LinuxBackend.Wayland, Pick(null));
        Assert.Equal(LinuxBackend.Wayland, Pick("wayland"));
        Assert.Equal(LinuxBackend.X11, Pick("auto", ":2"));
        Assert.Equal(LinuxBackend.X11, LinuxBackendSelection.Select(k => k switch
        { "GPX_LINUX_BACKEND" => "x11", "DISPLAY" => ":0", _ => throw new Exception(k) }, () => throw new Exception("client load")));
        Assert.Equal(LinuxBackend.Wayland, LinuxBackendSelection.Select(k => k switch
        { "GPX_LINUX_BACKEND" => "wayland", "WAYLAND_SOCKET" => "0", _ => throw new Exception(k) }, () => true));
        available = false;
        Assert.Equal(LinuxBackend.X11, Pick("auto"));
        Assert.True(Assert.Throws<InvalidOperationException>(() => Pick("wayland")).Message.Contains("libwayland-client"));
        env.Clear();
        available = true;
        env["WAYLAND_SOCKET"] = "6";
        Assert.Equal(LinuxBackend.Wayland, Pick("auto"));
        env["WAYLAND_SOCKET"] = "-1";
        Assert.Throws<InvalidOperationException>(() => Pick("wayland"));
        Assert.Throws<InvalidOperationException>(() => Pick("x11"));
        Assert.Throws<InvalidOperationException>(() => Pick("bogus"));
    }

    static void AtspiCoordinates()
    {
        var platform = new HeadlessPlatform(scaleFactor: 2);
        using var native = platform.OpenWindow(new() { Bounds = new(70, 90, 200, 150) });
        var host = new WaylandAtspiHost(native, platform, () => null);
        Assert.Equal((0, 0), host.ClientOriginOnScreen());
        using var bridge = new AtspiBridge(new AtspiBridgeOptions { Mode = "0" });
        using var adapter = new AtspiWindow(bridge, host, new AtspiTests.FakeSource());
        Assert.Equal((8, 12, 16, 20), adapter.Extents(new(4, 6, 8, 10), AtspiCoord.Screen, null));
        Assert.Equal(new Point(4, 6), adapter.ToWindow(8, 12, AtspiCoord.Screen, null));
    }

    static void LaunchEnvironment()
    {
        var original = Environment.GetEnvironmentVariable("XDG_ACTIVATION_TOKEN");
        var display = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var child = XdgOpen.StartInfo("/tmp/gpx file", null, "wayland-test", "child-token");
        Assert.Equal("wayland-test", child.Environment["WAYLAND_DISPLAY"]);
        Assert.Equal("child-token", child.Environment["XDG_ACTIVATION_TOKEN"]);
        Assert.False(child.Environment.ContainsKey("WAYLAND_SOCKET"));
        Assert.False(XdgOpen.StartInfo("p", null, "wayland-test").Environment.ContainsKey("XDG_ACTIVATION_TOKEN"));
        Assert.Equal(original, Environment.GetEnvironmentVariable("XDG_ACTIVATION_TOKEN"));
        Assert.Equal(display, Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
    }

    static void Alpha()
    {
        const WGPUCompositeAlphaMode pre = WGPUCompositeAlphaMode.Premultiplied, post = WGPUCompositeAlphaMode.Unpremultiplied,
            opaque = WGPUCompositeAlphaMode.Opaque;
        Assert.Equal(pre, WgpuRenderer.SelectAlpha([opaque, post, pre], true));
        Assert.Equal(post, WgpuRenderer.SelectAlpha([opaque, post], true));
        Assert.Equal(opaque, WgpuRenderer.SelectAlpha([opaque], true));
        Assert.Equal(opaque, WgpuRenderer.SelectAlpha([pre, opaque], false));
        Assert.Equal(WGPUCompositeAlphaMode.Auto, WgpuRenderer.SelectAlpha([], true));
    }

    static void SkippedDraw()
    {
        WgpuChecks.Native.Check();
        var surface = new FakeSurface();
        using var gpu = WgpuRenderer.CreateWithBackend(surface, new(8, 8), 1);
        var scene = new Scene { ViewportSize = new(8, 8), ClearColor = Colors.Rgb(0x20c060) };
        gpu.Draw(scene);
        Assert.True(gpu.LastDrawPresented);
        var frames = new WaylandFrameLoop(() => { }, () => { });
        frames.Configure();
        foreach (var status in new[] { WGPUSurfaceGetCurrentTextureStatus.Timeout, WGPUSurfaceGetCurrentTextureStatus.Occluded })
        {
            surface.NextStatuses.Enqueue(status);
            Assert.True(frames.BeginTick(frames.State == FrameState.RetryScheduled));
            gpu.Draw(scene);
            Assert.False(gpu.LastDrawPresented);
            Assert.Equal(status.ToString(), gpu.LastSkipReason);
            frames.Presented(gpu.LastDrawPresented);
            frames.EndTick();
            Assert.Equal(FrameState.RetryScheduled, frames.State);
        }
        Assert.True(frames.BeginTick(true));
        gpu.Draw(scene);
        frames.Presented(gpu.LastDrawPresented);
        frames.EndTick();
        Assert.Equal(FrameState.AwaitingCallback, frames.State);
        frames.CallbackDone();
        Assert.Equal(FrameState.Parked, frames.State);
        surface.AssertClean("draw retry");
    }

    [SupportedOSPlatform("linux")]
    static void InheritedSocket()
    {
        if (Environment.GetEnvironmentVariable("WAYLAND_SOCKET") != null)
            throw new TestSkippedException("the process already owns a compositor-provided WAYLAND_SOCKET");
        using var server = new MockWaylandServer();
        server.AddGlobal("wl_compositor", 6);
        server.AddGlobal("xdg_wm_base", 6);
        server.Start();
        var mode = Environment.GetEnvironmentVariable("GPX_LINUX_BACKEND");
        var name = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        int fd = server.TakeClientFd();
        try
        {
            Assert.Equal(0, WaylandLibC.fcntl(fd, WaylandLibC.F_SETFD, 0));
            Environment.SetEnvironmentVariable("GPX_LINUX_BACKEND", "wayland");
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", null);
            Environment.SetEnvironmentVariable("WAYLAND_SOCKET", fd.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var platform = new LinuxPlatform();
            Assert.Equal("linux-wayland", platform.Name);
            Assert.Equal(fd, platform.Wayland!.Connection.DisplayFd);
            Assert.True((WaylandLibC.fcntl(fd, WaylandLibC.F_GETFD, 0) & WaylandLibC.FD_CLOEXEC) != 0);
            Assert.True(Environment.GetEnvironmentVariable("WAYLAND_SOCKET") == null);
            Assert.True(LinuxEnvironment.Json().Contains("\"active_backend\":\"linux-wayland"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GPX_LINUX_BACKEND", mode);
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", name);
            Environment.SetEnvironmentVariable("WAYLAND_SOCKET", null);
        }
    }

    [SupportedOSPlatform("linux")]
    static void MockCounter()
    {
        var oldRenderer = Environment.GetEnvironmentVariable("GPX_RENDERER");
        var oldPortal = Environment.GetEnvironmentVariable("GPX_LINUX_PORTAL");
        var context = SynchronizationContext.Current;
        int handles = WaylandDispatch.ActiveHandleCount;
        using var server = new MockWaylandServer();
        server.AddGlobal("wl_compositor", 6);
        server.AddGlobal("wl_shm", 1);
        server.AddGlobal("xdg_wm_base", 6);
        server.AddGlobal("wl_seat", 9);
        server.AddGlobal("wp_cursor_shape_manager_v1", 1);
        uint surface = 0, pendingFrame = 0, attached = 0;
        server.OnRequest = r =>
        {
            foreach (var fd in r.Fds) LibC.close(fd);
            if (r.Interface == "wl_compositor" && r.Opcode == WlCompositorOp.CreateSurface)
                surface = BitConverter.ToUInt32(r.Payload);
            if (r.ObjectId != surface) return;
            if (r.Opcode == WlSurfaceOp.Frame) pendingFrame = BitConverter.ToUInt32(r.Payload);
            if (r.Opcode == WlSurfaceOp.Attach) attached = BitConverter.ToUInt32(r.Payload);
            if (r.Opcode == WlSurfaceOp.Commit && attached != 0)
            {
                server.SendEvent(attached, (ushort)WlBufferEvt.Release);
                if (pendingFrame != 0)
                    server.SendEvent(pendingFrame, (ushort)WlCallbackEvt.Done, w => w.WriteUInt(16));
                attached = pendingFrame = 0;
            }
        };
        server.Start();
        try
        {
            Environment.SetEnvironmentVariable("GPX_RENDERER", "software");
            Environment.SetEnvironmentVariable("GPX_LINUX_PORTAL", "0");
            var connection = WaylandConnection.ConnectToFd(server.TakeClientFd());
            using var platform = LinuxPlatform.CreateWaylandForTesting(connection);
            Exception? failure = null;
            Application.New(platform).Run(cx =>
            {
                cx.BindKeys(new KeyBinding("a", new LinuxInc(), "LinuxCounter"));
                var handle = cx.OpenWindow(new() { Bounds = new(0, 0, 320, 200) },
                    (w, c) => c.New<LinuxCounterView>(v => new(w, v)));
                var window = (WaylandWindow)platform.LastOpenedPlatformWindow!;
                platform.Dispatcher.DispatchOnMainThread(() =>
                {
                    try
                    {
                        void Sync() => Assert.True(connection.Roundtrip() >= 0);
                        Sync();
                        uint seat = platform.Wayland!.Seat.SeatProxy!.ObjectId;
                        server.SendEvent(seat, (ushort)WlSeatEvt.Capabilities, w => w.WriteUInt(3));
                        server.SendEvent(window.XdgSurfaceProxy.ObjectId, (ushort)XdgSurfaceEvt.Configure, w => w.WriteUInt(1));
                        Wait(platform, () => window.DrawCount > 0);
                        Assert.Equal("software-wayland", window.RendererName);
                        Sync();
                        uint Child(uint parent, uint op) => BitConverter.ToUInt32(server.ReceivedRequests.Last(r => r.ObjectId == parent && r.Opcode == op).Payload);
                        uint pointer = Child(seat, WlSeatOp.GetPointer), keyboard = Child(seat, WlSeatOp.GetKeyboard);
                        uint surfaceId = WaylandNative.wl_proxy_get_id(window.WlSurfaceHandle);
                        Assert.True(Pixels.Near(window.CaptureFrame()!.GetPixel(76, 36), LinuxCounterView.Even));
                        WaylandInputTests.SendKeymap(server, keyboard);
                        server.SendEvent(keyboard, (ushort)WlKeyboardEvt.Enter, w => { w.WriteUInt(2); w.WriteObject(surfaceId); w.WriteArray([]); });
                        server.SendEvent(pointer, (ushort)WlPointerEvt.Enter, w =>
                        { w.WriteUInt(3); w.WriteObject(surfaceId); w.WriteFixed(76.0); w.WriteFixed(36.0); });
                        foreach (var down in new uint[] { 1, 0 })
                            server.SendEvent(pointer, (ushort)WlPointerEvt.Button, w =>
                            { w.WriteUInt(5 - down); w.WriteUInt(100); w.WriteUInt(0x110); w.WriteUInt(down); });
                        Wait(platform, () => handle.Read(cx).Count == 1 && Pixels.Near(window.CaptureFrame()!.GetPixel(76, 36), LinuxCounterView.Odd));
                        foreach (var down in new uint[] { 1, 0 })
                            server.SendEvent(keyboard, (ushort)WlKeyboardEvt.Key, w =>
                            { w.WriteUInt(7 - down); w.WriteUInt(125); w.WriteUInt(30); w.WriteUInt(down); });
                        Wait(platform, () => handle.Read(cx).Count == 2 && Pixels.Near(window.CaptureFrame()!.GetPixel(76, 36), LinuxCounterView.Even));
                        handle.Window.Close();
                        Assert.False(platform.Wayland.IsSurfaceAlive(window.WlSurfaceHandle));
                        Sync();
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { cx.Quit(); }
                });
            });
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
            Environment.SetEnvironmentVariable("GPX_RENDERER", oldRenderer);
            Environment.SetEnvironmentVariable("GPX_LINUX_PORTAL", oldPortal);
        }
        Assert.Equal(handles, WaylandDispatch.ActiveHandleCount);
    }

    [SupportedOSPlatform("linux")]
    static void Wait(LinuxPlatform p, Func<bool> condition) =>
        Assert.True(p.RunUntil(condition, TimeSpan.FromSeconds(5)), "Wayland event deadline expired");

    [SupportedOSPlatform("linux")]
    static WaylandWindow Paint(LinuxPlatform platform, WindowOptions? options = null)
    {
        var w = (WaylandWindow)platform.OpenWindow(options ?? new() { Bounds = new(0, 0, 320, 240), Focus = false });
        w.OnRequestFrame = _ => w.Draw(new Scene { ViewportSize = w.DevicePixelSize, ScaleFactor = w.ScaleFactor, ClearColor = Colors.Rgb(0x2060c0) });
        Wait(platform, () => w.DrawCount > 0);
        Assert.True(w.IsConfigured);
        return w;
    }

    [SupportedOSPlatform("linux")]
    static void ZeroX()
    {
        Assert.True(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")), "Run zero-xwayland with DISPLAY unset");
        if (Environment.GetEnvironmentVariable(ZeroXChild) != "1" && File.ReadAllLines("/proc/self/maps").Any(line => line.Contains("/libX11.so")))
        {
            // An earlier test of this run mapped libX11 (SVG decoding loads librsvg, whose cairo links it), so this process cannot
            // show what the Wayland platform maps. Repeat the check alone in a fresh process.
            RunZeroXAlone();
            return;
        }
        using (var p = new LinuxPlatform())
        {
            Assert.Equal("linux-wayland", p.Name);
            CheckMaps("platform connected");
            using var window = Paint(p);
            window.Accessibility = new AtspiTests.FakeSource();
            _ = p.Displays;
            _ = p.Appearance;
            ((IPlatformBackend)p).OnDisplaysChange(() => { });
            p.SetCursorStyle(CursorStyle.IBeam);
            Assert.True(window.CaptureFrame() is { Width: > 0 });
            CheckMaps("live renderer and accessibility bridge");
        }
        CheckMaps("after teardown");

        static void CheckMaps(string phase)
        {
            var paths = File.ReadAllLines("/proc/self/maps");
            Assert.True(paths.Any(line => line.Contains("/libwayland-client.so")), phase);
            var x11 = paths.FirstOrDefault(line => line.Contains("/libX11.so"));
            Assert.True(x11 == null, $"{phase}: {x11}");
        }
    }

    const string ZeroXChild = "GPX_TEST_ZERO_XWAYLAND_CHILD";

    /// <summary>Runs wayland-live/zero-xwayland in a child process of this test executable (apphost, Native AOT, or dotnet + dll).</summary>
    static void RunZeroXAlone()
    {
        string host = Environment.ProcessPath ?? throw new AssertionException("no process path to rerun zero-xwayland alone");
        var psi = new ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(host) == "dotnet") psi.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        psi.ArgumentList.Add("--filter");
        psi.ArgumentList.Add("wayland-live/zero-xwayland");
        psi.Environment[ZeroXChild] = "1";
        using var child = Process.Start(psi) ?? throw new AssertionException("the zero-xwayland child did not start");
        var stderr = child.StandardError.ReadToEndAsync();
        string stdout = child.StandardOutput.ReadToEnd();
        if (!child.WaitForExit(60_000)) { child.Kill(true); throw new AssertionException("the zero-xwayland child did not finish in 60 s"); }
        string result = stdout.Split('\n').FirstOrDefault(line => line.Contains(" wayland-live/zero-xwayland")) ?? "";
        Report.Add("wayland.zero_xwayland", "rerun alone: " + result.Trim());
        Assert.True(child.ExitCode == 0 && result.StartsWith("PASS ", StringComparison.Ordinal),
            $"zero-xwayland alone exited {child.ExitCode}: {result.Trim()} {stderr.Result.Trim()}");
    }

    [SupportedOSPlatform("linux")]
    static void Globals()
    {
        using var p = new LinuxPlatform();
        var globals = p.Wayland!.Connection.Globals;
        Report.Add("wayland.bound", string.Join(" ", globals.BoundVersions.Select(pair => $"{pair.Key}={pair.Value}")));
        Assert.True(globals.HasCompositor && globals.HasSeat && globals.HasShm && globals.HasXdgWmBase);
        Assert.True(p.Displays.Count >= 1);
        using var w = Paint(p);
        if (!globals.HasServerDecorations) Assert.Equal(WindowDecorations.Client, w.Decorations.Kind);
    }

    [SupportedOSPlatform("linux")]
    static void GpuWindow()
    {
        if (Renderers.EnvironmentOverride is { } choice && choice.ToLowerInvariant() is not ("wgpu" or "auto"))
            WgpuPrerequisite.Unavailable($"GPX_RENDERER={choice} overrides the wgpu window");
        WgpuChecks.Native.Check();
        int initial = WaylandDispatch.ActiveHandleCount;
        using (var p = new LinuxPlatform())
        {
            int afterClose = -1;
            for (int i = 0; i < 5; i++)
            {
                using (var w = Paint(p, new WindowOptions { Bounds = new(0, 0, 320, 240), Focus = false, Renderer = RendererPreference.Wgpu }))
                {
                    Assert.Equal("wgpu", w.RendererName, w.RendererInfo.ToString());
                    Assert.Equal("Vulkan", w.RendererInfo.Backend);
                    if (i == 0) Report.Add("wayland.wgpu", w.RendererInfo.ToString());
                    Assert.False(w.RendererInfo.IsSoftware);
                    foreach (var size in new Size[] { new(320, 240), new(480, 360), new(400, 300) })
                    {
                        long draws = w.DrawCount;
                        w.Resize(size);
                        Wait(p, () => w.DrawCount > draws && w.IdleDrawCheck);
                        Assert.Equal(size, w.ContentSize);
                        var image = Assert.NotNull(w.CaptureFrame());
                        Assert.Equal(w.DevicePixelSize, new IntSize(image.Width, image.Height));
                        Assert.True(Pixels.Near(image.GetPixel(image.Width / 2, image.Height / 2), Colors.Rgb(0x2060c0)));
                    }
                    long idle = w.DrawCount;
                    p.RunUntil(() => false, TimeSpan.FromMilliseconds(500));
                    Assert.Equal(idle, w.DrawCount);
                    w.RequestFrame();
                    Wait(p, () => w.IdleDrawCheck && w.DrawCount > idle);
                    Assert.Equal(idle + 1, w.DrawCount);
                }
                Assert.True(p.Wayland!.Connection.Roundtrip() >= 0);
                if (afterClose >= 0) Assert.Equal(afterClose, WaylandDispatch.ActiveHandleCount);
                afterClose = WaylandDispatch.ActiveHandleCount;
            }
        }
        Assert.Equal(initial, WaylandDispatch.ActiveHandleCount);
    }

    [SupportedOSPlatform("linux")]
    static void SoftwareWindow()
    {
        var prev = Environment.GetEnvironmentVariable("GPX_RENDERER");
        try
        {
            Environment.SetEnvironmentVariable("GPX_RENDERER", "software");
            using var p = new LinuxPlatform();
            using var w = Paint(p);
            Assert.Equal("software-wayland", w.RendererName);
            Assert.True(w.RendererInfo.IsSoftware);
            Assert.True(Pixels.Near(Assert.NotNull(w.CaptureFrame()).GetPixel(10, 10), Colors.Rgb(0x2060c0)));
        }
        finally { Environment.SetEnvironmentVariable("GPX_RENDERER", prev); }
    }

    [SupportedOSPlatform("linux")]
    static void Popup()
    {
        var old = SynchronizationContext.Current;
        try
        {
            using var p = new LinuxPlatform();
            var app = Application.New(p).App;
            var parent = app.OpenWindow(new() { Bounds = new(0, 0, 320, 240) }, (w, c) => c.New<LinuxCounterView>(v => new(w, v)));
            var toplevel = (WaylandWindow)p.LastOpenedPlatformWindow!;
            Wait(p, () => toplevel.DrawCount > 0);
            using var popup = Paint(p, new() { Kind = WindowKind.AnchoredPopup, Popup = new(parent, new(20, 20, 40, 20), Grab: false), Bounds = new(0, 0, 80, 60) });
            popup.Resize(new(96, 72));
            Wait(p, () => popup.ContentSize == new Size(96, 72));
            parent.Window.Close();
            Assert.True(popup.Disposed && toplevel.Disposed);
        }
        finally { SynchronizationContext.SetSynchronizationContext(old); }
    }

    [SupportedOSPlatform("linux")]
    static void Modal()
    {
        using var p = new LinuxPlatform();
        using var parent = Paint(p);
        using var dialog = Paint(p, new() { Kind = WindowKind.Dialog, Bounds = new(0, 0, 160, 120) });
        // Sway need not advertise xdg_wm_dialog_v1. Gpx still blocks the parent locally.
        Assert.Equal(p.Wayland!.Connection.Globals.HasXdgDialog, dialog.HasDialogRole);
        Assert.False(parent.HasDialogRole);
        Assert.True(parent.IsBlockedByModal);
        Assert.Equal(DispatchEventResult.Handled, parent.DispatchInput(new ModifiersChangedEvent(default)));
        dialog.Close();
        Assert.False(dialog.HasDialogRole);
        Assert.False(parent.IsBlockedByModal);
    }

    [SupportedOSPlatform("linux")]
    static void CursorAndDispatcher()
    {
        using var p = new LinuxPlatform();
        using var w = Paint(p);
        var clock = Stopwatch.StartNew();
        var ui = Environment.CurrentManagedThreadId;
        int worker = 0, posted = 0, timed = 0;
        var thread = new Thread(() =>
        {
            worker = Environment.CurrentManagedThreadId;
            p.Dispatcher.DispatchOnMainThread(() => posted = Environment.CurrentManagedThreadId);
        });
        p.Dispatcher.DispatchAfter(TimeSpan.FromMilliseconds(80), () => timed = Environment.CurrentManagedThreadId);
        thread.Start();
        Wait(p, () => posted != 0 && timed != 0);
        thread.Join();
        Assert.True(worker != ui && posted == ui && timed == ui && clock.ElapsedMilliseconds >= 75);
        Report.Add("wayland.dispatcher_wake_and_timer_ms", clock.ElapsedMilliseconds);
        var seat = p.Wayland!.Seat;
        p.SetCursorStyle(CursorStyle.IBeam);
        if (!p.RunUntil(() => seat.PointerFocus == w.WlSurfaceHandle, TimeSpan.FromSeconds(2)))
            throw new TestSkippedException("dispatcher passed; compositor did not send pointer enter to the window");
        Assert.True(seat.ApplyCursor(), "cursor request was not sent");
        Assert.True(p.Wayland.Connection.Roundtrip() >= 0);
    }
}
