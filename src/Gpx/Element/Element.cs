// Element model (GPUI: Element / IntoElement / AnyElement / RenderOnce / Render; gpui/src/element.rs, gpui/src/view.rs).
// Lifecycle per frame, mirroring GPUI: RequestLayout (whole tree) → layout computed → Prepaint → Paint.
using System.Collections.Immutable;

namespace Gpx;

/// <summary>Anything that can become an element (GPUI: IntoElement).</summary>
public interface IIntoElement
{
    /// <summary>Converts this value into a type-erased element for one frame.</summary>
    /// <remarks>
    /// An <see cref="Entity{T}"/> whose state does not implement <see cref="IRender{T}"/> for its own type can be converted,
    /// but its first layout pass throws <see cref="InvalidOperationException"/>. Pass the model entity to a view and use
    /// that view as the child element instead.
    /// </remarks>
    /// <returns>The element. An <see cref="AnyElement"/> returns itself.</returns>
    AnyElement IntoElement();
}

/// <summary>A UI element. Implement it by subclassing <see cref="Element{TLayout, TPrepaint}"/>.</summary>
public interface IElement : IIntoElement
{
    /// <summary>Optional id. Elements with an id get a <see cref="GlobalElementId"/> and can keep state across frames.</summary>
    ElementId? ElementId { get; }
    internal LayoutId RequestLayoutErased(GlobalElementId? id, Window window, App cx);
    internal void PrepaintErased(GlobalElementId? id, Bounds bounds, Window window, App cx);
    internal void PaintErased(GlobalElementId? id, Bounds bounds, Window window, App cx);
}

/// <summary>
/// Base class for custom elements (GPUI: the Element trait). An element object is used for one frame: the state
/// returned by RequestLayout is passed by ref to Prepaint and Paint; the state returned by Prepaint is passed to Paint.
/// Use <see cref="Window.WithElementState{S, R}"/> for state that survives across frames.
/// </summary>
public abstract class Element<TLayout, TPrepaint> : IElement
{
    TLayout _layout = default!;
    TPrepaint _prepaint = default!;

    /// <summary>Optional element id (default none).</summary>
    public virtual ElementId? ElementId => null;

    /// <summary>Request a layout node (window.RequestLayout / RequestMeasuredLayout) and return per-frame layout state.</summary>
    public abstract (LayoutId LayoutId, TLayout State) RequestLayout(GlobalElementId? id, Window window, App cx);
    /// <summary>Called with the computed bounds (window coordinates, logical px): register hitboxes, compute child positions.</summary>
    public abstract TPrepaint Prepaint(GlobalElementId? id, Bounds bounds, ref TLayout layout, Window window, App cx);
    /// <summary>Emit primitives (window.PaintQuad etc.) and register input handlers.</summary>
    public abstract void Paint(GlobalElementId? id, Bounds bounds, ref TLayout layout, ref TPrepaint prepaint, Window window, App cx);

    /// <inheritdoc/>
    public AnyElement IntoElement() => new(this);

    LayoutId IElement.RequestLayoutErased(GlobalElementId? id, Window window, App cx)
    {
        var (layoutId, state) = RequestLayout(id, window, cx);
        _layout = state;
        return layoutId;
    }
    void IElement.PrepaintErased(GlobalElementId? id, Bounds bounds, Window window, App cx) => _prepaint = Prepaint(id, bounds, ref _layout, window, cx);
    void IElement.PaintErased(GlobalElementId? id, Bounds bounds, Window window, App cx) => Paint(id, bounds, ref _layout, ref _prepaint, window, cx);
}

/// <summary>A type-erased element driving one element through its frame phases (GPUI: AnyElement).</summary>
public sealed class AnyElement : IIntoElement
{
    enum Phase { Start, LayoutRequested, Prepainted, Painted }
    readonly IElement _element;
    Phase _phase;
    LayoutId _layoutId;
    Bounds _bounds;
    GlobalElementId? _globalId;
    int _inspectorIndex = -1;

