// Inspector hooks: why a frame ran, per-node layout/paint data and frame stats. Everything here is gated on an
// attached IWindowInspector, so a window without one pays only a null check per invalidation and per element.
// (No GPUI equivalent with this shape; GPUI's inspector lives in gpui/src/inspector.rs behind a feature flag.)
using System.Diagnostics;

namespace Gpx;

/// <summary>What invalidated a window (inspector data).</summary>
public enum InvalidationKind
{
    /// <summary>First frame after the window opened.</summary>
    Initial,
    /// <summary>An entity rendered by this window notified (see <see cref="InvalidationReason.Entity"/>).</summary>
    EntityNotified,
    /// <summary>Window.Refresh was called outside input dispatch.</summary>
    Refresh,
    /// <summary>Window.RefreshPaint was called outside input dispatch (paint-only frame).</summary>
    RefreshPaint,
    /// <summary>Refresh or RefreshPaint while handling platform input (hover, press, scroll...; Detail names the event).</summary>
    Input,
    /// <summary>Content size or scale factor changed.</summary>
    Resize,
    /// <summary>The window became active or inactive.</summary>
    Activation,
    /// <summary>An OnNextFrame callback was registered.</summary>
    NextFrame,
    /// <summary>RequestAnimationFrame (animations).</summary>
    AnimationFrame,
    /// <summary>A hot-reload metadata update refreshed all windows.</summary>
    HotReload,
    /// <summary>The platform asked for a forced render.</summary>
    Forced,
    /// <summary>The window's light/dark appearance changed.</summary>
    Appearance,
    /// <summary>A value read while drawing changed. Detail is the optional state name.</summary>
    StateChanged,
}

/// <summary>One reason a frame was requested.</summary>
/// <param name="Kind">The kind of invalidation.</param>
/// <param name="Entity">The notifying entity for EntityNotified, or the reading view for StateChanged when known.</param>
/// <param name="Detail">Extra text such as the entity type, state name, input event type or resize size.</param>
public readonly record struct InvalidationReason(InvalidationKind Kind, EntityId? Entity = null, string? Detail = null)
{
    /// <inheritdoc/>
    public override string ToString() => Kind + (Entity is { } e ? " " + e.Value : "") + (Detail is null ? "" : " (" + Detail + ")");
}

/// <summary>One element as laid out and prepainted in a frame (inspector data).</summary>
/// <param name="Index">Position in <see cref="FrameReport.Nodes"/> (prepaint order).</param>
/// <param name="Parent">Index of the parent element, or -1 for a root.</param>
/// <param name="Depth">Nesting depth (0 = root).</param>
/// <param name="ElementType">The element's CLR type name (Div, StyledText, ViewElement`1...).</param>
/// <param name="Id">Global element id, when the element has an id.</param>
/// <param name="View">The innermost view entity rendering this element.</param>
/// <param name="Bounds">Resolved bounds in window coordinates (logical px).</param>
/// <param name="ContentMask">Clip applied to the element (window coordinates).</param>
/// <param name="LayoutStyle">The style the layout engine received for this node (size/min/max/flex/margins = its constraints).</param>
/// <param name="AvailableSpace">Available space given when this node was computed as a layout root; null for non-roots.</param>
/// <param name="SceneFirst">Scene.PrimitiveCount when the element started painting.</param>
/// <param name="SceneCount">Primitives the element and its descendants added to the scene.</param>
/// <param name="Interactivity">The element's Interactivity (base + hover/active/focus/group refinements and listeners) for Div and other
/// IInteractiveElement elements; null otherwise. Lets the inspector explain which state layer produced a value (docs/STYLING.md "Token provenance").</param>
public sealed record InspectorNode(int Index, int Parent, int Depth, string ElementType, GlobalElementId? Id, EntityId? View,
    Bounds Bounds, Bounds ContentMask, Style? LayoutStyle, AvailableSize? AvailableSpace, int SceneFirst = 0, int SceneCount = 0,
    Interactivity? Interactivity = null);

