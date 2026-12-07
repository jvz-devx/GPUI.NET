// Cached-view replay (GPUI: Window::reuse_prepaint / reuse_paint in gpui/src/window.rs; PrepaintStateIndex / PaintIndex ranges).
// On a cache hit, a cached view copies what its subtree registered in the frame it was last painted (hitboxes, mouse
// listeners, cursors, dispatch nodes, tab stops, focus owners, IME handler, scene primitives) instead of laying out,
// prepainting and painting the subtree again. Behavior mirrored, code written fresh. Owner: agent B.
namespace Gpx;

/// <summary>What a cached view's subtree registered during prepaint.</summary>
internal sealed class PrepaintRecord
{
    public Hitbox[] Hitboxes = [];
    public (HitboxId Id, GlobalElementId Owner)[] HitboxOwners = [];
    /// <summary>Child view → parent view links inside the subtree (so a nested view's notify still dirties the cached view).</summary>
    public (EntityId Child, EntityId Parent)[] ViewLinks = [];
    /// <summary>False when the subtree deferred draws (they prepaint/paint after the root, outside the range).</summary>
    public bool Replayable;
}

/// <summary>What a cached view's subtree registered during paint.</summary>
internal sealed class PaintRecord
{
    public SceneRange Scene = new();
    public IPlatformAtlas? Atlas;
    public Action<PlatformInput, DispatchPhase, Window, App>[] MouseListeners = [];
    public (HitboxId? Hitbox, CursorStyle Style)[] Cursors = [];
    public DispatchNode[] DispatchNodes = [];
    public (int[] Path, FocusHandle Handle)[] TabStops = [];
    public (FocusId Id, GlobalElementId Owner)[] FocusOwners = [];
    public FocusId[] SecureFocus = [];
    public PlatformInputHandler? InputHandler;
    /// <summary>Whether accessibility collection was on when this was recorded (replayed only in a frame with the same setting).</summary>
    public bool Accessibility;
    /// <summary>Accessibility nodes (Parent range-relative, -1 = the node the range hung under), their action handlers, and
    /// range-relative focus / active-descendant indices (-1 = none in the range).</summary>
    public AccessibilityNode[] A11yNodes = [];
    public ((string Id, AccessibilityAction Action) Key, Action<Window, App> Handler)[] A11yActions = [];
    public int A11yFocus = -1, A11yActiveDescendant = -1;
    public (int Index, FocusHandle Owner)[] A11yActiveDescendantFor = [];
    /// <summary>False when the subtree painted surfaces (their per-frame registration is not replayed).</summary>
    public bool Replayable;
    internal PaintRecord WithAccessibility(Window w, PaintMark m) => w.CaptureAccessibility(this, m);
}

internal readonly record struct PrepaintMark(int Hitboxes, int Deferred, List<(EntityId, EntityId)>? OuterViewLinks);
internal readonly record struct PaintMark(SceneMark Scene, int MouseListeners, int Cursors, int DispatchNodes, int TabStops,
    PlatformInputHandler? InputHandler, int Surfaces, int A11yNodes, int A11yFocus, int A11yActiveDescendant, int A11yActiveDescendantFor);

public sealed partial class Window
{
    bool _paintRequested, _replayAllowed;
    int _surfacePaints;
    List<(EntityId, EntityId)>? _viewLinkCapture;

    /// <summary>
    /// Cached-view replay (default on): on a cache hit, a cached view copies the scene primitives, hitboxes, mouse listeners,
    /// cursors, dispatch nodes and tab stops its subtree registered when it was last painted, without layout, prepaint or paint
    /// of the subtree (GPUI: reuse_prepaint/reuse_paint). Off: a cache hit still skips Render but lays out and paints the kept
    /// element tree. Replay is skipped automatically in paint-only frames, after RefreshPaint, while an inspector or input-node
    /// collection is on, and for subtrees that defer draws or paint surfaces. With accessibility on, the subtree's accessibility
    /// nodes, actions and focus are replayed too.
    /// </summary>
    public bool CachedViewReplay { get; set; } = true;
    /// <summary>Cache hits that were replayed (no layout, prepaint or paint of the subtree).</summary>
    public int CachedViewReplays { get; private set; }

