// Variable-height virtualized list (GPUI: list() + ListState in gpui/src/elements/list.rs; behavior mirrored, code fresh).
// Items are rendered only around the viewport (plus overdraw), measured lazily at the list width and their heights cached
// until the width changes or the app invalidates them (Splice/Reset/Remeasure). The scroll position is logical: an item
// index plus a pixel offset into that item, so inserting items above the viewport does not make the content jump.
namespace Gpx;

/// <summary>Where a list sits when its items do not fill it, and which end it sticks to (GPUI: ListAlignment).</summary>
public enum ListAlignment
{
    /// <summary>Items start at the top.</summary>
    Top,
    /// <summary>Items end at the bottom; while scrolled to the end the list follows new items (chat logs).</summary>
    Bottom,
}

/// <summary>Logical scroll position: item index plus pixels scrolled into that item (GPUI: ListOffset).</summary>
public readonly record struct ListOffset(int ItemIndex, float OffsetInItem);

/// <summary>State of a <see cref="ListElement"/> (GPUI: ListState). Keep it in your view and pass it to Ui.List each render.</summary>
public sealed class ListState
{
    readonly ThreadAffinity _affinity = new(null);
    readonly List<float?> _heights;
    double _measuredSum;
    // Measured portion of [0, _prefix). Move this cursor with the viewport, so a wheel step costs only the
    // rows crossed, even at the far end of a long list. Unmeasured rows on either side use the current mean.
    int _prefix, _prefixCount;
    double _prefixSum;
    internal readonly ScrollHandle Scrollbar = new();
    internal ulong StructureVersion { get; private set; }
    bool _alignEnd;
    ListOffset _top;
    bool _followTail;
    float _width = -1;
    int? _reveal;
    internal Window? Window;
    internal readonly Dictionary<int, Bounds> ItemBounds = new();

    /// <summary>Creates state for itemCount items. overdraw: extra pixels rendered above and below the viewport.</summary>
    public ListState(int itemCount, ListAlignment alignment = ListAlignment.Top, float overdraw = 0)
    {
        _heights = new(Math.Max(0, itemCount));
        SetUnmeasured(itemCount);
        Alignment = alignment; Overdraw = overdraw;
        _followTail = alignment == ListAlignment.Bottom;
    }

    /// <summary>Number of items.</summary>
    public int ItemCount => _heights.Count;
    /// <summary>Top or Bottom.</summary>
    public ListAlignment Alignment { get; }
    /// <summary>Pixels rendered beyond the viewport on each side.</summary>
    public float Overdraw { get; }
    /// <summary>Items rendered in the last frame.</summary>
    public ItemRange VisibleRange { get; internal set; }
    /// <summary>Items whose height is currently known.</summary>
    public int MeasuredCount { get; private set; }
    /// <summary>The current logical scroll position (GPUI: logical_scroll_top).</summary>
    public ListOffset LogicalScrollTop
    {
        get { Gpx.Window.TrackPaintInput(PaintInput); return _top; }
    }
    /// <summary>True while a Bottom-aligned list is scrolled to its end and follows appended items.</summary>
    public bool IsFollowingTail
    {
        get { Gpx.Window.TrackPaintInput(PaintInput); return _followTail; }
    }

    internal readonly PaintInput PaintInput = new();

    void CheckThread(string operation) => (Window?.ScrollThreadAffinity ?? _affinity).Check(operation);

    void Changed()
    {
        PaintInput.Invalidate();
        Window?.RefreshTrackedPaint(scroll: true);
    }

    /// <summary>Replaces all items with count unmeasured ones and scrolls to the start (or end for Bottom) (GPUI: reset).</summary>
    public void Reset(int count)
    {
        CheckThread("ListState.Reset");
        StructureVersion++;
        SetUnmeasured(count);
        ClearPrefix();
        _alignEnd = false;
        _measuredSum = 0; MeasuredCount = 0;
        _top = default; _followTail = Alignment == ListAlignment.Bottom; _reveal = null;
        Changed();
    }

