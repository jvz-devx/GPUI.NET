// Focus scope: trap Tab/Shift-Tab inside a region, focus something on mount, restore focus on unmount.
// Behavior reference: modal dialogs in GPUI Kit/shadcn (focus moves in on open, Tab cycles inside, focus returns to the trigger on
// close). Clean-room implementation on the public focus API.
namespace Gpx.ComponentKit.Base;

/// <summary>Retained state of a <see cref="FocusScope"/>.</summary>
public sealed class KitFocusScopeState
{
    readonly List<FocusHandle> _members = [];
    internal FocusHandle Handle = null!;
    internal bool Mounted;
    internal long Generation;
    internal FocusHandle? RestoreTarget;
    internal bool RestoreOnUnmount;
    internal KitWindowState? Owner;

    /// <summary>The scope container's own focus handle (focused when the scope holds no tab stops).</summary>
    public FocusHandle ContainerHandle => Handle;
    /// <summary>Focus handles registered by Kit controls rendered inside the scope in the last render, in render order.</summary>
    public IReadOnlyList<FocusHandle> Members => _members;
    /// <summary>What was focused before the scope mounted (focus returns here on unmount when restore is on).</summary>
    public FocusHandle? FocusBeforeMount => RestoreTarget;

    internal void Register(FocusHandle h) { if (!_members.Contains(h)) _members.Add(h); }
    internal void BeginRender() => _members.Clear();

    /// <summary>Tab stops of the scope in traversal order: members ordered by the window's tab order, unrendered ones dropped.</summary>
    public List<FocusHandle> TabStops(Window window)
    {
        var order = window.TabOrder;
        var list = new List<FocusHandle>();
        foreach (var h in order) if (_members.Contains(h)) list.Add(h);
        // Tab stops rendered for the first time this frame are not in the last frame's order yet: append in render order.
        foreach (var h in _members) if (h.IsTabStop && !list.Contains(h) && !h.IsRendered(window)) list.Add(h);
        return list;
    }

    /// <summary>True when the focused element is this scope's container, a registered member, or a descendant of the container.</summary>
    public bool ContainsFocus(Window window)
    {
        var f = window.FocusedHandle;
        if (f is null) return false;
        return f.Equals(Handle) || _members.Contains(f) || Handle.ContainsFocused(window);
    }
}

/// <summary>
/// Wraps content in a focus scope. <b>Trap</b>: Tab/Shift-Tab cycle through the scope's tab stops instead of leaving it.
/// <b>AutoFocus</b>: when the scope first renders, focus moves to <see cref="InitialFocus"/>, else the first tab stop, else the
/// container. <b>Restore</b>: when the scope stops being rendered, focus returns to what was focused before it mounted
/// (needs <c>Kit.Root</c>, which notices unmounts). Only Kit controls (and handles passed to
/// <see cref="KitState.RegisterFocusable"/>) take part in the Tab cycle.
/// <code>new FocusScope("settings", Ui.Div().Child(...)).Trap().AutoFocus().Restore()</code>
/// </summary>
public sealed class FocusScope(ElementId id, Div content) : IRenderOnce
{
    bool _trap, _auto, _restore;
    FocusHandle? _initial;
    Action<KitFocusScopeState, Window, App>? _onState;

    /// <summary>Tab/Shift-Tab cycle inside the scope (modal dialogs).</summary>
    public FocusScope Trap(bool trap = true) { _trap = trap; return this; }
    /// <summary>Moves focus into the scope when it mounts.</summary>
    public FocusScope AutoFocus(bool autoFocus = true) { _auto = autoFocus; return this; }
    /// <summary>Returns focus to the element focused before mount when the scope unmounts.</summary>
    public FocusScope Restore(bool restore = true) { _restore = restore; return this; }
    /// <summary>The element to focus on mount (default: first tab stop).</summary>
    public FocusScope InitialFocus(FocusHandle? handle) { _initial = handle; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public FocusScope OnState(Func<KitFocusScopeState, Window, App, ValueTask> f) => throw new NotSupportedException();

    /// <summary>Called during render with the scope's retained state (for components built on top).</summary>
    public FocusScope OnState(Action<KitFocusScopeState, Window, App> f) { _onState = f; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var st = KitState.Get(window, id, () => new KitFocusScopeState());
        st.Handle ??= cx.FocusHandle();
        st.RestoreOnUnmount = _restore;
        var ws = KitWindowState.TryGet(window);
        if (ws is not null) { st.Generation = ws.Generation; ws.TrackScope(st); }
        bool justMounted = !st.Mounted;
        if (justMounted)
        {
            st.Mounted = true;
            st.RestoreTarget = window.FocusedHandle;
            if (_auto)
            {
                var initial = _initial;
                cx.Defer(app =>
                {
                    if (window.IsClosed) return;
                    var target = initial ?? st.TabStops(window).FirstOrDefault() ?? st.Handle;
                    window.Focus(target);
                });
            }
        }
        _onState?.Invoke(st, window, cx);
        content.TrackFocus(st.Handle);
        if (_trap)
        {
            content.CaptureKeyDown((e, w, app) =>
            {
                var k = e.Keystroke;
                if (k.Key != "tab" || k.Modifiers.Control || k.Modifiers.Alt || k.Modifiers.Platform || k.Modifiers.Function) return;
                CycleFocus(st, w, backwards: k.Modifiers.Shift);
                app.StopPropagation();
            });
            content.CaptureAction<WindowActions.FocusNext>((_, w, app) => { CycleFocus(st, w, false); app.StopPropagation(); });
            content.CaptureAction<WindowActions.FocusPrev>((_, w, app) => { CycleFocus(st, w, true); app.StopPropagation(); });
        }
        return new ScopeElement(() => { st.BeginRender(); KitState.PushScope(st); }, KitState.PopScope, content.IntoElement());
    }

    /// <summary>Moves focus to the next (or previous) tab stop of the scope, wrapping around; focuses the container when it has none.</summary>
    public static void CycleFocus(KitFocusScopeState st, Window window, bool backwards)
    {
        var stops = st.TabStops(window);
        if (stops.Count == 0) { window.Focus(st.Handle); return; }
        int ix = window.FocusedHandle is { } f ? stops.IndexOf(f) : -1;
        int next = ix < 0 ? (backwards ? stops.Count - 1 : 0) : ((ix + (backwards ? -1 : 1)) % stops.Count + stops.Count) % stops.Count;
        window.Focus(stops[next]);
    }
}
