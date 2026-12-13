// Element-scoped state entities (GPUI: Window::use_state / use_keyed_state in gpui/src/window.rs). Behavior mirrored, code written fresh.
using System.Runtime.CompilerServices;

namespace Gpx;

public sealed partial class Window
{
    /// <summary>Depth of open debug_below scopes during paint (debug builds).</summary>
    internal int DebugBelowDepth { get; private set; }
    internal void PushDebugBelow() => DebugBelowDepth++;
    internal void PopDebugBelow() => DebugBelowDepth--;
    /// <summary>Order key for App.WindowStack: set when the window opens or becomes active.</summary>
    internal long StackSeq { get; private set; }

    /// <summary>
    /// An entity that lives as long as the calling element keeps being rendered (GPUI: window.use_keyed_state). The first call
    /// creates it with init; later frames return the same entity. It is released after the first frame in which the element
    /// did not call this (element state is dropped). Notifying it re-renders the view that called this.
    /// Call it while rendering (in Render or an IRenderOnce component), inside the element whose lifetime it should follow;
    /// key must be unique among the calls of that element.
    /// Gpx note: the entity is released explicitly when the state is dropped (GPUI drops its last strong handle).
    /// </summary>
    /// <typeparam name="T">The state type.</typeparam>
    /// <param name="key">Identifies this state within the calling element; combined with the element id path.</param>
    /// <param name="cx">The application that opened this window.</param>
    /// <param name="init">Creates the state on the first call, or after the previous entity was released.</param>
    /// <returns>The state entity. Do not release it yourself; Gpx releases it when the element stops calling this.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another application,
    /// or called outside a frame's layout or prepaint phase.</exception>
    public Entity<T> UseKeyedState<T>(ElementId key, App cx, Func<Window, Context<T>, T> init) where T : class
    {
        _core.CheckThread("Window.UseKeyedState");
        CheckApp(cx);
        if (_phase is not (FramePhase.Layout or FramePhase.Prepaint))
            throw new InvalidOperationException($"UseKeyedState<{typeof(T).Name}>(\"{key}\") was called outside rendering. Fix: call it from Render (or an IRenderOnce component's Render), not from an event handler or after the frame.");
        var entity = WithElementId(key, gid => WithElementState<UseStateSlot<T>, Entity<T>>(gid!, (slot, w) =>
        {
            if (slot is null || !slot.IsAlive)
            {
                slot = new UseStateSlot<T>(cx.New<T>(c => init(w, c)), _core);
                // Like GPUI observe_keyed_state: a notify of the state re-renders the view that owns it (or the whole window).
                var view = w.CurrentView;
                cx.Observe(slot.Entity, (_, app) => { if (w.IsClosed) return; if (view is { } v) app.Notify(v); else w.Refresh(); });
            }
            return (slot.Entity, slot);
        }));
        return entity;
    }

    /// <summary>UseKeyedState with an init that needs no context (lets C# infer T: <c>window.UseKeyedState("n", cx, () => new Counter())</c>).</summary>
    /// <typeparam name="T">The state type.</typeparam>
    /// <param name="key">Identifies this state within the calling element; combined with the element id path.</param>
    /// <param name="cx">The application that opened this window.</param>
    /// <param name="init">Creates the state on the first call, or after the previous entity was released.</param>
    /// <returns>The state entity; see <see cref="UseKeyedState{T}(ElementId, App, Func{Window, Context{T}, T})"/>.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another application,
    /// or called outside a frame's layout or prepaint phase.</exception>
    public Entity<T> UseKeyedState<T>(ElementId key, App cx, Func<T> init) where T : class
    {
        _core.CheckThread("Window.UseKeyedState");
        return UseKeyedState<T>(key, cx, (_, _) => init());
    }

