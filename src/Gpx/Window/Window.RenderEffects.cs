// Kept component renders. A component in a kept view tree is the same instance on later frames, and its render can be kept as
// a kept view's is. What a render does besides building elements must then happen again: Kit's overlay requests, focus-scope
// registration and duplicate-id checks are recorded as render effects and run again in order when the render is kept. Anything
// else a render changes (a Defer or an event, a Notify, a new entity, focus handle, subscription, spawn or key binding) marks
// it as one that cannot be kept. A refresh, an animation request or a global change renders the view again next frame anyway.
namespace Gpx;

/// <summary>Counts changes a render can make that a kept render would not make again. A render that moved it cannot be kept.</summary>
internal static class RenderTaint
{
    [ThreadStatic] static ulong t_seq;
    internal static ulong Seq => t_seq;
    internal static void Note() => t_seq++;
}

public sealed partial class Window
{
    static readonly bool s_componentMemoDefault = Environment.GetEnvironmentVariable("GPX_COMPONENT_MEMO") != "0";

    /// <summary>One effect a recorded render ran, to run again when the render is kept.</summary>
    internal abstract class RenderEffectEntry { public abstract void Run(Window window, App cx); }
    sealed class RenderEffectEntry<TState>(TState state, Action<TState, Window, App> effect) : RenderEffectEntry
    {
        public override void Run(Window window, App cx) => effect(state, window, cx);
    }

    List<RenderEffectEntry>? _renderEffects;
    /// <summary>A component render is being recorded.</summary>
    internal bool RecordsRenderEffects => _renderEffects is not null;

    // Which components may keep their render (see ComponentElement): set once by Gpx.Kit for its own components, whose renders
    // depend only on their fields, on what they read through entities, element state and the text style, and on what refreshes
    // the window when it changes (focus, globals, the theme), and make every other change through RenderEffect.
    static Func<IRenderOnce, bool>? s_memoRender;
    internal static void SetMemoRender(Func<IRenderOnce, bool> which) => s_memoRender = which;

    /// <summary>
    /// Keeps the renders of the components <see cref="SetMemoRender"/> names in kept trees (default on with view reuse;
    /// GPX_COMPONENT_MEMO=0 turns it off for new windows).
    /// </summary>
    internal bool ComponentMemo { get; private set; } = s_componentMemoDefault;
    internal void SetComponentMemo(bool enabled) { _core.CheckThread("Window.ComponentMemo"); ComponentMemo = enabled; }
    /// <summary>Test hook: also keep the renders of components this returns true for.</summary>
    internal Func<IRenderOnce, bool>? MemoComponents { get; private set; }
    internal void SetMemoComponents(Func<IRenderOnce, bool>? which) { _core.CheckThread("Window.MemoComponents"); MemoComponents = which; }
    /// <summary>Component renders kept, and recorded (rendered under a capture).</summary>
    internal int ComponentMemoHits { get; private set; }
    internal int ComponentMemoRecords { get; private set; }
    /// <summary>Test hook: when set, collects the types of components whose render was kept.</summary>
    internal IReadOnlyCollection<Type>? MemoHitTypes => _memoHitTypes;
    HashSet<Type>? _memoHitTypes;
    /// <summary>Starts collecting <see cref="MemoHitTypes"/>.</summary>
    internal void CollectMemoHitTypes() => _memoHitTypes ??= new();
    internal void CountComponentMemo(IRenderOnce component, bool hit)
    {
        if (!hit) { ComponentMemoRecords++; return; }
        ComponentMemoHits++;
        _memoHitTypes?.Add(component.GetType());
    }

    internal bool MemoizesComponent(IRenderOnce component) =>
        ComponentMemo && (s_memoRender?.Invoke(component) == true || MemoComponents?.Invoke(component) == true);

    /// <summary>
    /// Runs effect now. While a component render is recorded, also records it: when a later frame keeps that render, the
    /// effect runs again at the point the component would have rendered. Use it for what a render changes outside its elements.
    /// </summary>
    internal void RenderEffect<TState>(TState state, Action<TState, Window, App> effect)
    {
        effect(state, this, _core.Root);
        _renderEffects?.Add(new RenderEffectEntry<TState>(state, effect));
    }

    /// <summary>Starts recording render effects into log; returns the log to restore.</summary>
    internal List<RenderEffectEntry>? BeginRenderEffects(List<RenderEffectEntry> log)
    {
        var outer = _renderEffects;
        _renderEffects = log;
        return outer;
    }

    /// <summary>Stops recording; outer is what BeginRenderEffects returned.</summary>
    internal void EndRenderEffects(List<RenderEffectEntry>? outer) => _renderEffects = outer;

    /// <summary>Runs the effects of a kept render again, in order.</summary>
    internal void ReplayRenderEffects(List<RenderEffectEntry> log, App cx)
    {
        foreach (var e in log) e.Run(this, cx);
    }
}
