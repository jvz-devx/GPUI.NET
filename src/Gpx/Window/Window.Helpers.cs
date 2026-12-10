// GPUI Window helpers (gpui/src/window.rs: highest_precedence_binding_for_action*, bindings_for_action_in*, listener_for,
// handler_for, replace_root). Reads the rendered dispatch tree without changing it.
namespace Gpx;

public sealed partial class Window
{
    bool _hasReplacementRoot;

    /// <summary>The binding for the action that wins for the focused element, or null (GPUI: highest_precedence_binding_for_action).</summary>
    public KeyBinding? HighestPrecedenceBindingForAction(IAction action, App cx) => LastOrNull(BindingsForActionCore(action, cx));

    /// <summary>Bindings for the action whose predicate matches the single key context (GPUI: bindings_for_action_in_context).</summary>
    public IReadOnlyList<KeyBinding> BindingsForActionInContext(IAction action, KeyContext context, App cx) => BindingsForActionInContextCore(action, context, cx);

    List<KeyBinding> BindingsForActionInContextCore(IAction action, KeyContext context, App cx)
    {
        _core.CheckThread("Window.BindingsForActionInContext");
        CheckApp(cx);
        return BindingsMatching(action, [context], cx);
    }

    /// <summary>The winning binding for the action in the key context, or null (GPUI: highest_precedence_binding_for_action_in_context).</summary>
    public KeyBinding? HighestPrecedenceBindingForActionInContext(IAction action, KeyContext context, App cx) => LastOrNull(BindingsForActionInContextCore(action, context, cx));

    /// <summary>
    /// Bindings that would run the action if focus were on focus (GPUI: bindings_for_action_in): matched against the key
    /// contexts from the root to that element in the last rendered frame. Empty when the handle was not rendered.
    /// </summary>
    public IReadOnlyList<KeyBinding> BindingsForActionIn(IAction action, FocusHandle focus, App cx) => BindingsForActionInCore(action, focus, cx);

    List<KeyBinding> BindingsForActionInCore(IAction action, FocusHandle focus, App cx)
    {
        _core.CheckThread("Window.BindingsForActionIn");
        CheckApp(cx);
        CheckFocusOwner(focus);
        var tree = _renderedInput.Dispatch;
        if (tree.FocusableNode(focus.Id) is not { } node) return [];
        return BindingsMatching(action, tree.ContextStack(tree.DispatchPath(node)), cx);
    }

    /// <summary>The winning binding for the action if focus were on focus, or null (GPUI: highest_precedence_binding_for_action_in).</summary>
    public KeyBinding? HighestPrecedenceBindingForActionIn(IAction action, FocusHandle focus, App cx) => LastOrNull(BindingsForActionInCore(action, focus, cx));

    static List<KeyBinding> BindingsMatching(IAction action, IReadOnlyList<KeyContext> ctx, App cx)
    {
        var list = new List<KeyBinding>();
        foreach (var b in cx.Keymap.BindingsForAction(action))
            if (b.Predicate is null || b.Predicate.Eval(ctx)) list.Add(b);
        return list;
    }
    static KeyBinding? LastOrNull(List<KeyBinding> l) => l.Count > 0 ? l[^1] : null;

    /// <summary>
    /// An element listener that updates entity (GPUI: listener_for): <c>.OnClick(window.ListenerFor&lt;Editor, ClickEvent&gt;(editor, OnEditorClick))</c>.
    /// Holds the entity weakly; does nothing once it is released.
    /// </summary>
    public Action<E, Window, App> ListenerFor<T, E>(Entity<T> entity, Action<T, E, Window, Context<T>> f) where T : class
    {
        _core.CheckOwner(entity.Slot);
        var weak = entity.Downgrade();
        return (e, w, app) => { w.CheckApp(app); if (weak.Upgrade() is { } live) live.Update(app, (v, c) => f(v, e, w, c)); };
    }

    /// <summary>A callback that updates entity (GPUI: handler_for). Holds the entity weakly; does nothing once it is released.</summary>
    public Action<Window, App> HandlerFor<T>(Entity<T> entity, Action<T, Window, Context<T>> f) where T : class
    {
        _core.CheckOwner(entity.Slot);
        var weak = entity.Downgrade();
        return (w, app) => { w.CheckApp(app); if (weak.Upgrade() is { } live) live.Update(app, (v, c) => f(v, w, c)); };
    }

    /// <summary>
    /// Makes a new view the window's root and re-renders (GPUI: replace_root). The window's typed handle keeps its original
    /// RootView; use <see cref="Root"/> or the returned entity. A subsequent replacement releases the previous replacement.
    /// </summary>
    public Entity<V> ReplaceRoot<V>(App cx, Func<Window, Context<V>, V> build) where V : class, IRender<V>
    {
        _core.CheckThread("ReplaceRoot");
        CheckApp(cx);
        if (IsClosed) throw new InvalidOperationException("Cannot replace the root of a closed window. Check its handle's IsOpen first.");
        return _core.Batch(() =>
        {
            var view = _core.NewEntity<V>(null, context => build(this, context), ownerWindow: this);
            var previous = _hasReplacementRoot ? _root : null;
            _root = view.ToAnyView();
            _hasReplacementRoot = true;
            Refresh();
            previous?.Entity.Release(cx);
            return view;
        });
    }
}
