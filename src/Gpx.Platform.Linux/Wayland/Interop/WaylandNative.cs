// Native AOT-safe dynamic bindings for libwayland-client.so.0 and libwayland-cursor.so.0.
// Uses NativeLibrary.TryLoad + NativeLibrary.GetExport into unmanaged[Cdecl] function pointers (zero C variadics,
// zero runtime marshalling, zero reflection, zero SetDllImportResolver conflicts).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Linux.Wayland.Interop;

/// <summary>Fixed-signature P/Invoke surface for <c>libwayland-client</c> and <c>libwayland-cursor</c>.</summary>
internal static unsafe class WaylandNative
{
    public const uint WL_MARSHAL_FLAG_DESTROY = 1u << 0;

    static readonly Lock s_lock = new();
    static bool s_clientTried;
    static nint s_clientLib;
    static bool s_cursorTried;
    static nint s_cursorLib;

    public static string? ClientLoadedFrom { get; private set; }
    public static string? ClientLoadError { get; private set; }
    public static string? CursorLoadedFrom { get; private set; }
    public static string? CursorLoadError { get; private set; }

    // libwayland-client function pointers (all Cdecl, zero variadics)
    static delegate* unmanaged[Cdecl]<byte*, nint> s_wl_display_connect;
    static delegate* unmanaged[Cdecl]<int, nint> s_wl_display_connect_to_fd;
    static delegate* unmanaged[Cdecl]<nint, void> s_wl_display_disconnect;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_get_fd;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_dispatch;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_dispatch_pending;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_prepare_read;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_read_events;
    static delegate* unmanaged[Cdecl]<nint, void> s_wl_display_cancel_read;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_flush;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_roundtrip;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_get_error;
    static delegate* unmanaged[Cdecl]<nint, WlInterface**, uint*, uint> s_wl_display_get_protocol_error;
    static delegate* unmanaged[Cdecl]<nint, uint, WlInterface*, uint, uint, WlArgument*, nint> s_wl_proxy_marshal_array_flags;
    static delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, nint, uint, WlMessage*, WlArgument*, int>, nint, nint, int> s_wl_proxy_add_dispatcher;
    static delegate* unmanaged[Cdecl]<nint, void> s_wl_proxy_destroy;
    static delegate* unmanaged[Cdecl]<nint, uint> s_wl_proxy_get_version;
    static delegate* unmanaged[Cdecl]<nint, uint> s_wl_proxy_get_id;
    static delegate* unmanaged[Cdecl]<nint, nint, void> s_wl_proxy_set_user_data;
    static delegate* unmanaged[Cdecl]<nint, nint> s_wl_proxy_get_user_data;

    // libwayland-cursor function pointers
    static delegate* unmanaged[Cdecl]<byte*, int, nint, nint> s_wl_cursor_theme_load;
    static delegate* unmanaged[Cdecl]<nint, void> s_wl_cursor_theme_destroy;
    static delegate* unmanaged[Cdecl]<nint, byte*, WlCursor*> s_wl_cursor_theme_get_cursor;
    static delegate* unmanaged[Cdecl]<WlCursorImage*, nint> s_wl_cursor_image_get_buffer;

    /// <summary>True when <c>libwayland-client</c> loaded and every required symbol resolved. Safe on any OS.</summary>
    public static bool IsAvailable
    {
        get
        {
            if (!OperatingSystem.IsLinux()) return false;
            if (Volatile.Read(ref s_clientTried)) return Volatile.Read(ref s_clientLib) != 0;
            return EnsureClientLoaded();
        }
    }

    /// <summary>True when <c>libwayland-cursor</c> loaded and every required symbol resolved. Safe on any OS.</summary>
    public static bool IsCursorAvailable
    {
        get
        {
            if (!OperatingSystem.IsLinux()) return false;
            if (Volatile.Read(ref s_cursorTried)) return Volatile.Read(ref s_cursorLib) != 0;
            return EnsureCursorLoaded();
        }
    }

