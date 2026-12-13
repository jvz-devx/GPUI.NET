// Overlay/portal layer for Kit (menus, popovers, dialogs, tooltips, toasts), built only on the public element API:
// overlay content is laid out as its own layout root during the layer's prepaint and placed with PrepaintAt, which is how GPUI's
// deferred/anchored elements work (gpui/src/elements/anchored.rs, deferred.rs: behavior reference only). The layer is the last
// child of Kit.Root, so overlays paint (and hit-test) on top of the app and their dispatch path still runs through the root view.
namespace Gpx.ComponentKit.Base;

/// <summary>Which side of the anchor an overlay opens on (it flips to the opposite side when it does not fit).</summary>
public enum OverlaySide
{
    /// <summary>Below the anchor.</summary>
    Bottom,
    /// <summary>Above the anchor.</summary>
    Top,
    /// <summary>Right of the anchor.</summary>
    Right,
    /// <summary>Left of the anchor.</summary>
    Left,
}

/// <summary>Alignment of an overlay along the anchor's edge.</summary>
public enum OverlayAlign
{
    /// <summary>Left (or top) edges aligned.</summary>
    Start,
    /// <summary>Centered on the anchor.</summary>
    Center,
    /// <summary>Right (or bottom) edges aligned.</summary>
    End,
}

/// <summary>Pure placement math for anchored overlays (flip to the other side, then shift into the viewport).</summary>
internal static class Placement
{
    /// <summary>
    /// Top-left position for content of size next to anchor inside viewport: on side (flipped when it does not fit and the
    /// other side does), aligned by align, gap px away from the anchor, kept margin px inside the viewport.
    /// </summary>
    public static Point Compute(Bounds anchor, Size content, Size viewport, OverlaySide side, OverlayAlign align, float gap = 4, float margin = 8)
    {
        bool vertical = side is OverlaySide.Bottom or OverlaySide.Top;
        float x, y;
        if (vertical)
        {
            float below = anchor.Bottom + gap, above = anchor.Top - gap - content.Height;
            bool fitsBelow = below + content.Height <= viewport.Height - margin, fitsAbove = above >= margin;
            y = side == OverlaySide.Bottom ? (fitsBelow || !fitsAbove ? below : above) : (fitsAbove || !fitsBelow ? above : below);
            x = align switch { OverlayAlign.Center => anchor.Center.X - content.Width / 2, OverlayAlign.End => anchor.Right - content.Width, _ => anchor.Left };
        }
        else
        {
            float right = anchor.Right + gap, left = anchor.Left - gap - content.Width;
            bool fitsRight = right + content.Width <= viewport.Width - margin, fitsLeft = left >= margin;
            x = side == OverlaySide.Right ? (fitsRight || !fitsLeft ? right : left) : (fitsLeft || !fitsRight ? left : right);
            y = align switch { OverlayAlign.Center => anchor.Center.Y - content.Height / 2, OverlayAlign.End => anchor.Bottom - content.Height, _ => anchor.Top };
        }
        x = Clamp(x, margin, viewport.Width - margin - content.Width);
        y = Clamp(y, margin, viewport.Height - margin - content.Height);
        return new Point(x, y);
    }

    static float Clamp(float v, float min, float max) => max < min ? min : Math.Clamp(v, min, max);
}

