// Lane W5 (ACCEPTANCE WC3, Windows part): Win32 style and extended style per WindowKind. Behaviour follows upstream
// crates/gpui_windows/src/window.rs (WindowsWindow::new) at zed 7c643f45; own implementation. Kept OS-independent so the
// mapping is unit-tested on every OS; WindowsWindow.Kinds.cs applies it and handles the Dialog owner.
namespace Gpx.Platform.Windows;

/// <summary>The window style and extended style a <see cref="WindowKind"/> gets on Win32.</summary>
internal static class WindowKindStyle
{
    internal const uint WS_POPUP = 0x80000000, WS_CAPTION = 0x00C00000, WS_SYSMENU = 0x00080000, WS_THICKFRAME = 0x00040000,
        WS_MAXIMIZEBOX = 0x00010000, WS_MINIMIZEBOX = 0x00020000, WS_OVERLAPPEDWINDOW = 0x00CF0000;
    internal const uint WS_EX_DLGMODALFRAME = 0x00000001, WS_EX_TOPMOST = 0x00000008, WS_EX_TOOLWINDOW = 0x00000080,
        WS_EX_APPWINDOW = 0x00040000;

    /// <summary>
    /// Normal and Floating: an overlapped window with a taskbar button (WS_EX_APPWINDOW). Upstream gives Floating no Win32-specific
    /// treatment at the pin (no owner, no WS_EX_TOPMOST), so neither does this backend.
    /// Dialog (as upstream): WS_POPUP | WS_CAPTION | WS_SYSMENU, plus WS_THICKFRAME | WS_MAXIMIZEBOX when resizable and WS_MINIMIZEBOX
    /// when minimizable; extended style WS_EX_DLGMODALFRAME (no WS_EX_APPWINDOW, so an owned dialog gets no taskbar button).
    /// PopUp: unchanged from before lane W5 (WS_POPUP + WS_EX_APPWINDOW).
    /// Not resizable removes WS_THICKFRAME | WS_MAXIMIZEBOX; not minimizable removes WS_MINIMIZEBOX.
    /// </summary>
    public static (uint Style, uint ExStyle) For(WindowKind kind, bool resizable, bool minimizable)
    {
        uint style, ex;
        switch (kind)
        {
            case WindowKind.Dialog:
                style = WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_THICKFRAME | WS_MAXIMIZEBOX | WS_MINIMIZEBOX;
                ex = WS_EX_DLGMODALFRAME;
                break;
            case WindowKind.PopUp:
                style = WS_POPUP;
                ex = WS_EX_APPWINDOW;
                break;
            default:
                style = WS_OVERLAPPEDWINDOW;
                ex = WS_EX_APPWINDOW;
                break;
        }
        if (!resizable) style &= ~(WS_THICKFRAME | WS_MAXIMIZEBOX);
        if (!minimizable) style &= ~WS_MINIMIZEBOX;
        return (style, ex);
    }

    /// <summary>True for kinds that are owned by the window active when they open and disable it while open (upstream: Dialog).</summary>
    public static bool IsModalOwned(WindowKind kind) => kind == WindowKind.Dialog;
}
