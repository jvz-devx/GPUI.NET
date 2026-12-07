using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

internal enum WindowsPumpResult { Empty, Dispatched, Quit }

internal interface IWindowsPlatformNative
{
    nint GetModuleHandle();
    bool TrySetDpiAwareness();
    int InitializeOle();
    void UninitializeOle();
    void RegisterWindowClass(nint instance);
    nint CreateHelperWindow(nint instance, bool broadcast);
    void DestroyWindow(nint window);
    bool ReadLowPowerMode();
    bool DispatchNextMessage();
    WindowsPumpResult DispatchPendingMessage();
    void PostQuitMessage();
    bool TryDiscardQuitMessage();
    void PostDispatcherWake(nint window);
}

public sealed unsafe partial class WindowsPlatform
{
    [SupportedOSPlatform("windows")]
    sealed class Win32PlatformNative : IWindowsPlatformNative
    {
        internal static readonly Win32PlatformNative Instance = new();

        public nint GetModuleHandle() => Kernel32.GetModuleHandleW(null);
        public bool TrySetDpiAwareness() => User32.SetProcessDpiAwarenessContext(User32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2) != 0;
        public int InitializeOle() => Ole.OleInitialize(null);
        public void UninitializeOle() => Ole.OleUninitialize();

        public void RegisterWindowClass(nint instance)
        {
            fixed (char* cls = WindowClassName)
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW), style = User32.CS_HREDRAW | User32.CS_VREDRAW,
                    lpfnWndProc = &WindowProc, hInstance = instance, hCursor = User32.LoadCursorW(0, User32.IDC_ARROW), lpszClassName = cls,
                };
                if (User32.RegisterClassExW(&windowClass) == 0)
                {
                    int error = Marshal.GetLastPInvokeError();
                    if (error != 1410) throw new WindowsApiException("RegisterClassExW", error);
                }
            }
        }

        public nint CreateHelperWindow(nint instance, bool broadcast)
        {
            nint window;
            fixed (char* cls = WindowClassName)
                window = User32.CreateWindowExW(broadcast ? User32.WS_EX_TOOLWINDOW : 0, cls, null, 0, 0, 0, 0, 0,
                    broadcast ? 0 : User32.HWND_MESSAGE, 0, instance, null);
            if (window != 0) return window;
            int error = Marshal.GetLastPInvokeError();
            if (!broadcast) throw new WindowsApiException("CreateWindowExW(message window)", error);
            ReportWarning("no broadcast window (CreateWindowExW failed with " + error + "): display changes are not reported");
            return 0;
        }

        public void DestroyWindow(nint window)
        {
            if (User32.DestroyWindow(window) == 0)
                throw new WindowsApiException("DestroyWindow", Marshal.GetLastPInvokeError());
        }

        public bool ReadLowPowerMode()
        {
            SYSTEM_POWER_STATUS status;
            return Kernel32.GetSystemPowerStatus(&status) != 0 && status.SystemStatusFlag == 1;
        }

        public bool DispatchNextMessage()
        {
            MSG message;
            if (User32.GetMessageW(&message, 0, 0, 0) <= 0) return false;
            User32.TranslateMessage(&message);
            User32.DispatchMessageW(&message);
            return true;
        }

        public WindowsPumpResult DispatchPendingMessage()
        {
            MSG message;
            if (User32.PeekMessageW(&message, 0, 0, 0, User32.PM_REMOVE) == 0) return WindowsPumpResult.Empty;
            if (message.message == WM.QUIT) return WindowsPumpResult.Quit;
            User32.TranslateMessage(&message);
            User32.DispatchMessageW(&message);
            return WindowsPumpResult.Dispatched;
        }

        public void PostQuitMessage() => User32.PostQuitMessage(0);
        public bool TryDiscardQuitMessage()
        {
            MSG message;
            return User32.PeekMessageW(&message, 0, WM.QUIT, WM.QUIT, User32.PM_REMOVE) != 0;
        }
        public void PostDispatcherWake(nint window) => User32.PostMessageW(window, WindowsDispatcher.WM_GPX_DISPATCH, 0, 0);
    }
}
