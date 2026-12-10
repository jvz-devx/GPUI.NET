// Displays (upstream gpui_windows platform.rs): a hidden top-level tool window receives the WM_DISPLAYCHANGE broadcast (the message-only
// dispatcher window gets none). It only posts; the callbacks run later from the dispatcher queue, since broadcasts can arrive inside a
// nested call. Work-area changes are not reported, as upstream.
namespace Gpx.Platform.Windows;

public sealed unsafe partial class WindowsPlatform
{
    nint _broadcastWindow;
    readonly List<Action> _onDisplaysChanged = [];

    internal nint BroadcastWindow => _broadcastWindow;
    internal int DisplayChangeMessages { get; private set; }
    internal int DisplayChangeDispatches { get; private set; }
    // Test hook: rewrites the list Displays returns (simulates a changed monitor without touching any display setting).
    internal Func<IReadOnlyList<PlatformDisplay>, IReadOnlyList<PlatformDisplay>>? DisplaysForTest { get; set; }

    void IPlatformBackend.OnDisplaysChange(Action callback) => _onDisplaysChanged.Add(callback);

    void OnDisplayChangeMessage()
    {
        DisplayChangeMessages++;
        _dispatcher.DispatchOnMainThread(RaiseDisplaysChanged);
    }

    void RaiseDisplaysChanged()
    {
        DisplayChangeDispatches++;
        foreach (var cb in _onDisplaysChanged.ToArray())
            try { cb(); } catch (Exception e) { ReportException("OnDisplaysChange", e); }
    }

    // open_with_system: tests replace the launcher with a recorder. A failure lands in LastShellError (UI thread) and on stderr.
    internal Func<ShellExecuteRequest, nint> ShellLauncher { get; set; } = ShellOpen.Execute;
    internal int OpenWithSystemCompleted { get; private set; }

    void IPlatformBackend.OpenWithSystem(string path) => OpenWithSystem(path);

    internal bool OpenWithSystem(string path) => ShellOpen.Start(path, ShellLauncher, (request, error) =>
    {
        if (error is not null) ReportException("open_with_system", new InvalidOperationException(error));
        _dispatcher.DispatchOnMainThread(() => { LastShellError = error; OpenWithSystemCompleted++; });
    });
}
