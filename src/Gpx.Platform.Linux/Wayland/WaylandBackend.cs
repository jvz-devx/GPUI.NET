using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Accessibility;
using Gpx.Platform.Linux.Wayland.Core;
using Gpx.Platform.Linux.Wayland.Input;
using Gpx.Platform.Linux.Wayland.Interop;
using Gpx.Platform.Linux.Wayland.Windowing;

namespace Gpx.Platform.Linux.Wayland;

internal enum LinuxBackend { Wayland, X11 }

internal static class LinuxBackendSelection
{
    internal static LinuxBackend Select(Func<string, string?> env, Func<bool> clientAvailable, string? explicitXDisplay = null)
    {
        var mode = env("GPX_LINUX_BACKEND")?.Trim().ToLowerInvariant();
        if (mode is not (null or "" or "auto" or "wayland" or "x11"))
            throw new InvalidOperationException($"Unknown GPX_LINUX_BACKEND '{mode}'. Select auto, wayland or x11.");
        if (mode == "x11" || (explicitXDisplay != null && mode != "wayland"))
        {
            if (string.IsNullOrEmpty(explicitXDisplay ?? env("DISPLAY")))
                throw new InvalidOperationException("The X11 backend requires DISPLAY. Set DISPLAY or run under xvfb-run.");
            return LinuxBackend.X11;
        }
        var socket = env("WAYLAND_SOCKET");
        bool validSocket = TrySocket(socket, out _);
        if (mode == "wayland" && !string.IsNullOrEmpty(socket) && !validSocket && string.IsNullOrEmpty(env("WAYLAND_DISPLAY")))
            throw new InvalidOperationException("WAYLAND_SOCKET must be a non-negative file descriptor.");
        if (validSocket || !string.IsNullOrEmpty(env("WAYLAND_DISPLAY")))
        {
            if (clientAvailable()) return LinuxBackend.Wayland;
            if (mode == "wayland") throw new InvalidOperationException("Cannot load libwayland-client.so.0. Check GPX_WAYLAND_CLIENT_LIB.");
        }
        if (mode == "wayland") throw new InvalidOperationException("Set WAYLAND_DISPLAY or WAYLAND_SOCKET to connect to the Wayland compositor.");
        if (!string.IsNullOrEmpty(env("DISPLAY"))) return LinuxBackend.X11;
        throw new InvalidOperationException("No usable display. Check WAYLAND_DISPLAY, WAYLAND_SOCKET and libwayland-client.so.0, or set DISPLAY for X11.");
    }

    internal static bool TrySocket(string? value, out int fd) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out fd) && fd >= 0;
}

[SupportedOSPlatform("linux")]
internal sealed partial class WaylandBackend : IWaylandInputHost, IDisposable
{
    readonly Dictionary<nint, WaylandWindow> _windows = [];
    readonly LinuxPlatform _platform;
    readonly Action _layoutChanged;
    readonly WaylandWindowHostCallbacks _callbacks;
    internal readonly WaylandConnection Connection;
    internal readonly WaylandSeat Seat;
    internal readonly WaylandActivation Activation;
    internal WaylandWindow? LastOpened { get; private set; }

    internal WaylandBackend(LinuxPlatform platform, WaylandConnection connection, Action displaysChanged, Action layoutChanged)
    {
        _platform = platform;
        _layoutChanged = layoutChanged;
        Connection = connection;
        try
        {
            if (!connection.Globals.HasCompositor || !connection.Globals.HasXdgWmBase)
                throw new InvalidOperationException("The compositor must advertise wl_compositor and xdg_wm_base.");
            Seat = new(connection, this);
            Activation = new(connection, Seat, this, "gpx");
            _callbacks = new()
            {
                RequestActivate = w => Activation.RequestActivation(w.WlSurfaceHandle),
                RequestCursorStyle = (w, style) => { if (Seat.PointerFocus == w.WlSurfaceHandle) Seat.SetCursorStyle(style); },
                GetAppearance = () => platform.Appearance,
                OnInputHandlerChanged = _ => Seat.TextInput?.Refresh(),
                OnCursorBoundsChanged = _ => Seat.TextInput?.Refresh(),
                OnModalStateChanged = _ => { Seat.TextInput?.Refresh(); Seat.ApplyCursor(); },
                OnScaleChanged = w => { if (Seat.PointerFocus == w.WlSurfaceHandle) Seat.ApplyCursor(); },
                AttachAtspi = (w, source) => new(platform.A11yBridge, new WaylandAtspiHost(w, platform, () => w.InputHandler), source),
                OnClosed = w =>
                {
                    Seat.ForgetSurface(w.WlSurfaceHandle);
                    _windows.Remove(w.WlSurfaceHandle);
                    if (LastOpened == w) LastOpened = _windows.Values.LastOrDefault();
                }
            };
            connection.Displays.OnDisplaysChanged = () =>
            {
                foreach (var w in _windows.Values.ToArray()) w.RefreshOutputs();
                displaysChanged();
            };
        }
        catch
        {
            Activation?.Dispose();
            Seat?.Dispose();
            connection.Dispose();
            throw;
        }
    }

    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int unsetenv(string name);