    /// <summary>Wraps element.</summary>
    public AnyElement(IElement element) { _element = element; }
    /// <inheritdoc/>
    public AnyElement IntoElement() => this;
    /// <summary>The wrapped element.</summary>
    public IElement Inner => _element;
    /// <summary>The wrapped element's id.</summary>
    public ElementId? ElementId => _element.ElementId;
    /// <summary>Bounds computed during prepaint (window coordinates, logical px). A clipping div skips the prepaint of child
    /// subtrees that can't show inside its content mask, so elements in such a subtree keep the bounds of the last frame they
    /// were prepainted in.</summary>
    public Bounds Bounds => _bounds;
    /// <summary>Layout node requested in the last RequestLayout.</summary>
    public LayoutId LayoutId => _layoutId;

    /// <summary>Phase 1: request layout for this element and its children.</summary>
    /// <param name="window">The window being drawn.</param>
    /// <param name="cx">The app that owns <paramref name="window"/>.</param>
    /// <returns>The layout node of this element, for <see cref="Window.LayoutBounds"/> or a parent's child list.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="cx"/> belongs to another application than
    /// <paramref name="window"/>, or the element's own layout throws it (an interactive element with a stateful feature and no
    /// id).</exception>
    public LayoutId RequestLayout(Window window, App cx)
    {
        window.CheckApp(cx);
        var id = _element.ElementId;
        if (id is { } eid) window.PushElementId(eid);
        try
        {
            _globalId = id is null ? null : window.CurrentGlobalElementId();
            _layoutId = _element.RequestLayoutErased(_globalId, window, cx);
        }
        finally { if (id is not null) window.PopElementId(); }
        _phase = Phase.LayoutRequested;
        return _layoutId;
    }

    /// <summary>Phase 2: bounds come from the computed layout plus the window's current element offset.</summary>
    /// <param name="window">The window being drawn.</param>
    /// <param name="cx">The app that owns <paramref name="window"/>.</param>
    /// <exception cref="InvalidOperationException"><see cref="RequestLayout"/> was never called on this element, or
    /// <paramref name="cx"/> belongs to another application than <paramref name="window"/>.</exception>
    public void Prepaint(Window window, App cx)
    {
        window.CheckApp(cx);
        if (_phase == Phase.Start)
            throw new InvalidOperationException("AnyElement.Prepaint was called before RequestLayout. Fix: call RequestLayout (or LayoutAsRoot) on this element in the same frame first; custom elements must forward each phase to every child they requested layout for.");
        _bounds = window.LayoutBounds(_layoutId);
        var id = _element.ElementId;
        if (id is { } eid) window.PushElementId(eid);
        int insp = _inspectorIndex = window.InspectorPush(this, _globalId);
        try { _element.PrepaintErased(_globalId, _bounds, window, cx); }
        finally { window.InspectorPop(insp); if (id is not null) window.PopElementId(); }
        _phase = Phase.Prepainted;
    }

    /// <summary>Phase 3: paint. Each element paint is wrapped in a dispatch node (input/focus tree).</summary>
    /// <param name="window">The window being drawn.</param>
    /// <param name="cx">The app that owns <paramref name="window"/>.</param>
    /// <exception cref="InvalidOperationException">The element was not prepainted since its last layout request or paint, or
    /// <paramref name="cx"/> belongs to another application than <paramref name="window"/>.</exception>
    public void Paint(Window window, App cx)
    {
        window.CheckApp(cx);
        if (_phase != Phase.Prepainted)
            throw new InvalidOperationException($"AnyElement.Paint was called in phase {_phase}. Fix: call Prepaint on this element (from your element's Prepaint) before painting it; elements created during paint must be laid out with LayoutAsRoot and prepainted with PrepaintAt first.");
        window.PushDispatchNode();
        var id = _element.ElementId;
        if (id is { } eid) window.PushElementId(eid);
        if (_inspectorIndex >= 0) window.InspectorPaintStart(_inspectorIndex);
        try { _element.PaintErased(_globalId, _bounds, window, cx); }
        finally
        {
            if (_inspectorIndex >= 0) window.InspectorPaintEnd(_inspectorIndex);
            if (id is not null) window.PopElementId();
            window.PopDispatchNode();
        }
        _phase = Phase.Painted;
    }