/// <summary>One overlay registered for the current frame (see <see cref="Overlays.Request"/>).</summary>
public sealed class OverlayRequest
{
    /// <summary>Identity of the overlay (state of controls inside it is keyed under it).</summary>
    public required ElementId Key { get; init; }
    /// <summary>Builds the overlay content; called during the layer's prepaint, after everything below it was laid out.</summary>
    public required Func<Window, App, IIntoElement> Build { get; init; }
    /// <summary>Anchor whose bounds were recorded this frame (the trigger). Ignored when <see cref="FullWindow"/> is set.</summary>
    public KitAnchor? Anchor { get; init; }
    /// <summary>Fixed anchor rectangle (e.g. the mouse position of a context menu as a zero-size rect).</summary>
    public Bounds? AnchorBounds { get; init; }
    /// <summary>Preferred side.</summary>
    public OverlaySide Side { get; init; } = OverlaySide.Bottom;
    /// <summary>Alignment along the anchor edge.</summary>
    public OverlayAlign Align { get; init; } = OverlayAlign.Start;
    /// <summary>Distance from the anchor in px.</summary>
    public float Gap { get; init; } = 4;
    /// <summary>Lay the content out at window size at (0, 0) (modal scrims, toast regions).</summary>
    public bool FullWindow { get; init; }
    /// <summary>Where the overlay was placed in the last frame (window coordinates).</summary>
    public Bounds Bounds { get; internal set; }
    /// <summary>Stacking index (0 = bottom-most overlay) in the current frame.</summary>
    public int Index { get; internal set; }
    internal AnyElement? Element;
    internal float Appear = 1;
    internal ElementId ScopeId;
}

/// <summary>Per-window Kit bookkeeping: the overlay stack of the current frame and mounted focus scopes.</summary>
internal sealed class KitWindowState
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, KitWindowState> s_table = new();
    readonly List<OverlayRequest> _overlays = [];
    readonly List<KitFocusScopeState> _scopes = [];
    internal long Generation;
    long _nextOverlayId;
    long _rootFrame = -1;
    internal int MainCount;
    internal bool FullFrame;
    internal bool InLayer;
    internal Window Window = null!;

    /// <summary>The Kit state of a window that renders a Kit.Root this frame, or null.</summary>
    public static KitWindowState? TryGet(Window window)
        => s_table.TryGetValue(window, out var s) && (s.InLayer || s._rootFrame == window.FrameCount) ? s : null;

    /// <summary>The Kit state of a window that rendered a Kit.Root at some point (for event handlers), or null.</summary>
    public static KitWindowState? Last(Window window) => s_table.TryGetValue(window, out var s) ? s : null;

    internal static KitWindowState GetOrCreate(Window window)
    {
        var s = s_table.GetOrCreateValue(window);
        s.Window = window;
        return s;
    }

    /// <summary>Overlays of the current frame, bottom to top.</summary>
    public IReadOnlyList<OverlayRequest> Overlays => _overlays;

    internal void BeginFrame(Window window)
    {
        _rootFrame = window.FrameCount;
        Generation++;
        _overlays.Clear();
        MainCount = 0;
    }

    sealed record OverlayIdentity(ElementId Id);

    internal void Add(OverlayRequest r)
    {
        // Resolve under the requesting view and parent overlay, before the portal moves the content to the
        // window root. A display string is not a key: ("row", 7) and "row-7" print identically.
        r.ScopeId = KitState.Get(Window, r.Key, () => new OverlayIdentity(new ElementId("overlay", ++_nextOverlayId))).Id;
        r.Index = _overlays.Count;
        _overlays.Add(r);
    }

    internal void Truncate(int count) { if (_overlays.Count > count) _overlays.RemoveRange(count, _overlays.Count - count); }

    internal void TrackScope(KitFocusScopeState st) { if (!_scopes.Contains(st)) _scopes.Add(st); }

    /// <summary>True when point lies inside an overlay stacked above index (used to ignore "outside" clicks on nested popups).</summary>
    public bool IsInsideOverlayAbove(int index, Point point)
    {
        for (int i = index + 1; i < _overlays.Count; i++) if (!_overlays[i].FullWindow && _overlays[i].Bounds.Contains(point)) return true;
        return false;
    }

    // After a full frame: scopes that were not rendered are unmounted; give focus back to what was focused before they mounted.
    internal void FinishFullFrame(App cx)
    {
        for (int i = _scopes.Count - 1; i >= 0; i--)
        {
            var st = _scopes[i];
            if (st.Generation == Generation) continue;
            _scopes.RemoveAt(i);
            st.Mounted = false;
            if (!st.RestoreOnUnmount || st.RestoreTarget is not { } target) continue;
            var window = Window;
            bool focusWasInside = window.FocusedHandle is null || st.ContainsFocus(window);
            if (!focusWasInside) continue;
            cx.Defer(_ => { if (!window.IsClosed) window.Focus(target); });
        }
    }
}

