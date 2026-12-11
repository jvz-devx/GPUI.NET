// Clickable / hoverable text ranges (GPUI: InteractiveText in gpui/src/elements/text.rs; behavior mirrored, code written fresh).
namespace Gpx;

/// <summary>
/// Text whose character ranges react to the mouse (GPUI: InteractiveText): click handlers per range (links), a hover callback
/// with the character index under the mouse, and a pointing-hand cursor over clickable ranges.
/// <code>Ui.InteractiveText("about", Ui.Text("Read the docs or the FAQ")).OnClick([(9, 13), (21, 24)], (ix, w, app) => Open(ix))</code>
/// </summary>
public sealed class InteractiveText : Element<TextLayout, Hitbox?>
{
    sealed class State { public int? DownRange; public int? HoveredIndex; }

    readonly ElementId _id;
    readonly StyledText _text;
    (int Start, int End)[] _ranges = [];
    Action<int, Window, App>? _onClick;
    Action<int?, MouseMoveEvent, Window, App>? _onHover;

    /// <summary>Wraps text; id keeps the hover/press state across frames.</summary>
    public InteractiveText(ElementId id, StyledText text) { _id = id; _text = text ?? throw new ArgumentNullException(nameof(text)); }

    /// <inheritdoc/>
    public override ElementId? ElementId => _id;
    /// <summary>Layout of the wrapped text (valid after prepaint).</summary>
    public TextLayout Layout => _text.Layout;

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public InteractiveText OnClick(IEnumerable<(int Start, int End)> ranges, Func<int, Window, App, ValueTask> listener) => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>
    /// Calls listener with the index into ranges when a press and release both land inside the same range (GPUI: on_click).
    /// Ranges are UTF-16 [Start, End) offsets into the text.
    /// </summary>
    public InteractiveText OnClick(IEnumerable<(int Start, int End)> ranges, Action<int, Window, App> listener)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        // Check before storing, so a rejected call leaves the ranges and listener from the last good call.
        var checkedRanges = ranges.ToArray();
        foreach (var (s, e) in checkedRanges)
            if (s < 0 || e < s || e > _text.Text.Length)
                throw new ArgumentOutOfRangeException(nameof(ranges), $"range [{s}, {e}) is outside the text (length {_text.Text.Length}). Fix: use UTF-16 offsets with 0 <= Start <= End <= text length.");
        _ranges = checkedRanges;
        _onClick = listener;
        return this;
    }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public InteractiveText OnHover(Func<int?, MouseMoveEvent, Window, App, ValueTask> listener)
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls listener when the character index under the mouse changes (null when it leaves the glyphs) (GPUI: on_hover).</summary>
    public InteractiveText OnHover(Action<int?, MouseMoveEvent, Window, App> listener) { _onHover = listener; return this; }

    int? RangeAt(int? index)
    {
        if (index is not { } i) return null;
        for (int r = 0; r < _ranges.Length; r++) if (i >= _ranges[r].Start && i < _ranges[r].End) return r;
        return null;
    }

    /// <inheritdoc/>
    public override (LayoutId, TextLayout) RequestLayout(GlobalElementId? id, Window window, App cx) => _text.RequestLayout(null, window, cx);

    /// <inheritdoc/>
    public override Hitbox? Prepaint(GlobalElementId? id, Bounds bounds, ref TextLayout layout, Window window, App cx)
    {
        _text.Prepaint(null, bounds, ref layout, window, cx);
        return window.InsertHitbox(bounds);
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref TextLayout layout, ref Hitbox? hitbox, Window window, App cx)
    {
        var tl = layout;
        _text.Paint(null, bounds, ref layout, ref tl, window, cx);
        if (hitbox is not { } hb) return;
        var state = window.WithElementState<State, State>(id!, (s, w) => { s ??= new State(); return (s, s); });
        var text = tl;

        if (_onClick is { } click && _ranges.Length > 0)
        {
            if (hb.IsHovered(window) && RangeAt(text.IndexForPosition(window.PlatformWindow.MousePosition)) is not null)
                window.SetCursorStyle(CursorStyle.PointingHand, hb);
            window.OnMouseEvent<MouseDownEvent>((e, phase, w, app) =>
            {
                if (phase != DispatchPhase.Bubble || e.Button != MouseButton.Left || !hb.IsHovered(w)) return;
                state.DownRange = RangeAt(text.IndexForPosition(e.Position));
            });
            window.OnMouseEvent<MouseUpEvent>((e, phase, w, app) =>
            {
                if (phase != DispatchPhase.Bubble || e.Button != MouseButton.Left) return;
                var down = state.DownRange;
                state.DownRange = null;
                if (down is { } r && hb.IsHovered(w) && RangeAt(text.IndexForPosition(e.Position)) == r) click(r, w, app);
            });
        }
        if (_onHover is { } hover)
        {
            window.OnMouseEvent<MouseMoveEvent>((e, phase, w, app) =>
            {
                if (phase != DispatchPhase.Bubble) return;
                int? ix = hb.IsHovered(w) ? text.IndexForPosition(e.Position) : null;
                if (ix == state.HoveredIndex) return;
                state.HoveredIndex = ix;
                hover(ix, e, w, app);
            });
        }
    }
}
