// GPUI: mark_view_dirty in gpui/src/window.rs. The window schedules frames; this cache decides what survives them.
namespace Gpx;

internal sealed class WindowViewCache(Window window, AppCore core)
{
    readonly Window _window = window;
    readonly AppCore _core = core;
    LayoutEngine Layout => _window.ViewLayout;
    HashSet<EntityId> _renderedEntities = new(), _nextRenderedEntities = new();
    List<Window.ElementPath> _rootLayoutPaths = new(), _nextRootLayoutPaths = new();
    List<(GlobalElementId, Type)>? _stateCapture;
    readonly HashSet<EntityId> _pendingAnimations = new();
    readonly Dictionary<EntityId, ulong> _animatedViews = new();
    ulong _viewFrame;
    bool _refreshAll = true, _frameRefreshing = true;
    bool _trackingFrame, _retirementWake, _measuredEntity, _nextMeasuredEntity;
    bool _notifiedDuringDraw; // InvalidateDuringDraw ran since the last full frame: the next frame must render, not replay paint
    internal bool IsPaintOnlyViewFrame { get; private set; }
    ulong _trackedReads;
    HashSet<EntityId> _rootLayoutEntities = new(), _nextRootLayoutEntities = new();
    AccessScope _accessScope;
    [ThreadStatic] static AccessCapture? t_paintInputCapture;

    // A window owns the set of cells that can wake it. A cell never holds its readers alive.
    // As with entity reads, keep layout reads on a paint-only frame and publish only successful draws.
    [ThreadStatic] static WindowViewCache? t_drawing;
    internal static WindowViewCache? Drawing => t_drawing;
    internal static WindowViewCache? SwapDrawing(WindowViewCache? cache)
    {
        var outer = t_drawing;
        t_drawing = cache;
        return outer;
    }
    internal WeakReference<AppCore> StateOwner => _core.StateOwner;
    StateReads? _states, _nextStates, _layoutStates, _nextLayoutStates;

    sealed class StateReads
    {
        internal readonly HashSet<StateInput> Inputs = new();
        internal HashSet<(StateInput Input, EntityId Reader)>? Readers;

        internal void UnionWith(StateReads other)
        {
            Inputs.UnionWith(other.Inputs);
            if (other.Readers is { Count: > 0 }) (Readers ??= new()).UnionWith(other.Readers);
        }

        internal void Clear()
        {
            Inputs.Clear();
            Readers?.Clear();
        }
    }

    internal void ReadState(StateInput state)
    {
        _trackedReads++;
        var reads = _nextStates ??= new();
        reads.Inputs.Add(state);
        if (_window.InspectorActive && _window.CurrentView is { } view)
            (reads.Readers ??= new()).Add((state, view));
        _accessScope.Capture?.ReadState(state);
    }

    internal void StateChanged(StateInput state, string? name)
    {
        // A focus callback can run after paint but before this frame's reads have been published.
        var reads = _trackingFrame && _nextStates?.Inputs.Contains(state) == true ? _nextStates : _states;
        if (reads?.Inputs.Contains(state) != true) return;
        EntityId? first = null;
        if (_window.InspectorActive && reads.Readers is { } readers)
            foreach (var (input, view) in readers)
            {
                if (input != state) continue;
                if (first is null) first = view;
                else _window.Invalidated(InvalidationKind.StateChanged, view, name);
            }
        _window.MarkDirty(InvalidationKind.StateChanged, first, name);
    }

    static readonly bool s_viewReuseDefault = Environment.GetEnvironmentVariable("GPX_VIEW_REUSE") != "0";
    internal bool ViewReuse { get; private set; } = s_viewReuseDefault;
    internal void SetViewReuse(bool enabled)
    {
        _core.CheckThread("Window.ViewReuse");
        ViewReuse = enabled;
    }
    /// <summary>Plain views whose Render was skipped (their last element tree was kept).</summary>
    internal int ViewReuseHits { get; private set; }
    /// <summary>Plain views that replayed their prepaint and paint records.</summary>
    internal int ViewReuseReplays { get; private set; }

    // Window.Draw (the forced full draw test contexts use), a frame the OS forces and RequestAnimationFrame from outside any view
    // render every plain view, as a frame without reuse does.
    bool _renderAllViews, _renderingAllViews;
    // The app's GlobalRevision at the last full frame: a global changed since renders every plain view (global reads are untracked).
    ulong _globalRevision;

