// Fast path for consecutive paint-only animation frames where every RequestAnimationPaint() call came from
// pure-paint Canvas elements (such as Kit.ProgressBar's indeterminate sweep). Keeps the previous frame's
// InputFrame, element states, text line ownership, accessibility tree and unchanged Scene ranges in place
// and repaints only the animated Canvas elements into their recorded Scene slots. Any input, invalidation,
// state/entity/global change, side effect or primitive-count change disarms the plan and runs normal Repaint.
namespace Gpx;

internal interface IAnimPatchCanvas
{
    void RepaintForAnimationPatch(Bounds bounds, Window window, App cx);
}

public sealed partial class Window
{
    readonly record struct AnimPatchEntry(
        IAnimPatchCanvas Canvas,
        Bounds Bounds,
        Bounds ContentMask,
        float Opacity,
        TextStyleRefinement[] TextStyles,
        Point Offset,
        EntityId? View,
        SceneMark Start,
        SceneMark End);

    internal readonly record struct AnimPatchPrepaintMark(
        int Hitboxes, int HitboxOwners, int NextStates, int KeepingStates, int Deferred,
        ulong TrackedReads, int TextLines, int A11yNodes, int A11yActions, long Invalidations);

    internal readonly record struct AnimPatchPaintMark(
        SceneMark Scene, ulong AnimVersion, long Invalidations,
        int Hitboxes, int HitboxOwners, int MouseListeners, int Cursors, int HoverWatches,
        int DispatchNodes, int TabStops, int FocusOwners, int SecureFocus, PlatformInputHandler? InputHandler,
        int A11yNodes, int A11yActions, int A11yOwners, int A11yFocus, int A11yActiveDesc,
        int NextStates, int KeepingStates, int Deferred, ulong TrackedReads, int TextLines,
        TextStyleRefinement[] TextStyles);

    readonly List<AnimPatchEntry> _animPatchEntries = [];
    bool _animPatchRecording, _animPatchArmed, _animPatchActive;
    int _animPatchCanvasDepth;
    ulong _animPatchStartVersion, _animPatchRecordedCalls, _animPatchGlobals;
    int _animPatchViewReuseReplays, _animPatchCachedViewReplays;
    int _animPatchReplaysStart, _animPatchCachedStart;
    bool _animPatchReduceMotion;
    IPlatformAtlas? _animPatchAtlas;
    SceneMark _animPatchShape;

    /// <summary>Animation-only frames that repainted only recorded pure canvases (tests and profiling).</summary>
    internal int AnimPatchHits { get; private set; }
    internal bool IsRecordingAnimPatch => _animPatchRecording;
    internal void BeginAnimPatchCanvasPrepaint() => _phase = FramePhase.Prepaint;
    internal void BeginAnimPatchCanvasPaint() => _phase = FramePhase.Paint;

    internal void InvalidateAnimPatch()
    {
        _animPatchArmed = false;
        _animPatchRecording = false;
        _animPatchEntries.Clear();
    }

    bool CanUseAnimPatch(App app) =>
        ViewCache.CanReuseViews && Replay.CanReplayCachedViews
        && !InspectorActive && !CollectInputNodes
        && ActiveDrag is null && ActiveTooltip is null
        && !Replay.IsScrollPaint && !Replay.IsPaintRefreshFrame
        && !ViewCache.NeedsFullFrame && !_frames.HasFullDemand
#if DEBUG
        && Diagnostics.CheckViewReuse <= 0
#endif
        && !IsClosed;

    void BeginAnimPatchRecording(App app)
    {
        _animPatchArmed = false;
        _animPatchEntries.Clear();
        _animPatchCanvasDepth = 0;
        _animPatchRecordedCalls = 0;
        _animPatchRecording = _scene.Animation && CanUseAnimPatch(app);
        if (!_animPatchRecording) return;
        _animPatchStartVersion = _animationPaint.Version;
        _animPatchReplaysStart = ViewCache.ViewReuseReplays;
        _animPatchCachedStart = Replay.CachedViewReplays;
    }

    void FinishAnimPatchRecording(App app)
    {
        if (!_animPatchRecording) return;
        _animPatchRecording = false;
        ulong totalCalls = _animationPaint.Version - _animPatchStartVersion;
        if (totalCalls == 0 || _animPatchRecordedCalls != totalCalls || _animPatchEntries.Count == 0 || !CanUseAnimPatch(app))
        {
            _animPatchEntries.Clear();
            return;
        }
        _animPatchGlobals = _core.GlobalRevision;
        _animPatchReduceMotion = app.ReduceMotion;
        _animPatchAtlas = PlatformWindow.SpriteAtlas;
        _animPatchViewReuseReplays = ViewCache.ViewReuseReplays - _animPatchReplaysStart;
        _animPatchCachedViewReplays = Replay.CachedViewReplays - _animPatchCachedStart;
        _animPatchShape = _scene.Mark();
        _animPatchArmed = true;
    }

