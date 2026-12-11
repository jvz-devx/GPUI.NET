// Window-level platform state: screen position, minimized/maximized, display, appearance.
// GPUI: Window::bounds, is_maximized, display, appearance, observe_window_appearance (gpui/src/window.rs).
namespace Gpx;

/// <summary>A window's state and the bounds it returns to from maximized/fullscreen (GPUI: WindowBounds).</summary>
public readonly record struct WindowBounds(WindowStartState State, Bounds Restore);

public sealed partial class Window
{
    WindowAppearance _appearance;
    readonly List<SubEntry> _appearanceObservers = new();

    /// <summary>Content area in screen coordinates (logical px, origin at the top-left of the primary display, y down;
    /// GPUI: window.bounds()). Platforms that do not track position report origin 0.</summary>
    public Bounds ScreenBounds => PlatformWindow.ScreenBounds;
    /// <summary>Moves the window so its content area's top-left is at origin (screen coordinates).</summary>
    /// <param name="origin">The new top-left in logical pixels, screen coordinates (origin at the primary display's top-left).</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetScreenPosition(Point origin) { _core.CheckThread("Window.SetScreenPosition"); PlatformWindow.SetScreenPosition(origin); }
    /// <summary>Minimized to the Dock / taskbar (GPUI: is_minimized).</summary>
    public bool IsMinimized => PlatformWindow.IsMinimized;
    /// <summary>Zoomed / maximized (GPUI: is_maximized).</summary>
    public bool IsMaximized => PlatformWindow.IsMaximized;
    /// <summary>The display the window is mostly on (GPUI: window.display()), or null when the platform does not report displays.</summary>
    public PlatformDisplay? Display => _core.Root.FindDisplay(PlatformWindow.DisplayId);
    /// <summary>
    /// The window's state and restore bounds (GPUI: window_bounds()), for saving and reopening it the same way:
    /// <c>new WindowOptions { Bounds = wb.Restore, StartState = wb.State }</c>.
    /// </summary>
    /// <returns>Fullscreen, Maximized or Windowed (in that order of precedence), with the platform's restore bounds in logical
    /// pixels, screen coordinates.</returns>
    public WindowBounds WindowBounds() => new(
        PlatformWindow.IsFullscreen ? WindowStartState.Fullscreen : PlatformWindow.IsMaximized ? WindowStartState.Maximized : WindowStartState.Windowed,
        PlatformWindow.RestoreBounds);
    /// <summary>Plays the system alert sound (GPUI: play_system_bell). Platforms without one do nothing.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void PlaySystemBell() { _core.CheckThread("Window.PlaySystemBell"); PlatformWindow.PlaySystemBell(); }
    /// <summary>Runs f with rem size set to rem (GPUI: with_rem_size); null keeps the current size. Rem-based lengths in elements
    /// laid out inside f use it.</summary>
    /// <typeparam name="R">The callback's result type.</typeparam>
    /// <param name="rem">The rem size in logical pixels while <paramref name="f"/> runs; null keeps <see cref="RemSize"/>.</param>
    /// <param name="f">Runs once; <see cref="RemSize"/> is restored when it returns or throws.</param>
    /// <returns>What <paramref name="f"/> returns.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public R WithRemSize<R>(float? rem, Func<R> f)
    {
        _core.CheckThread("Window.WithRemSize");
        if (rem is not { } r) return f();
        float prev = RemSize; RemSize = r;
        try { return f(); } finally { RemSize = prev; }
    }
    /// <summary>Runs f with rem size set to rem (GPUI: with_rem_size).</summary>
    /// <param name="rem">The rem size in logical pixels while <paramref name="f"/> runs; null keeps <see cref="RemSize"/>.</param>
    /// <param name="f">Runs once; <see cref="RemSize"/> is restored when it returns or throws.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void WithRemSize(float? rem, Action f) { _core.CheckThread("Window.WithRemSize"); WithRemSize(rem, () => { f(); return 0; }); }
    /// <summary>Rounds a logical length to the device pixel grid (GPUI: pixel_snap).</summary>
    /// <param name="value">A length or coordinate in logical pixels.</param>
    /// <returns>The nearest multiple of 1 / <see cref="ScaleFactor"/>, in logical pixels.</returns>
    public float PixelSnap(float value) => MathF.Round(value * _scale) / _scale;
    /// <summary>Rounds a point to the device pixel grid (GPUI: pixel_snap_point).</summary>
    /// <param name="p">A point in logical pixels.</param>
    /// <returns>The point with each coordinate snapped like <see cref="PixelSnap(float)"/>.</returns>
    public Point PixelSnap(Point p) => new(PixelSnap(p.X), PixelSnap(p.Y));
    /// <summary>Rounds bounds to the device pixel grid: edges snap, so adjacent bounds stay adjacent (GPUI: pixel_snap_bounds).</summary>
    /// <param name="b">Bounds in logical pixels.</param>
    /// <returns>Bounds whose four edges are snapped like <see cref="PixelSnap(float)"/>; the size is the difference of the
    /// snapped edges.</returns>
    public Bounds PixelSnap(Bounds b)
    {
        float l = PixelSnap(b.Left), t = PixelSnap(b.Top), r = PixelSnap(b.Left + b.Width), btm = PixelSnap(b.Top + b.Height);
        return new Bounds(new Point(l, t), new Size(r - l, btm - t));
    }
    /// <summary>Changes how the window background shows through transparent pixels (GPUI: set_background_appearance).</summary>
    /// <param name="appearance">How the background shows through transparent pixels; platforms that do not support it ignore the call.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetBackgroundAppearance(WindowBackgroundAppearance appearance)
    {
        _core.CheckThread("Window.SetBackgroundAppearance");
        PlatformWindow.SetBackgroundAppearance(appearance);
    }
    /// <summary>Starts dragging the window with the current mouse-down (GPUI: start_window_move); for custom titlebars, call it
    /// from a mouse-down handler.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void StartWindowMove() { _core.CheckThread("Window.StartWindowMove"); PlatformWindow.StartWindowMove(); }
    /// <summary>Marks the window's document as edited (macOS: dot in the close button; GPUI: set_window_edited).</summary>
    /// <param name="edited">True to mark the document as having unsaved changes.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetWindowEdited(bool edited) { _core.CheckThread("Window.SetWindowEdited"); PlatformWindow.SetEdited(edited); }
    /// <summary>Whether the window is marked edited.</summary>
    public bool IsWindowEdited => PlatformWindow.IsEdited;
    /// <summary>The window's light/dark appearance (GPUI: window.appearance()).</summary>
    public WindowAppearance Appearance => _appearance;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveAppearance(Func<Window, App, ValueTask> f) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f after the window's appearance changed (GPUI: observe_window_appearance). The window also re-renders.</summary>
    /// <param name="f">Called on the UI thread with this window and the app; read <see cref="Appearance"/> for the new value.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when the window closes; on a closed window an inactive
    /// subscription is returned and f never runs.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveAppearance(Action<Window, App> f) => AddObs(_appearanceObservers, f);
    internal Subscription AddAppearanceObserver(Action<Window, App> f, EntitySlot subscriber) => AddObs(_appearanceObservers, f, subscriber);