    /// <summary>True when this frame may replay cached subtrees.</summary>
    internal bool CanReplayCachedViews => CachedViewReplay && _replayAllowed && Inspector is null && !_collectInputNodes;

    void ReplayBeginFullFrame() { _replayAllowed = !_paintRequested; _paintRequested = false; }
    void ReplayBeginPaintOnlyFrame() { _replayAllowed = false; _paintRequested = false; }

    internal PrepaintMark MarkPrepaint()
    {
        var outer = _viewLinkCapture;
        _viewLinkCapture = [];
        return new(_nextInput.Hitboxes.Count, _deferred.Count, outer);
    }

    internal PrepaintRecord CapturePrepaint(PrepaintMark m)
    {
        var hitboxes = _nextInput.Hitboxes.GetRange(m.Hitboxes, _nextInput.Hitboxes.Count - m.Hitboxes).ToArray();
        var owners = new List<(HitboxId, GlobalElementId)>();
        foreach (var h in hitboxes) if (_nextInput.HitboxOwners.TryGetValue(h.Id, out var o)) owners.Add((h.Id, o));
        var links = _viewLinkCapture!.ToArray();
        _viewLinkCapture = m.OuterViewLinks;
        _viewLinkCapture?.AddRange(links);
        return new PrepaintRecord { Hitboxes = hitboxes, HitboxOwners = owners.ToArray(), ViewLinks = links, Replayable = _deferred.Count == m.Deferred };
    }

    internal void ReplayPrepaint(PrepaintRecord r)
    {
        _nextInput.Hitboxes.AddRange(r.Hitboxes);
        foreach (var (id, owner) in r.HitboxOwners) _nextInput.HitboxOwners[id] = owner;
        foreach (var (child, parent) in r.ViewLinks) { _viewParents[child] = parent; _viewLinkCapture?.Add((child, parent)); }
        _hitTestStale = true;
        CachedViewReplays++;
    }

    internal PaintMark MarkPaint() => new(_scene.Mark(), _nextInput.MouseListeners.Count, _nextInput.Cursors.Count,
        _nextInput.Dispatch.MarkRange(), _nextInput.TabStops.LogCount, _nextInput.InputHandler, _surfacePaints,
        _a11yNext.Count, _a11yFocusNext, _a11yActiveDescNext, _a11yActiveDescForNext.Count);

    internal PaintRecord CapturePaint(PaintMark m)
    {
        var nodes = _nextInput.Dispatch.CaptureRange(m.DispatchNodes);
        var owners = new List<(FocusId, GlobalElementId)>();
        var secure = new List<FocusId>();
        foreach (var n in nodes)
        {
            if (n.Focus is { } f && _nextInput.FocusOwners.TryGetValue(f.Id, out var o)) owners.Add((f.Id, o));
            if (n.Focus is { } sf && _nextInput.SecureFocus.Contains(sf.Id)) secure.Add(sf.Id);
        }
        var scene = _scene.Capture(m.Scene);
        return new PaintRecord
        {
            Scene = scene,
            Atlas = scene.MonochromeSprites.Length != 0 || scene.PolychromeSprites.Length != 0 ? PlatformWindow.SpriteAtlas : null,
            MouseListeners = _nextInput.MouseListeners.GetRange(m.MouseListeners, _nextInput.MouseListeners.Count - m.MouseListeners).ToArray(),
            Cursors = _nextInput.Cursors.GetRange(m.Cursors, _nextInput.Cursors.Count - m.Cursors).ToArray(),
            DispatchNodes = nodes,
            TabStops = _nextInput.TabStops.CaptureLog(m.TabStops),
            FocusOwners = owners.ToArray(),
            SecureFocus = secure.ToArray(),
            InputHandler = ReferenceEquals(_nextInput.InputHandler, m.InputHandler) ? null : _nextInput.InputHandler,
            Replayable = _surfacePaints == m.Surfaces,
        }.WithAccessibility(this, m);
    }