    internal AnimPatchPrepaintMark BeginAnimPatchPrepaint()
    {
        _animPatchCanvasDepth++;
        return new(
            _nextInput.Hitboxes.Count, _nextInput.HitboxOwners.Count,
            _nextState.Count, _keepingStates.Count, _deferred.Count,
            ViewCache.TrackedReads, _textLines.Current.Count,
            Accessibility.NodeCount, Accessibility.ActionCount, _frames.InvalidationCount);
    }

    internal bool EndAnimPatchPrepaint(in AnimPatchPrepaintMark mark)
    {
        _animPatchCanvasDepth--;
        return _animPatchCanvasDepth == 0
            && _nextInput.Hitboxes.Count == mark.Hitboxes
            && _nextInput.HitboxOwners.Count == mark.HitboxOwners
            && _nextState.Count == mark.NextStates
            && _keepingStates.Count == mark.KeepingStates
            && _deferred.Count == mark.Deferred
            && ViewCache.TrackedReads == mark.TrackedReads
            && _textLines.Current.Count == mark.TextLines
            && Accessibility.NodeCount == mark.A11yNodes
            && Accessibility.ActionCount == mark.A11yActions
            && _frames.InvalidationCount == mark.Invalidations;
    }

    internal AnimPatchPaintMark BeginAnimPatchPaint()
    {
        _animPatchCanvasDepth++;
        return new(
            _scene.Mark(), _animationPaint.Version, _frames.InvalidationCount,
            _nextInput.Hitboxes.Count, _nextInput.HitboxOwners.Count,
            _nextInput.MouseListeners.Count, _nextInput.Cursors.Count, _nextInput.HoverWatches.Count,
            _nextInput.Dispatch.Count, _nextInput.TabStops.LogCount,
            _nextInput.FocusOwners.Count, _nextInput.SecureFocus.Count, _nextInput.InputHandler,
            Accessibility.NodeCount, Accessibility.ActionCount, Accessibility.OwnerCount,
            Accessibility.FocusIndex, Accessibility.ActiveDescendantIndex,
            _nextState.Count, _keepingStates.Count, _deferred.Count,
            ViewCache.TrackedReads, _textLines.Current.Count,
            _textStyleStack.Count > 0 ? _textStyleStack.ToArray() : []);
    }

    internal void EndAnimPatchPaint(IAnimPatchCanvas canvas, Bounds bounds, bool purePrepaint, in AnimPatchPaintMark mark)
    {
        _animPatchCanvasDepth--;
        ulong animDelta = _animationPaint.Version - mark.AnimVersion;
        if (animDelta == 0 || !purePrepaint || _animPatchCanvasDepth != 0 || Replay.HasPaintCapture) return;
        var after = _scene.Mark();
        if (after.Paths != mark.Scene.Paths || after.Surfaces != mark.Scene.Surfaces
            || after.PolychromeSprites != mark.Scene.PolychromeSprites || after.MonochromeSprites != mark.Scene.MonochromeSprites)
            return;
        if (_frames.InvalidationCount - mark.Invalidations != (long)animDelta) return;
        if (_nextInput.Hitboxes.Count != mark.Hitboxes || _nextInput.HitboxOwners.Count != mark.HitboxOwners
            || _nextInput.MouseListeners.Count != mark.MouseListeners || _nextInput.Cursors.Count != mark.Cursors
            || _nextInput.HoverWatches.Count != mark.HoverWatches || _nextInput.Dispatch.Count != mark.DispatchNodes
            || _nextInput.TabStops.LogCount != mark.TabStops || _nextInput.FocusOwners.Count != mark.FocusOwners
            || _nextInput.SecureFocus.Count != mark.SecureFocus || !ReferenceEquals(_nextInput.InputHandler, mark.InputHandler))
            return;
        if (Accessibility.NodeCount != mark.A11yNodes || Accessibility.ActionCount != mark.A11yActions
            || Accessibility.OwnerCount != mark.A11yOwners || Accessibility.FocusIndex != mark.A11yFocus
            || Accessibility.ActiveDescendantIndex != mark.A11yActiveDesc)
            return;
        if (_nextState.Count != mark.NextStates || _keepingStates.Count != mark.KeepingStates
            || _deferred.Count != mark.Deferred || ViewCache.TrackedReads != mark.TrackedReads
            || _textLines.Current.Count != mark.TextLines)
            return;
        if (_animPatchEntries.Count > 0 && mark.Scene.Order < _animPatchEntries[^1].End.Order) return;

        _animPatchEntries.Add(new(canvas, bounds, ContentMask, ElementOpacity, mark.TextStyles, ElementOffset, CurrentView, mark.Scene, after));
        _animPatchRecordedCalls += animDelta;
    }