    // Makes the list count unmeasured items (none for a negative count) in one pass instead of one Add per item.
    void SetUnmeasured(int count)
    {
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(_heights, Math.Max(0, count));
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_heights).Clear();
    }

    /// <summary>Replaces items [start, start+removed) with inserted new (unmeasured) items (GPUI: splice). The scroll
    /// position stays on the same item when it is outside the replaced range.</summary>
    public void Splice(int start, int removed, int inserted)
    {
        CheckThread("ListState.Splice");
        if (start < 0 || removed < 0 || inserted < 0 || start + removed > _heights.Count)
            throw new ArgumentOutOfRangeException(nameof(start), $"ListState.Splice({start}, {removed}, {inserted}) is outside 0..{_heights.Count}. Fix: splice within the current ItemCount.");
        int count = _heights.Count;
        StructureVersion++;
        if (start < _prefix) ClearPrefix();
        ForgetHeights(start, start + removed);
        _heights.RemoveRange(start, removed);
        _heights.InsertRange(start, Enumerable.Repeat<float?>(null, inserted));
        // An empty list's top (0) names no item to stay on, so it stays at the start.
        if (_top.ItemIndex >= start + removed && _top.ItemIndex < count) _top = _top with { ItemIndex = _top.ItemIndex + inserted - removed };
        else if (_top.ItemIndex >= start) _top = new ListOffset(Math.Min(start, Math.Max(0, _heights.Count - 1)), 0);
        Changed();
    }

    /// <summary>Forgets all measured heights (e.g. after a font change).</summary>
    public void Remeasure()
    {
        CheckThread("ListState.Remeasure");
        ForgetHeights(0, ItemCount);
        Changed();
    }
    /// <summary>Forgets the heights of items in range (their content changed).</summary>
    public void RemeasureItems(ItemRange range)
    {
        CheckThread("ListState.RemeasureItems");
        ForgetHeights(Math.Max(0, range.Start), Math.Min(range.End, ItemCount));
        Changed();
    }

    void ForgetHeights(int start, int end)
    {
        for (int index = start; index < end; index++)
            if (_heights[index] is { } height)
            {
                _heights[index] = null;
                _measuredSum -= height;
                if (index < _prefix) { _prefixSum -= height; _prefixCount--; }
                MeasuredCount--;
            }
        if (MeasuredCount == 0) _measuredSum = 0;
    }

    /// <summary>Sets the logical scroll position (GPUI: scroll_to).</summary>
    public void ScrollTo(ListOffset offset)
    {
        CheckThread("ListState.ScrollTo");
        _alignEnd = false;
        _top = new ListOffset(Math.Clamp(offset.ItemIndex, 0, Math.Max(0, ItemCount - 1)), MathF.Max(0, offset.OffsetInItem));
        _followTail = false; _reveal = null;
        Scrollbar.RevealScrollbar();
        Changed();
    }

    /// <summary>Scrolls the minimum amount so item ix is fully visible on the next frame (GPUI: scroll_to_reveal_item).</summary>
    public void ScrollToRevealItem(int ix)
    {
        CheckThread("ListState.ScrollToRevealItem");
        _alignEnd = false;
        _reveal = Math.Clamp(ix, 0, Math.Max(0, ItemCount - 1));
        Scrollbar.RevealScrollbar();
        Changed();
    }

    /// <summary>Scrolls by dy pixels (positive = towards the end). Non-finite deltas are ignored.</summary>
    public void ScrollBy(float dy)
    {
        CheckThread("ListState.ScrollBy");
        if (ItemCount == 0 || dy == 0 || !float.IsFinite(dy)) return;
        _alignEnd = false;
        float est = Estimate();
        int ix = _top.ItemIndex; float off = MathF.Min(_top.OffsetInItem + dy, float.MaxValue);
        while (off < 0 && ix > 0) { ix--; off += ScrollHeight(ix, est); }
        if (off < 0) off = 0;
        while (ix < ItemCount - 1)
        {
            float height = ScrollHeight(ix, est);
            if (off < height) break;
            off -= height; ix++;
        }
        _top = new ListOffset(ix, off);
        if (dy < 0) _followTail = false;
        _reveal = null;
        Scrollbar.RevealScrollbar();
        Changed();
    }

    /// <summary>Bounds (window coordinates) of item ix in the last frame, if it was rendered (GPUI: bounds_for_item).</summary>
    public Bounds? BoundsForItem(int ix) => ItemBounds.TryGetValue(ix, out var b) ? b : null;

    internal float Estimate() => MeasuredCount == 0 ? 24 : (float)(_measuredSum / MeasuredCount);
    internal float? HeightOf(int ix) => _heights[ix];
    internal long ScrollRowVisits { get; private set; }
    float ScrollHeight(int index, float estimate) { ScrollRowVisits++; return _heights[index] ?? estimate; }
    internal void SetHeight(int ix, float h)
    {
        if (ix < _prefix)
        {
            if (_heights[ix] is { } old) _prefixSum -= old; else _prefixCount++;
            _prefixSum += h;
        }
        if (_heights[ix] is { } previous) _measuredSum -= previous; else MeasuredCount++;
        _heights[ix] = h;
        _measuredSum += h;
    }
    void ClearPrefix() { _prefix = _prefixCount = 0; _prefixSum = 0; }

    float EstimatedTop()
    {
        while (_prefix < _top.ItemIndex)
            if (_heights[_prefix++] is { } added) { _prefixSum += added; _prefixCount++; }
        while (_prefix > _top.ItemIndex)
            if (_heights[--_prefix] is { } removed) { _prefixSum -= removed; _prefixCount--; }
        return (float)(_prefixSum + (_prefix - _prefixCount) * (double)Estimate() + _top.OffsetInItem);
    }

    float EstimatedHeight => (float)(_measuredSum + (ItemCount - MeasuredCount) * (double)Estimate());

    internal void UpdateScrollbar(Bounds viewport)
    {
        Scrollbar.Window = Window;
        // Freeze the track geometry and keep the grabbed point under the pointer while measurements refine.
        // On release the logical top, not the estimate at the start of the drag, determines the thumb.
        if (Scrollbar.ScrollbarDrag is not null && EstimatedHeight > viewport.Height && Scrollbar.Bounds == viewport) return;
        Scrollbar.SetLayout(viewport, new Size(viewport.Width, EstimatedHeight));
        Scrollbar.SetOffsetDuringPrepaint(new Point(0, -EstimatedTop()));
        if (Scrollbar.MaxOffset.Height == 0) Scrollbar.SetScrollbarDrag(null);
    }

    internal void DragTo(float target)
    {
        if (-Scrollbar.Offset.Y == target) return;
        Scrollbar.Offset = new Point(0, -target);
        float fraction = target / Scrollbar.MaxOffset.Height;
        if (fraction >= 1)
        {
            ScrollTo(new ListOffset(ItemCount - 1, 0));
            _alignEnd = true; // measure the actual last row, which can be taller than the viewport
        }
        else if (fraction <= 0) ScrollTo(default);
        else ScrollBy(fraction * (EstimatedHeight - Scrollbar.Bounds.Height) - EstimatedTop());
    }

    internal void ScrollToEnd()
    {
        if (ItemCount == 0) return;
        ScrollTo(new ListOffset(ItemCount - 1, 0));
        _alignEnd = true;
    }

    internal bool TakeAlignEnd() { bool end = _alignEnd; _alignEnd = false; return end; }
    internal void SetWidth(float w) { if (w != _width) { _width = w; ForgetHeights(0, ItemCount); } }
    internal ListOffset Top { get => _top; set => _top = value; }
    internal bool FollowTail { get => _followTail; set => _followTail = value; }
    internal int? TakeReveal() { var r = _reveal; _reveal = null; return r; }
}