/// <summary>Stats and reasons for one drawn frame. Only produced while an inspector is attached.</summary>
public sealed class FrameReport
{
    /// <summary>Window frame number (Window.FrameCount after the frame).</summary>
    public long Frame { get; init; }
    /// <summary>True when the last element tree and layout were reused (prepaint + paint only).</summary>
    public bool PaintOnly { get; init; }
    /// <summary>Why this frame ran, in the order the invalidations happened (duplicates collapsed).</summary>
    public required IReadOnlyList<InvalidationReason> Reasons { get; init; }
    /// <summary>Render + layout time (0 for paint-only frames).</summary>
    public double LayoutMs { get; init; }
    /// <summary>Prepaint + paint time.</summary>
    public double PaintMs { get; init; }
    /// <summary>Whole Window.Draw time including <see cref="PlatformDrawMs"/>.</summary>
    public double TotalMs { get; init; }
    /// <summary>Time spent in IPlatformWindow.Draw (renderer encode/submit).</summary>
    public double PlatformDrawMs { get; init; }
    /// <summary>Scene primitive counts by kind.</summary>
    public int Quads { get; init; }
    /// <inheritdoc cref="Quads"/>
    public int Sprites { get; init; }
    /// <inheritdoc cref="Quads"/>
    public int Shadows { get; init; }
    /// <inheritdoc cref="Quads"/>
    public int Underlines { get; init; }
    /// <summary>Layout nodes allocated this frame.</summary>
    public int LayoutNodes { get; init; }
    /// <summary>Scene primitives produced.</summary>
    public int Primitives { get; init; }
    /// <summary>Line layout cache hits and misses during this frame.</summary>
    public long TextCacheHits { get; init; }
    /// <inheritdoc cref="TextCacheHits"/>
    public long TextCacheMisses { get; init; }
    /// <summary>Per-element data; empty unless <see cref="IWindowInspector.CaptureNodes"/> is true.</summary>
    public required IReadOnlyList<InspectorNode> Nodes { get; init; }
}

/// <summary>Receives a <see cref="FrameReport"/> after every frame of the windows it is attached to.</summary>
public interface IWindowInspector
{
    /// <summary>Whether to collect per-element <see cref="InspectorNode"/> data (costs an allocation per element).</summary>
    bool CaptureNodes { get; }
    /// <summary>Called on the main thread after the frame was handed to the platform.</summary>
    void OnFrame(Window window, FrameReport report);
}

public sealed partial class Window
{
    IWindowInspector? _inspector;
    List<int>? _paintFirst, _paintCount;
    internal bool InspectorActive => _inspector is not null || Diagnostics.Enabled;
    internal void DiagnosticsEnabledChanged() { if (InspectorActive) _reasons ??= new(); else { _reasons = null; _nodes = null; } }
    List<InvalidationReason>? _reasons;
    List<InspectorNode>? _nodes;
    List<int>? _nodeParents;
    Dictionary<LayoutId, AvailableSize>? _rootSpaces;
    PlatformInput? _dispatchingInput;
    bool _hotReloading;

    /// <summary>Attaches an inspector (null detaches). While none is attached no reasons, timings or nodes are collected.</summary>
    /// <value>The attached inspector, or null. Setting it replaces any inspector already attached.</value>
    /// <exception cref="InvalidOperationException">Set off the UI thread.</exception>
    public IWindowInspector? Inspector
    {
        get => _inspector;
        set
        {
            _core.CheckThread("Window.Inspector");
            bool wasActive = InspectorActive;
            _inspector = value;
            _nodes = null; _nodeParents = null; _rootSpaces = null;
            _reasons = InspectorActive ? (_reasons ?? new()) : null;
            // Views are not reused while an inspector watches, so they keep no reuse state; the next frame renders and lays
            // them out again, or paint-only frames (an animation drawn in paint) would never record or replay them.
            if (wasActive && !InspectorActive && !IsClosed) MarkDirty();
        }
    }

    /// <summary>Schedules a redraw with an explicit reason (shows up in the inspector).</summary>
    /// <param name="reason">Recorded in the next <see cref="FrameReport.Reasons"/> while an inspector or diagnostics is on.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    /// <remarks>EntityNotified, StateChanged, AnimationFrame and NextFrame only request a frame.
    /// Other kinds re-render every view like <see cref="Refresh()"/>. Does nothing on a closed window.</remarks>
    public void Refresh(InvalidationReason reason) { _core.CheckThread("Window.Refresh"); MarkDirty(reason); }