    /// <summary>Requests layout and computes it as an independent root with the given available space; returns its size.</summary>
    /// <param name="availableSpace">The space the root may fill, in logical px.</param>
    /// <param name="window">The window being drawn.</param>
    /// <param name="cx">The app that owns <paramref name="window"/>.</param>
    /// <returns>The computed size in logical px.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread, or <paramref name="cx"/> belongs to another
    /// application than <paramref name="window"/>.</exception>
    public Size LayoutAsRoot(AvailableSize availableSpace, Window window, App cx)
    {
        RequestLayout(window, cx);
        window.ComputeLayout(_layoutId, availableSpace, cx);
        return window.LayoutSize(_layoutId);
    }

    /// <summary>Prepaints with the element's layout origin placed at origin (window coordinates).</summary>
    public void PrepaintAt(Point origin, Window window, App cx)
    {
        window.CheckApp(cx);
        using var offset = window.PushAbsoluteElementOffsetScope(origin);
        Prepaint(window, cx);
    }

    /// <summary>LayoutAsRoot + PrepaintAt.</summary>
    public void PrepaintAsRoot(Point origin, AvailableSize availableSpace, Window window, App cx)
    {
        LayoutAsRoot(availableSpace, window, cx);
        PrepaintAt(origin, window, cx);
    }
}

/// <summary>A view: an entity that renders an element tree each frame (GPUI: Render).</summary>
/// <example>
/// A view: its fields are the state, and Render turns them into elements. A click handler made with <see
/// cref="Context{T}.Listener{E}(Action{T,E,Window,Context{T}})"/> updates the view and notifies, so the window renders it
/// again.
/// <code>
/// public sealed class CounterView : IRender&lt;CounterView&gt;
/// {
///     public int Count { get; private set; }
///
///     public IIntoElement Render(Window window, Context&lt;CounterView&gt; cx) =&gt;
///         Ui.Div().Flex().Gap2().P4()
///             .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel($"Count: {Count}").Child($"Count: {Count}"))
///             .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("Increment").Child("+")
///                 .OnClick(cx.Listener&lt;ClickEvent&gt;((self, e, window, cx) =&gt;
///                 {
///                     self.Count++;
///                     cx.Notify();
///                 })));
/// }
/// </code>
/// </example>
public interface IRender<T> where T : class
{
    /// <summary>Builds this frame's element tree. Called when the view, or an entity it read while rendering, was notified, when
    /// a global changed, or when its window refreshed.</summary>
    /// <param name="window">The window being drawn.</param>
    /// <param name="cx">This view's context; Notify, Listener and Spawn here act on the view's entity.</param>
    /// <returns>The element tree for this frame.</returns>
    /// <remarks>Runs on the UI thread during the render phase. Keep it free of side effects other than reading state: a Notify of an
    /// entity this window displays only invalidates it for the next frame.</remarks>
    IIntoElement Render(Window window, Context<T> cx);
}

/// <summary>
/// A stateless component rendered once into elements (GPUI: RenderOnce + derive(IntoElement)). Implementing types are
/// elements automatically.
/// </summary>
public interface IRenderOnce : IIntoElement
{
    /// <summary>Builds the component's elements (called once per frame the component is used).</summary>
    IIntoElement Render(Window window, App cx);
    AnyElement IIntoElement.IntoElement() => new(new ComponentElement(this));
}

/// <summary>Element wrapper for <see cref="IRenderOnce"/> components.</summary>
/// <remarks>A component in a kept view tree is the same instance on later frames and is laid out again. An
/// component that <see cref="Window.SetMemoRender"/> names then renders under a capture from its second layout on, and a later layout keeps what it
/// rendered while nothing that render read changed: no entity it read notified or animated, and no paint input it read (a scroll
/// offset) changed. A refreshed frame (Window.Refresh, a focus change, a global change) renders its view again, so the component
/// is a new instance then; the text style and everything else the kept tree around it decides are unchanged, or the view would
/// have rendered again. The render effects it recorded
/// run again (see <see cref="Window.RenderEffect"/>). A render that made any other change, or laid out another component while
/// it rendered, is not kept (see <see cref="RenderTaint"/>).</remarks>
internal sealed class ComponentElement(IRenderOnce component) : Element<AnyElement, bool>
{
    sealed class Memo
    {
        public AnyElement? Kept;
        public WindowViewCache.AccessCapture Access = new();
        public TextSystem.LineCapture? Lines;
        public readonly List<Window.RenderEffectEntry> Effects = new();
    }

    Memo? _memo;