/// <summary>Registering overlays from components.</summary>
public static class Overlays
{
    /// <summary>
    /// Registers an overlay for this frame. Call this from an <see cref="IRenderOnce"/> component's Render, not from
    /// a view's Render, which can be skipped when its element tree is reused. The overlay paints above the app and
    /// every overlay registered before it.
    /// </summary>
    /// <param name="window">The window being rendered.</param>
    /// <param name="request">The overlay to add; its position in the window's overlay list is assigned here.</param>
    /// <returns><paramref name="request"/> itself.</returns>
    /// <exception cref="InvalidOperationException">The window does not render a Kit.Root (the message names the fix).</exception>
    public static OverlayRequest Request(Window window, OverlayRequest request)
    {
        // A render effect: a kept render requests its overlay again, at the same place in the stack.
        window.RenderEffect(request, static (r, w, _) => Add(w, r));
        return request;
    }

    static void Add(Window window, OverlayRequest request)
    {
        var ws = KitWindowState.TryGet(window) ?? throw new InvalidOperationException(
            $"Kit overlay '{request.Key}' (Dialog, menus, Select, Popover, Tooltip, Toast, CommandPalette) needs a Kit.Root in this window. " +
            "Fix: return Kit.Root(yourContent) from your root view's Render, e.g. 'public IIntoElement Render(Window w, Context<MyView> cx) => Kit.Root(Ui.Div()...);'.");
        ws.Add(request);
    }
}

/// <summary>The root every Kit app renders (GPUI Kit: Root): theme surface + overlay layer. Created with Kit.Root(content).</summary>
/// <param name="content">The window's content. Kit overlays requested while it renders paint above it.</param>
public sealed class KitRoot(IIntoElement content) : IRenderOnce
{
    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var ws = KitWindowState.GetOrCreate(window);
        window.RenderEffect(ws, static (ws, w, _) => ws.BeginFrame(w));
        var t = cx.KitTheme();
        return Ui.Div().Relative().Size(Length.Full)
            .Bg(t.Colors.Background).TextColor(t.Colors.Foreground)
            .FontFamily(t.Typography.FontFamily).TextSize(t.Typography.Sm)
            .Child(content)
            .Child(new OverlayLayerElement(ws));
    }
}

internal sealed class OverlayLayerElement(KitWindowState ws) : Element<bool, bool>
{
    sealed class Entrance(TimeSpan start) { public readonly TimeSpan Start = start; }

