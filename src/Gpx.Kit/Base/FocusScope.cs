// Focus scope: trap Tab/Shift-Tab inside a region, focus something on mount, restore focus on unmount.
// Behavior reference: modal dialogs in GPUI Kit/shadcn (focus moves in on open, Tab cycles inside, focus returns to the trigger on
// close). Built on the public focus API.
namespace Gpx.ComponentKit.Base;

/// <summary>Retained state of a <see cref="FocusScope"/>.</summary>
public sealed class KitFocusScopeState
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FocusHandle, object> s_focusable = new();
    readonly List<FocusHandle> _members = [];
    internal FocusHandle Handle = null!;
    internal bool Mounted;
    internal long Generation;
    internal FocusHandle? RestoreTarget;
    internal bool RestoreOnUnmount;

    internal KitFocusScopeState() { }

    /// <summary>The scope container's own focus handle (focused when the scope holds no tab stops).</summary>
    public FocusHandle ContainerHandle => Handle;
    /// <summary>What was focused before the scope mounted (focus returns here on unmount when restore is on).</summary>
    public FocusHandle? FocusBeforeMount => RestoreTarget;

    // A cached view can replay a registered handle without running its layout, even under a different scope.
    // Remember only whether it opted in. The rendered dispatch tree determines which scope it belongs to now.
    internal static void MarkFocusable(FocusHandle h) => s_focusable.GetValue(h, static _ => new object());
    internal void Register(FocusHandle h) { if (!_members.Contains(h)) _members.Add(h); }
    internal void BeginRender() => _members.Clear();

    // Tab stops of the scope in traversal order: members ordered by the window's tab order, unrendered ones dropped.
    internal List<FocusHandle> TabStops(Window window)
    {
        var order = window.TabOrder;
        var list = new List<FocusHandle>();
        foreach (var h in order)
            if (h.IsTabStop && s_focusable.TryGetValue(h, out _) && Handle.Contains(h, window)) list.Add(h);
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
/// <see cref="KitState.RegisterFocusable(FocusHandle)"/>) take part in the Tab cycle.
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
        // A render effect: a kept render clears the scope's members and marks it rendered this frame again (and mounts it, should
        // it have unmounted).
        window.RenderEffect((this, st), static (s, w, app) => s.Item1.Mount(s.Item2, w, app));
        content.TrackFocus(st.Handle);
        var child = content.IntoElement();
        if (_trap) child = new TrapElement(this, st, child).IntoElement();
        return new ScopeElement(() => KitState.PushScope(st), KitState.PopScope, child);
    }

    // The content Div can outlive a render. Install capture listeners on this frame's dispatch node instead of
    // appending them to the Div, so a later Trap(false) leaves both keys and actions to the normal dispatch path.
    sealed class TrapElement(FocusScope scope, KitFocusScopeState state, AnyElement child) : Element<bool, bool>
    {
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx) => (child.RequestLayout(window, cx), true);
        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
        {
            child.Prepaint(window, cx);
            return true;
        }

        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx)
        {
            window.OnKeyEvent<KeyDownEvent>(OnKey);
            window.OnActionListener(typeof(WindowActions.FocusNext), OnFocusAction);
            window.OnActionListener(typeof(WindowActions.FocusPrev), OnFocusAction);
            child.Paint(window, cx);
        }

        void OnKey(KeyDownEvent e, DispatchPhase phase, Window window, App app)
        {
            if (!scope._trap || phase != DispatchPhase.Capture) return;
            var k = e.Keystroke;
            if (k.Key != "tab" || k.Modifiers.Control || k.Modifiers.Alt || k.Modifiers.Platform || k.Modifiers.Function) return;
            CycleFocus(state, window, backwards: k.Modifiers.Shift);
            app.StopPropagation();
        }

        void OnFocusAction(IAction action, DispatchPhase phase, Window window, App app)
        {
            if (!scope._trap || phase != DispatchPhase.Capture) { app.Propagate(); return; }
            CycleFocus(state, window, backwards: action is WindowActions.FocusPrev);
            app.StopPropagation();
        }
    }

    void Mount(KitFocusScopeState st, Window window, App cx)
    {
        st.BeginRender();
        st.RestoreOnUnmount = _restore;
        var ws = KitWindowState.TryGet(window);
        if (ws is not null) { st.Generation = ws.Generation; ws.TrackScope(st); }
        if (!st.Mounted)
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
    }

    // Moves focus to the next (or previous) tab stop of the scope, wrapping around; focuses the container when it has none.
    internal static void CycleFocus(KitFocusScopeState st, Window window, bool backwards)
    {
        var stops = st.TabStops(window);
        if (stops.Count == 0) { window.Focus(st.Handle); return; }
        int ix = window.FocusedHandle is { } f ? stops.IndexOf(f) : -1;
        int next = ix < 0 ? (backwards ? stops.Count - 1 : 0) : ((ix + (backwards ? -1 : 1)) % stops.Count + stops.Count) % stops.Count;
        window.Focus(stops[next]);
    }
}
