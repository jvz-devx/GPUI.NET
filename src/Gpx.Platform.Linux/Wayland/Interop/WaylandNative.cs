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
    static bool s_clientTried, s_cursorTried;
    static nint s_clientLib, s_cursorLib;

    public static string? ClientLoadedFrom { get; private set; }
    public static string? ClientLoadError { get; private set; }
    public static string? CursorLoadError { get; private set; }

    // libwayland-client function pointers (all Cdecl, zero variadics)
    static delegate* unmanaged[Cdecl]<byte*, nint> s_wl_display_connect;
    static delegate* unmanaged[Cdecl]<int, nint> s_wl_display_connect_to_fd;
    static delegate* unmanaged[Cdecl]<nint, void> s_wl_display_disconnect;
    static delegate* unmanaged[Cdecl]<nint, int> s_wl_display_get_fd;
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
    static delegate* unmanaged[Cdecl]<nint, uint> s_wl_proxy_get_id;
    static delegate* unmanaged[Cdecl]<nint, nint, void> s_wl_proxy_set_user_data;
    static delegate* unmanaged[Cdecl]<nint, nint> s_wl_proxy_get_user_data;

    // libwayland-cursor function pointers
    static delegate* unmanaged[Cdecl]<byte*, int, nint, nint> s_wl_cursor_theme_load;
    static delegate* unmanaged[Cdecl]<nint, void> s_wl_cursor_theme_destroy;
    static delegate* unmanaged[Cdecl]<nint, byte*, WlCursor*> s_wl_cursor_theme_get_cursor;
    static delegate* unmanaged[Cdecl]<WlCursorImage*, nint> s_wl_cursor_image_get_buffer;

    /// <summary>True when <c>libwayland-client</c> loaded and every required symbol resolved. Safe on any OS.</summary>
    public static bool IsAvailable => OperatingSystem.IsLinux()
        && (Volatile.Read(ref s_clientTried) ? Volatile.Read(ref s_clientLib) != 0 : EnsureClientLoaded());

    /// <summary>True when <c>libwayland-cursor</c> loaded and every required symbol resolved. Safe on any OS.</summary>
    public static bool IsCursorAvailable => OperatingSystem.IsLinux()
        && (Volatile.Read(ref s_cursorTried) ? Volatile.Read(ref s_cursorLib) != 0 : EnsureCursorLoaded());

    static bool EnsureClientLoaded()
    {
        lock (s_lock)
        {
            if (s_clientTried) return s_clientLib != 0;
            nint lib = Load("GPX_WAYLAND_CLIENT_LIB", "libwayland-client.so.0", "libwayland-client.so", null, out var from, out string? error);
            if (lib != 0)
            {
                try
                {
                    s_wl_display_connect = (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(lib, "wl_display_connect");
                    s_wl_display_connect_to_fd = (delegate* unmanaged[Cdecl]<int, nint>)NativeLibrary.GetExport(lib, "wl_display_connect_to_fd");
                    s_wl_display_disconnect = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "wl_display_disconnect");
                    s_wl_display_get_fd = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(lib, "wl_display_get_fd");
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
                    s_wl_proxy_get_id = (delegate* unmanaged[Cdecl]<nint, uint>)NativeLibrary.GetExport(lib, "wl_proxy_get_id");
                    s_wl_proxy_set_user_data = (delegate* unmanaged[Cdecl]<nint, nint, void>)NativeLibrary.GetExport(lib, "wl_proxy_set_user_data");
                    s_wl_proxy_get_user_data = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(lib, "wl_proxy_get_user_data");
                    ClientLoadedFrom = from;
                    Volatile.Write(ref s_clientLib, lib);
                }
                catch (EntryPointNotFoundException ex)
                {
                    error = $"libwayland-client missing required symbol (requires Wayland >= 1.20): {ex.Message}";
                    NativeLibrary.Free(lib);
                }
            }
            ClientLoadError = error;
            Volatile.Write(ref s_clientTried, true);
            return s_clientLib != 0;
        }
    }

    static bool EnsureCursorLoaded()
    {
        // Try client first so sibling directory lookup works on NixOS.
        _ = IsAvailable;
        lock (s_lock)
        {
            if (s_cursorTried) return s_cursorLib != 0;
            nint lib = Load("GPX_WAYLAND_CURSOR_LIB", "libwayland-cursor.so.0", "libwayland-cursor.so", ClientLoadedFrom, out _, out string? error);
            if (lib != 0)
            {
                try
                {
                    s_wl_cursor_theme_load = (delegate* unmanaged[Cdecl]<byte*, int, nint, nint>)NativeLibrary.GetExport(lib, "wl_cursor_theme_load");
                    s_wl_cursor_theme_destroy = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(lib, "wl_cursor_theme_destroy");
                    s_wl_cursor_theme_get_cursor = (delegate* unmanaged[Cdecl]<nint, byte*, WlCursor*>)NativeLibrary.GetExport(lib, "wl_cursor_theme_get_cursor");
                    s_wl_cursor_image_get_buffer = (delegate* unmanaged[Cdecl]<WlCursorImage*, nint>)NativeLibrary.GetExport(lib, "wl_cursor_image_get_buffer");
                    Volatile.Write(ref s_cursorLib, lib);
                }
                catch (EntryPointNotFoundException ex)
                {
                    error = $"libwayland-cursor missing required symbol: {ex.Message}";
                    NativeLibrary.Free(lib);
                }
            }
            CursorLoadError = error;
            Volatile.Write(ref s_cursorTried, true);
            return s_cursorLib != 0;
        }
    }

    static nint Load(string envVar, string soname, string unversioned, string? siblingOf, out string? loadedFrom, out string? error)
    {
        var env = Environment.GetEnvironmentVariable(envVar);
        foreach (var candidate in Candidates(env, soname, unversioned, siblingOf))
        {
            if (NativeLibrary.TryLoad(candidate, out var lib))
            {
                (loadedFrom, error) = (candidate, null);
                return lib;
            }
        }
        loadedFrom = null;
        error = soname + " not found" + (string.IsNullOrEmpty(env) ? "" : $" ({envVar}={env} did not load)");
        return 0;
    }

    // The override, the sonames, a sibling of an already loaded library, then NixOS and standard system directories for when
    // LD_LIBRARY_PATH omits wayland. Absolute candidates are tried only when the file exists.
    static IEnumerable<string> Candidates(string? env, string soname, string unversioned, string? siblingOf)
    {
        if (!string.IsNullOrWhiteSpace(env)) yield return env;
        yield return soname;
        yield return unversioned;
        var paths = new List<string>();
        if (Path.IsPathRooted(siblingOf) && Path.GetDirectoryName(siblingOf) is { Length: > 0 } dir) paths.Add(Path.Combine(dir, soname));
        foreach (var system in new[] { "/run/current-system/sw/lib", "/usr/lib/x86_64-linux-gnu", "/usr/lib/aarch64-linux-gnu", "/usr/lib64", "/usr/lib" })
            paths.Add(Path.Combine(system, soname));
        foreach (var path in paths)
            if (File.Exists(path)) yield return path;
        if (!Directory.Exists("/nix/store")) yield break;
        var store = new List<string>();
        try { store.AddRange(Directory.EnumerateDirectories("/nix/store", "*-wayland-*").Select(pkg => Path.Combine(pkg, "lib", soname)).Where(File.Exists)); }
        catch { } // restricted /nix/store permissions
        foreach (var path in store) yield return path;
    }

    static void Client() { if (!IsAvailable) throw new DllNotFoundException(ClientLoadError ?? "libwayland-client.so.0 is not available"); }
    static void Cursor() { if (!IsCursorAvailable) throw new DllNotFoundException(CursorLoadError ?? "libwayland-cursor.so.0 is not available"); }

    // ---- libwayland-client wrappers ----
    [SupportedOSPlatform("linux")] public static nint wl_display_connect(byte* name) { Client(); return s_wl_display_connect(name); }
    [SupportedOSPlatform("linux")] public static nint wl_display_connect_to_fd(int fd) { Client(); return s_wl_display_connect_to_fd(fd); }
    [SupportedOSPlatform("linux")] public static void wl_display_disconnect(nint display) { Client(); s_wl_display_disconnect(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_get_fd(nint display) { Client(); return s_wl_display_get_fd(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_dispatch_pending(nint display) { Client(); return s_wl_display_dispatch_pending(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_prepare_read(nint display) { Client(); return s_wl_display_prepare_read(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_read_events(nint display) { Client(); return s_wl_display_read_events(display); }
    [SupportedOSPlatform("linux")] public static void wl_display_cancel_read(nint display) { Client(); s_wl_display_cancel_read(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_flush(nint display) { Client(); return s_wl_display_flush(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_roundtrip(nint display) { Client(); return s_wl_display_roundtrip(display); }
    [SupportedOSPlatform("linux")] public static int wl_display_get_error(nint display) { Client(); return s_wl_display_get_error(display); }

    [SupportedOSPlatform("linux")]
    public static uint wl_display_get_protocol_error(nint display, WlInterface** iface, uint* id) { Client(); return s_wl_display_get_protocol_error(display, iface, id); }

    [SupportedOSPlatform("linux")]
    public static nint wl_proxy_marshal_array_flags(nint proxy, uint opcode, WlInterface* iface, uint version, uint flags, WlArgument* args)
    { Client(); return s_wl_proxy_marshal_array_flags(proxy, opcode, iface, version, flags, args); }

    [SupportedOSPlatform("linux")]
    public static int wl_proxy_add_dispatcher(nint proxy, delegate* unmanaged[Cdecl]<nint, nint, uint, WlMessage*, WlArgument*, int> dispatcher,
        nint implementation, nint data) { Client(); return s_wl_proxy_add_dispatcher(proxy, dispatcher, implementation, data); }

    [SupportedOSPlatform("linux")] public static void wl_proxy_destroy(nint proxy) { Client(); s_wl_proxy_destroy(proxy); }
    [SupportedOSPlatform("linux")] public static uint wl_proxy_get_id(nint proxy) { Client(); return s_wl_proxy_get_id(proxy); }
    [SupportedOSPlatform("linux")] public static void wl_proxy_set_user_data(nint proxy, nint data) { Client(); s_wl_proxy_set_user_data(proxy, data); }
    [SupportedOSPlatform("linux")] public static nint wl_proxy_get_user_data(nint proxy) { Client(); return s_wl_proxy_get_user_data(proxy); }

    // ---- libwayland-cursor wrappers ----
    [SupportedOSPlatform("linux")] public static nint wl_cursor_theme_load(byte* name, int size, nint shm) { Cursor(); return s_wl_cursor_theme_load(name, size, shm); }
    [SupportedOSPlatform("linux")] public static void wl_cursor_theme_destroy(nint theme) { Cursor(); s_wl_cursor_theme_destroy(theme); }
    [SupportedOSPlatform("linux")] public static WlCursor* wl_cursor_theme_get_cursor(nint theme, byte* name) { Cursor(); return s_wl_cursor_theme_get_cursor(theme, name); }
    [SupportedOSPlatform("linux")] public static nint wl_cursor_image_get_buffer(WlCursorImage* image) { Cursor(); return s_wl_cursor_image_get_buffer(image); }
}

/// <summary>Wayland-scoped libc constants and helpers.</summary>
[SupportedOSPlatform("linux")]
internal static unsafe partial class WaylandLibC
{
    const string Lib = "libc.so.6";

    public const short POLLIN = 0x0001, POLLOUT = 0x0004, POLLERR = 0x0008, POLLHUP = 0x0010, POLLNVAL = 0x0020;
    public const int EINTR = 4, EAGAIN = 11, EPIPE = 32;
    public const int F_GETFD = 1, F_SETFD = 2, FD_CLOEXEC = 1;

    [LibraryImport(Lib, SetLastError = true)] public static partial int fcntl(int fd, int cmd, int arg);
    [LibraryImport(Lib)] private static partial int* __errno_location();

    public static int GetErrno()
    {
        try { int* p = __errno_location(); return p != null ? *p : 0; }
        catch { return 0; }
    }
}
