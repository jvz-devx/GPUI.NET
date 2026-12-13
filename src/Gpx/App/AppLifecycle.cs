namespace Gpx;

/// <summary>How the app ends: quit and window-closed callbacks, the quit mode, and the shutdown sequence (GPUI: App::quit, the
/// window-removal path in app.rs). Talks only to <see cref="AppCore"/>, never to another app unit (GPA008).</summary>
internal sealed class AppLifecycle(AppCore core, QuitPlatformKind platformKind)
{
    readonly CancellationTokenSource _shutdown = new();
    readonly List<SubEntry> _quitCallbacks = new();
    readonly List<SubEntry> _windowClosedCallbacks = new();
    bool _quitRequested;

    internal CancellationToken ShutdownToken => _shutdown.Token;
    internal bool Quitting { get; private set; }
    internal bool ShutDown { get; private set; }
    internal int QuitCallbackCount => _quitCallbacks.Count;
    internal int WindowClosedCallbackCount => _windowClosedCallbacks.Count;

    internal QuitMode QuitMode { get; private set; } = QuitMode.Default;
    internal void SetQuitMode(QuitMode mode) { core.CheckThread(nameof(SetQuitMode)); QuitMode = mode; }
    /// <summary>Which platform family decides what <see cref="QuitMode.Default"/> means (set from the platform; tests override it to
    /// check every family on one host).</summary>
    internal QuitPlatformKind QuitPlatform { get; private set; } = platformKind;
    internal void SetQuitPlatformForTest(QuitPlatformKind kind) => QuitPlatform = kind;

    internal Subscription OnQuit(Action<App> callback, EntitySlot? owner) =>
        Quitting ? core.InactiveSubscription : core.AddListObserver(_quitCallbacks, callback, owner);
    internal Subscription OnWindowClosed(Action<App, WindowId> callback, EntitySlot? owner) =>
        Quitting ? core.InactiveSubscription : core.AddListObserver(_windowClosedCallbacks, (id, app) => callback(app, (WindowId)id!), owner);

    /// <summary>Runs on_window_closed callbacks, then applies the quit mode (GPUI: the window-removal path in app.rs: observers first,
    /// then quit when no window is left and the mode asks for it). A callback that opens a new window keeps the app running.</summary>
    public void WindowClosed(Window w)
    {
        if (Quitting) return;
        object id = w.Id;
        core.Defer(app =>
        {
            var errors = new CallbackErrors();
            core.RunListObservers(_windowClosedCallbacks, id, ref errors);
            if (QuitPolicy.QuitsWhenLastWindowCloses(QuitMode, QuitPlatform) && core.Windows.Count == 0 && !Quitting) errors.Run(app.Quit);
            errors.ThrowPrimary();
        });
    }

    public void Shutdown()
    {
        if (Quitting) return;
        Quitting = true;
        core.SyncContext.BeginShutdownCleanup();
        var errors = new CallbackErrors();
        errors.Run(_shutdown.Cancel);
        errors.Run(() => core.Batch(() =>
        {
            core.RunListObservers(_quitCallbacks, null, ref errors);
            while (_quitCallbacks.Count > 0) _quitCallbacks[^1].Cancel();
            while (_windowClosedCallbacks.Count > 0) _windowClosedCallbacks[^1].Cancel();
            foreach (var w in core.Windows) errors.Run(() => w.CloseInternal(fromPlatform: false));
            errors.Run(core.ReleaseAll);
        }));
        // A quit queued inside an update runs as an effect, so the Batch above could not flush: run the release callbacks
        // (and effects queued after Quit) now, before the app counts as shut down and the platform stops.
        core.DrainEffectsIfFlushing();
        ShutDown = true;
        errors.Run(core.AppScope.Cancel);
        errors.Run(core.SyncContext.DrainShutdownCleanup);
        HotReload.Unregister(core);
        errors.ThrowPrimary();
    }

    public void Quit()
    {
        core.CheckThread("Quit");
        if (Quitting || _quitRequested) return;
        if (core.UpdateDepth != 0)
        {
            _quitRequested = true;
            core.EnqueueEffect(QuitNow);
            return;
        }
        QuitNow();
    }

    void QuitNow()
    {
        _quitRequested = false;
        if (Quitting) return;
        var errors = new CallbackErrors();
        errors.Run(Shutdown);
        errors.Run(core.Platform.Quit);
        errors.ThrowPrimary();
    }
}