    public override (LayoutId LayoutId, bool State) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        Toaster.RequestOverlay(window, cx);
        ws.MainCount = ws.Overlays.Count;
        ws.FullFrame = true;
        var s = new StyleRefinement();
        s.Absolute().Left(0).Top(0).Size(0);
        return (window.RequestLayout(new Style().Refine(s), [], cx), true);
    }

    public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool layout, Window window, App cx)
    {
        ws.Truncate(ws.MainCount);
        ws.InLayer = true;
        try
        {
            var viewport = window.ViewportSize;
            for (int i = 0; i < ws.Overlays.Count; i++)
            {
                var req = ws.Overlays[i];
                var prefix = req.ScopeId;
                var duration = cx.KitTheme().MotionDuration;
                req.Appear = 1;
                if (!cx.ReduceMotion && duration > TimeSpan.Zero)
                {
                    var now = cx.Now;
                    var entrance = KitState.Get(window, prefix, () => new Entrance(now));
                    float progress = Math.Clamp((float)((now - entrance.Start) / duration), 0, 1);
                    req.Appear = 1 - MathF.Pow(1 - progress, 3);
                    if (progress < 1) window.RequestAnimationFrame();
                }
                AnyElement built;
                KitState.PushPrefix(prefix);
                try { built = req.Build(window, cx).IntoElement(); }
                finally { KitState.PopPrefix(); }
                // Give core state and accessibility actions the same isolation as Kit controls.
                var el = new ScopeElement(() => KitState.PushPrefix(prefix), KitState.PopPrefix, built, prefix).IntoElement();
                Point origin;
                Size size;
                if (req.FullWindow)
                {
                    size = el.LayoutAsRoot(AvailableSize.Definite(viewport), window, cx);
                    origin = Point.Zero;
                }
                else
                {
                    size = el.LayoutAsRoot(AvailableSize.MaxContent, window, cx);
                    var anchor = req.Anchor?.Bounds ?? req.AnchorBounds ?? new Bounds(viewport.Width / 2, viewport.Height / 2, 0, 0);
                    origin = Placement.Compute(anchor, size, viewport, req.Side, req.Align, req.Gap);
                    origin = new Point(origin.X, origin.Y + (1 - req.Appear) * (origin.Y >= anchor.Bottom ? -4 : 4));
                }
                // Cached views decide whether to reuse their painted scene during prepaint.
                if (req.Appear >= 1) el.PrepaintAt(origin, window, cx);
                else window.WithElementOpacity(req.Appear, () => el.PrepaintAt(origin, window, cx));
                req.Bounds = new Bounds(origin, size);
                req.Element = el;
            }
            if (ws.FullFrame) ws.FinishFullFrame(cx);
        }
        finally { ws.InLayer = false; ws.FullFrame = false; }
        return true;
    }

    public override void Paint(GlobalElementId? id, Bounds bounds, ref bool layout, ref bool prepaint, Window window, App cx)
    {
        foreach (var req in ws.Overlays)
        {
            if (req.Appear >= 1) req.Element?.Paint(window, cx);
            else window.WithElementOpacity(req.Appear, () => req.Element?.Paint(window, cx));
        }
    }
}

/// <summary>Why a dismissable layer asked to close.</summary>
public enum DismissReason
{
    /// <summary>Escape was pressed while focus was inside the layer.</summary>
    Escape,
    /// <summary>The mouse went down outside the layer (and outside overlays stacked above it).</summary>
    OutsideClick,
}

/// <summary>Dismiss behavior for overlays (GPUI Kit/shadcn: DismissableLayer).</summary>
public static class DismissableLayerExtensions
{
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public static Div DismissableLayer(this Div layer, Func<DismissReason, Window, App, ValueTask> onDismiss, bool escape = true, bool outsideClick = true, int layerIndex = -1, Func<Point, bool>? ignore = null) => throw new NotSupportedException();

    /// <summary>
    /// Calls onDismiss when Escape is pressed with focus inside the element, or when the mouse goes down outside it. Clicks
    /// inside overlays stacked above layerIndex, or for which ignore returns true (e.g. on the trigger), do not count as outside.
    /// </summary>
    public static Div DismissableLayer(this Div layer, Action<DismissReason, Window, App> onDismiss, bool escape = true, bool outsideClick = true,
        int layerIndex = -1, Func<Point, bool>? ignore = null)
    {
        if (escape)
            layer.OnKeyDown((e, w, app) =>
            {
                if (e.Keystroke.Key != "escape" || e.Keystroke.Modifiers.Any) return;
                app.StopPropagation();
                onDismiss(DismissReason.Escape, w, app);
            });
        if (outsideClick)
            layer.OnMouseDownOut((e, w, app) =>
            {
                if (ignore?.Invoke(e.Position) == true) return;
                if (layerIndex >= 0 && KitWindowState.Last(w) is { } ws && ws.IsInsideOverlayAbove(layerIndex, e.Position)) return;
                onDismiss(DismissReason.OutsideClick, w, app);
            });
        return layer;
    }
}