    /// <inheritdoc/>
    public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        // Laid out while another component's render is recorded: that render would not lay this out again when kept.
        if (window.RecordsRenderEffects) RenderTaint.Note();
        var child = window.MemoizesComponent(component) ? RenderMemo(window, cx) : component.Render(window, cx).IntoElement();
        return (child.RequestLayout(window, cx), child);
    }

    AnyElement RenderMemo(Window w, App cx)
    {
        var m = _memo;
        if (m is null)
        {
            // Most instances are laid out once (their view renders every frame): the first layout records nothing.
            _memo = new();
            return component.Render(w, cx).IntoElement();
        }
        if (m.Kept is { } kept && m.Access.IsValid(w.ViewCache) && m.Access.PaintInputsAreCurrent())
        {
            w.ViewCache.RetainAccess(m.Access);
            cx.Core.TextSystem.RetainLines(m.Lines);
            w.ReplayRenderEffects(m.Effects, cx);
            w.CountComponentMemo(component, hit: true);
            return kept;
        }
        m.Kept = null;
        m.Effects.Clear();
        var access = m.Access = new();
        var outer = w.ViewCache.BeginAccess(access);
        var lines = cx.Core.TextSystem.BeginLineCapture();
        var outerEffects = w.BeginRenderEffects(m.Effects);
        ulong taint = RenderTaint.Seq;
        AnyElement child;
        try { child = component.Render(w, cx).IntoElement(); }
        finally
        {
            w.EndRenderEffects(outerEffects);
            m.Lines = cx.Core.TextSystem.EndLineCapture(lines);
            w.ViewCache.SetAccessScope(outer);
        }
        if (RenderTaint.Seq == taint) m.Kept = child;
        w.CountComponentMemo(component, hit: false);
        return child;
    }
    /// <inheritdoc/>
    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx) { child.Prepaint(window, cx); return true; }
    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool p, Window window, App cx) => child.Paint(window, cx);
}

/// <summary>A type-erased view handle (GPUI: AnyView).</summary>
public sealed class AnyView : IIntoElement
{
    readonly Func<IElement> _factory;
    readonly Func<StyleRefinement, IElement>? _cachedFactory;
    internal AnyView(AnyEntity entity, Func<IElement> factory, Func<StyleRefinement, IElement>? cachedFactory = null)
    { Entity = entity; _factory = factory; _cachedFactory = cachedFactory; }
    /// <summary>The view's entity.</summary>
    public AnyEntity Entity { get; }
    /// <summary>The view's entity id.</summary>
    public EntityId EntityId => Entity.Id;
    /// <inheritdoc/>
    public AnyElement IntoElement() => new(_factory());

    /// <summary>
    /// This view with caching (GPUI: AnyView::cached): its outer box is laid out with style (give it a size, e.g.
    /// <c>new StyleRefinement().SizeFull()</c>), and Render runs only when the view (or a view inside it) was notified, its
    /// bounds/content mask/text style/opacity changed, or the window was refreshed. Use it for expensive views that change
    /// rarely, such as panes next to a frequently updating one.
    /// </summary>
    public AnyView Cached(StyleRefinement style)
    {
        ArgumentNullException.ThrowIfNull(style);
        var make = _cachedFactory ?? throw new InvalidOperationException("This AnyView cannot be cached. Fix: create it with entity.ToAnyView().");
        return new AnyView(Entity, () => make(style), _cachedFactory);
    }
    /// <summary>Cached with a style built fluently: <c>view.Cached(s => s.SizeFull())</c>.</summary>
    public AnyView Cached(Func<StyleRefinement, StyleRefinement> style) => Cached(style(new StyleRefinement()));
}