    /// <summary>App appearance changed: re-reads the window's appearance; on change re-renders and notifies observers.</summary>
    internal void PlatformAppearanceChanged()
    {
        if (IsClosed) return;
        var a = PlatformWindow.Appearance;
        if (a == _appearance) return;
        _appearance = a;
        MarkDirty(InvalidationKind.Appearance, null, a.ToString());
        RunObservers(_appearanceObservers);
    }

    // ---------------- window chrome (GPUI window.rs @7c643f45). Forwarders to IPlatformWindow; see docs/WINDOW-CHROME.md.
    readonly List<SubEntry> _visibilityObservers = new();
    bool _visibilityWired;
    readonly List<SubEntry> _tabActionObservers = new();
    bool _tabActionWired;
    SystemWindowTabAction _lastTabAction;

    /// <summary>The window title as the platform has it (GPUI: window_title).</summary>
    /// <returns>The platform window's current title.</returns>
    public string WindowTitle() => PlatformWindow.Title;
    /// <summary>The user can resize this window (GPUI: is_resizable).</summary>
    public bool IsResizable => PlatformWindow.IsResizable;
    /// <summary>The user can minimize this window (GPUI: is_minimizable).</summary>
    public bool IsMinimizable => PlatformWindow.IsMinimizable;
    /// <summary>Sets the file this window represents, or null (GPUI: set_document_path; macOS: proxy icon and AXDocument).</summary>
    /// <param name="path">The file's path, or null for none.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetDocumentPath(string? path) { _core.CheckThread("Window.SetDocumentPath"); PlatformWindow.SetDocumentPath(path); }
    /// <summary>The file this window represents, or null.</summary>
    public string? DocumentPath => PlatformWindow.DocumentPath;
    /// <summary>Performs the system titlebar double-click action for this window (GPUI: titlebar_double_click). For custom titlebars:
    /// call it from the titlebar's double-click handler.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void TitlebarDoubleClick() { _core.CheckThread("Window.TitlebarDoubleClick"); PlatformWindow.TitlebarDoubleClick(IsResizable, IsMinimizable); }
    /// <summary>Moves the macOS window buttons to position, window px from the top-left (GPUI: set_traffic_light_position).</summary>
    /// <param name="position">The buttons' position in window pixels from the top-left; platforms other than macOS ignore it.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetTrafficLightPosition(Point position) { _core.CheckThread("Window.SetTrafficLightPosition"); PlatformWindow.SetTrafficLightPosition(position); }
    /// <summary>Shows or hides the native titlebar and its buttons (GPUI: set_native_titlebar_visibility).</summary>
    /// <param name="visible">True to show the native titlebar.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetNativeTitlebarVisibility(bool visible) { _core.CheckThread("Window.SetNativeTitlebarVisibility"); PlatformWindow.SetNativeTitlebarVisible(visible); }
    /// <summary>Window controls the platform supports (GPUI: window_controls).</summary>
    /// <returns>Which of fullscreen, maximize, minimize and the window menu the platform offers for this window.</returns>
    public WindowControls WindowControls() => PlatformWindow.WindowControls;
    /// <summary>The decorations the window has (GPUI: window_decorations). macOS: always Server.</summary>
    /// <returns>Server-side decorations, or client-side ones with the tiling the platform reports.</returns>
    public Decorations WindowDecorations() => PlatformWindow.Decorations;
    /// <summary>Asks for server- or client-side decorations (GPUI: request_decorations; X11/Wayland, ignored on macOS).</summary>
    /// <param name="decorations">Server- or client-side decorations; ignored on macOS.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RequestDecorations(WindowDecorations decorations) { _core.CheckThread("Window.RequestDecorations"); PlatformWindow.RequestDecorations(decorations); }
    /// <summary>Asks the OS to draw attention to this window when it is not active (GPUI: request_attention).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RequestAttention() { _core.CheckThread("Window.RequestAttention"); PlatformWindow.RequestAttention(); }
    /// <summary>Whether the platform presents this window's frames (GPUI: visibility).</summary>
    public WindowVisibility Visibility => PlatformWindow.Visibility;
    /// <summary>Whether frames drawn for this window are shown (GPUI: is_visible). Not the shown/hidden state: a covered or minimized
    /// window is not visible here.</summary>
    public bool IsVisible => Visibility == WindowVisibility.Visible;
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveWindowVisibility(Func<WindowVisibility, Window, App, ValueTask> f)
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f with the new visibility after it changed (GPUI: observe_window_visibility).</summary>
    /// <param name="f">Called on the UI thread with the new <see cref="Visibility"/>, this window and the app.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when the window closes; on a closed window an inactive
    /// subscription is returned and f never runs.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveWindowVisibility(Action<WindowVisibility, Window, App> f)
    {
        _core.CheckThread("Window.ObserveWindowVisibility");
        return AddPlatformObs(ref _visibilityWired, () => PlatformWindow.OnVisibilityChange = OnPlatformVisibilityChanged,
            _visibilityObservers, (w, app) => f(w.Visibility, w, app));
    }

