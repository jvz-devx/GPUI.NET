// Lane L6 (WC3, X11): what each WindowKind sets on an X11 window, as upstream gpui_linux x11/window.rs X11WindowState::new
// (@7c643f45, lines 483-688; parent from client.rs open_window = the keyboard-focused window). Behaviour only, not its code:
// - AnchoredPopup: rejected (PopupNotSupportedException) before anything is created;
// - PopUp: override-redirect (the window manager neither decorates nor places it) and _NET_WM_WINDOW_TYPE_NOTIFICATION;
// - Floating: WM_TRANSIENT_FOR the keyboard-focused window, when there is one (no window type, as upstream);
// - Dialog: WM_TRANSIENT_FOR the keyboard-focused window when there is one, _NET_WM_WINDOW_TYPE_DIALOG and _NET_WM_STATE_MODAL; with a
//   parent the parent is blocked until the dialog goes away (input to it is dropped, its cursor stays the arrow) and closing the parent
//   closes the dialog first;
// - Normal: none of these.
namespace Gpx.Platform.Linux;

/// <summary>X11 properties and behaviour for one <see cref="WindowKind"/>.</summary>
internal readonly record struct X11WindowKindPlan(bool OverrideRedirect, string? WindowType, bool TransientForFocused, bool Modal)
{
    /// <summary>X.h CWOverrideRedirect (XSetWindowAttributes value mask bit) and Xatom.h XA_WINDOW.</summary>
    public const int CWOverrideRedirect = 1 << 9;
    public const nint XA_WINDOW = 33;

    public static X11WindowKindPlan For(WindowKind kind) => kind switch
    {
        WindowKind.Normal => default,
        WindowKind.PopUp => new(OverrideRedirect: true, WindowType: "_NET_WM_WINDOW_TYPE_NOTIFICATION", false, false),
        WindowKind.Floating => new(false, null, TransientForFocused: true, false),
        WindowKind.Dialog => new(false, "_NET_WM_WINDOW_TYPE_DIALOG", TransientForFocused: true, Modal: true),
        WindowKind.AnchoredPopup => throw new PopupNotSupportedException(),
        _ => default,
    };
}
