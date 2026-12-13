// Win32 declarations for the system-integration members (displays, appearance, keyboard layout, shell, DWM title bar).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MONITORINFOEXW
{ public uint cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; public fixed char szDevice[32]; }

// 220 bytes on every arch; only the fields Gpx reads are named.
[StructLayout(LayoutKind.Explicit, Size = 220)]
internal struct DEVMODEW
{
    [FieldOffset(68)] public ushort dmSize;
    [FieldOffset(184)] public uint dmDisplayFrequency;
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class User32
{
    public const uint MONITOR_DEFAULTTONEAREST = 2, MONITOR_DEFAULTTOPRIMARY = 1, MONITORINFOF_PRIMARY = 1,
        ENUM_CURRENT_SETTINGS = 0xFFFFFFFF;
    public const int GWL_STYLE = -16, KL_NAMELENGTH = 9, HTCAPTION = 2, SW_SHOWNORMAL = 1;
    public const uint SWP_NOSIZE = 0x1, SWP_FRAMECHANGED = 0x20, WS_VISIBLE = 0x10000000;

    [LibraryImport("user32.dll")]
    public static partial int EnumDisplayMonitors(nint hdc, RECT* clip, delegate* unmanaged<nint, nint, RECT*, nint, int> proc, nint data);
    [LibraryImport("user32.dll")] public static partial int GetMonitorInfoW(nint monitor, MONITORINFOEXW* info);
    [LibraryImport("user32.dll")] public static partial nint MonitorFromWindow(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] public static partial int EnumDisplaySettingsW(char* device, uint mode, DEVMODEW* devMode);
    [LibraryImport("user32.dll")] public static partial int GetKeyboardLayoutNameW(char* id);
    [LibraryImport("user32.dll")] public static partial nint GetWindowLongPtrW(nint hwnd, int index);
    [LibraryImport("user32.dll")] public static partial nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    public const uint MF_BYCOMMAND = 0, MF_ENABLED = 0, MF_GRAYED = 1;
    [LibraryImport("user32.dll")] public static partial int GetMenuItemCount(nint menu);
    [LibraryImport("user32.dll")] public static partial uint GetMenuItemID(nint menu, int pos);
    [LibraryImport("user32.dll")] public static partial int EnableMenuItem(nint menu, uint id, uint flags);
    [LibraryImport("user32.dll")] public static partial uint GetMenuState(nint menu, uint id, uint flags);
    [LibraryImport("user32.dll")] public static partial nint GetSubMenu(nint menu, int pos);
    [LibraryImport("user32.dll")] public static partial nint GetMenu(nint hwnd);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Shcore
{
    public const int MDT_EFFECTIVE_DPI = 0;
    [LibraryImport("shcore.dll")] public static partial int GetDpiForMonitor(nint monitor, int type, uint* dpiX, uint* dpiY);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Shell32
{
    [LibraryImport("shell32.dll")] public static partial int SHGetPropertyStoreForWindow(nint hwnd, Guid* iid, void** propertyStore);
    // The taskbar groups windows by this id.
    public static readonly PROPERTYKEY PKEY_AppUserModel_ID = new() { fmtid = new Guid("9f4c2855-9f79-4b39-a8d0-e1d42de1d5f3"), pid = 5 };
    [LibraryImport("shell32.dll")] public static partial nint ShellExecuteW(nint hwnd, char* operation, char* file, char* parameters, char* directory, int show);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Advapi32
{
    public static readonly nint HKEY_CURRENT_USER = unchecked((nint)(int)0x80000001), HKEY_LOCAL_MACHINE = unchecked((nint)(int)0x80000002);
    public const uint RRF_RT_REG_SZ = 0x2, RRF_RT_REG_DWORD = 0x10;
    public const uint KEY_NOTIFY = 0x0010, REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;
    [LibraryImport("advapi32.dll")]
    public static partial int RegGetValueW(nint key, char* subKey, char* value, uint flags, uint* type, void* data, uint* size);
    [LibraryImport("advapi32.dll")]
    public static partial int RegOpenKeyExW(nint key, char* subKey, uint options, uint samDesired, nint* result);
    [LibraryImport("advapi32.dll")]
    public static partial int RegNotifyChangeKeyValue(nint key, int watchSubtree, uint notifyFilter, nint hEvent, int asynchronous);
    [LibraryImport("advapi32.dll")]
    public static partial int RegCloseKey(nint key);

    // Null when the key or value is missing (read-only, no key is created).
    public static uint? ReadDword(nint root, string subKey, string value)
    {
        uint data = 0, size = 4;
        fixed (char* k = subKey) fixed (char* v = value)
            return RegGetValueW(root, k, v, RRF_RT_REG_DWORD, null, &data, &size) == 0 ? data : null;
    }

    public static string? ReadString(nint root, string subKey, string value)
    {
        char* buf = stackalloc char[260];
        uint size = 260 * sizeof(char);
        fixed (char* k = subKey) fixed (char* v = value)
            if (RegGetValueW(root, k, v, RRF_RT_REG_SZ, null, buf, &size) != 0) return null;
        return new string(buf, 0, Math.Max(0, (int)(size / sizeof(char)) - 1));
    }
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Dwmapi
{
    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    [LibraryImport("dwmapi.dll")] public static partial int DwmSetWindowAttribute(nint hwnd, uint attribute, void* value, uint size);
    [LibraryImport("dwmapi.dll")] public static partial int DwmFlush();
}

internal struct PROPERTYKEY { public Guid fmtid; public uint pid; }

// Only VT_EMPTY and VT_LPWSTR are used; 24 bytes on x64 like the SDK's union.
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PROPVARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public nint pointer;
    public const ushort VT_EMPTY = 0, VT_LPWSTR = 31;
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class PropSys
{
    static void** V(void* p) => *(void***)p;
    [LibraryImport("ole32.dll")] public static partial int PropVariantClear(PROPVARIANT* pv);

    // null clears it.
    public static int SetAppUserModelId(nint hwnd, string? id)
    {
        Unk* store = null; var iid = Iid.IID_IPropertyStore;
        int hr = Shell32.SHGetPropertyStoreForWindow(hwnd, &iid, (void**)&store);
        if (hr < 0) return hr;
        try
        {
            var key = Shell32.PKEY_AppUserModel_ID;
            fixed (char* s = id)
            {
                var v = new PROPVARIANT { vt = id is null ? PROPVARIANT.VT_EMPTY : PROPVARIANT.VT_LPWSTR, pointer = (nint)s };
                hr = ((delegate* unmanaged[Stdcall]<Unk*, PROPERTYKEY*, PROPVARIANT*, int>)V(store)[Vt.IPropertyStore.SetValue])(store, &key, &v);
            }
            if (hr >= 0) hr = ((delegate* unmanaged[Stdcall]<Unk*, int>)V(store)[Vt.IPropertyStore.Commit])(store);
            return hr;
        }
        finally { Com.Release(store); }
    }

    public static string? GetAppUserModelId(nint hwnd)
    {
        Unk* store = null; var iid = Iid.IID_IPropertyStore;
        if (Shell32.SHGetPropertyStoreForWindow(hwnd, &iid, (void**)&store) < 0) return null;
        try
        {
            var key = Shell32.PKEY_AppUserModel_ID;
            PROPVARIANT v = default;
            if (((delegate* unmanaged[Stdcall]<Unk*, PROPERTYKEY*, PROPVARIANT*, int>)V(store)[Vt.IPropertyStore.GetValue])(store, &key, &v) < 0) return null;
            try { return v.vt == PROPVARIANT.VT_LPWSTR && v.pointer != 0 ? new string((char*)v.pointer) : null; }
            finally { PropVariantClear(&v); }
        }
        finally { Com.Release(store); }
    }
}
