// WindowKind.Dialog ownership (upstream gpui_windows window.rs + events.rs handle_destroy_msg): a Dialog is owned by the window
// active when it opens, which stays disabled while the dialog exists and is enabled and brought forward on destroy. With no active
// window the dialog is unowned and nothing is disabled.
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

internal sealed unsafe partial class WindowsWindow
{
    uint _style, _exStyle;
    nint _owner;

    internal static Func<nint>? DialogOwnerSourceForTests { get; set; } // replaces GetActiveWindow (null: the real one)
    internal nint DialogOwner => _owner;
    internal (uint Style, uint ExStyle) CreationStyle => (_style, _exStyle); // before any fullscreen change

    // The owner is disabled before the dialog is created.
    void TakeDialogOwner()
    {
        if (!WindowKindStyle.IsModalOwned(_options.Kind)) return;
        nint owner = DialogOwnerSourceForTests is { } source ? source() : User32.GetActiveWindow();
        if (owner == 0 || User32.IsWindow(owner) == 0) return;
        // Counted per owner: several dialogs can share one (each opened without taking focus), and the first to close must not
        // re-enable the owner while the others are still open.
        var counts = _platform.DisabledDialogOwners;
        counts[owner] = counts.GetValueOrDefault(owner) + 1;
        User32.EnableWindow(owner, 0);
        _owner = owner;
    }

    // Win32 ignores CW_USEDEFAULT for popups: center an unplaced dialog in the primary work area (ApplyStartPlacement handles DisplayId).
    void CenterUnplacedDialog()
    {
        if (_options.Kind != WindowKind.Dialog || _options.Bounds is not null || _options.DisplayId is not null) return;
        nint monitor = User32.MonitorFromWindow(0, User32.MONITOR_DEFAULTTOPRIMARY);
        if (monitor != 0) CenterInWorkArea(monitor);
    }

    // On destroy a visible owner is also brought to the foreground (not with GPX_NO_ACTIVATE=1, nor for a hidden owner, which
    // upstream would activate without showing).
    void ReleaseDialogOwner(bool activate)
    {
        nint owner = _owner;
        if (owner == 0) return;
        _owner = 0;
        var counts = _platform.DisabledDialogOwners;
        if (counts.TryGetValue(owner, out int open) && open > 1) { counts[owner] = open - 1; return; }
        counts.Remove(owner);
        if (User32.IsWindow(owner) == 0) return;
        User32.EnableWindow(owner, 1);
        if (activate && User32.IsWindowVisible(owner) != 0 && Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1")
            User32.SetForegroundWindow(owner);
    }
}