    /// <summary>UseState with an init that needs no context (lets C# infer T).</summary>
    /// <typeparam name="T">The state type.</typeparam>
    /// <param name="cx">The application that opened this window.</param>
    /// <param name="init">Creates the state on the first call, or after the previous entity was released.</param>
    /// <param name="file">Filled in by the compiler with the caller's source file; do not pass it.</param>
    /// <param name="line">Filled in by the compiler with the caller's line; do not pass it.</param>
    /// <returns>The state entity; see <see cref="UseKeyedState{T}(ElementId, App, Func{Window, Context{T}, T})"/>.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another application,
    /// or called outside a frame's layout or prepaint phase.</exception>
    public Entity<T> UseState<T>(App cx, Func<T> init, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : class
    {
        _core.CheckThread("Window.UseState");
        return UseKeyedState<T>(new ElementId($"use_state:{Path.GetFileName(file)}:{line}"), cx, (_, _) => init());
    }

    /// <summary>
    /// Like UseKeyedState, keyed by the calling source line (GPUI: window.use_state with #[track_caller]). Two calls on the same
    /// line of the same element share one entity; use UseKeyedState in loops.
    /// </summary>
    /// <typeparam name="T">The state type.</typeparam>
    /// <param name="cx">The application that opened this window.</param>
    /// <param name="init">Creates the state on the first call, or after the previous entity was released.</param>
    /// <param name="file">Filled in by the compiler with the caller's source file; do not pass it.</param>
    /// <param name="line">Filled in by the compiler with the caller's line; do not pass it.</param>
    /// <returns>The state entity; see <see cref="UseKeyedState{T}(ElementId, App, Func{Window, Context{T}, T})"/>.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, <paramref name="cx"/> belongs to another application,
    /// or called outside a frame's layout or prepaint phase.</exception>
    public Entity<T> UseState<T>(App cx, Func<Window, Context<T>, T> init,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) where T : class
    {
        _core.CheckThread("Window.UseState");
        return UseKeyedState<T>(new ElementId($"use_state:{Path.GetFileName(file)}:{line}"), cx, init);
    }

    /// <summary>Element states not carried into the new frame: disposable ones (use_state slots) are disposed.</summary>
    void DropElementStates(Dictionary<(GlobalElementId, Type), object?> dropped)
    {
        if (dropped.Count == 0) return;
        List<IDisposable>? disposables = null;
        foreach (var v in dropped.Values) if (v is IDisposable d) (disposables ??= new()).Add(d);
        dropped.Clear();
        if (disposables is null) return;
        var errors = new CallbackErrors();
        foreach (var disposable in disposables) errors.Run(disposable.Dispose);
        errors.ThrowPrimary();
    }

    /// <summary>Keeps element states that a skipped Render would have touched (cached views).</summary>
    internal bool RetainElementStates(List<(GlobalElementId, Type)> keys)
    {
        if (_scene.Animation)
        {
            _keepingStates.Add(keys);
            return true;
        }
        foreach (var key in keys)
        {
            if (_nextState.ContainsKey(key)) continue;
            if (_renderedState.Remove(key, out var v)) _nextState[key] = v;
            ViewCache.RecordState(key);
            if (_phase == FramePhase.Layout) _layoutPhaseStateKeys.Add(key);
        }
        return false;
    }

    // At the end of a repaint every state belongs to layout, a replayed capture or
    // a direct call to WithElementState. The latter already moved to _nextState.
    // When all three sets survive, keep the others in place. Otherwise transfer
    // exactly the requested keys and let CommitElementStates dispose the remainder.
    List<List<(GlobalElementId, Type)>> _keepingStates = [], _keptStates = [];
    readonly List<(GlobalElementId, Type)> _directStates = [];
    bool _hasKeptStates;

    void ForgetKeptStates()
    {
        _hasKeptStates = false;
        _directStates.Clear();
        _keptStates.Clear();
        _keepingStates.Clear();
    }

    void KeepRepaintStates()
    {
        bool same = _scene.Animation && _hasKeptStates && _keepingStates.Count == _keptStates.Count;
        for (int i = 0; same && i < _keptStates.Count; i++)
            same = ReferenceEquals(_keptStates[i], _keepingStates[i]);
        if (same)
            foreach (var key in _directStates)
                if (!_nextState.ContainsKey(key)) { same = false; break; }

        _hasKeptStates = _scene.Animation;
        if (_hasKeptStates)
        {
            _directStates.Clear();
            foreach (var key in _nextState.Keys) _directStates.Add(key);
        }
        (_keptStates, _keepingStates) = (_keepingStates, _keptStates);
        _keepingStates.Clear();
        if (same)
        {
            foreach (var pair in _nextState) _renderedState.Add(pair.Key, pair.Value);
            _nextState.Clear();
            (_renderedState, _nextState) = (_nextState, _renderedState);
            return;
        }
        foreach (var keys in _keptStates)
            foreach (var key in keys) Move(key);
        foreach (var key in _layoutPhaseStateKeys) Move(key);

        void Move((GlobalElementId, Type) key)
        {
            if (!_renderedState.Remove(key, out var kept)) return;
            StateTransfers++;
            _nextState[key] = kept;
        }
    }
}

/// <summary>Element-state slot holding a use_state entity; releasing the slot releases the entity.</summary>
sealed class UseStateSlot<T>(Entity<T> entity, AppCore core) : IDisposable where T : class
{
    public Entity<T> Entity { get; } = entity;
    public bool IsAlive => core.IsAlive(Entity.Id);
    public void Dispose() { if (IsAlive) Entity.Release(core.Root); }
}