    internal bool CanReuseViews => ViewReuse && !_window.InspectorActive;
    /// <summary>This frame may keep plain views' element trees (not refreshed, not a forced full draw).</summary>
    internal bool CanKeepViews => IsViewCacheValid && !_renderingAllViews;
    internal ulong ViewFrame => _viewFrame;
    internal ulong GlobalRevision => _core.GlobalRevision;
    /// <summary>No capture that keeps element states and paths is open (no cached view's, no recording view's).</summary>
    internal bool OutsideRetainingCapture => _accessScope.Capture is null or { ReadsOnly: true };
    internal void CountViewReuse(bool replay) { if (replay) ViewReuseReplays++; else ViewReuseHits++; }
    internal void AddFastViewReuseReplays(int count) => ViewReuseReplays += count;

    internal bool TrackingFrame => _trackingFrame;
    internal bool NeedsFullFrame => _notifiedDuringDraw;
    internal void StartingFullFrame() => _notifiedDuringDraw = false;
    internal void RenderAllViews() => _renderAllViews = true;

    internal void Invalidate(InvalidationKind kind)
    {
        if (kind is not (InvalidationKind.EntityNotified or InvalidationKind.StateChanged or InvalidationKind.AnimationFrame or InvalidationKind.NextFrame)) _refreshAll = true;
    }

    /// <summary>Statistics for cached views (<see cref="AnyView.Cached(StyleRefinement)"/>).</summary>
    internal int CachedViewHits { get; private set; }
    /// <summary>Cached views that had to render (dirty, refreshed, or bounds/mask/text style/opacity changed).</summary>
    internal int CachedViewMisses { get; private set; }

    internal void MarkViewDirty(EntityId view) => _pendingAnimations.Add(view);

    ulong AnimationStamp(EntityId view) => _animatedViews.GetValueOrDefault(view);

    internal void BeginFrame(bool paintOnly)
    {
        RowLayoutNodes = 0;
        IsPaintOnlyViewFrame = paintOnly;
        _viewFrame++;
        _divStyleStamp = Interlocked.Increment(ref s_divStyleFrames);
        _frameRefreshing = !paintOnly && _refreshAll;
        _trackingFrame = true;
        _retirementWake = false;
        _nextRenderedEntities.Clear();
        if (paintOnly)
        {
            _nextRenderedEntities.UnionWith(_rootLayoutEntities);
            if (_layoutStates is not null) (_nextStates ??= new()).UnionWith(_layoutStates);
            foreach (var path in _rootLayoutPaths) _window.RetainElementPath(path);
        }
        else
        {
            foreach (var id in _pendingAnimations) _animatedViews[id] = _viewFrame;
            _pendingAnimations.Clear();
            _refreshAll = false;
            _renderingAllViews = _renderAllViews || _globalRevision != _core.GlobalRevision;
            _renderAllViews = false;
            _globalRevision = _core.GlobalRevision;
            Layout.BlockTopReuse = _measuredEntity;
            _nextMeasuredEntity = false;
            _nextRootLayoutEntities.Clear();
        }
    }

    internal ulong TrackedReads => _trackedReads;
    internal void MeasuredRoot(ulong before) => _nextMeasuredEntity = before != _trackedReads;
    internal void CaptureRootLayout()
    {
        _nextRootLayoutEntities.UnionWith(_nextRenderedEntities);
        if (_nextStates is not null) (_nextLayoutStates ??= new()).UnionWith(_nextStates);
    }

    internal void CommitDependencies()
    {
        _nextRenderedEntities.RemoveWhere(id => !_core.IsAlive(id));
        (_renderedEntities, _nextRenderedEntities) = (_nextRenderedEntities, _renderedEntities);
        (_states, _nextStates) = (_nextStates, _states);
        if (!IsPaintOnlyViewFrame)
        {
            (_layoutStates, _nextLayoutStates) = (_nextLayoutStates, _layoutStates);
            _nextRootLayoutEntities.RemoveWhere(id => !_core.IsAlive(id));
            (_rootLayoutEntities, _nextRootLayoutEntities) = (_nextRootLayoutEntities, _rootLayoutEntities);
            (_rootLayoutPaths, _nextRootLayoutPaths) = (_nextRootLayoutPaths, _rootLayoutPaths);
            _measuredEntity = _nextMeasuredEntity;
        }
        foreach (var (id, _) in _animatedViews)
            if (!_renderedEntities.Contains(id)) _animatedViews.Remove(id);
    }

