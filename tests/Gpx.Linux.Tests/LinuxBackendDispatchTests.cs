using System.Runtime.Versioning;
using Gpx.Linux.Tests.Wayland;
using Gpx.Platform.Linux;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

static class LinuxBackendDispatchTests
{
    internal static void Register(TestRegistry tests) => tests.Group("linux-backend-dispatch", group =>
    {
        group.Test("X11 opens an X11 window and serves clipboard and primary selections", () =>
        {
            if (!OperatingSystem.IsLinux() || !Env.HasDisplay)
                throw new TestSkippedException("requires an X11 display (run under xvfb-run)");
            X11Dispatch();
        });
        group.Test("Wayland opens and minimizes through the compositor without X11 state", () =>
        {
            if (!OperatingSystem.IsLinux() || !WaylandNative.IsAvailable)
                throw new TestSkippedException("requires Linux socketpair and libwayland-client");
            WaylandDispatch();
        });
    });

    [SupportedOSPlatform("linux")]
    static void X11Dispatch()
    {
        using var platform = new LinuxPlatform(Environment.GetEnvironmentVariable("DISPLAY"));
        Assert.Equal("linux-x11", platform.Name);
        Assert.True(platform.Display != 0 && platform.Root != 0);
        Assert.True(platform.DisplayInfos.Count > 0);

        var options = new WindowOptions { Show = false, Renderer = RendererPreference.CoreGraphics };
        using var window = (X11Window)platform.OpenWindow(options);
        using var diagnosticWindow = platform.OpenX11Window(options);
        Assert.Equal(2, platform.OpenX11Windows.Count);
        Assert.True(ReferenceEquals(window, platform.LastOpenedWindow));
        Assert.True(ReferenceEquals(window, platform.LastOpenedPlatformWindow));

        IPlatform desktop = platform;
        desktop.WriteToClipboard(ClipboardItem.FromString("x11 clipboard"));
        desktop.WriteToPrimary(ClipboardItem.FromString("x11 primary"));
        Assert.Equal("x11 clipboard", desktop.ReadFromClipboardAsync().GetAwaiter().GetResult()?.CombinedString()?.Text);
        Assert.Equal("x11 primary", platform.ReadPrimaryText());
    }

    [SupportedOSPlatform("linux")]
    static void WaylandDispatch()
    {
        using var server = new MockWaylandServer();
        server.AddGlobal("wl_compositor", 6);
        server.AddGlobal("xdg_wm_base", 6);
        server.AddGlobal("wp_cursor_shape_manager_v1", 1);
        server.Start();
        using var platform = LinuxPlatform.CreateWaylandForTesting(WaylandConnection.ConnectToFd(server.TakeClientFd()));
        Assert.Equal("linux-wayland", platform.Name);
        Assert.Equal("wl_pointer", platform.PointerBackend);
        Assert.Equal("wp_cursor_shape", platform.CursorSource(CursorStyle.Arrow));
        Assert.Equal((0, (nint)0, (nint)0), (platform.Screen, platform.Display, platform.Root));
        Assert.False(platform.DetectableAutoRepeat);
        Assert.True(platform.XInput2UnavailableReason is null, "Wayland has no XInput 2 state");
        Assert.Equal(0, platform.InputDevices.Count);
        Assert.Equal(0, platform.DisplayInfos.Count);
        Assert.Equal(0, platform.OpenX11Windows.Count);
        platform.RefreshInputDevices();
        Assert.Throws<InvalidOperationException>(() => platform.OpenX11Window(new()));

        using var window = (WaylandWindow)platform.OpenWindow(new() { Renderer = RendererPreference.CoreGraphics });
        Assert.True(platform.LastOpenedWindow is null, "Wayland does not track a last-opened X11 window");
        Assert.True(ReferenceEquals(window, platform.LastOpenedPlatformWindow), "Wayland tracks its own last-opened window");
        platform.Hide();
        Assert.True(platform.Wayland!.Connection.Roundtrip() >= 0, "flush minimize request to the compositor");
        uint toplevel = window.XdgToplevelProxy!.ObjectId;
        Assert.True(server.ReceivedRequests.Any(request => request.ObjectId == toplevel
            && request.Opcode == XdgToplevelOp.SetMinimized), "Hide should send xdg_toplevel.set_minimized for this window");
    }
}