    internal void Invalidated(InvalidationKind kind, EntityId? entity = null, string? detail = null)
    {
        if (_reasons is null) return;
        if (_hotReloading) kind = InvalidationKind.HotReload;
        else if (_dispatchingInput is { } e && kind is InvalidationKind.Refresh or InvalidationKind.RefreshPaint)
        { detail = e.GetType().Name; kind = InvalidationKind.Input; }
        var r = new InvalidationReason(kind, entity, detail);
        if (!_reasons.Contains(r)) _reasons.Add(r);
    }

    internal void RefreshForHotReload()
    {
        _hotReloading = true;
        try { Refresh(); } finally { _hotReloading = false; }
    }

    internal DispatchEventResult DispatchInputTracked(PlatformInput e, App cx)
    {
        InvalidateAnimPatch();
        var prev = _dispatchingInput;
        _dispatchingInput = e;
        try { return DispatchPlatformInput(e, cx); } finally { _dispatchingInput = prev; }
    }

    // ---- per-frame capture ----
    long _t0, _tLayout, _hits0, _miss0;
    long _tDraw;
    void InspectorBeginFrame()
    {
        if (!InspectorActive) return;
        _t0 = Stopwatch.GetTimestamp();
        _hits0 = _core.TextSystem.CacheHits; _miss0 = _core.TextSystem.CacheMisses;
        if (Diagnostics.Enabled || _inspector!.CaptureNodes) { _nodes = new(); _nodeParents = new(); _rootSpaces = new(); _paintFirst = new(); _paintCount = new(); }
        else { _nodes = null; _nodeParents = null; _rootSpaces = null; _paintFirst = null; _paintCount = null; }
    }
    void InspectorLayoutDone() { if (InspectorActive) _tLayout = Stopwatch.GetTimestamp(); }
    void InspectorBeforePlatformDraw() { if (InspectorActive) _tDraw = Stopwatch.GetTimestamp(); }
    void InspectorEndFrame(bool paintOnly)
    {
        if (!InspectorActive) return;
        long end = Stopwatch.GetTimestamp();
        if (_nodes is not null)
            for (int i = 0; i < _nodes.Count; i++) _nodes[i] = _nodes[i] with { SceneFirst = _paintFirst![i], SceneCount = _paintCount![i] };
        var reasons = _reasons!.ToArray();
        _reasons.Clear();
        var report = new FrameReport
        {
            Frame = FrameCount,
            PaintOnly = paintOnly,
            Reasons = reasons,
            LayoutMs = paintOnly ? 0 : Stopwatch.GetElapsedTime(_t0, _tLayout).TotalMilliseconds,
            PaintMs = Stopwatch.GetElapsedTime(paintOnly ? _t0 : _tLayout, _tDraw).TotalMilliseconds,
            TotalMs = Stopwatch.GetElapsedTime(_t0, end).TotalMilliseconds,
            PlatformDrawMs = Stopwatch.GetElapsedTime(_tDraw, end).TotalMilliseconds,
            Quads = _scene.Quads.Count,
            Sprites = _scene.MonochromeSprites.Count + _scene.PolychromeSprites.Count,
            Shadows = _scene.Shadows.Count,
            Underlines = _scene.Underlines.Count,
            LayoutNodes = _layout.NodeCount,
            Primitives = _scene.PrimitiveCount,
            TextCacheHits = _core.TextSystem.CacheHits - _hits0,
            TextCacheMisses = _core.TextSystem.CacheMisses - _miss0,
            Nodes = (IReadOnlyList<InspectorNode>?)_nodes?.ToArray() ?? Array.Empty<InspectorNode>(),
        };
        _nodes = null; _nodeParents = null; _rootSpaces = null; _paintFirst = null; _paintCount = null;
        Diagnostics.Record(report);
        _inspector?.OnFrame(this, report);
    }

    void InspectorPaintOverlay(App cx)
    {
        if (!Diagnostics.HasOverlay) return;
        _maskStack.Clear(); _offsetStack.Clear(); _opacityStack.Clear();
        Diagnostics.RaisePaintOverlay(this, cx);
    }

    internal void InspectorPaintStart(int index) { if (_paintFirst is not null && index >= 0 && index < _paintFirst.Count) _paintFirst[index] = _scene.PrimitiveCount; }
    internal void InspectorPaintEnd(int index) { if (_paintCount is not null && index >= 0 && index < _paintCount.Count) _paintCount[index] = _scene.PrimitiveCount - _paintFirst![index]; }

