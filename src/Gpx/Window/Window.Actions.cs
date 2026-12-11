// Action dispatch through the dispatch tree (behavior mirrors gpui/src/window.rs dispatch_action_on_node:
// global capture → window capture (root→focused) → window bubble (focused→root, a bubble listener stops propagation
// unless it calls cx.Propagate()) → global bubble).
namespace Gpx;

public sealed partial class Window
{
    /// <summary>Rejects asynchronous action listeners.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnActionListener(Type actionType, Func<IAction, DispatchPhase, Window, App, ValueTask> listener)
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Rejects asynchronous action listeners.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public void OnAction<A>(Func<A, DispatchPhase, Window, App, ValueTask> listener) where A : IAction
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Registers an action listener on the current dispatch node (call during paint).</summary>
    /// <remarks>The listener runs for actions dispatched with focus on this node or a descendant: in the Capture phase from the
    /// root down, then in the Bubble phase back up. A Bubble listener stops propagation unless it calls
    /// <c>cx.Propagate()</c>.</remarks>
    /// <param name="actionType">The action's exact runtime type.</param>
    /// <param name="listener">Called with the action, the phase, this window and the app.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void OnActionListener(Type actionType, Action<IAction, DispatchPhase, Window, App> listener)
    {
        _core.CheckThread("Window.OnActionListener");
        RequireFrame(nameof(OnActionListener));
        _nextInput.Dispatch.OnAction(actionType, listener);
    }

    /// <summary>Typed convenience over OnActionListener.</summary>
    /// <typeparam name="A">The action type, matched exactly (not derived types).</typeparam>
    /// <param name="listener">Called with the action, the phase, this window and the app.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or outside a frame (the registration would be
    /// dropped: the next frame starts with none).</exception>
    public void OnAction<A>(Action<A, DispatchPhase, Window, App> listener) where A : IAction
    {
        _core.CheckThread("Window.OnAction");
        RequireFrame(nameof(OnAction));
        _nextInput.Dispatch.OnAction(typeof(A), (a, p, w, cx) => listener((A)a, p, w, cx));
    }

    /// <summary>Dispatches an action from the focused element up to the root, then to App-level listeners.
    /// Runs after the current event/update completes (like GPUI's deferred dispatch).</summary>
    /// <remarks>The focus at the time of this call is used. Does nothing on a closed window. Use
    /// <see cref="DispatchActionNow"/> to know whether a listener handled it.</remarks>
    /// <param name="action">The action to dispatch.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public void DispatchAction(IAction action, App cx)
    {
        _core.CheckThread("Window.DispatchAction");
        CheckApp(cx);
        if (IsClosed) return;
        var focus = _focus;
        bool caused = _inputDepth > 0; // dispatched by an input listener: a replay reproduces it from the input itself
        cx.Defer(app =>
        {
            if (caused) _inputDepth++;
            try { DispatchActionFrom(focus, action, app); }
            finally { if (caused) _inputDepth--; }
        });
    }

    /// <summary>Dispatches immediately from the focused element (or from the root when no focused element was drawn). Returns
    /// true if a listener handled it.</summary>
    /// <remarks>Uses the last drawn frame's listeners. Built-in <see cref="WindowActions.FocusNext"/> and
    /// <see cref="WindowActions.FocusPrev"/> are handled when no listener stops them.</remarks>
    /// <param name="action">The action to dispatch.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>True when a listener stopped propagation (handled it); false when nothing did or the window is closed.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public bool DispatchActionNow(IAction action, App cx) { _core.CheckThread("Window.DispatchActionNow"); return DispatchActionFrom(_focus, action, cx); }

    // Every caller is a public entry point on the UI thread; api names it in the thread guard (FocusHandle.DispatchAction calls in here directly).
    internal bool DispatchActionFrom(FocusHandle? from, IAction action, App cx, string api = "Window.DispatchAction")
    {
        _core.CheckThread(api);
        CheckApp(cx);
        if (from is not null) CheckFocusOwner(from);
        if (IsClosed) return false;
        var tree = _renderedInput.Dispatch;
        int node = from is not null && tree.FocusableNode(from.Id) is { } n ? n : tree.UnfocusedTarget();
        RecordAction(action);
        bool handled;
        _inputWalks++;
        _inputDepth++;
        try { handled = DispatchActionOnNode(node, action, cx); }
        finally { _inputDepth--; EndInputWalk(); }
        if (!handled) ReportUnhandledAction(action);
        return handled;
    }

