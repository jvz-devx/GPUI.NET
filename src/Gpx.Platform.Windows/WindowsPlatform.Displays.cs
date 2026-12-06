// Display-change reports and open_with_system on Windows (lane W4; GPUI Platform::on_displays_changed and open_with_system,
// gpui_windows/src/platform.rs at the pinned zed revision). Own implementation.
// Displays: like upstream, a hidden top-level tool window (never shown, WS_EX_TOOLWINDOW, no parent) receives the WM_DISPLAYCHANGE
// broadcast even when no Gpx window is open (the dispatcher's message-only window gets no broadcasts). The message only posts; the
// callbacks run from the dispatcher queue on the UI thread after it returned (upstream posts WM_GPUI_DISPLAYS_CHANGED to itself for the
// same reason: broadcasts can arrive while the app is inside a nested call). The core then re-reads Displays and diffs them (bounds,
// refresh rate). Work-area changes (WM_SETTINGCHANGE SPI_SETWORKAREA) are not reported, as upstream; the core diff ignores them too.
using System.Runtime.InteropServices;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsPlatform
{
    nint _broadcastWindow;
    readonly List<Action> _onDisplaysChanged = [];

    /// <summary>The hidden top-level window that receives system broadcasts (0 when it could not be created). Tests and diagnostics.</summary>
    internal nint BroadcastWindow => _broadcastWindow;
    /// <summary>WM_DISPLAYCHANGE messages received by the broadcast window.</summary>
    internal int DisplayChangeMessages { get; private set; }
    /// <summary>Times the display-change callbacks ran (once per WM_DISPLAYCHANGE, on the UI thread).</summary>
    internal int DisplayChangeDispatches { get; private set; }
    /// <summary>Test hook: rewrites the list Displays returns (simulates a changed monitor without touching any display setting).</summary>
    internal Func<IReadOnlyList<PlatformDisplay>, IReadOnlyList<PlatformDisplay>>? DisplaysForTest { get; set; }

    void CreateBroadcastWindow()
    {
        fixed (char* cls = WindowClassName)
            _broadcastWindow = User32.CreateWindowExW(User32.WS_EX_TOOLWINDOW, cls, null, 0, 0, 0, 0, 0, 0, 0, Instance, null);
        if (_broadcastWindow == 0)
            ReportWarning("no broadcast window (CreateWindowExW failed with " + Marshal.GetLastPInvokeError() + "): display changes are not reported");
    }

    /// <summary>Calls <paramref name="callback"/> on the UI thread after a WM_DISPLAYCHANGE broadcast (a monitor was connected,
    /// disconnected, or changed resolution, arrangement or refresh rate). Every registration runs.</summary>
    void IPlatform.OnDisplaysChanged(Action callback) => _onDisplaysChanged.Add(callback);

    void OnDisplayChangeMessage()
    {
        DisplayChangeMessages++;
        _dispatcher.DispatchOnMainThread(RaiseDisplaysChanged);
    }

    void RaiseDisplaysChanged()
    {
        DisplayChangeDispatches++;
        foreach (var cb in _onDisplaysChanged.ToArray())
            try { cb(); } catch (Exception e) { ReportException("OnDisplaysChanged", e); }
    }

    // ---- open_with_system --------------------------------------------------------------------------------------------------------
    /// <summary>The ShellExecuteW call behind OpenWithSystem (tests replace it with a recorder; nothing is opened then).</summary>
    internal Func<ShellExecuteRequest, nint> ShellLauncher { get; set; } = ShellOpen.Execute;
    /// <summary>OpenWithSystem requests that finished (counted on the UI thread, after LastShellError was set).</summary>
    internal int OpenWithSystemCompleted { get; private set; }

    /// <summary>Opens the file or folder with its default application: ShellExecuteW "open" with SW_SHOWDEFAULT on a background thread,
    /// as upstream. Returns at once; a failure lands in <see cref="LastShellError"/> (on the UI thread) and on stderr. An empty path
    /// does nothing.</summary>
    void IPlatform.OpenWithSystem(string path) => OpenWithSystem(path);

    internal bool OpenWithSystem(string path) => ShellOpen.Start(path, ShellLauncher, (request, error) =>
    {
        if (error is not null) ReportException("open_with_system", new InvalidOperationException(error));
        _dispatcher.DispatchOnMainThread(() => { LastShellError = error; OpenWithSystemCompleted++; });
    });
}