    internal void EndFrame(bool committed)
    {
        _rowScratch?.ShrinkPool(RowLayoutNodes);
        _trackingFrame = false;
        _nextStates?.Clear();
        _nextLayoutStates?.Clear();
        _divStyleStamp = 0;
        _lastDivBaseStyle = null;
        if (_window.IsClosed) _divBaseStyles.Clear();
        _nextRenderedEntities.Clear();
        _nextRootLayoutPaths.Clear();
        _accessScope = default;
        _stateCapture = null;
        if (committed && !_window.IsClosed) return;
        _rootLayoutPaths.Clear();
        _refreshAll = true;
        _measuredEntity = true;
    }

    internal void Close()
    {
        _rowScratch = null;
        _states = _nextStates = _layoutStates = _nextLayoutStates = null;
        _renderedEntities.Clear();
        _rootLayoutEntities.Clear();
        _animatedViews.Clear();
        _pendingAnimations.Clear();
        _notifiedDuringDraw = false;
        _rootLayoutPaths.Clear();
        _nextRootLayoutPaths.Clear();
        _divBaseStyles.Clear();
    }

    internal void RecordEntityAccess(EntityId id, ulong revision)
    {
        if (!_trackingFrame || _window.IsClosed) return;
        _trackedReads++;
        _nextRenderedEntities.Add(id);
        if (_accessScope.Capture is { } capture)
            (capture.Reads ??= new()).TryAdd(id, (revision, AnimationStamp(id)));
    }

    /// <summary>
    /// A notify made while this window renders, prepaints or paints (GPUI: invalidate_view with draw_phase != None): when this
    /// window displayed id on its last committed frame and no other window did, id's cached views are invalidated for the next
    /// full frame and true is returned, so no Notify effect is queued, no observer runs and no frame is requested. The change
    /// shows on the next frame something else asks for, which is then drawn in full. Entities first read during this frame, or
    /// also shown in another window, take the normal notify path (GPUI: only windows tracking the entity invalidate it).
    /// </summary>
    internal bool InvalidateDuringDraw(EntityId id, IReadOnlyList<Window> windows)
    {
        if (!_renderedEntities.Contains(id)) return false;
        for (int i = 0; i < windows.Count; i++)
            if (!ReferenceEquals(windows[i], _window) && windows[i].ViewCache._renderedEntities.Contains(id)) return false;
        MarkViewDirty(id);
        _notifiedDuringDraw = true;
        return true;
    }

    internal bool Tracks(EntityId id) => _renderedEntities.Contains(id) || (_trackingFrame && _nextRenderedEntities.Contains(id));

    internal bool Retire(EntityId id)
    {
        _animatedViews.Remove(id);
        _pendingAnimations.Remove(id);
        return (_trackingFrame ? _nextRenderedEntities : _renderedEntities).Contains(id);
    }

    internal void OnEntityRetired(EntityId id)
    {
        if (_trackingFrame)
        {
            if (_retirementWake) return;
            _retirementWake = true;
        }
        _window.MarkDirty(InvalidationKind.EntityNotified, id);
    }

    internal bool IsViewCacheValid => !_frameRefreshing;
    internal void CountCachedView(bool hit) { if (hit) CachedViewHits++; else CachedViewMisses++; }

    internal AccessScope CurrentAccess => _accessScope;

    internal void RecordPath(Window.ElementPath path, bool layout)
    {
        _accessScope.Capture?.AddPath(path);
        if (layout) _nextRootLayoutPaths.Add(path);
    }

    internal void RecordState((GlobalElementId, Type) key) => _stateCapture?.Add(key);

    internal AccessScope SetAccessScope(AccessScope scope)
    {
        var old = _accessScope with { IsRestore = true, PreviousPaintInputCapture = t_paintInputCapture };
        t_paintInputCapture = scope.IsRestore ? scope.PreviousPaintInputCapture : scope.Capture;
        _accessScope = new(scope.Capture, scope.DeferredPaint);
        _stateCapture = scope.Capture is { ReadsOnly: false } capture ? capture.States : null;
        return old;
    }

    // Attach once when opening a capture. Restoring a scope or resuming a deferred draw must not attach it again.
    internal AccessScope BeginAccess(AccessCapture capture, AccessCapture? deferredPaint = null)
    {
        AttachAccess(capture);
        return SetAccessScope(new(capture, deferredPaint));
    }

    void AttachAccess(AccessCapture capture)
    {
        if (_accessScope.Capture is not { } parent) return;
        (parent.Children ??= new()).Add(capture);
        capture.Attached = true;
    }

    internal static void TrackPaintInput(PaintInput input) => t_paintInputCapture?.TrackPaintInput(input);

