// Focus state, traversal and focus change notifications.
// Behavior mirrors gpui/src/window.rs (focus, blur, focus_next/prev, on_focus_in/out, focus events after draw) and
// gpui/src/tab_stop.rs.
namespace Gpx;

public sealed partial class Window
{
    readonly WindowFocus _focus = new();
    readonly WindowFocusListeners _focusListeners = new();

    internal bool FocusActive => _focus.Active;

    /// <summary>The focused element's handle, or null.</summary>
    public FocusHandle? FocusedHandle => _focus.Current;
    /// <summary>Incremented whenever focus moves (used by keyboard activation).</summary>
    internal long FocusGeneration => _focus.Generation;

    /// <summary>Moves focus to the handle's element. Clears pending multi-keystroke input and re-renders.</summary>
    /// <remarks>Does nothing when the handle is already focused or focus was disabled with <see cref="DisableFocus"/>. The handle
    /// need not be attached to an element yet. Focus-in and focus-out listeners run at the end of the next drawn frame.</remarks>
    /// <param name="handle">The handle to focus, created by the application that owns this window.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="handle"/> belongs to another
    /// application.</exception>
    /// <exception cref="ObjectDisposedException">The window is closed.</exception>
    public void Focus(FocusHandle handle)
    {
        _core.CheckThread("Window.Focus");
        ObjectDisposedException.ThrowIf(IsClosed, this);
        CheckFocusOwner(handle);
        if (!_focus.MoveTo(handle)) return;
        InvalidateAnimPatch();
        ClearPendingKeystrokes();
        RecordFocusChange(handle);
        Refresh();
    }

    /// <summary>Removes focus from every element in the window.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void Blur()
    {
        _core.CheckThread("Window.Blur");
        ClearPendingKeystrokes();
        if (!_focus.Enabled) return;
        InvalidateAnimPatch();
        if (_focus.MoveTo(null)) RecordFocusChange(null);
        Refresh();
    }

    /// <summary>Blurs and prevents any element from taking focus again.</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void DisableFocus() { _core.CheckThread("Window.DisableFocus"); Blur(); _focus.Disable(); }

    /// <summary>Moves focus to the next tab stop of the last rendered frame (tab-index order, then tree order; wraps).</summary>
    /// <remarks>Does nothing when the last frame had no tab stops or focus is disabled.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void FocusNext()
    {
        _core.CheckThread("Window.FocusNext");
        if (_focus.Next(_renderedInput.TabStops) is { } h) Focus(h);
    }

    /// <summary>Moves focus to the previous tab stop (wraps).</summary>
    /// <remarks>Does nothing when the last frame had no tab stops or focus is disabled.</remarks>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void FocusPrev()
    {
        _core.CheckThread("Window.FocusPrev");
        if (_focus.Previous(_renderedInput.TabStops) is { } h) Focus(h);
    }

    /// <summary>Tab stops of the last rendered frame in traversal order.</summary>
    public IReadOnlyList<FocusHandle> TabOrder => _renderedInput.TabStops.Ordered();

    internal void CheckFocusOwner(FocusHandle handle)
    {
        if (handle.AppIdentity is { } identity && !ReferenceEquals(identity, _core.Identity))
            throw new InvalidOperationException("This focus handle belongs to a different application, so this window cannot focus or track it. " +
                "Fix: create the handle with cx.FocusHandle() from the App or Context of the application that owns this window.");
    }

    internal bool FocusContains(FocusHandle parent, FocusHandle? child)
    {
        CheckFocusOwner(parent);
        return child is not null && _renderedInput.Dispatch.FocusContains(parent.Id, child.Id);
    }

    internal bool IsFocusRendered(FocusHandle h) { CheckFocusOwner(h); return _renderedInput.Dispatch.FocusableNode(h.Id) is not null; }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public IDisposable OnFocusIn(FocusHandle handle, App cx, Func<Window, App, ValueTask> listener) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls listener when the handle or a descendant gains focus (it was not focused before).
    /// Dispose the returned subscription to stop.</summary>
    /// <remarks>Focus events are computed at the end of each drawn frame by comparing its focus path with the previous frame's
    /// (GPUI parity), so the listener runs at the end of the first frame drawn after the change. Focus-in fires again when the
    /// window is reactivated.</remarks>
    /// <param name="handle">The element's focus handle.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <param name="listener">Called with this window and the app.</param>
    /// <returns>A subscription: dispose it to stop. On a closed window an inactive subscription is returned.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> or <paramref name="handle"/>
    /// belongs to another application.</exception>
    public IDisposable OnFocusIn(FocusHandle handle, App cx, Action<Window, App> listener)
    {
        _core.CheckThread("Window.OnFocusIn");
        CheckApp(cx);
        CheckFocusOwner(handle);
        return IsClosed ? _core.InactiveSubscription : _focusListeners.Subscribe(handle, _core.Affinity, onIn: listener);
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public IDisposable OnFocusOut(FocusHandle handle, App cx, Func<FocusOutEvent, Window, App, ValueTask> listener) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls listener when the handle or a descendant loses focus (including when the window deactivates).</summary>
    /// <remarks>Computed at the end of each drawn frame, like <see cref="OnFocusIn(FocusHandle, App, Action{Window, App})"/>.</remarks>
    /// <param name="handle">The element's focus handle.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <param name="listener">Called with the event (the handle that was focused), this window and the app.</param>
    /// <returns>A subscription: dispose it to stop. On a closed window an inactive subscription is returned.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> or <paramref name="handle"/>
    /// belongs to another application.</exception>
    public IDisposable OnFocusOut(FocusHandle handle, App cx, Action<FocusOutEvent, Window, App> listener)
    {
        _core.CheckThread("Window.OnFocusOut");
        CheckApp(cx);
        CheckFocusOwner(handle);
        return IsClosed ? _core.InactiveSubscription : _focusListeners.Subscribe(handle, _core.Affinity, onOut: listener);
    }

    /// <summary>B calls this from IPlatformWindow.OnActiveStatusChange. Like GPUI, focus is kept while the window is inactive,
    /// but focus-out listeners fire (and focus-in fires again on reactivation).</summary>
    internal void OnWindowActivationChanged(bool active, App cx)
    {
        InvalidateAnimPatch();
        _focus.SetActive(active);
        RecordActivation(active);
        if (!active) ClearPendingKeystrokes();
        Refresh();
    }
}