    static bool EnsureClientLoaded()
    {
        lock (s_lock)
        {
            if (s_clientTried) return s_clientLib != 0;
            if (!OperatingSystem.IsLinux())
            {
                ClientLoadError = "Wayland is only available on Linux";
                Volatile.Write(ref s_clientTried, true);
                return false;
            }

            nint lib = TryLoadLibrary("GPX_WAYLAND_CLIENT_LIB", "libwayland-client.so.0", "libwayland-client.so", siblingOf: null, out var from);
            if (lib == 0)
            {
                var env = Environment.GetEnvironmentVariable("GPX_WAYLAND_CLIENT_LIB");
                ClientLoadError = "libwayland-client.so.0 not found" + (string.IsNullOrEmpty(env) ? "" : $" (GPX_WAYLAND_CLIENT_LIB={env} did not load)");
                Volatile.Write(ref s_clientTried, true);
                return false;
            }

            try
            {
                s_wl_display_connect = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(lib, "wl_display_connect");
                s_wl_display_connect_to_fd = (delegate* unmanaged[Cdecl]<int, nint>)NativeLibrary.GetExport(lib, "wl_display_connect_to_fd");
                s_wl_display_disconnect = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "wl_display_disconnect");
                s_wl_display_get_fd = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_get_fd");
                s_wl_display_dispatch = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_dispatch");
                s_wl_display_dispatch_pending = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_dispatch_pending");
                s_wl_display_prepare_read = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_prepare_read");
                s_wl_display_read_events = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_read_events");
                s_wl_display_cancel_read = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "wl_display_cancel_read");
                s_wl_display_flush = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_flush");
                s_wl_display_roundtrip = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_roundtrip");
                s_wl_display_get_error = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_get_error");
                s_wl_display_get_protocol_error = (delegate* unmanaged[Cdecl]<nint, WlInterface**, uint*, uint>)NativeLibrary.GetExport(lib, "wl_display_get_protocol_error");
                s_wl_proxy_marshal_array_flags = (delegate* unmanaged[Cdecl]<nint, uint, WlInterface*, uint, uint, WlArgument*, nint>)NativeLibrary.GetExport(lib, "wl_proxy_marshal_array_flags");
                s_wl_proxy_add_dispatcher = (delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<nint, nint, uint, WlMessage*, WlArgument*, int>, nint, nint, int>)NativeLibrary.GetExport(lib, "wl_proxy_add_dispatcher");
                s_wl_proxy_destroy = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "wl_proxy_destroy");
                s_wl_proxy_get_version = (delegate* unmanaged[Cdecl]<nint, uint>)NativeLibrary.GetExport(lib, "wl_proxy_get_version");
                s_wl_proxy_get_id = (delegate* unmanaged[Cdecl]<nint, uint>)NativeLibrary.GetExport(lib, "wl_proxy_get_id");
                s_wl_proxy_set_user_data = (delegate* unmanaged[Cdecl]<nint, nint, void>)NativeLibrary.GetExport(lib, "wl_proxy_set_user_data");
                s_wl_proxy_get_user_data = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(lib, "wl_proxy_get_user_data");

