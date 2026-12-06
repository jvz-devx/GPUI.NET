// Lane W5 (ACCEPTANCE WC3, Windows part): WindowKind.Dialog ownership. As upstream crates/gpui_windows/src/window.rs + events.rs
// (handle_destroy_msg) at zed 7c643f45: a Dialog is owned by the window active on the UI thread when it opens (GetActiveWindow), that
// window is disabled while the dialog exists (modal), and it is enabled and brought to the foreground again when the dialog is
// destroyed. With no active window the dialog is unowned and nothing is disabled. Own implementation.
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsWindow
{
    uint _style, _exStyle;
    nint _owner;

    /// <summary>Tests only: replaces GetActiveWindow when a Dialog picks its owner (null: the real active window).</summary>
    internal static Func<nint>? DialogOwnerSourceForTests;

    /// <summary>The window this Dialog disabled and is owned by (0: not a Dialog, no active window at open, or already destroyed).</summary>
    internal nint DialogOwner => _owner;

    /// <summary>Style and extended style this window was created with (before any fullscreen change).</summary>
    internal (uint Style, uint ExStyle) CreationStyle => (_style, _exStyle);

    /// <summary>Upstream: the active window becomes the owner and is disabled before the dialog is created.</summary>
    void TakeDialogOwner()
    {
        if (!WindowKindStyle.IsModalOwned(_options.Kind)) return;
        nint owner = DialogOwnerSourceForTests is { } source ? source() : User32.GetActiveWindow();
        if (owner == 0 || User32.IsWindow(owner) == 0) return;
        User32.EnableWindow(owner, 0);
        _owner = owner;
    }

    /// <summary>Win32 ignores CW_USEDEFAULT for popup windows. Give an unplaced dialog a restore position in the primary
    /// work area before applying the requested start state. ApplyStartPlacement handles an explicit display.</summary>
    void CenterUnplacedDialog()
    {
        if (_options.Kind != WindowKind.Dialog || _options.Bounds is not null || _options.DisplayId is not null) return;
        nint monitor = User32.MonitorFromWindow(0, User32.MONITOR_DEFAULTTOPRIMARY);
        if (monitor != 0) CenterInWorkArea(monitor);
    }

    /// <summary>Enables the owner again; on destroy a visible owner is also brought to the foreground as upstream (skipped with
    /// GPX_NO_ACTIVATE=1, and for a hidden owner, which upstream would activate without showing).</summary>
    void ReleaseDialogOwner(bool activate)
    {
        nint owner = _owner;
        if (owner == 0) return;
        _owner = 0;
        if (User32.IsWindow(owner) == 0) return;
        User32.EnableWindow(owner, 1);
        if (activate && User32.IsWindowVisible(owner) != 0 && Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1")
            User32.SetForegroundWindow(owner);
    }
}