    static readonly Lock SocketLock = new();

    internal static WaylandConnection Connect()
    {
        lock (SocketLock) return ConnectUnderLock();
    }

    static WaylandConnection ConnectUnderLock()
    {
        const string variable = "WAYLAND_SOCKET";
        var socket = Environment.GetEnvironmentVariable(variable);
        if (LinuxBackendSelection.TrySocket(socket, out int fd))
        {
            int flags = WaylandLibC.fcntl(fd, WaylandLibC.F_GETFD, 0);
            if (flags < 0 || WaylandLibC.fcntl(fd, WaylandLibC.F_SETFD, flags | WaylandLibC.FD_CLOEXEC) < 0)
                throw new InvalidOperationException($"Cannot set close-on-exec on WAYLAND_SOCKET fd {fd}.");
            Environment.SetEnvironmentVariable(variable, null);
            unsetenv(variable);
            return WaylandConnection.ConnectToFd(fd);
        }
        var name = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        if (string.IsNullOrEmpty(name))
            throw new InvalidOperationException("No WAYLAND_DISPLAY or usable WAYLAND_SOCKET remains.");
        if (!string.IsNullOrEmpty(socket))
        {
            // libwayland consults WAYLAND_SOCKET even when a display name is supplied.
            Environment.SetEnvironmentVariable(variable, null);
            unsetenv(variable);
        }
        return WaylandConnection.Connect(name);
    }

    internal WaylandWindow Open(WindowOptions options)
    {
        WaylandWindow? parent = null;
        if (options.Kind == WindowKind.AnchoredPopup)
        {
            if (options.Popup?.Parent.Window.PlatformWindow is not WaylandWindow p || !_windows.ContainsValue(p))
                throw new ArgumentException("An anchored popup requires an open parent on this Wayland display.", nameof(options));
            parent = p;
        }
        else if (options.Kind is WindowKind.Dialog or WindowKind.PopUp or WindowKind.Floating)
        {
            parent = _windows.Values.LastOrDefault(w => w.IsActive && w.XdgToplevelProxy != null)
                ?? _windows.Values.LastOrDefault(w => w.XdgToplevelProxy != null);
        }
        var renderer = WaylandWindow.SelectRenderer(options.Renderer);
        var window = new WaylandWindow(Connection, options, _platform.Dispatcher, parent, _callbacks, renderer);
        _windows.Add(window.WlSurfaceHandle, window);
        LastOpened = window;
        if (window.XdgToplevelProxy != null && Activation.ConsumeStartupToken() is {} token)
            Activation.Activate(token, window.WlSurfaceHandle);
        return window;
    }

    internal void Hide() { foreach (var window in _windows.Values) window.Minimize(); }
    public IWaylandInputTarget? TryFindTarget(nint handle) => _windows.GetValueOrDefault(handle);
    public bool IsSurfaceAlive(nint handle) => _windows.ContainsKey(handle);
    public void OnKeyboardLayoutChanged() => _layoutChanged();
    public void PostToUi(Action work) => _platform.Dispatcher.DispatchOnMainThread(work);

    public void Dispose()
    {
        Connection.Displays.OnDisplaysChanged = null;
        foreach (var window in _windows.Values.ToArray()) window.Dispose();
        Activation.Dispose();
        Seat.Dispose();
        Connection.Dispose();
    }
}
