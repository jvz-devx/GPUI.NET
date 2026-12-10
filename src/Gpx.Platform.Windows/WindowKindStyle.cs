// Win32 style and extended style per WindowKind (upstream gpui_windows window.rs WindowsWindow::new). OS-independent so the mapping
// is unit-tested everywhere; WindowsWindow.Kinds.cs applies it and handles the Dialog owner.
namespace Gpx.Platform.Windows;

internal static class WindowKindStyle
{
    internal const uint WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_THICKFRAME = 0x00040000,
        WS_MAXIMIZEBOX = 0x00010000, WS_MINIMIZEBOX = 0x00020000, WS_OVERLAPPEDWINDOW = 0x00CF0000;
    internal const uint WS_EX_DLGMODALFRAME = 0x00000001, WS_EX_TOPMOST = 0x00000008, WS_EX_TOOLWINDOW = 0x00000080,
        WS_EX_APPWINDOW = 0x00040000;

    // Normal/Floating: overlapped with a taskbar button (upstream gives Floating no owner and no WS_EX_TOPMOST). Dialog: popup caption
    // with WS_EX_DLGMODALFRAME and no WS_EX_APPWINDOW, so an owned dialog has no taskbar button. PopUp: WS_POPUP + WS_EX_APPWINDOW.
    public static (uint Style, uint ExStyle) For(WindowKind kind, bool resizable, bool minimizable)
    {
        var (style, ex) = kind switch
        {
            WindowKind.Dialog => (WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MAXIMIZEBOX | WS_MINIMIZEBOX, WS_EX_DLGMODALFRAME),
            WindowKind.PopUp => (WS_POPUP, WS_EX_APPWINDOW),
            _ => (WS_OVERLAPPEDWINDOW, WS_EX_APPWINDOW),
        };
        if (!resizable) style &= ~(WS_THICKFRAME | WS_MAXIMIZEBOX);
        if (!minimizable) style &= ~WS_MINIMIZEBOX;
        return (style, ex);
    }

    // Owned by the window active when they open, which they disable while open (upstream: Dialog).
    public static bool IsModalOwned(WindowKind kind) => kind == WindowKind.Dialog;
}