    internal void RetainAccess(AccessCapture capture)
    {
        AttachAccess(capture);
        var states = _stateCapture;
        _stateCapture = null;
        try { capture.Retain(this); }
        finally { _stateCapture = states; }
    }

    internal LayoutEngine.RetainedLayout LayoutCachedSubtree(AnyElement element, Size size, App cx)
    {
        var layout = new LayoutEngine { BlockTopReuse = true };
        using var scope = Layout.RequestInto(layout);
        element.LayoutAsRoot(AvailableSize.Definite(size), _window, cx);
        var retained = layout.CaptureLayout();
        Layout.Retain(retained);
        return retained;
    }

    internal LayoutEngine.RetainedReadScope ReadCachedLayout(AccessCapture capture) => Layout.ReadRetained(capture.Layout);

    LayoutEngine? _rowScratch;
    internal int RowLayoutNodes { get; private set; }

    internal Size LayoutRow(AnyElement element, AvailableSize available, App cx, RenderRecord record)
    {
        var scratch = _rowScratch ??= new LayoutEngine { BlockTopReuse = true };
        using var scope = Layout.RequestInto(scratch);
        try
        {
            var size = element.LayoutAsRoot(available, _window, cx);
            // Only the inspector and cached-view translation need node styles. Rows always prepaint at their new origin.
            var retained = scratch.CaptureLayout(includeStyles: false);
            RowLayoutNodes += scratch.NodeCount;
            record.RetainLayout(retained);
            Layout.Retain(retained);
            return size;
        }
        finally { scratch.FinishRow(); }
    }

    /// <summary>The index the next layout node of this window's own layout gets, or -1 when nodes go elsewhere (a cached
    /// view's separate layout) or bounds are read from a retained layout.</summary>
    internal int ViewLayoutMark => Layout.IsRedirected ? -1 : Layout.NodeCount;

    /// <summary>Copies the bounds of layout nodes [start, end) into the array (resized as needed).</summary>
    internal void CopyLayoutBounds(int start, int end, ref Bounds[] into)
    {
        int count = end - start;
        if (into.Length != count) into = new Bounds[count];
        for (int index = 0; index < count; index++) into[index] = Layout.NodeBounds(start + index);
    }

    /// <summary>Whether layout nodes [start, end) still exist and have exactly the bounds recorded.</summary>
    internal bool SameLayoutBounds(int start, int end, Bounds[] recorded)
    {
        if (start < 0 || Layout.IsRedirected || end > Layout.NodeCount || end - start != recorded.Length) return false;
        for (int index = 0; index < recorded.Length; index++)
            if (Layout.NodeBounds(start + index) != recorded[index]) return false;
        return true;
    }

    const int DivBaseStyleCapacity = 4096;
    readonly Dictionary<int, Style> _divBaseStyles = new();
    Style? _lastDivBaseStyle;

    internal Style ResolveDivBaseStyle(StyleRefinement refinement, Style? previous)
    {
        if (_window.InspectorActive) return new Style().Refine(refinement);
        if (previous is not null && previous.MatchesBase(refinement)) return previous;
        if (_lastDivBaseStyle is { } style && style.MatchesBase(refinement)) return style;
        var hash = refinement.BaseStyleBucket();
        if (_divBaseStyles.TryGetValue(hash, out style) && style.MatchesBase(refinement)) return _lastDivBaseStyle = style;
        bool replacesBucket = style is not null;
        style = new Style().Refine(refinement);
        if (replacesBucket || _divBaseStyles.Count < DivBaseStyleCapacity) _divBaseStyles[hash] = style;
        return _lastDivBaseStyle = style;
    }

    // A div checks its base style against its refinement once per frame: layout resolves it (or a paint-only frame's prepaint
    // does), and the later phases of the same frame reuse it. Each frame of any window takes a stamp no other frame used;
    // between frames the stamp is 0 and nothing is reused, so a refinement changed between frames is always seen.
    static long s_divStyleFrames;
    long _divStyleStamp;

    internal Style ResolveFrameDivBaseStyle(StyleRefinement refinement, DivFrameState frame)
    {
        if (_window.InspectorActive) return ResolveDivBaseStyle(refinement, null);
        long stamp = _divStyleStamp;
        if (stamp != 0 && frame.BaseStyleStamp == stamp && frame.BaseStyle is { } style)
        {
#if DEBUG
            WarnStaleDivStyle(style, refinement);
#endif
            return style;
        }
        style = ResolveDivBaseStyle(refinement, frame.BaseStyle);
        frame.BaseStyle = style;
        frame.BaseStyleStamp = stamp;
        return style;
    }

#if DEBUG
    static bool s_staleDivStyleWarned;