/// <summary>Per-frame state of a ListElement.</summary>
public sealed class ListFrameState
{
    internal ListFrameState() { }
    internal readonly List<AnyElement> Items = new();
    internal Hitbox? Hitbox, ScrollHitbox;
    internal Style? Style;
}

/// <summary>A virtualized list of items with different heights (GPUI: List). Give it a size (e.g. .SizeFull()).</summary>
public sealed class ListElement : Element<ListFrameState, ListFrameState>, IStyled, IStatefulInteractiveElement
{
    readonly ListState _list;
    readonly Func<int, Window, App, IIntoElement> _render;
    readonly ListFrameState _frame = new();
    // Keep only the previous frame, on the element rather than ListState: when a view builds a new
    // list its callback may close over different data, even if it passes the same state.
    readonly record struct Row(AnyElement Element, float H, KeptRow? Kept);
    Dictionary<int, Row> _previous = new(), _current = new();
    ulong _structure;

    /// <summary>Renders item ix on demand.</summary>
    public ListElement(ListState state, Func<int, Window, App, IIntoElement> render) { _list = state; _render = render; }
    /// <inheritdoc/>
    public Interactivity Interactivity { get; } = new();
    /// <inheritdoc/>
    public StyleRefinement Style => Interactivity.BaseStyle;
    /// <inheritdoc/>
    public override ElementId? ElementId => Interactivity.ElementId;