    // Wires the platform callback on the first observer, then adds this one.
    Subscription AddPlatformObs(ref bool wired, Action wire, List<SubEntry> list, Action<Window, App> f)
    {
        if (IsClosed) return _core.InactiveSubscription;
        if (!wired) { wired = true; wire(); }
        return AddObs(list, f);
    }

    void OnPlatformVisibilityChanged(WindowVisibility visibility)
        => _core.Batch(() => { if (!IsClosed) RunObservers(_visibilityObservers); });

    /// <summary>The windows in this window's native tab group with their titles, in tab order (GPUI: tabbed_windows); null when the
    /// platform has no native tabs. Platform windows Gpx did not open are skipped.</summary>
    /// <returns>A new list of the tabs, or null when the platform reports no tab group.</returns>
    public IReadOnlyList<SystemWindowTab>? TabbedWindows()
    {
        if (PlatformWindow.TabbedWindows is not { } tabs) return null;
        var result = new List<SystemWindowTab>(tabs.Count);
        foreach (var pw in tabs)
            foreach (var w in _core.Windows)
                if (ReferenceEquals(w.PlatformWindow, pw)) { result.Add(new SystemWindowTab(pw.Title, w.Handle)); break; }
        return result;
    }
    /// <summary>Whether the native tab bar is shown (GPUI: tab_bar_visible).</summary>
    public bool TabBarVisible => PlatformWindow.TabBarVisible;
    /// <summary>Merges every window with the same tabbing identifier into this window's tabs (GPUI: merge_all_windows).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void MergeAllWindows() { _core.CheckThread("Window.MergeAllWindows"); PlatformWindow.MergeAllWindows(); }
    /// <summary>Moves this window's tab into its own window (GPUI: move_tab_to_new_window).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void MoveTabToNewWindow() { _core.CheckThread("Window.MoveTabToNewWindow"); PlatformWindow.MoveTabToNewWindow(); }
    /// <summary>Shows or hides the native tab overview (GPUI: toggle_window_tab_overview).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ToggleWindowTabOverview() { _core.CheckThread("Window.ToggleWindowTabOverview"); PlatformWindow.ToggleWindowTabOverview(); }
    /// <summary>Sets the native tabbing identifier, or null to turn automatic tabbing off (GPUI: set_tabbing_identifier).</summary>
    /// <param name="identifier">Windows with the same identifier are tabbed together; null turns automatic tabbing off.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetTabbingIdentifier(string? identifier) { _core.CheckThread("Window.SetTabbingIdentifier"); PlatformWindow.SetTabbingIdentifier(identifier); }
    /// <summary>The window's native restorable state as an opaque blob, or null (GPUI: native_window_state).</summary>
    /// <returns>A platform-specific blob to pass to <see cref="RestoreNativeWindowState"/> later, or null when the platform has
    /// none or the window is fullscreen.</returns>
    public byte[]? NativeWindowState() => PlatformWindow.NativeWindowState();
    /// <summary>Restores a blob from NativeWindowState (GPUI: restore_native_window_state).</summary>
    /// <param name="state">A blob <see cref="NativeWindowState"/> returned on the same platform.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void RestoreNativeWindowState(ReadOnlySpan<byte> state) { _core.CheckThread("Window.RestoreNativeWindowState"); PlatformWindow.RestoreNativeWindowState(state); }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription ObserveSystemWindowTabActions(Func<SystemWindowTabAction, Window, App, ValueTask> f)
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f after the system performed a native tab action on this window: Window menu Move Tab to New Window, Merge All
    /// Windows, Show Next/Previous Tab, or Show/Hide Tab Bar (GPUI: the platform window's on_move_tab_to_new_window, on_merge_all_windows,
    /// on_select_next_tab, on_select_previous_tab, on_toggle_tab_bar). Gpx also feeds them into the app-wide
    /// <see cref="App.SystemWindowTabs"/> controller, as upstream does.</summary>
    /// <param name="f">Called on the UI thread with the action, this window and the app.</param>
    /// <returns>A subscription: dispose it to stop. It ends by itself when the window closes; on a closed window an inactive
    /// subscription is returned and f never runs.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public Subscription ObserveSystemWindowTabActions(Action<SystemWindowTabAction, Window, App> f)
    {
        _core.CheckThread("Window.ObserveSystemWindowTabActions");
        return AddPlatformObs(ref _tabActionWired, () => PlatformWindow.OnSystemWindowTabAction = OnPlatformSystemWindowTabAction,
            _tabActionObservers, (w, app) => f(w._lastTabAction, w, app));
    }

    void OnPlatformSystemWindowTabAction(SystemWindowTabAction action)
        => _core.Batch(() =>
        {
            if (IsClosed) return;
            _lastTabAction = action;
            RunObservers(_tabActionObservers);
        });
}

/// <summary>One native tab (GPUI: SystemWindowTab): its title and the Gpx window.</summary>
/// <param name="Title">The tab's title.</param>
/// <param name="Handle">The window shown in that tab.</param>
public sealed record SystemWindowTab(string Title, AnyWindowHandle Handle);