    // Debug builds only: says once per process that a div's Style changed after the div resolved it in this frame.
    static void WarnStaleDivStyle(Style style, StyleRefinement refinement)
    {
        if (s_staleDivStyleWarned || style.MatchesBase(refinement)) return;
        s_staleDivStyleWarned = true;
        Console.Error.WriteLine("[gpx] a div's Style changed after its layout in this frame; the change shows from the next frame. " +
            "Restyle a div before it lays out.");
    }
#endif

    internal readonly record struct AccessScope(AccessCapture? Capture, AccessCapture? DeferredPaint,
        bool IsRestore = false, AccessCapture? PreviousPaintInputCapture = null);

    internal sealed class AccessCapture(int expectedIds = 0)
    {
        public List<(GlobalElementId, Type)> States = new(expectedIds);
        bool _retainedStates;
        public Dictionary<EntityId, (ulong Notify, ulong Animation)>? Reads;
        public List<AccessCapture>? Children;
        List<Window.ElementPath>? _paths = expectedIds > 0 ? new(expectedIds) : null;
        Dictionary<PaintInput, ulong>? _paintInputs;
        Dictionary<StateInput, ulong>? _stateReads;
        public LayoutEngine.RetainedLayout? Layout;
        /// <summary>A parent capture holds this one in its Children, so it is never emptied for reuse.</summary>
        public bool Attached;
        ulong _checkedFrame, _checkedRevision;
        bool _valid;

        /// <summary>Notes only entity reads and paint inputs, not element states and paths: no cached view holds it, so nothing
        /// ever retains them from it (a plain view's layout capture outside any cached view; see ViewElement).</summary>
        public bool ReadsOnly;

        public void AddPath(Window.ElementPath path) { if (!ReadsOnly) (_paths ??= new()).Add(path); }

        /// <summary>Empties the capture so the state that owns it alone can fill it again.</summary>
        public void Reset()
        {
            if (_retainedStates) { States = new(States.Capacity); _retainedStates = false; }
            else States.Clear();
            Reads?.Clear();
            Children?.Clear();
            _paths?.Clear();
            _paintInputs?.Clear();
            _stateReads?.Clear();
            Layout = null;
            _checkedFrame = _checkedRevision = 0;
            _valid = false;
        }

        public void TrackPaintInput(PaintInput input) => (_paintInputs ??= new()).TryAdd(input, input.Version);
        public void ReadState(StateInput state) => (_stateReads ??= new()).TryAdd(state, state.Version);

        public bool PaintInputsAreCurrent()
        {
            if (_paintInputs is { } inputs)
                foreach (var (input, version) in inputs)
                    if (input.Version != version) return false;
            if (Children is { } children)
                foreach (var child in children)
                    if (!child.PaintInputsAreCurrent()) return false;
            return true;
        }

        public bool IsValid(WindowViewCache cache)
        {
            var revision = cache._core.DependencyRevision;
            if (_checkedFrame == cache._viewFrame && _checkedRevision == revision) return _valid;
            _checkedFrame = cache._viewFrame;
            _checkedRevision = revision;
            _valid = false;
            if (_stateReads is { } inputs)
                foreach (var (state, version) in inputs)
                    if (state.Version != version) return false;
            if (Reads is { } reads)
                foreach (var (id, stamp) in reads)
                    if (!cache._core.IsCurrentDependency(id, stamp.Notify) || cache.AnimationStamp(id) != stamp.Animation)
                        return false;
            if (Children is { } children)
                foreach (var child in children)
                    if (!child.IsValid(cache)) return false;
            return _valid = true;
        }

        public void Retain(WindowViewCache cache)
        {
            if (Layout is { } layout) cache.Layout.Retain(layout);
            if (_stateReads is { } inputs) (cache._nextStates ??= new()).Inputs.UnionWith(inputs.Keys);
            if (_paths is { } paths)
                foreach (var path in paths) cache._window.RetainElementPath(path);
            if (Reads is { } reads)
                foreach (var id in reads.Keys)
                {
                    cache._nextRenderedEntities.Add(id);
                    if (!cache._core.IsAlive(id)) cache.OnEntityRetired(id);
                }
            if (States.Count != 0) _retainedStates |= cache._window.RetainElementStates(States);
            if (Children is { } children)
                foreach (var child in children) child.Retain(cache);
        }
    }
}
