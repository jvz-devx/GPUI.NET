// Kept component renders. A component in a kept view tree is the same instance on later frames, and its render can be kept as
// a kept view's is. What a render does besides building elements must then happen again: Kit's overlay requests, focus-scope
// registration and duplicate-id checks are recorded as render effects and run again in order when the render is kept. Anything
// else a render changes (a Defer or an event, a Notify, a new entity, focus handle, subscription, spawn or key binding) marks
// it as one that cannot be kept. A refresh, an animation request or a global change renders the view again next frame anyway.
namespace Gpx;

/// <summary>
/// What one recorded build (a component render, or a run of list rows) read, shaped and did besides building elements. A later
/// frame may keep what the build returned while <see cref="CanKeep"/> holds, and then calls <see cref="Keep"/>.
/// </summary>
internal sealed class RenderRecord
{
    WindowViewCache.AccessCapture _access = null!; // Begin creates it before the first recording
    TextSystem.LineCapture? _lines;
    readonly List<Window.RenderEffectEntry> _effects = new();
    bool _clean;

    internal void RetainLayout(LayoutEngine.RetainedLayout layout) => _access.Layout = layout;

    internal readonly record struct Scope(WindowViewCache.AccessScope Outer, TextSystem.LineCapture? Lines,
        List<Window.RenderEffectEntry>? OuterEffects, ulong Taint);

    /// <summary>The build made no change besides its render effects, and nothing it read changed since.</summary>
    public bool CanKeep(Window w) => _clean && _access.IsValid(w.ViewCache) && _access.PaintInputsAreCurrent();

    /// <summary>Keeps the build for this frame: what it read and shaped stays tracked, and its render effects run again.</summary>
    public void Keep(Window w, App cx)
    {
        w.ViewCache.RetainAccess(_access);
        cx.Core.TextSystem.RetainLines(_lines);
        w.ReplayRenderEffects(_effects, cx);
    }

    /// <summary>Starts recording a build; pass the result to <see cref="End"/> in a finally.</summary>
    public Scope Begin(Window w, App cx, int expectedIds = 0)
    {
        _clean = false;
        _effects.Clear();
        var access = _access = new(expectedIds);
        var outer = w.ViewCache.BeginAccess(access);
        var lines = cx.Core.TextSystem.BeginLineCapture();
        return new(outer, lines, w.BeginRenderEffects(_effects), RenderTaint.Seq);
    }

    /// <summary>Ends the recording. A build that made any other change than its render effects is never kept.</summary>
    public void End(in Scope scope, Window w, App cx)
    {
        w.EndRenderEffects(scope.OuterEffects);
        _lines = cx.Core.TextSystem.EndLineCapture(scope.Lines);
        w.ViewCache.SetAccessScope(scope.Outer);
        _clean = RenderTaint.Seq == scope.Taint;
    }
}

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

    // Set while a component that may keep its render renders: lists it builds may keep their rows too (UniformList).
    [ThreadStatic] static int t_keepableRenders;
    internal static bool InKeepableRender => t_keepableRenders > 0;
    internal static void EnterKeepableRender() => t_keepableRenders++;
    internal static void ExitKeepableRender() => t_keepableRenders--;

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