    internal void InspectorRootSpace(LayoutId id, AvailableSize space) { if (_rootSpaces is not null) _rootSpaces[id] = space; }

    /// <summary>Called by AnyElement.Prepaint before the element prepaints its children; returns a token for InspectorPop.</summary>
    internal int InspectorPush(AnyElement e, GlobalElementId? id)
    {
        if (_nodes is null) return -1;
        int parent = _nodeParents!.Count > 0 ? _nodeParents[^1] : -1;
        int index = _nodes.Count;
        AvailableSize? space = _rootSpaces!.TryGetValue(e.LayoutId, out var s) ? s : null;
        _nodes.Add(new InspectorNode(index, parent, _nodeParents.Count, e.Inner.GetType().Name, id, CurrentView, e.Bounds, ContentMask,
            _layout.StyleOf(e.LayoutId), space, Interactivity: (e.Inner as IInteractiveElement)?.Interactivity));
        _nodeParents.Add(index);
        _paintFirst!.Add(0); _paintCount!.Add(0);
        return index;
    }
    internal void InspectorPop(int token) { if (token >= 0 && _nodeParents is { Count: > 0 }) _nodeParents.RemoveAt(_nodeParents.Count - 1); }
}

public sealed partial class WindowDiagnostics
{
#if DEBUG
    internal int CheckViewReuse = int.TryParse(Environment.GetEnvironmentVariable("GPX_CHECK_VIEW_REUSE"), out int interval) ? interval : 0;
    internal string? StaleViewWarning;
#endif

    /// <summary>The most recent stale-view warning for this window. Null until a Debug build with
    /// <c>GPX_CHECK_VIEW_REUSE</c> enabled detects a difference. Always null in Release.</summary>
    public string? LastStaleViewWarning =>
#if DEBUG
        StaleViewWarning;
#else
        null;
#endif

    internal Window? Owner;
    bool _enabled;
    FrameReport? _last;
    Action<Window, App>? _overlay;

    /// <summary>
    /// Off by default. When on, every frame records a <see cref="FrameReport"/> with per-node data (<see cref="Nodes"/>,
    /// <see cref="LastFrame"/>, <see cref="LastInvalidation"/>, <see cref="HitTest"/>). Costs nothing while off.
    /// </summary>
    public bool Enabled { get => _enabled; set { _enabled = value; if (!value) _last = null; Owner?.DiagnosticsEnabledChanged(); } }
    /// <summary>The last completed frame's report (null until a frame ran with diagnostics or an inspector on).</summary>
    public FrameReport? LastFrame => _last;
    /// <summary>Elements of the last frame in prepaint order (parents before children).</summary>
    public IReadOnlyList<InspectorNode> Nodes => _last?.Nodes ?? Array.Empty<InspectorNode>();
    /// <summary>Why the last frame ran, e.g. "EntityNotified 12 (Counter), Input (MouseMoveEvent)".</summary>
    public string? LastInvalidation => _last is null ? null : string.Join(", ", _last.Reasons);
    /// <summary>The innermost (last prepainted) node whose bounds and clip contain the point (window logical px), ignoring hitboxes.</summary>
    public InspectorNode? HitTest(Point p)
    {
        var nodes = Nodes;
        for (int i = nodes.Count - 1; i >= 0; i--)
            if (nodes[i].Bounds.Contains(p) && nodes[i].ContentMask.Contains(p)) return nodes[i];
        return null;
    }
    /// <summary>Called after the root painted, in the same frame, with clip/offset/opacity reset: paint highlights or a panel
    /// here (window.PaintQuad, or AnyElement.PrepaintAsRoot + Paint). Does not affect the app's layout.</summary>
    public event Action<Window, App>? PaintOverlay
    {
        add { _overlay += value; Owner?.RefreshPaint(); }
        remove { _overlay -= value; Owner?.RefreshPaint(); }
    }
    internal bool HasOverlay => _overlay is not null;
    internal void RaisePaintOverlay(Window w, App cx) => _overlay?.Invoke(w, cx);
    internal void Record(FrameReport r) { if (_enabled) _last = r; }
}