    /// <inheritdoc/>
    public override (LayoutId, ListFrameState) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var st = _frame;
        var layoutId = Interactivity.RequestLayout(id, window, cx, (style, w, c) => { st.Style = style; return w.RequestLayout(style, Array.Empty<LayoutId>(), c); });
        return (layoutId, st);
    }

    /// <inheritdoc/>
    public override ListFrameState Prepaint(GlobalElementId? id, Bounds bounds, ref ListFrameState state, Window window, App cx)
    {
        var st = state;
        st.Items.Clear();
        var list = _list;
        (_previous, _current) = (_current, _previous);
        _current.Clear();
        if (_structure != list.StructureVersion || !window.ViewCache.IsViewCacheValid) _previous.Clear();
        _structure = list.StructureVersion;
        list.Window = window;
        Window.TrackPaintInput(list.PaintInput);
        list.ItemBounds.Clear();
        var style0 = st.Style ?? new Style();
        var pad = UniformList.ContentInsets(style0, window.RemSize);
        var inner = bounds.Inset(pad);
        Interactivity.Prepaint(id, bounds, bounds.Size, window, cx, (style, _, hitbox, w, c) =>
        {
            st.Hitbox = hitbox;
            st.Style = style;
            st.ScrollHitbox = w.InsertHitbox(bounds);
            int count = list.ItemCount;
            if (style.Display == Display.None || count == 0 || inner.Height <= 0) { list.VisibleRange = default; return; }
            w.WithTextStyle(style.Text, () => LayoutItems(st, list, inner, style, bounds, w, c));
        });
        if (st.Style is { ScrollbarHidden: false, Display: not Display.None, Visibility: not Visibility.Hidden } visible)
        {
            list.UpdateScrollbar(inner);
            Interactivity.InsertScrollbarHitboxes(list.Scrollbar, visible, window, variableList: true);
        }
        _previous.Clear();
        return st;
    }

    void LayoutItems(ListFrameState st, ListState list, Bounds inner, Style style, Bounds bounds, Window w, App c)
    {
        int count = list.ItemCount;
        float width = inner.Width, viewport = inner.Height, over = list.Overdraw;
        list.SetWidth(width);
        var available = new AvailableSize(AvailableSpace.Definite(width), AvailableSpace.MaxContent);
        bool keep = w.ViewCache.CanReuseViews && w.ComponentMemo && !w.Replay.IsPaintRefreshFrame;
        Row Get(int ix)
        {
            if (_current.TryGetValue(ix, out var v)) return v;
            KeptRow? row = null;
            AnyElement el;
            if (!keep) el = _render(ix, w, c).IntoElement();
            else if (list.HeightOf(ix) is not null && _previous.TryGetValue(ix, out var old)
                && old.Kept is { } kept && kept.Build.CanKeep(w))
            {
                row = kept;
                row.Build.Keep(w, c);
                el = row.Element;
            }
            else
            {
                var record = new RenderRecord();
                var scope = record.Begin(w, c);
                try { el = _render(ix, w, c).IntoElement(); }
                finally { record.End(scope, w, c); }
                row = new KeptRow(el, record);
            }
            var size = row?.Layout(available, w, c) ?? el.LayoutAsRoot(available, w, c);
            list.SetHeight(ix, size.Height);
            return _current[ix] = new(el, size.Height, row);
        }

        // 1. Anchor: an item index and the y of its top edge (relative to the content top).
        int anchor; float anchorY;
        var top = list.Top; // ScrollTo, Splice, ScrollBy and the last layout keep it on an item
        if (list.TakeReveal() is { } reveal)
        {
            int rv = Math.Min(reveal, count - 1); // a splice after ScrollToRevealItem can leave fewer items
            list.FollowTail = false;
            if (rv <= top.ItemIndex) { anchor = rv; anchorY = 0; }
            else
            {
                float y = -top.OffsetInItem; int ix = top.ItemIndex;
                for (; ix < rv && y < viewport; ix++) y += Get(ix).H;
                float h = Get(rv).H;
                if (ix < rv || y + h > viewport) { anchor = rv; anchorY = viewport - h; }
                else { anchor = top.ItemIndex; anchorY = -top.OffsetInItem; }
            }
        }
        else if (list.TakeAlignEnd() || list.FollowTail) { anchor = count - 1; anchorY = viewport - Get(count - 1).H; }
        else { anchor = top.ItemIndex; anchorY = -top.OffsetInItem; }

        // 2. Lay out down to viewport + overdraw and up to -overdraw.
        int first = anchor, last = anchor;
        float firstY = anchorY, bottom = anchorY + Get(anchor).H;
        while (last + 1 < count && bottom < viewport + over) { last++; bottom += Get(last).H; }
        while (first > 0 && firstY > -over) { first--; firstY -= Get(first).H; }

        // 3. Never leave empty space below the last item while items above could fill it.
        if (last == count - 1 && bottom < viewport)
        {
            float missing = viewport - bottom;
            while (missing > 0 && (firstY < 0 || first > 0))
            {
                if (firstY >= 0) { first--; firstY -= Get(first).H; continue; }
                float shift = MathF.Min(missing, -firstY);
                firstY += shift; bottom += shift; missing -= shift;
            }
        }
        // 4. Never scroll above the first item.
        if (first == 0 && firstY > 0) { bottom -= firstY; firstY = 0; }
        // 5. Bottom alignment: content shorter than the viewport sits at the bottom.
        if (list.Alignment == ListAlignment.Bottom && first == 0 && last == count - 1 && bottom - firstY < viewport)
        {
            float shift = viewport - bottom; firstY += shift; bottom += shift;
        }

        // 6. Prepaint and record the new logical top.
        var mask = Div.ClipMask(style, bounds, w.RemSize) ?? bounds;
        int visFirst = int.MaxValue, visLast = -1;
        ListOffset? newTop = null;
        using var opacity = w.PushElementOpacityScope(style.Opacity);
        w.WithContentMask(mask, () =>
        {
            float y = firstY;
            for (int ix = first; ix <= last; ix++)
            {
                var (el, h, _) = Get(ix);
                var origin = new Point(inner.Left, inner.Top + y);
                el.PrepaintAt(origin, w, c);
                st.Items.Add(el);
                list.ItemBounds[ix] = new Bounds(origin, new Size(width, h));
                if (y + h > 0 && y < viewport) { visFirst = Math.Min(visFirst, ix); visLast = Math.Max(visLast, ix); }
                if (newTop is null && y + h > 0) newTop = new ListOffset(ix, MathF.Max(0, -y));
                y += h;
            }
        });
        list.Top = newTop ?? new ListOffset(first, 0);
        list.VisibleRange = visLast >= 0 ? new ItemRange(visFirst, visLast + 1) : default;
        // 7. A Bottom-aligned list scrolled to its end keeps following new items.
        if (list.Alignment == ListAlignment.Bottom && last == count - 1 && bottom <= viewport + 0.5f) list.FollowTail = true;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref ListFrameState layout, ref ListFrameState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        var list = _list;
        var scrollHitbox = st.ScrollHitbox;
        window.WithElementOpacity(st.Style?.Opacity, () => Interactivity.Paint(id, bounds, st.Hitbox, window, cx, (style, w, c) =>
        {
            if (scrollHitbox is not null)
                w.OnMouseEvent<ScrollWheelEvent>((e, phase, ww, app) =>
                {
                    if (phase != DispatchPhase.Bubble || !scrollHitbox.ShouldHandleScroll(ww)) return;
                    float dy = e.Delta.Precise ? e.Delta.Delta.Y : e.Delta.Delta.Y * ww.LineHeight;
                    list.ScrollBy(-dy);
                });
            Interactivity.PaintScrollKeyboard(list.Scrollbar, style, w, list);
            w.WithTextStyle(style.Text, () =>
                w.WithContentMask(Div.ClipMask(style, bounds, w.RemSize) ?? bounds, () =>
                {
                    foreach (var el in st.Items) el.Paint(w, c);
                }));
            if (!style.ScrollbarHidden) Interactivity.PaintScrollbars(list.Scrollbar, list.Scrollbar.Bounds, style, w, list);
        }));
    }
}
