// Wayland client connection, initial registry roundtrips, automatic xdg_wm_base ping/pong,
// and race-free libwayland-client poll loop (prepare_read -> flush -> poll -> read_events/cancel_read -> dispatch_pending).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Interop;
using Gpx.Platform.Linux.Wayland.Interop;

namespace Gpx.Platform.Linux.Wayland.Core;

/// <summary>Events observed by a single <see cref="WaylandConnection.PollOnce"/> iteration.</summary>
[Flags]
internal enum WaylandPollEvents
{
    None = 0,
    Wayland = 1 << 0,
    Wake = 1 << 1,
    RepeatTimer = 1 << 2,
    Error = 1 << 3,
    Disconnected = 1 << 4,
}

/// <summary>
/// Owns a native <c>wl_display*</c> connection, its <see cref="WaylandGlobals"/>, <see cref="WaylandDisplayRegistry"/>,
/// and <see cref="WaylandSerialTracker"/>. Exposes <see cref="WlDisplay"/> for Vulkan/wgpu surface creation.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed unsafe class WaylandConnection : IDisposable
{
    nint _display;
    bool _disposed;
    int _pingCount;

    WaylandConnection(nint display, bool bindInitialGlobals)
    {
        _display = display;
        DisplayFd = WaylandNative.wl_display_get_fd(display);
        Serials = new WaylandSerialTracker();
        Displays = new WaylandDisplayRegistry();

        try
        {
            WlArgument regArg = WlArgument.FromNewId(0);
            nint regHandle = WaylandNative.wl_proxy_marshal_array_flags(
                display,
                WlDisplayOp.GetRegistry,
                WaylandInterfaces.WlRegistry,
                version: 1,
                flags: 0,
                &regArg);
            if (regHandle == 0)
                throw new InvalidOperationException("wl_display_get_registry failed.");

            var registryProxy = new WaylandProxy(regHandle, WaylandInterfaces.WlRegistry, version: 1, ownsProxy: true);
            Globals = new WaylandGlobals(registryProxy, Displays)
            {
                OnXdgWmBaseBound = AttachXdgWmBasePingPong,
            };

            if (bindInitialGlobals)
            {
                // Roundtrip 1: receive wl_registry.global announcements and bind singletons + wl_outputs.
                if (Roundtrip() < 0)
                    throw new InvalidOperationException($"Initial Wayland wl_display_roundtrip failed (error {GetError()}).");

                // Ensure zxdg_output_v1 is attached even if wl_output arrived before zxdg_output_manager_v1.
                if (Globals.XdgOutputManager is { IsAlive: true } xdgOutMgr)
                    Displays.AttachXdgOutputManager(xdgOutMgr);

                // Roundtrip 2: receive initial wl_output/zxdg_output_v1 geometry/mode/scale/done + seat capabilities.
                if (Roundtrip() < 0)
                    throw new InvalidOperationException($"Secondary Wayland wl_display_roundtrip failed (error {GetError()}).");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Connects to the compositor named by <paramref name="displayName"/> (or <c>WAYLAND_SOCKET</c>/<c>WAYLAND_DISPLAY</c> when null).</summary>
    public static WaylandConnection Connect(string? displayName = null)
    {
        if (!WaylandNative.IsAvailable)
            throw new DllNotFoundException(WaylandNative.ClientLoadError ?? "libwayland-client.so.0 is not available.");

        nint display;
        if (string.IsNullOrEmpty(displayName))
        {
            display = WaylandNative.wl_display_connect(null);
        }
        else
        {
            var z = new Utf8Z(displayName);
            fixed (byte* p = z.Bytes) display = WaylandNative.wl_display_connect(p);
        }

        if (display == 0)
        {
            string envDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") ?? "<unset>";
            string envRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "<unset>";
            throw new InvalidOperationException(
                $"wl_display_connect({displayName ?? "null"}) failed (WAYLAND_DISPLAY={envDisplay}, XDG_RUNTIME_DIR={envRuntime}).");
        }

        return new WaylandConnection(display, bindInitialGlobals: true);
    }

    /// <summary>
    /// Connects to an already-open Wayland socket fd (e.g. from <c>socketpair</c> in tests or <c>WAYLAND_SOCKET</c>).
    /// On success <c>libwayland-client</c> takes ownership of <paramref name="fd"/> and closes it on <see cref="Dispose"/>.
    /// </summary>
    public static WaylandConnection ConnectToFd(int fd)
    {
        if (!WaylandNative.IsAvailable)
            throw new DllNotFoundException(WaylandNative.ClientLoadError ?? "libwayland-client.so.0 is not available.");
        if (fd < 0) throw new ArgumentOutOfRangeException(nameof(fd), "Socket fd must be non-negative.");

        nint display = WaylandNative.wl_display_connect_to_fd(fd);
        if (display == 0)
            throw new InvalidOperationException($"wl_display_connect_to_fd({fd}) failed.");

        return new WaylandConnection(display, bindInitialGlobals: true);
    }

    /// <summary>Native <c>wl_display*</c> pointer (for <see cref="PlatformSurface"/> with <see cref="SurfaceKind.WaylandSurface"/>).</summary>
    public nint WlDisplay => _display;

    /// <summary>Underlying Wayland socket file descriptor returned by <c>wl_display_get_fd</c>.</summary>
    public int DisplayFd { get; }

    /// <summary>True while the connection has not been disposed and has no fatal display error.</summary>
    public bool IsConnected => !_disposed && _display != 0 && WaylandNative.wl_display_get_error(_display) == 0;

    /// <summary>Registry global manager and bound singleton proxies.</summary>
    public WaylandGlobals Globals { get; }

    /// <summary>Output/display registry backed by <c>wl_output</c> and optional <c>zxdg_output_v1</c>.</summary>
    public WaylandDisplayRegistry Displays { get; }

    /// <summary>Input serial tracker shared by windows, popups, clipboard, DnD, and activation.</summary>
    public WaylandSerialTracker Serials { get; }

    /// <summary>Count of <c>xdg_wm_base.ping</c> events automatically answered with <c>pong</c>.</summary>
    public int PingCount => Volatile.Read(ref _pingCount);

    /// <summary>Optional diagnostic hook invoked after answering an <c>xdg_wm_base.ping</c> serial.</summary>
    public Action<uint>? OnPing { get; set; }

    /// <summary>Builds a <see cref="PlatformSurface"/> for wgpu/Vulkan presentation on this display and a <c>wl_surface*</c>.</summary>
    public PlatformSurface CreatePlatformSurface(nint wlSurfaceHandle)
    {
        EnsureOpen();
        return new PlatformSurface(SurfaceKind.WaylandSurface, _display, wlSurfaceHandle);
    }

    /// <summary>Flushes queued outgoing Wayland requests to the socket.</summary>
    public int Flush()
    {
        EnsureOpen();
        return WaylandNative.wl_display_flush(_display);
    }

    /// <summary>Dispatches already-read pending events without blocking.</summary>
    public int DispatchPending()
    {
        EnsureOpen();
        return WaylandNative.wl_display_dispatch_pending(_display);
    }

    /// <summary>Blocks until the compositor processes all previously sent requests.</summary>
    public int Roundtrip()
    {
        EnsureOpen();
        return WaylandNative.wl_display_roundtrip(_display);
    }

    /// <summary>Returns the last fatal errno on the display, or 0 if healthy.</summary>
    public int GetError() => _display == 0 ? -1 : WaylandNative.wl_display_get_error(_display);

    /// <summary>Returns detailed protocol error information when <see cref="GetError"/> reports <c>EPROTO</c>.</summary>
    public (uint ErrorCode, string? InterfaceName, uint ObjectId)? GetProtocolError()
    {
        if (_display == 0) return null;
        WlInterface* iface = null;
        uint id = 0;
        uint code = WaylandNative.wl_display_get_protocol_error(_display, &iface, &id);
        if (iface == null && id == 0 && code == 0) return null;
        return (code, iface != null ? Utf8Z.Read(iface->Name) : null, id);
    }

    /// <summary>
    /// Executes one iteration of the exact race-free <c>libwayland-client</c> poll pattern:
    /// <c>wl_display_dispatch_pending</c> -&gt; <c>wl_display_prepare_read</c> -&gt; <c>wl_display_flush</c>
    /// -&gt; <c>poll(displayFd, wakeFd, repeatTimerFd)</c> -&gt; <c>wl_display_read_events</c> or
    /// <c>wl_display_cancel_read</c> -&gt; <c>wl_display_dispatch_pending</c>.
    /// </summary>
    public WaylandPollEvents PollOnce(int timeoutMs, int wakeFd = -1, int repeatTimerFd = -1)
    {
        if (_disposed || _display == 0)
            return WaylandPollEvents.Disconnected;

        // 1. Dispatch any already-queued events first so we never sleep with pending work,
        //    then acquire the read lock via wl_display_prepare_read (returns 0 when queue is empty).
        int preDispatched = WaylandNative.wl_display_dispatch_pending(_display);
        if (preDispatched < 0)
            return WaylandPollEvents.Error | WaylandPollEvents.Disconnected;
        if (preDispatched > 0)
        {
            _ = WaylandNative.wl_display_flush(_display);
            return WaylandPollEvents.Wayland;
        }

        while (WaylandNative.wl_display_prepare_read(_display) != 0)
        {
            int n = WaylandNative.wl_display_dispatch_pending(_display);
            if (n < 0)
                return WaylandPollEvents.Error | WaylandPollEvents.Disconnected;
            if (n > 0)
            {
                _ = WaylandNative.wl_display_flush(_display);
                return WaylandPollEvents.Wayland;
            }
        }

        // 2. Flush pending outgoing requests. EAGAIN means socket send buffer is full -> include POLLOUT.
        bool wantPollOut = false;
        if (WaylandNative.wl_display_flush(_display) < 0)
        {
            if (WaylandNative.wl_display_get_error(_display) != 0)
            {
                WaylandNative.wl_display_cancel_read(_display);
                return WaylandPollEvents.Error | WaylandPollEvents.Disconnected;
            }

            int err = WaylandLibC.GetErrno();
            if (err == WaylandLibC.EAGAIN)
            {
                wantPollOut = true;
            }
            else if (err != WaylandLibC.EPIPE)
            {
                WaylandNative.wl_display_cancel_read(_display);
                return WaylandPollEvents.Error | WaylandPollEvents.Disconnected;
            }
            // On EPIPE: still poll/read so any final wl_display.error protocol message is read.
        }

        // 3. Poll Wayland display fd + optional dispatcher wakeFd + optional key-repeat timerfd.
        LibC.PollFd* fds = stackalloc LibC.PollFd[3];
        int nfds = 0;
        int wlIdx = nfds++;
        fds[wlIdx] = new LibC.PollFd
        {
            fd = DisplayFd,
            events = (short)(WaylandLibC.POLLIN | (wantPollOut ? WaylandLibC.POLLOUT : 0)),
        };

        int wakeIdx = -1;
        if (wakeFd >= 0)
        {
            wakeIdx = nfds++;
            fds[wakeIdx] = new LibC.PollFd { fd = wakeFd, events = WaylandLibC.POLLIN };
        }

        int repeatIdx = -1;
        if (repeatTimerFd >= 0)
        {
            repeatIdx = nfds++;
            fds[repeatIdx] = new LibC.PollFd { fd = repeatTimerFd, events = WaylandLibC.POLLIN };
        }

        int polled = LibC.poll(fds, (nuint)nfds, timeoutMs);
        if (polled < 0)
        {
            WaylandNative.wl_display_cancel_read(_display);
            int err = Marshal.GetLastPInvokeError();
            return err == WaylandLibC.EINTR ? WaylandPollEvents.None : WaylandPollEvents.Error;
        }

        if (polled == 0)
        {
            WaylandNative.wl_display_cancel_read(_display);
            return WaylandPollEvents.None;
        }

        // 4. Read events if Wayland fd is ready/errored/hung up; otherwise MUST cancel_read.
        WaylandPollEvents events = WaylandPollEvents.None;
        short wlRevents = fds[wlIdx].revents;
        if ((wlRevents & (WaylandLibC.POLLIN | WaylandLibC.POLLERR | WaylandLibC.POLLHUP)) != 0)
        {
            if (WaylandNative.wl_display_read_events(_display) < 0)
                return WaylandPollEvents.Error | WaylandPollEvents.Disconnected;
            events |= WaylandPollEvents.Wayland;
        }
        else
        {
            WaylandNative.wl_display_cancel_read(_display);
        }

        if ((wlRevents & WaylandLibC.POLLOUT) != 0)
            _ = WaylandNative.wl_display_flush(_display);

        if (wakeIdx >= 0 && (fds[wakeIdx].revents & WaylandLibC.POLLIN) != 0)
            events |= WaylandPollEvents.Wake;

        if (repeatIdx >= 0 && (fds[repeatIdx].revents & WaylandLibC.POLLIN) != 0)
            events |= WaylandPollEvents.RepeatTimer;

        // 5. Dispatch newly queued events and flush any replies they generated.
        if (WaylandNative.wl_display_dispatch_pending(_display) < 0)
            return events | WaylandPollEvents.Error | WaylandPollEvents.Disconnected;

        if ((wlRevents & (WaylandLibC.POLLHUP | WaylandLibC.POLLERR | WaylandLibC.POLLNVAL)) != 0 &&
            WaylandNative.wl_display_get_error(_display) != 0)
            return events | WaylandPollEvents.Error | WaylandPollEvents.Disconnected;

        if (WaylandNative.wl_display_get_error(_display) == 0)
            _ = WaylandNative.wl_display_flush(_display);

        return events;
    }

    void AttachXdgWmBasePingPong(WaylandProxy xdgWmBase)
    {
        xdgWmBase.SetListener((proxy, opcode, args) =>
        {
            if (opcode != XdgWmBaseEvt.Ping) return;
            uint serial = args.UInt(0);
            WlArgument pongArg = WlArgument.FromUInt(serial);
            proxy.MarshalVoid(XdgWmBaseOp.Pong, new ReadOnlySpan<WlArgument>(&pongArg, 1));
            _ = WaylandNative.wl_display_flush(_display);
            Interlocked.Increment(ref _pingCount);
            OnPing?.Invoke(serial);
        });
    }

    /// <summary>Destroys all managed proxies and disconnects the native <c>wl_display*</c>.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { Displays?.Dispose(); }
        finally
        {
            try { Globals?.Dispose(); }
            finally
            {
                nint d = _display;
                _display = 0;
                if (d != 0)
                {
                    if (WaylandNative.wl_display_get_error(d) == 0)
                        _ = WaylandNative.wl_display_flush(d);
                    WaylandNative.wl_display_disconnect(d);
                }
            }
        }
    }

    void EnsureOpen()
    {
        if (_disposed || _display == 0)
            throw new ObjectDisposedException(nameof(WaylandConnection));
    }
}
