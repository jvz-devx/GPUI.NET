// GPUI Window helpers (gpui/src/window.rs: bindings_for_action_in*, listener_for,
// handler_for, replace_root). Reads the rendered dispatch tree without changing it.
namespace Gpx;

public sealed partial class Window
{
    bool _hasReplacementRoot;

    /// <summary>Bindings for the action whose predicate matches the single key context (GPUI: bindings_for_action_in_context).</summary>
    /// <param name="action">The action; bindings are matched by type and Equals.</param>
    /// <param name="context">The one key context the predicates are evaluated against, as if it were the whole path.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>A new list in keymap order (last = highest precedence); empty when none match.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application.</exception>
    public IReadOnlyList<KeyBinding> BindingsForActionInContext(IAction action, KeyContext context, App cx)
    {
        _core.CheckThread("Window.BindingsForActionInContext");
        CheckApp(cx);
        return BindingsMatching(action, [context], cx);
    }

    /// <summary>
    /// Bindings that would run the action if focus were on focus (GPUI: bindings_for_action_in): matched against the key
    /// contexts from the root to that element in the last rendered frame. Empty when the handle was not rendered.
    /// </summary>
    /// <param name="action">The action; bindings are matched by type and Equals.</param>
    /// <param name="focus">The element whose key context path is used.</param>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <returns>A new list in keymap order (last = highest precedence).</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> or <paramref name="focus"/>
    /// belongs to another application.</exception>
    public IReadOnlyList<KeyBinding> BindingsForActionIn(IAction action, FocusHandle focus, App cx)
    {
        _core.CheckThread("Window.BindingsForActionIn");
        CheckApp(cx);
        CheckFocusOwner(focus);
        var tree = _renderedInput.Dispatch;
        if (tree.FocusableNode(focus.Id) is not { } node) return [];
        return BindingsMatching(action, tree.ContextStack(tree.DispatchPath(node)), cx);
    }

    static List<KeyBinding> BindingsMatching(IAction action, IReadOnlyList<KeyContext> ctx, App cx)
    {
        var list = new List<KeyBinding>();
        foreach (var b in cx.Keymap.BindingsForAction(action))
            if (b.Predicate is null || b.Predicate.Eval(ctx)) list.Add(b);
        return list;
    }

    /// <summary>
    /// An element listener that updates entity (GPUI: listener_for): <c>.OnClick(window.ListenerFor&lt;Editor, ClickEvent&gt;(editor, OnEditorClick))</c>.
    /// Holds the entity weakly; does nothing once it is released.
    /// </summary>
    /// <typeparam name="T">The entity's state type.</typeparam>
    /// <typeparam name="E">The event type the listener receives.</typeparam>
    /// <param name="entity">The entity to update; it is not kept alive by the listener.</param>
    /// <param name="f">Called inside an update of <paramref name="entity"/> with its state, the event, the window and its context.</param>
    /// <returns>A listener that runs <paramref name="f"/> in <c>entity.Update</c>, with the update's exceptions
    /// (<see cref="EntityAlreadyBorrowedException"/> on a re-entrant update), and throws InvalidOperationException when invoked
    /// with a window or app of another application.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="entity"/> belongs to another application.</exception>
    public Action<E, Window, App> ListenerFor<T, E>(Entity<T> entity, Action<T, E, Window, Context<T>> f) where T : class
    {
        _core.CheckOwner(entity.Slot);
        var weak = entity.Downgrade();
        return (e, w, app) => { w.CheckApp(app); if (weak.Upgrade() is { } live) live.Update(app, (v, c) => f(v, e, w, c)); };
    }

    /// <summary>A callback that updates entity (GPUI: handler_for). Holds the entity weakly; does nothing once it is released.</summary>
    /// <typeparam name="T">The entity's state type.</typeparam>
    /// <param name="entity">The entity to update; it is not kept alive by the callback.</param>
    /// <param name="f">Called inside an update of <paramref name="entity"/> with its state, the window and its context.</param>
    /// <returns>A callback that runs <paramref name="f"/> in <c>entity.Update</c>, like <see cref="ListenerFor{T, E}(Entity{T}, Action{T, E, Window, Context{T}})"/>.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="entity"/> belongs to another application.</exception>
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
    /// <remarks>The new view is owned by the window and released when it closes. The original root view is not released.</remarks>
    /// <typeparam name="V">The new root view type.</typeparam>
    /// <param name="cx">The context of the application that opened this window.</param>
    /// <param name="build">Called once, synchronously, with this window and the new entity's context; returns its state.</param>
    /// <returns>The new root view.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another
    /// application, the window is closed, the application is quitting, or <paramref name="build"/> returned null.</exception>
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
