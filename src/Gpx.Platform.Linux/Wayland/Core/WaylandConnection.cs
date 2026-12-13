// Wayland client connection, initial registry roundtrips, automatic xdg_wm_base ping/pong,
// and race-free libwayland-client poll loop (prepare_read -> flush -> poll -> read_events/cancel_read -> dispatch_pending).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Events observed by a single <see cref="WaylandConnection.PollOnce"/> iteration.</summary>
[Flags]
internal enum WaylandPollEvents { None = 0, Wayland = 1 << 0, Wake = 1 << 1, RepeatTimer = 1 << 2, Error = 1 << 3, Disconnected = 1 << 4 }

/// <summary>Owns a native <c>wl_display*</c> connection, its <see cref="WaylandGlobals"/>, <see cref="WaylandDisplayRegistry"/>
/// and <see cref="WaylandSerialTracker"/>. Exposes <see cref="WlDisplay"/> for Vulkan/wgpu surface creation.</summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandConnection : IDisposable
{
    const WaylandPollEvents Lost = WaylandPollEvents.Error | WaylandPollEvents.Disconnected;
    nint _display;
    bool _disposed;
    int _pingCount;

    WaylandConnection(nint display)
    {
        _display = display;
        DisplayFd = WaylandNative.wl_display_get_fd(display);
        try
        {
            WlArgument regArg = WlArgument.FromNewId(0);
            nint regHandle = WaylandNative.wl_proxy_marshal_array_flags(display, WlDisplayOp.GetRegistry, WaylandInterfaces.WlRegistry, version: 1, flags: 0, &regArg);
            if (regHandle == 0) throw new InvalidOperationException("wl_display_get_registry failed.");
            Globals = new WaylandGlobals(new WaylandProxy(regHandle, WaylandInterfaces.WlRegistry, version: 1, ownsProxy: true), Displays)
            {
                OnXdgWmBaseBound = AttachXdgWmBasePingPong,
            };
            // Roundtrip 1: receive wl_registry.global announcements and bind singletons + wl_outputs.
            if (Roundtrip() < 0) throw new InvalidOperationException($"Initial Wayland wl_display_roundtrip failed (error {GetError()}).");
            // Ensure zxdg_output_v1 is attached even if wl_output arrived before zxdg_output_manager_v1.
            if (Globals.XdgOutputManager is { IsAlive: true } xdgOutMgr) Displays.AttachXdgOutputManager(xdgOutMgr);
            // Roundtrip 2: receive initial wl_output/zxdg_output_v1 geometry/mode/scale/done + seat capabilities.
            if (Roundtrip() < 0) throw new InvalidOperationException($"Secondary Wayland wl_display_roundtrip failed (error {GetError()}).");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    static void RequireClient()
    {
        if (!WaylandNative.IsAvailable) throw new DllNotFoundException(WaylandNative.ClientLoadError ?? "libwayland-client.so.0 is not available.");
    }

    /// <summary>Connects to the compositor named by <paramref name="displayName"/> (or <c>WAYLAND_SOCKET</c>/<c>WAYLAND_DISPLAY</c> when null).</summary>
    public static WaylandConnection Connect(string? displayName = null)
    {
        RequireClient();
        nint display;
        if (string.IsNullOrEmpty(displayName)) display = WaylandNative.wl_display_connect(null);
        else fixed (byte* p = new Utf8Z(displayName).Bytes) display = WaylandNative.wl_display_connect(p);
        if (display == 0)
            throw new InvalidOperationException($"wl_display_connect({displayName ?? "null"}) failed (WAYLAND_DISPLAY=" +
                $"{Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? "<unset>"}, XDG_RUNTIME_DIR={Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "<unset>"}).");
        return new WaylandConnection(display);
    }

    /// <summary>Connects to an already-open Wayland socket fd (a test socketpair or <c>WAYLAND_SOCKET</c>). On success
    /// <c>libwayland-client</c> owns <paramref name="fd"/> and closes it on <see cref="Dispose"/>.</summary>
    public static WaylandConnection ConnectToFd(int fd)
    {
        RequireClient();
        if (fd < 0) throw new ArgumentOutOfRangeException(nameof(fd), "Socket fd must be non-negative.");
        nint display = WaylandNative.wl_display_connect_to_fd(fd);
        return display != 0 ? new WaylandConnection(display) : throw new InvalidOperationException($"wl_display_connect_to_fd({fd}) failed.");
    }

    /// <summary>Native <c>wl_display*</c> pointer (for <see cref="PlatformSurface"/> with <see cref="SurfaceKind.WaylandSurface"/>).</summary>
    public nint WlDisplay => _display;
    public int DisplayFd { get; }
    /// <summary>True while the connection has not been disposed and has no fatal display error.</summary>
    public bool IsConnected => !_disposed && _display != 0 && WaylandNative.wl_display_get_error(_display) == 0;
    public WaylandGlobals Globals { get; }
    public WaylandDisplayRegistry Displays { get; } = new();
    /// <summary>Input serial tracker shared by windows, popups, clipboard, DnD, and activation.</summary>
    public WaylandSerialTracker Serials { get; } = new();
    /// <summary>Count of <c>xdg_wm_base.ping</c> events answered with <c>pong</c>.</summary>
    public int PingCount => Volatile.Read(ref _pingCount);

    public PlatformSurface CreatePlatformSurface(nint wlSurfaceHandle)
    {
        EnsureOpen();
        return new PlatformSurface(SurfaceKind.WaylandSurface, _display, wlSurfaceHandle);
    }

    public int Flush() { EnsureOpen(); return WaylandNative.wl_display_flush(_display); }
    public int Roundtrip() { EnsureOpen(); return WaylandNative.wl_display_roundtrip(_display); }

    /// <summary>The last fatal errno on the display, or 0 if healthy.</summary>
    public int GetError() => _display == 0 ? -1 : WaylandNative.wl_display_get_error(_display);

    /// <summary>Protocol error details when <see cref="GetError"/> reports <c>EPROTO</c>.</summary>
    public (uint ErrorCode, string? InterfaceName, uint ObjectId)? GetProtocolError()
    {
        if (_display == 0) return null;
        WlInterface* iface = null;
        uint id = 0;
        uint code = WaylandNative.wl_display_get_protocol_error(_display, &iface, &id);
        return iface == null && id == 0 && code == 0 ? null : (code, iface != null ? Utf8Z.Read(iface->Name) : null, id);
    }

    /// <summary>One iteration of the race-free <c>libwayland-client</c> poll pattern: dispatch_pending -&gt; prepare_read -&gt;
    /// flush -&gt; poll(displayFd, wakeFd, repeatTimerFd, timerFd) -&gt; read_events or cancel_read -&gt; dispatch_pending.</summary>
    public WaylandPollEvents PollOnce(int timeoutMs, int wakeFd = -1, int repeatTimerFd = -1, int timerFd = -1)
    {
        if (_disposed || _display == 0) return WaylandPollEvents.Disconnected;

        // 1. Dispatch already-queued events first so we never sleep with pending work, then take the read lock
        //    (prepare_read returns 0 once the queue is empty).
        do
        {
            int dispatched = WaylandNative.wl_display_dispatch_pending(_display);
            if (dispatched < 0) return Lost;
            if (dispatched > 0)
            {
                _ = WaylandNative.wl_display_flush(_display);
                return WaylandPollEvents.Wayland;
            }
        } while (WaylandNative.wl_display_prepare_read(_display) != 0);

        // 2. Flush pending requests. EAGAIN means the socket send buffer is full: also poll for POLLOUT. On EPIPE still poll
        //    and read, so a final wl_display.error message is read.
        bool wantPollOut = false;
        if (WaylandNative.wl_display_flush(_display) < 0)
        {
            int err = WaylandNative.wl_display_get_error(_display) != 0 ? -1 : WaylandLibC.GetErrno();
            wantPollOut = err == WaylandLibC.EAGAIN;
            if (!wantPollOut && err != WaylandLibC.EPIPE)
            {
                WaylandNative.wl_display_cancel_read(_display);
                return Lost;
            }
        }

        // 3. Poll the display, dispatcher and key repeat. Drain consumes any dispatcher deadline after poll.
        LibC.PollFd* fds = stackalloc LibC.PollFd[4];
        fds[0] = new LibC.PollFd { fd = DisplayFd, events = (short)(WaylandLibC.POLLIN | (wantPollOut ? WaylandLibC.POLLOUT : 0)) };
        int nfds = 1, wakeIdx = -1, repeatIdx = -1;
        if (wakeFd >= 0) fds[wakeIdx = nfds++] = new LibC.PollFd { fd = wakeFd, events = WaylandLibC.POLLIN };
        if (repeatTimerFd >= 0) fds[repeatIdx = nfds++] = new LibC.PollFd { fd = repeatTimerFd, events = WaylandLibC.POLLIN };
        if (timerFd >= 0) fds[nfds++] = new LibC.PollFd { fd = timerFd, events = WaylandLibC.POLLIN };
        int polled = LibC.poll(fds, (nuint)nfds, timeoutMs);
        if (polled <= 0)
        {
            WaylandNative.wl_display_cancel_read(_display);
            return polled == 0 || Marshal.GetLastPInvokeError() == WaylandLibC.EINTR ? WaylandPollEvents.None : WaylandPollEvents.Error;
        }

        // 4. Read events if the display fd is ready, errored or hung up; otherwise cancel_read is required.
        var events = WaylandPollEvents.None;
        short wlRevents = fds[0].revents;
        if ((wlRevents & (WaylandLibC.POLLIN | WaylandLibC.POLLERR | WaylandLibC.POLLHUP)) != 0)
        {
            if (WaylandNative.wl_display_read_events(_display) < 0) return Lost;
            events |= WaylandPollEvents.Wayland;
        }
        else WaylandNative.wl_display_cancel_read(_display);
        if ((wlRevents & WaylandLibC.POLLOUT) != 0) _ = WaylandNative.wl_display_flush(_display);
        if (wakeIdx >= 0 && (fds[wakeIdx].revents & WaylandLibC.POLLIN) != 0) events |= WaylandPollEvents.Wake;
        if (repeatIdx >= 0 && (fds[repeatIdx].revents & WaylandLibC.POLLIN) != 0) events |= WaylandPollEvents.RepeatTimer;

        // 5. Dispatch newly queued events and flush any replies they generated.
        if (WaylandNative.wl_display_dispatch_pending(_display) < 0) return events | Lost;
        if ((wlRevents & (WaylandLibC.POLLHUP | WaylandLibC.POLLERR | WaylandLibC.POLLNVAL)) != 0 && WaylandNative.wl_display_get_error(_display) != 0)
            return events | Lost;
        if (WaylandNative.wl_display_get_error(_display) == 0) _ = WaylandNative.wl_display_flush(_display);
        return events;
    }

    void AttachXdgWmBasePingPong(WaylandProxy xdgWmBase) => xdgWmBase.SetListener((proxy, opcode, args) =>
    {
        if (opcode != XdgWmBaseEvt.Ping) return;
        WlArgument pongArg = WlArgument.FromUInt(args.UInt(0));
        proxy.MarshalVoid(XdgWmBaseOp.Pong, new ReadOnlySpan<WlArgument>(&pongArg, 1));
        _ = WaylandNative.wl_display_flush(_display);
        Interlocked.Increment(ref _pingCount);
    });

    /// <summary>Destroys all managed proxies and disconnects the native <c>wl_display*</c>.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { Displays.Dispose(); }
        finally
        {
            try { Globals?.Dispose(); }
            finally
            {
                nint d = _display;
                _display = 0;
                if (d != 0)
                {
                    if (WaylandNative.wl_display_get_error(d) == 0) _ = WaylandNative.wl_display_flush(d);
                    WaylandNative.wl_display_disconnect(d);
                }
            }
        }
    }

    void EnsureOpen() { if (_disposed || _display == 0) throw new ObjectDisposedException(nameof(WaylandConnection)); }
}