                ClientLoadedFrom = from;
                ClientLoadError = null;
                Volatile.Write(ref s_clientLib, lib);
                Volatile.Write(ref s_clientTried, true);
                return true;
            }
            catch (EntryPointNotFoundException ex)
            {
                ClientLoadError = $"libwayland-client missing required symbol (requires Wayland >= 1.20): {ex.Message}";
                NativeLibrary.Free(lib);
                Volatile.Write(ref s_clientTried, true);
                return false;
            }
        }
    }

    static bool EnsureCursorLoaded()
    {
        // Try client first so sibling directory lookup works on NixOS.
        _ = IsAvailable;
        lock (s_lock)
        {
            if (s_cursorTried) return s_cursorLib != 0;
            if (!OperatingSystem.IsLinux())
            {
                CursorLoadError = "Wayland is only available on Linux";
                Volatile.Write(ref s_cursorTried, true);
                return false;
            }

            nint lib = TryLoadLibrary("GPX_WAYLAND_CURSOR_LIB", "libwayland-cursor.so.0", "libwayland-cursor.so", ClientLoadedFrom, out var from);
            if (lib == 0)
            {
                var env = Environment.GetEnvironmentVariable("GPX_WAYLAND_CURSOR_LIB");
                CursorLoadError = "libwayland-cursor.so.0 not found" + (string.IsNullOrEmpty(env) ? "" : $" (GPX_WAYLAND_CURSOR_LIB={env} did not load)");
                Volatile.Write(ref s_cursorTried, true);
                return false;
            }

            try
            {
                s_wl_cursor_theme_load = (delegate* unmanaged[Cdecl]<byte*, int, nint, nint>)NativeLibrary.GetExport(lib, "wl_cursor_theme_load");
                s_wl_cursor_theme_destroy = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "wl_cursor_theme_destroy");
                s_wl_cursor_theme_get_cursor = (delegate* unmanaged[Cdecl]<nint, byte*, WlCursor*>)NativeLibrary.GetExport(lib, "wl_cursor_theme_get_cursor");
                s_wl_cursor_image_get_buffer = (delegate* unmanaged[Cdecl]<WlCursorImage*, nint>)NativeLibrary.GetExport(lib, "wl_cursor_image_get_buffer");

                CursorLoadedFrom = from;
                CursorLoadError = null;
                Volatile.Write(ref s_cursorLib, lib);
                Volatile.Write(ref s_cursorTried, true);
                return true;
            }
            catch (EntryPointNotFoundException ex)
            {
                CursorLoadError = $"libwayland-cursor missing required symbol: {ex.Message}";
                NativeLibrary.Free(lib);
                Volatile.Write(ref s_cursorTried, true);
                return false;
            }
        }
    }

    static nint TryLoadLibrary(string envVar, string soname, string unversioned, string? siblingOf, out string? loadedFrom)
    {
        loadedFrom = null;
        var env = Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(env) && NativeLibrary.TryLoad(env, out var envLib))
        {
            loadedFrom = env;
            return envLib;
        }

        if (NativeLibrary.TryLoad(soname, out var stdLib))
        {
            loadedFrom = soname;
            return stdLib;
        }

        if (NativeLibrary.TryLoad(unversioned, out var unvLib))
        {
            loadedFrom = unversioned;
            return unvLib;
        }

        if (!string.IsNullOrEmpty(siblingOf) && Path.IsPathRooted(siblingOf))
        {
            var dir = Path.GetDirectoryName(siblingOf);
            if (!string.IsNullOrEmpty(dir))
            {
                var sibling = Path.Combine(dir, soname);
                if (File.Exists(sibling) && NativeLibrary.TryLoad(sibling, out var sibLib))
                {
                    loadedFrom = sibling;
                    return sibLib;
                }
            }
        }

        // NixOS / standard system fallbacks when LD_LIBRARY_PATH omits wayland.
        ReadOnlySpan<string> staticDirs =
        [
            "/run/current-system/sw/lib",
            "/usr/lib/x86_64-linux-gnu",
            "/usr/lib/aarch64-linux-gnu",
            "/usr/lib64",
            "/usr/lib",
        ];
        foreach (var dir in staticDirs)
        {
            var path = Path.Combine(dir, soname);
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out var lib))
            {
                loadedFrom = path;
                return lib;
            }
        }

        if (Directory.Exists("/nix/store"))
        {
            try
            {
                foreach (var pkgDir in Directory.EnumerateDirectories("/nix/store", "*-wayland-*"))
                {
                    var candidate = Path.Combine(pkgDir, "lib", soname);
                    if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var nixLib))
                    {
                        loadedFrom = candidate;
                        return nixLib;
                    }
                }
            }
            catch
            {
                // Ignore restricted /nix/store permissions.
            }
        }

        return 0;
    }

    static void ThrowIfClientUnavailable()
    {
        if (!IsAvailable)
            throw new DllNotFoundException(ClientLoadError ?? "libwayland-client.so.0 is not available");
    }

    static void ThrowIfCursorUnavailable()
    {
        if (!IsCursorAvailable)
            throw new DllNotFoundException(CursorLoadError ?? "libwayland-cursor.so.0 is not available");
    }

    // ---- libwayland-client wrappers ----

    [SupportedOSPlatform("linux")]
    public static nint wl_display_connect(byte* name)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_connect(name);
    }

    [SupportedOSPlatform("linux")]
    public static nint wl_display_connect_to_fd(int fd)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_connect_to_fd(fd);
    }

    [SupportedOSPlatform("linux")]
    public static void wl_display_disconnect(nint display)
    {
        ThrowIfClientUnavailable();
        s_wl_display_disconnect(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_get_fd(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_get_fd(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_dispatch(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_dispatch(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_dispatch_pending(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_dispatch_pending(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_prepare_read(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_prepare_read(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_read_events(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_read_events(display);
    }

    [SupportedOSPlatform("linux")]
    public static void wl_display_cancel_read(nint display)
    {
        ThrowIfClientUnavailable();
        s_wl_display_cancel_read(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_flush(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_flush(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_roundtrip(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_roundtrip(display);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_display_get_error(nint display)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_get_error(display);
    }

    [SupportedOSPlatform("linux")]
    public static uint wl_display_get_protocol_error(nint display, WlInterface** iface, uint* id)
    {
        ThrowIfClientUnavailable();
        return s_wl_display_get_protocol_error(display, iface, id);
    }

    [SupportedOSPlatform("linux")]
    public static nint wl_proxy_marshal_array_flags(nint proxy, uint opcode, WlInterface* iface, uint version, uint flags, WlArgument* args)
    {
        ThrowIfClientUnavailable();
        return s_wl_proxy_marshal_array_flags(proxy, opcode, iface, version, flags, args);
    }

    [SupportedOSPlatform("linux")]
    public static int wl_proxy_add_dispatcher(
        nint proxy,
        delegate* unmanaged[Cdecl]<nint, nint, uint, WlMessage*, WlArgument*, int> dispatcher,
        nint implementation,
        nint data)
    {
        ThrowIfClientUnavailable();
        return s_wl_proxy_add_dispatcher(proxy, dispatcher, implementation, data);
    }

    [SupportedOSPlatform("linux")]
    public static void wl_proxy_destroy(nint proxy)
    {
        ThrowIfClientUnavailable();
        s_wl_proxy_destroy(proxy);
    }

    [SupportedOSPlatform("linux")]
    public static uint wl_proxy_get_version(nint proxy)
    {
        ThrowIfClientUnavailable();
        return s_wl_proxy_get_version(proxy);
    }

    [SupportedOSPlatform("linux")]
    public static uint wl_proxy_get_id(nint proxy)
    {
        ThrowIfClientUnavailable();
        return s_wl_proxy_get_id(proxy);
    }

    [SupportedOSPlatform("linux")]
    public static void wl_proxy_set_user_data(nint proxy, nint data)
    {
        ThrowIfClientUnavailable();
        s_wl_proxy_set_user_data(proxy, data);
    }

    [SupportedOSPlatform("linux")]
    public static nint wl_proxy_get_user_data(nint proxy)
    {
        ThrowIfClientUnavailable();
        return s_wl_proxy_get_user_data(proxy);
    }

    // ---- libwayland-cursor wrappers ----

    [SupportedOSPlatform("linux")]
    public static nint wl_cursor_theme_load(byte* name, int size, nint shm)
    {
        ThrowIfCursorUnavailable();
        return s_wl_cursor_theme_load(name, size, shm);
    }

    [SupportedOSPlatform("linux")]
    public static void wl_cursor_theme_destroy(nint theme)
    {
        ThrowIfCursorUnavailable();
        s_wl_cursor_theme_destroy(theme);
    }

    [SupportedOSPlatform("linux")]
    public static WlCursor* wl_cursor_theme_get_cursor(nint theme, byte* name)
    {
        ThrowIfCursorUnavailable();
        return s_wl_cursor_theme_get_cursor(theme, name);
    }

    [SupportedOSPlatform("linux")]
    public static nint wl_cursor_image_get_buffer(WlCursorImage* image)
    {
        ThrowIfCursorUnavailable();
        return s_wl_cursor_image_get_buffer(image);
    }
}

/// <summary>Wayland-scoped libc constants and helpers (keeps Interop/Libs.cs untouched).</summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class WaylandLibC
{
    const string Lib = "libc.so.6";

    public const short POLLIN = 0x0001;
    public const short POLLOUT = 0x0004;
    public const short POLLERR = 0x0008;
    public const short POLLHUP = 0x0010;
    public const short POLLNVAL = 0x0020;

    public const int EINTR = 4;
    public const int EAGAIN = 11;
    public const int EPIPE = 32;

    public const int F_GETFD = 1;
    public const int F_SETFD = 2;
    public const int FD_CLOEXEC = 1;

    [LibraryImport(Lib, SetLastError = true)]
    public static partial int fcntl(int fd, int cmd, int arg);

    [LibraryImport(Lib)]
    private static partial int* __errno_location();

    public static int GetErrno()
    {
        try
        {
            int* p = __errno_location();
            return p != null ? *p : 0;
        }
        catch
        {
            return 0;
        }
    }
}