/// <summary>Identifies an element among its siblings: a name, a number, or both (GPUI: ElementId).</summary>
/// <param name="Name">The name part, or null.</param>
/// <param name="Number">The number part, or null.</param>
public readonly record struct ElementId(string? Name, long? Number)
{
    /// <summary>A named id.</summary>
    /// <param name="name">The name.</param>
    public ElementId(string name) : this(name, null) { }
    /// <summary>A numbered id (list rows).</summary>
    /// <param name="number">The number, for example a row index.</param>
    public ElementId(long number) : this(null, number) { }
    /// <summary>A named id.</summary>
    /// <param name="name">The name.</param>
    /// <returns>An id with only a name.</returns>
    public static implicit operator ElementId(string name) => new(name, null);
    /// <summary>A numbered id.</summary>
    /// <param name="number">The number.</param>
    /// <returns>An id with only a number.</returns>
    public static implicit operator ElementId(int number) => new(null, number);
    /// <summary>A numbered id.</summary>
    /// <param name="number">The number.</param>
    /// <returns>An id with only a number.</returns>
    public static implicit operator ElementId(long number) => new(null, number);
    /// <summary>A name plus number, e.g. ("row", i).</summary>
    /// <param name="t">The name and number.</param>
    /// <returns>An id with both parts; ("row", 3) differs from ("row", 4) and from "row".</returns>
    public static implicit operator ElementId((string Name, int Number) t) => new(t.Name, t.Number);
    /// <inheritdoc/>
    public override string ToString() => Name is null ? Number?.ToString() ?? "?" : Number is null ? Name : $"{Name}-{Number}";
}

/// <summary>The path of element ids from the window root to an element (GPUI: GlobalElementId). Value equality.</summary>
public sealed class GlobalElementId : IEquatable<GlobalElementId>
{
    readonly ImmutableArray<ElementId> _path;
    readonly int _hash;
    /// <summary>Snapshots the path so subsequent changes to the caller's array cannot change this key.</summary>
    public GlobalElementId(params ElementId[] path) : this(ImmutableArray.CreateRange(path)) { }

    /// <summary>Builds a stable key from a path without requiring an intermediate array for individual arguments.</summary>
    public static GlobalElementId FromPath(params ReadOnlySpan<ElementId> path) => new(ImmutableArray.Create(path));

    internal GlobalElementId(ImmutableArray<ElementId> path)
    {
        _path = path;
        var h = new HashCode();
        foreach (var p in path) h.Add(p);
        _hash = h.ToHashCode();
    }
    /// <summary>The ids from the root to the element.</summary>
    public IReadOnlyList<ElementId> Path => _path;
    /// <summary>The element's own id.</summary>
    public ElementId Last => _path[^1];
    /// <inheritdoc/>
    public bool Equals(GlobalElementId? other)
    {
        if (other is null || other._hash != _hash || other._path.Length != _path.Length) return false;
        for (int i = 0; i < _path.Length; i++) if (!_path[i].Equals(other._path[i])) return false;
        return true;
    }
    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as GlobalElementId);
    /// <inheritdoc/>
    public override int GetHashCode() => _hash;
    /// <summary>The stable path used by accessibility, focus and input recordings. Use the complete path as an opaque key;
    /// individual <see cref="ElementId.ToString"/> values are display text and can be ambiguous.</summary>
    public override string ToString()
    {
        if (_path.Length == 1) return Segment(_path[0]);
        var path = new System.Text.StringBuilder();
        foreach (var id in _path)
        {
            if (path.Length != 0) path.Append('/');
            path.Append(Segment(id));
        }
        return path.ToString();
    }

    // Keep existing numeric and name-number paths (including view-1 and overlay-2). Quote a literal that
    // could be read as either. A negative tuple needs its own tag: ("a", -1) and ("a-", 1) both print a--1.
    static string Segment(ElementId id)
    {
        string? number = id.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (id.Name is not { } name) return number ?? "~d";
        name = name.Replace("~", "~0").Replace("/", "~1");
        if (number is not null)
            return name.Length == 0 || id.Number < 0 ? "~p" + number + ":" + name : name + "-" + number;

        int end = name.LastIndexOf('-') + 1;
        return name.Length == 0 || (end < name.Length && !name.AsSpan(end).ContainsAnyExceptInRange('0', '9'))
            ? "~s" + name : name;
    }
}

/// <summary>Handle of a node in the window's layout tree (GPUI: LayoutId).</summary>
/// <remarks>Constructing an ID from an integer creates an unbound local index. A window-issued ID retains its origin for
/// layout lookups; equality still compares index values.</remarks>
public readonly record struct LayoutId(int Value)
{
    internal LayoutId(int value, long origin) : this(value) => Origin = origin;
    internal long Origin { get; }

    /// <inheritdoc/>
    public bool Equals(LayoutId other) => Value == other.Value;
    /// <inheritdoc/>
    public override int GetHashCode() => Value.GetHashCode();
}