    bool TryDrawAnimationPatch(App app)
    {
        if (!_animPatchArmed || _animPatchEntries.Count == 0
            || !CanUseAnimPatch(app)
            || _core.GlobalRevision != _animPatchGlobals
            || app.ReduceMotion != _animPatchReduceMotion
            || !ReferenceEquals(PlatformWindow.SpriteAtlas, _animPatchAtlas)
            || PlatformWindow.ContentSize != _viewport || PlatformWindow.ScaleFactor != _scale)
        {
            _animPatchArmed = false;
            return false;
        }
        if (!_scene.BeginAnimationRestored())
        {
            _animPatchArmed = false;
            return false;
        }

        _frames.BeginPaintOnly();
        _textLines.Animation = true;
        _core.TextSystem.ResetAnimationFrameCounters();
        StateTransfers = 0;
        ResetFrameStacks();
        _inFrame = true;

        int deferredBefore = _deferred.Count;
        int a11yNodes = Accessibility.NodeCount, a11yActions = Accessibility.ActionCount, a11yOwners = Accessibility.OwnerCount;
        int a11yFocus = Accessibility.FocusIndex, a11yActiveDesc = Accessibility.ActiveDescendantIndex;
        var outer = WindowViewCache.SwapDrawing(ViewCache);
        var paint = FrameProfiler.Begin();
        try
        {
            SceneMark cursor = default;
            for (int i = 0; i < _animPatchEntries.Count; i++)
            {
                var entry = _animPatchEntries[i];
                if (cursor != entry.Start && !_scene.Keep(cursor, cursor, entry.Start))
                {
                    AbortAnimPatchToRepaint();
                    return false;
                }
                _maskStack.Clear(); _maskStack.Add(entry.ContentMask);
                _opacityStack.Clear(); if (entry.Opacity != 1f) _opacityStack.Add(entry.Opacity);
                _offsetStack.Clear(); if (entry.Offset != Point.Zero) _offsetStack.Add(entry.Offset);
                _textStyleStack.Clear(); if (entry.TextStyles.Length > 0) _textStyleStack.AddRange(entry.TextStyles);
                _viewStack.Clear(); if (entry.View is { } view) _viewStack.Add(view);

                entry.Canvas.RepaintForAnimationPatch(entry.Bounds, this, app);
                if (IsClosed)
                {
                    _animPatchArmed = false;
                    return true;
                }
                if (_scene.Mark() != entry.End
                    || !AnimPatchSideEffectsClean(deferredBefore, a11yNodes, a11yActions, a11yOwners, a11yFocus, a11yActiveDesc))
                {
                    AbortAnimPatchToRepaint();
                    return false;
                }
                cursor = entry.End;
            }
            if (cursor != _animPatchShape && !_scene.Keep(cursor, cursor, _animPatchShape))
            {
                AbortAnimPatchToRepaint();
                return false;
            }
            if (_scene.Mark() != _animPatchShape)
            {
                AbortAnimPatchToRepaint();
                return false;
            }
        }
        catch
        {
            InvalidateAnimPatch();
            _scene.Clear();
            _nextInput.Clear();
            _deferred.Clear();
            ResetFrameStacks();
            throw;
        }
        finally
        {
            ResetFrameStacks();
            FrameProfiler.End(FrameProfilePhase.Paint, paint);
            WindowViewCache.SwapDrawing(outer);
        }

        Diagnostics.PaintOnlyFrames++;
        Diagnostics.PaintPasses++;
        ViewCache.AddFastViewReuseReplays(_animPatchViewReuseReplays);
        Replay.ResetAnimationPatchCounters(_animPatchCachedViewReplays);
        AnimPatchHits++;
        _animPatchActive = true;
        return true;
    }

    bool AnimPatchSideEffectsClean(int deferredBefore, int a11yNodes, int a11yActions, int a11yOwners, int a11yFocus, int a11yActiveDesc) =>
        _nextInput.Hitboxes.Count == 0 && _nextInput.HitboxOwners.Count == 0
        && _nextInput.MouseListeners.Count == 0 && _nextInput.Cursors.Count == 0
        && _nextInput.HoverWatches.Count == 0 && _nextInput.Dispatch.Count == 0
        && _nextInput.TabStops.LogCount == 0 && _nextInput.FocusOwners.Count == 0
        && _nextInput.SecureFocus.Count == 0 && _nextInput.InputHandler is null
        && Accessibility.NodeCount == a11yNodes && Accessibility.ActionCount == a11yActions
        && Accessibility.OwnerCount == a11yOwners && Accessibility.FocusIndex == a11yFocus
        && Accessibility.ActiveDescendantIndex == a11yActiveDesc
        && _nextState.Count == 0 && _keepingStates.Count == 0 && _deferred.Count == deferredBefore
        && _textLines.Current.Count == 0 && !ViewCache.NeedsFullFrame
        && ActiveDrag is null && ActiveTooltip is null;

    void AbortAnimPatchToRepaint()
    {
        InvalidateAnimPatch();
        _scene.Clear();
        _nextInput.Clear();
        if (_nextState.Count > 0)
        {
            foreach (var (key, state) in _nextState) _renderedState.TryAdd(key, state);
            _nextState.Clear();
        }
        ResetFrameStacks();
        _inFrame = false;
    }
}