    /// <summary>Returns true when some listener handled (stopped) the action.</summary>
    internal bool DispatchActionOnNode(int node, IAction action, App cx)
    {
        var tree = _renderedInput.Dispatch;
        var path = tree.DispatchPath(node);
        var type = action.GetType();
        cx.PropagateEvent = true;

        // Global capture.
        foreach (var l in cx.GlobalActionListeners(type))
        {
            l(action, DispatchPhase.Capture, cx);
            if (IsClosed || !cx.PropagateEvent) return true;
        }
        // Window capture: root → target.
        foreach (var id in path)
            if (tree.Node(id).ActionListeners is { } ls)
                foreach (var (t, l) in ls.ToArray())
                    if (t == type) { l(action, DispatchPhase.Capture, this, cx); if (IsClosed || !cx.PropagateEvent) return true; }
        // Window bubble: target → root. Handling stops propagation by default.
        for (int i = path.Count - 1; i >= 0; i--)
            if (tree.Node(path[i]).ActionListeners is { } ls)
                foreach (var (t, l) in ls.ToArray())
                    if (t == type)
                    {
                        cx.PropagateEvent = false;
                        l(action, DispatchPhase.Bubble, this, cx);
                        if (IsClosed || !cx.PropagateEvent) return true;
                    }
        // Global bubble (most recently registered first).
        var globals = cx.GlobalActionListeners(type);
        for (int i = globals.Length - 1; i >= 0; i--)
        {
            cx.PropagateEvent = false;
            globals[i](action, DispatchPhase.Bubble, cx);
            if (IsClosed || !cx.PropagateEvent) return true;
        }
        // Built-in window actions.
        switch (action)
        {
            case WindowActions.FocusNext: FocusNext(); cx.PropagateEvent = false; return true;
            case WindowActions.FocusPrev: FocusPrev(); cx.PropagateEvent = false; return true;
        }
        cx.PropagateEvent = true;
        return false;
    }

    /// <summary>True when an action listener for this action type exists on the focused path or at App level.</summary>
    /// <param name="action">The action; only its runtime type is used.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>True when a listener in the last drawn frame's focus path or an app-level listener takes the type, or for the
    /// built-in FocusNext and FocusPrev actions.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public bool IsActionAvailable(IAction action, App cx)
    {
        _core.CheckThread("Window.IsActionAvailable");
        CheckApp(cx);
        var tree = _renderedInput.Dispatch;
        var type = action.GetType();
        return tree.AvailableActionTypes(FocusNode()).Contains(type) || cx.GlobalActionListeners(type).Length > 0
            || action is WindowActions.FocusNext or WindowActions.FocusPrev;
    }

    /// <summary>Key contexts from the root to the focused element in the last rendered frame.</summary>
    internal IReadOnlyList<KeyContext> ContextStack()
    {
        var tree = _renderedInput.Dispatch;
        return tree.ContextStack(tree.DispatchPath(FocusNode()));
    }

    /// <summary>Bindings for the action that are active for the focused element (last = highest precedence).</summary>
    /// <param name="action">The action; bindings are matched by type and Equals in the app keymap; bindings disabled by a later binding are left out.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>A new list of the bindings whose context predicate matches the last drawn frame's key contexts from the root to
    /// the focused element; empty when none.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public IReadOnlyList<KeyBinding> BindingsForAction(IAction action, App cx)
    {
        _core.CheckThread("Window.BindingsForAction");
        CheckApp(cx);
        return BindingsMatching(action, ContextStack(), cx);
    }

    /// <summary>Display text of the highest-precedence binding for the action, e.g. "cmd-shift-z", or the action name.</summary>
    /// <param name="action">The action.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>The winning binding's keystrokes separated by spaces, or <see cref="IAction.Name"/> when no binding is
    /// active.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public string KeystrokeTextFor(IAction action, App cx)
    {
        _core.CheckThread("Window.KeystrokeTextFor");
        var b = BindingsForAction(action, cx);
        return b.Count > 0 ? string.Join(" ", b[^1].Keystrokes) : action.Name;
    }
}
