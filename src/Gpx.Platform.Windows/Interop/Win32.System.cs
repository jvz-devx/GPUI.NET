// Win32 declarations for lane W4: the hidden top-level broadcast window (WM_DISPLAYCHANGE), the typed clipboard (registered formats,
// enumeration, sequence number) and the private window station the clipboard round-trip test runs in (x64 layouts).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[SupportedOSPlatform("windows")]
internal static unsafe partial class User32
{
    public const uint WM_DISPLAYCHANGE = 0x007E;
    public const uint WS_EX_TOOLWINDOW = 0x00000080;
    public const int GWL_EXSTYLE = -20;
    public const int SW_SHOWDEFAULT = 10;
    public const uint GA_PARENT = 1;
    public const uint CF_DIB = 8, CF_HDROP = 15;
    public const int UOI_NAME = 2;
    public const uint CWF_CREATE_ONLY = 1;
    public const uint WINSTA_ALL_ACCESS = 0x037F, DESKTOP_ALL_ACCESS = 0x01FF | 0x000F0000;

    [LibraryImport("user32.dll")] public static partial int IsWindowVisible(nint hwnd);
    [LibraryImport("user32.dll")] public static partial nint GetAncestor(nint hwnd, uint flags);
    [LibraryImport("user32.dll")] public static partial nint GetDesktopWindow();
    [LibraryImport("user32.dll")] public static partial int EnumThreadWindows(uint threadId, delegate* unmanaged<nint, nint, int> callback, nint data);
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint hwnd, uint* processId);

    [LibraryImport("user32.dll", SetLastError = true)] public static partial uint RegisterClipboardFormatW(char* name);
    [LibraryImport("user32.dll")] public static partial int GetClipboardFormatNameW(uint format, char* name, int max);
    [LibraryImport("user32.dll")] public static partial int CountClipboardFormats();
    [LibraryImport("user32.dll")] public static partial uint EnumClipboardFormats(uint format);
    [LibraryImport("user32.dll")] public static partial uint GetClipboardSequenceNumber();
    [LibraryImport("user32.dll")] public static partial nint GetClipboardOwner();

    [LibraryImport("user32.dll", SetLastError = true)] public static partial nint CreateWindowStationW(char* name, uint flags, uint access, void* security);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial int SetProcessWindowStation(nint winsta);
    [LibraryImport("user32.dll")] public static partial int CloseWindowStation(nint winsta);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial nint CreateDesktopW(char* name, char* device, void* devmode, uint flags, uint access, void* security);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial int SetThreadDesktop(nint desktop);
    [LibraryImport("user32.dll")] public static partial nint GetThreadDesktop(uint threadId);
    [LibraryImport("user32.dll")] public static partial int CloseDesktop(nint desktop);

    /// <summary>The name of a window station or desktop handle (GetUserObjectInformationW UOI_NAME), or null.</summary>
    public static string? ObjectName(nint obj)
    {
        char* buf = stackalloc char[256];
        uint needed = 0;
        return obj != 0 && GetUserObjectInformationW(obj, UOI_NAME, buf, 512, &needed) != 0 ? new string(buf) : null;
    }
}