    // Accessibility part of a paint record (the frame lists live in Interactivity/Accessibility.cs; read here, not changed there).
    internal PaintRecord CaptureAccessibility(PaintRecord r, PaintMark m)
    {
        r.Accessibility = _accessibilityActive;
        if (!_accessibilityActive) return r;
        int n0 = m.A11yNodes, count = _a11yNext.Count - n0;
        var nodes = new AccessibilityNode[count];
        var actions = new List<((string, AccessibilityAction), Action<Window, App>)>();
        for (int i = 0; i < count; i++)
        {
            var n = _a11yNext[n0 + i];
            nodes[i] = n with { Index = i, Parent = n.Parent >= n0 ? n.Parent - n0 : -1 };
            foreach (var a in Enum.GetValues<AccessibilityAction>())
                if (_a11yActionsNext.TryGetValue((n.Id, a), out var h)) actions.Add(((n.Id, a), h));
        }
        r.A11yNodes = nodes;
        r.A11yActions = actions.ToArray();
        r.A11yFocus = _a11yFocusNext >= n0 && _a11yFocusNext != m.A11yFocus ? _a11yFocusNext - n0 : -1;
        r.A11yActiveDescendant = _a11yActiveDescNext >= n0 && _a11yActiveDescNext != m.A11yActiveDescendant ? _a11yActiveDescNext - n0 : -1;
        var adf = new List<(int, FocusHandle)>();
        for (int i = m.A11yActiveDescendantFor; i < _a11yActiveDescForNext.Count; i++)
            if (_a11yActiveDescForNext[i].Index >= n0) adf.Add((_a11yActiveDescForNext[i].Index - n0, _a11yActiveDescForNext[i].Owner));
        r.A11yActiveDescendantFor = adf.ToArray();
        return r;
    }

    void ReplayAccessibility(PaintRecord r)
    {
        if (!_accessibilityActive || r.A11yNodes.Length == 0) return;
        int start = _a11yNext.Count, attach = _a11yStack.Count > 0 ? _a11yStack[^1] : -1;
        foreach (var n in r.A11yNodes) _a11yNext.Add(n with { Index = start + n.Index, Parent = n.Parent < 0 ? attach : start + n.Parent });
        foreach (var (key, h) in r.A11yActions) _a11yActionsNext[key] = h;
        if (r.A11yFocus >= 0) _a11yFocusNext = start + r.A11yFocus;
        if (r.A11yActiveDescendant >= 0) _a11yActiveDescNext = start + r.A11yActiveDescendant;
        foreach (var (i, owner) in r.A11yActiveDescendantFor) _a11yActiveDescForNext.Add((start + i, owner));
    }

    internal void ReplayPaint(PaintRecord r)
    {
        _scene.Replay(r.Scene);
        _nextInput.MouseListeners.AddRange(r.MouseListeners);
        _nextInput.Cursors.AddRange(r.Cursors);
        _nextInput.Dispatch.ReplayRange(r.DispatchNodes);
        foreach (var (path, handle) in r.TabStops) _nextInput.TabStops.InsertPath(path, handle);
        foreach (var (id, owner) in r.FocusOwners) _nextInput.FocusOwners[id] = owner;
        foreach (var id in r.SecureFocus) _nextInput.SecureFocus.Add(id);
        if (r.InputHandler is { } h) _nextInput.InputHandler = h;
        ReplayAccessibility(r);
    }

    /// <summary>True when a record can be replayed in this frame (same accessibility setting as when it was recorded).</summary>
    internal bool CanReplayRecord(PaintRecord r) => r.Replayable && r.Accessibility == _accessibilityActive &&
        (r.Atlas is null || ReferenceEquals(r.Atlas, PlatformWindow.SpriteAtlas));
}
