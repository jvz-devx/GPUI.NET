// Win32 user32/kernel32/imm32/dwmapi declarations for the window, input, clipboard and menu layer (x64 layouts).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct POINT { public int x, y; }

/// <summary>WINDOWPLACEMENT (44 bytes). rcNormalPosition is in workspace coordinates (relative to the monitor's work area).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WINDOWPLACEMENT { public uint length, flags, showCmd; public POINT ptMinPosition, ptMaxPosition; public RECT rcNormalPosition; }

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public nint hwnd;
    public uint message;
    public nuint wParam;
    public nint lParam;
    public uint time;
    public POINT pt;
    public uint lPrivate;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WNDCLASSEXW
{
    public uint cbSize, style;
    public delegate* unmanaged<nint, uint, nuint, nint, nint> lpfnWndProc;
    public int cbClsExtra, cbWndExtra;
    public nint hInstance, hIcon, hCursor, hbrBackground;
    public char* lpszMenuName, lpszClassName;
    public nint hIconSm;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

[StructLayout(LayoutKind.Sequential)]
internal struct TRACKMOUSEEVENT { public uint cbSize, dwFlags; public nint hwndTrack; public uint dwHoverTime; }

[StructLayout(LayoutKind.Sequential)]
internal struct COMPOSITIONFORM { public uint dwStyle; public POINT ptCurrentPos; public RECT rcArea; }

[StructLayout(LayoutKind.Sequential)]
internal struct CANDIDATEFORM { public uint dwIndex, dwStyle; public POINT ptCurrentPos; public RECT rcArea; }

internal static class WM
{
    public const uint CREATE = 0x0001, DESTROY = 0x0002, SIZE = 0x0005, ACTIVATE = 0x0006, SETFOCUS = 0x0007, KILLFOCUS = 0x0008,
        PAINT = 0x000F, CLOSE = 0x0010, QUIT = 0x0012, ERASEBKGND = 0x0014, SETCURSOR = 0x0020, GETMINMAXINFO = 0x0024,
        KEYDOWN = 0x0100, KEYUP = 0x0101, CHAR = 0x0102, SYSKEYDOWN = 0x0104, SYSKEYUP = 0x0105, SYSCHAR = 0x0106,
        IME_STARTCOMPOSITION = 0x010D, IME_ENDCOMPOSITION = 0x010E, IME_COMPOSITION = 0x010F, COMMAND = 0x0111,
        MOUSEMOVE = 0x0200, LBUTTONDOWN = 0x0201, LBUTTONUP = 0x0202, LBUTTONDBLCLK = 0x0203, RBUTTONDOWN = 0x0204, RBUTTONUP = 0x0205,
        MBUTTONDOWN = 0x0207, MBUTTONUP = 0x0208, MOUSEWHEEL = 0x020A, XBUTTONDOWN = 0x020B, XBUTTONUP = 0x020C, MOUSEHWHEEL = 0x020E,
        MOUSELEAVE = 0x02A3, DPICHANGED = 0x02E0, APP = 0x8000,
        SETTINGCHANGE = 0x001A, INPUTLANGCHANGE = 0x0051, NCLBUTTONDOWN = 0x00A1, INITMENUPOPUP = 0x0117, MOVE = 0x0003, DROPFILES = 0x0233;
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class User32
{
    public const int SW_SHOW = 5, SW_SHOWNA = 8, SW_HIDE = 0, SW_MINIMIZE = 6, SW_MAXIMIZE = 3, SW_RESTORE = 9;
    public const uint WS_OVERLAPPEDWINDOW = 0x00CF0000, WS_POPUP = 0x80000000, WS_THICKFRAME = 0x00040000, WS_MAXIMIZEBOX = 0x00010000,
        WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_MINIMIZEBOX = 0x00020000;
    public const uint WS_EX_NOREDIRECTIONBITMAP = 0x00200000, WS_EX_APPWINDOW = 0x00040000;
    public const uint CS_HREDRAW = 2, CS_VREDRAW = 1;
    public const int CW_USEDEFAULT = unchecked((int)0x80000000);
    public const nint HWND_MESSAGE = -3;
    public const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOMOVE = 0x2;
    public const nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;
    public const uint TME_LEAVE = 2;
    public const uint PM_REMOVE = 1;
    public const uint MF_STRING = 0, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    public const uint CF_UNICODETEXT = 13;
    public const int SM_CXDOUBLECLK = 36, SM_CYDOUBLECLK = 37;
    public const uint SPI_GETWHEELSCROLLLINES = 0x0068;
    public const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_CAPITAL = 0x14;
    public const int HTCLIENT = 1;
    public const int IDC_ARROW = 32512, IDC_IBEAM = 32513, IDC_HAND = 32649, IDC_SIZEWE = 32644, IDC_SIZENS = 32645, IDC_NO = 32648, IDC_SIZEALL = 32646,
        IDC_CROSS = 32515, IDC_SIZENWSE = 32642, IDC_SIZENESW = 32643;

    [LibraryImport("user32.dll", SetLastError = true)] public static partial ushort RegisterClassExW(WNDCLASSEXW* wc);
    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint CreateWindowExW(uint exStyle, char* className, char* windowName, uint style, int x, int y, int w, int h,
        nint parent, nint menu, nint instance, void* param);
    [LibraryImport("user32.dll")] public static partial nint DefWindowProcW(nint hwnd, uint msg, nuint w, nint l);
    [LibraryImport("user32.dll")] public static partial int DestroyWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ShowWindow(nint hwnd, int cmd);
    [LibraryImport("user32.dll")] public static partial int GetMessageW(MSG* msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] public static partial int PeekMessageW(MSG* msg, nint hwnd, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] public static partial int TranslateMessage(MSG* msg);
    [LibraryImport("user32.dll")] public static partial nint DispatchMessageW(MSG* msg);
    [LibraryImport("user32.dll")] public static partial int PostMessageW(nint hwnd, uint msg, nuint w, nint l);
    [LibraryImport("user32.dll")] public static partial int MessageBeep(uint type);
    [LibraryImport("user32.dll")] public static partial int IsWindowEnabled(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int GetWindowPlacement(nint hwnd, WINDOWPLACEMENT* placement);
    [LibraryImport("user32.dll")] public static partial int GetWindowTextW(nint hwnd, char* text, int max);
    [LibraryImport("user32.dll")] public static partial nint SendMessageW(nint hwnd, uint msg, nuint w, nint l);
    [LibraryImport("user32.dll")] public static partial void PostQuitMessage(int code);
    [LibraryImport("user32.dll")] public static partial int SetWindowTextW(nint hwnd, char* text);
    [LibraryImport("user32.dll")] public static partial int GetClientRect(nint hwnd, RECT* r);
    [LibraryImport("user32.dll")] public static partial int GetWindowRect(nint hwnd, RECT* r);
    [LibraryImport("user32.dll")] public static partial int SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [LibraryImport("user32.dll")] public static partial int AdjustWindowRectExForDpi(RECT* r, uint style, int menu, uint exStyle, uint dpi);
    [LibraryImport("user32.dll")] public static partial uint GetDpiForWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial uint GetDpiForSystem();
    [LibraryImport("user32.dll")] public static partial int SetProcessDpiAwarenessContext(nint ctx);
    [LibraryImport("user32.dll")] public static partial nint LoadCursorW(nint instance, nint name);
    [LibraryImport("user32.dll")] public static partial nint SetCursor(nint cursor);
    [LibraryImport("user32.dll")] public static partial short GetKeyState(int vk);
    [LibraryImport("user32.dll")] public static partial int GetKeyboardState(byte* state);
    [LibraryImport("user32.dll")] public static partial int ToUnicode(uint vk, uint scan, byte* state, char* buf, int size, uint flags);
    [LibraryImport("user32.dll")] public static partial uint MapVirtualKeyW(uint code, uint mapType);
    [LibraryImport("user32.dll")] public static partial uint GetDoubleClickTime();
    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] public static partial int SystemParametersInfoW(uint action, uint param, void* pv, uint winIni);
    [LibraryImport("user32.dll")] public static partial int TrackMouseEvent(TRACKMOUSEEVENT* e);
    [LibraryImport("user32.dll")] public static partial nint SetCapture(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ReleaseCapture();
    [LibraryImport("user32.dll")] public static partial int SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial nint SetFocus(nint hwnd);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] public static partial int IsIconic(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int IsZoomed(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ClientToScreen(nint hwnd, POINT* p);
    [LibraryImport("user32.dll")] public static partial int ScreenToClient(nint hwnd, POINT* p);
    [LibraryImport("user32.dll")] public static partial int IsWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial nint GetProcessWindowStation();
    [LibraryImport("user32.dll")] public static partial int GetUserObjectInformationW(nint obj, int index, void* info, uint length, uint* needed);
    [LibraryImport("user32.dll")] public static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint ms, uint wakeMask, uint flags);
    [LibraryImport("user32.dll")] public static partial int ValidateRect(nint hwnd, RECT* r);
    [LibraryImport("user32.dll")] public static partial int InvalidateRect(nint hwnd, RECT* r, int erase);
    [LibraryImport("user32.dll", SetLastError = true)] public static partial int OpenClipboard(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int CloseClipboard();
    [LibraryImport("user32.dll")] public static partial int EmptyClipboard();
    [LibraryImport("user32.dll")] public static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")] public static partial nint SetClipboardData(uint format, nint mem);
    [LibraryImport("user32.dll")] public static partial int IsClipboardFormatAvailable(uint format);
    [LibraryImport("user32.dll")] public static partial nint CreateMenu();
    [LibraryImport("user32.dll")] public static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] public static partial int AppendMenuW(nint menu, uint flags, nuint id, char* item);
    [LibraryImport("user32.dll")] public static partial int SetMenu(nint hwnd, nint menu);
    [LibraryImport("user32.dll")] public static partial int DestroyMenu(nint menu);
    [LibraryImport("user32.dll")] public static partial int DrawMenuBar(nint hwnd);
}

[StructLayout(LayoutKind.Sequential)]
internal struct USEROBJECTFLAGS { public int fInherit, fReserved; public uint dwFlags; }

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
{
    public uint biSize;
    public int biWidth, biHeight;
    public ushort biPlanes, biBitCount;
    public uint biCompression, biSizeImage;
    public int biXPelsPerMeter, biYPelsPerMeter;
    public uint biClrUsed, biClrImportant;
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Gdi32
{
    public const uint DIB_RGB_COLORS = 0, SRCCOPY = 0x00CC0020, BI_RGB = 0;
    [LibraryImport("gdi32.dll")]
    public static partial int StretchDIBits(nint hdc, int xDest, int yDest, int wDest, int hDest, int xSrc, int ySrc, int wSrc, int hSrc,
        void* bits, BITMAPINFOHEADER* info, uint usage, uint rop);
    [LibraryImport("user32.dll")] public static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint hwnd, nint hdc);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Kernel32
{
    public const uint GMEM_MOVEABLE = 2;
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial nint GetModuleHandleW(string? name);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll")] public static partial int ProcessIdToSessionId(uint pid, uint* session);
    [LibraryImport("kernel32.dll")] public static partial uint WTSGetActiveConsoleSessionId();
    [LibraryImport("kernel32.dll")] public static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")] public static partial void* GlobalLock(nint mem);
    [LibraryImport("kernel32.dll")] public static partial int GlobalUnlock(nint mem);
    [LibraryImport("kernel32.dll")] public static partial nint GlobalFree(nint mem);
    [LibraryImport("kernel32.dll")] public static partial nuint GlobalSize(nint mem);
    [LibraryImport("kernel32.dll")] public static partial int GetSystemPowerStatus(SYSTEM_POWER_STATUS* status);
}

/// <summary>SYSTEM_POWER_STATUS (12 bytes). SystemStatusFlag 1 = Battery Saver on.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SYSTEM_POWER_STATUS
{
    public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
    public uint BatteryLifeTime, BatteryFullLifeTime;
}

/// <summary>DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS: callback (ULONG (PVOID context, ULONG type, PVOID setting)) and its context.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
{
    public delegate* unmanaged<nint, uint, void*, uint> Callback;
    public nint Context;
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class PowrProf
{
    public const uint DEVICE_NOTIFY_CALLBACK = 2;
    [LibraryImport("powrprof.dll")] public static partial uint PowerSettingRegisterNotification(Guid* settingGuid, uint flags, void* recipient, nint* registrationHandle);
    [LibraryImport("powrprof.dll")] public static partial uint PowerSettingUnregisterNotification(nint registrationHandle);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class Imm32
{
    public const uint GCS_COMPSTR = 0x0008, GCS_RESULTSTR = 0x0800, GCS_CURSORPOS = 0x0080;
    public const uint CFS_POINT = 0x0002, CFS_CANDIDATEPOS = 0x0040, CFS_EXCLUDE = 0x0080;
    [LibraryImport("imm32.dll")] public static partial nint ImmGetContext(nint hwnd);
    [LibraryImport("imm32.dll")] public static partial int ImmReleaseContext(nint hwnd, nint himc);
    [LibraryImport("imm32.dll")] public static partial int ImmGetCompositionStringW(nint himc, uint index, void* buf, uint len);
    [LibraryImport("imm32.dll")] public static partial int ImmSetCompositionWindow(nint himc, COMPOSITIONFORM* f);
    [LibraryImport("imm32.dll")] public static partial int ImmSetCandidateWindow(nint himc, CANDIDATEFORM* f);
}

[SupportedOSPlatform("windows")]
internal static partial class Dwmapi
{
    [LibraryImport("dwmapi.dll")] public static partial int DwmFlush();
}
