namespace Gpx;

public sealed partial class Window
{
    internal readonly WindowViewCache ViewCache;
    internal LayoutEngine ViewLayout => _layout;

    // Cache states, unlike ordinary element state, must not survive an aborted frame.
    internal interface IViewCacheState;

    /// <summary>
    /// Plain view reuse (default on; GPX_VIEW_REUSE=0 turns it off for new windows). On: a view used as an element renders
    /// again when a State value it read changed, it or an entity it read was notified or animated, its inherited text style changed, a
    /// global changed, or the window was refreshed (<see cref="Refresh()"/>); otherwise its last element tree is laid out again in place. When that
    /// layout puts every box of the view where it was, and nothing its layout, prepaint or paint read changed, the hitboxes,
    /// listeners, dispatch nodes, tab stops and scene primitives it registered when last painted are replayed instead of
    /// prepainting and painting it (the same records and checks as <see cref="AnyView.Cached(StyleRefinement)"/>). A view
    /// records on a frame that did not render it (not on scroll-paint frames), so a view that renders every frame never records.
    /// Off: every frame renders every view, as GPUI does.
    /// </summary>
    internal bool ViewReuse { get => ViewCache.ViewReuse; set => ViewCache.SetViewReuse(value); }
    internal int ViewReuseHits => ViewCache.ViewReuseHits;
    internal int ViewReuseReplays => ViewCache.ViewReuseReplays;
    internal int CachedViewHits => ViewCache.CachedViewHits;
    internal int CachedViewMisses => ViewCache.CachedViewMisses;

    internal void MarkViewDirty(EntityId view) => ViewCache.MarkViewDirty(view);
    internal void RecordEntityAccess(EntityId id, ulong revision) => ViewCache.RecordEntityAccess(id, revision);
    internal static void TrackPaintInput(PaintInput input) => WindowViewCache.TrackPaintInput(input);
    internal void RefreshInteractionLayout() => MarkDirty(InvalidationKind.EntityNotified);

    internal Style ResolveDivBaseStyle(StyleRefinement refinement, Style? previous) => ViewCache.ResolveDivBaseStyle(refinement, previous);
    internal Style ResolveFrameDivBaseStyle(StyleRefinement refinement, DivFrameState frame) => ViewCache.ResolveFrameDivBaseStyle(refinement, frame);

    internal bool InvalidateDuringDraw(EntityId id, IReadOnlyList<Window> windows) =>
        _inFrame && _phase != FramePhase.Idle && ViewCache.InvalidateDuringDraw(id, windows);

    internal void OnEntityNotified(EntityId id)
    {
        if (ViewCache.Tracks(id))
            MarkDirty(InvalidationKind.EntityNotified, id, _reasons is null ? null : _core.EntityTypeOf(id)?.Name);
    }

    internal void OnEntitiesRetired(List<EntitySlot> retired)
    {
        var rootId = !IsClosed && _root is { } root ? root.Entity.Id : (EntityId?)null;
        EntityId? consumed = null;
        foreach (var slot in retired)
        {
            if (slot.Id == rootId)
            {
                // A window whose root was released cannot draw again. Close outside the release.
                rootId = null;
                _core.Defer(_ => { if (!IsClosed && _root is { } current && current.Entity.IsReleased) CloseInternal(fromPlatform: false); });
            }
            if (ViewCache.Retire(slot.Id)) consumed ??= slot.Id;
        }
        if (consumed is { } id) ViewCache.OnEntityRetired(id);
    }

    void EndViewFrame(bool committed)
    {
        if (_animPatchActive)
        {
            _animPatchActive = false;
            if (committed && !IsClosed) return;
            InvalidateAnimPatch();
        }
        ViewCache.EndFrame(committed);
        Replay.EndFrame();
        _elementPath = null;
        TrimElementPaths();
        if (committed && !IsClosed)
        {
            foreach (var draw in _deferred) draw.Access = default;
            return;
        }
        InvalidateAnimPatch();
        _deferred.Clear();
        _lastRoot = null;
        ForgetKeptStates();
        if (!IsClosed)
            foreach (var (key, state) in _nextState.ToArray())
                if (state is not IViewCacheState && _renderedState.TryAdd(key, state)) _nextState.Remove(key);
        DropElementStates(_nextState);
    }
}
