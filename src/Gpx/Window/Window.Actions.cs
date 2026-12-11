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
    public void OnActionListener(Type actionType, Action<IAction, DispatchPhase, Window, App> listener)
    {
        _core.CheckThread("Window.OnActionListener");
        RequireFrame(nameof(OnActionListener));
        _nextInput.Dispatch.OnAction(actionType, listener);
    }

    /// <summary>Typed convenience over OnActionListener.</summary>
    public void OnAction<A>(Action<A, DispatchPhase, Window, App> listener) where A : IAction
    {
        _core.CheckThread("Window.OnAction");
        RequireFrame(nameof(OnAction));
        _nextInput.Dispatch.OnAction(typeof(A), (a, p, w, cx) => listener((A)a, p, w, cx));
    }

    /// <summary>Dispatches an action from the focused element up to the root, then to App-level listeners.
    /// Runs after the current event/update completes (like GPUI's deferred dispatch).</summary>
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

    /// <summary>Dispatches immediately from the given focus handle (or the root). Returns true if a listener handled it.</summary>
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
    public IReadOnlyList<KeyBinding> BindingsForAction(IAction action, App cx)
    {
        _core.CheckThread("Window.BindingsForAction");
        CheckApp(cx);
        return BindingsMatching(action, ContextStack(), cx);
    }

    /// <summary>Display text of the highest-precedence binding for the action, e.g. "cmd-shift-z", or the action name.</summary>
    public string KeystrokeTextFor(IAction action, App cx)
    {
        _core.CheckThread("Window.KeystrokeTextFor");
        var b = BindingsForAction(action, cx);
        return b.Count > 0 ? string.Join(" ", b[^1].Keystrokes) : action.Name;
    }
}
