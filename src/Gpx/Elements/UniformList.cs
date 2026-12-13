// Virtualized list of equal-height rows (GPUI: uniform_list in gpui/src/elements/uniform_list.rs): the first item is
// measured to get the row height, and only rows intersecting the viewport are rendered, laid out and painted.
namespace Gpx;

/// <summary>Half-open index range [Start, End) handed to the UniformList render callback.</summary>
public readonly record struct ItemRange(int Start, int End) : IEnumerable<int>
{
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    /// <summary>Number of items in the range.</summary>
    public int Count => Math.Max(0, End - Start);
    /// <summary>True when the index lies in the range.</summary>
    public bool Contains(int i) => i >= Start && i < End;
    /// <summary>Enumerates the indices in the range.</summary>
    public IEnumerator<int> GetEnumerator() { for (int i = Start; i < End; i++) yield return i; }
    /// <inheritdoc/>
    public override string ToString() => $"{Start}..{End}";
}

/// <summary>Where ScrollToItem places the item (GPUI: ScrollStrategy).</summary>
public enum ScrollStrategy { /** <summary>Item at the top of the viewport.</summary> */ Top, /** <summary>Item centered in the viewport.</summary> */ Center, /** <summary>Item at the bottom of the viewport.</summary> */ Bottom, /** <summary>Scroll as little as needed to show the item; no scroll if it is visible.</summary> */ Nearest }

/// <summary>How a UniformList sizes itself (GPUI: ListSizingBehavior).</summary>
public enum ListSizingBehavior
{
    /// <summary>Height from its items: row height × count, capped at a definite available height (Gpx default).</summary>
    Infer,
    /// <summary>Size only from the list's own style (GPUI's default); give it a size, e.g. .SizeFull() or .H(..).</summary>
    Auto,
}

/// <summary>How wide a UniformList lays out its rows (GPUI: ListHorizontalSizingBehavior).</summary>
public enum ListHorizontalSizingBehavior
{
    /// <summary>Rows are as wide as the list (default).</summary>
    FitList,
    /// <summary>Rows are as wide as the widest measured row when that is wider than the list; the list scrolls horizontally.</summary>
    Unconstrained,
}

/// <summary>Scroll handle for a UniformList (GPUI: UniformListScrollHandle).</summary>
public sealed class UniformListScrollHandle
{
    /// <summary>The underlying scroll handle (offset, max offset, child bounds).</summary>
    public ScrollHandle Base { get; } = new();
    internal (int Index, ScrollStrategy Strategy, bool Strict)? Deferred;
    /// <summary>Row height measured in the last frame.</summary>
    public float ItemHeight { get; internal set; }
    /// <summary>Rows rendered in the last frame.</summary>
    public ItemRange VisibleRange { get; internal set; }
    /// <summary>Scroll offset (negative Y scrolls down).</summary>
    /// <exception cref="InvalidOperationException">Set off the UI thread (before a list laid the handle out: off the thread
    /// that created it).</exception>
    public Point Offset { get => Base.Offset; set => Base.Offset = value; }

    /// <summary>Scrolls so item ix is visible on the next frame. Non-strict: no scroll if already fully visible.</summary>
    /// <param name="ix">The 0-based item index.</param>
    /// <param name="strategy">Where to place the item when the list scrolls.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread (before a list laid the handle out: off the thread
    /// that created it).</exception>
    public void ScrollToItem(int ix, ScrollStrategy strategy = ScrollStrategy.Top)
    {
        Base.CheckThread("UniformListScrollHandle.ScrollToItem");
        Deferred = (ix, strategy, false);
        Base.RevealScrollbar();
        Base.RefreshScroll();
    }
    /// <summary>Scrolls so item ix is placed per strategy even if it is already visible.</summary>
    public void ScrollToItemStrict(int ix, ScrollStrategy strategy)
    {
        Base.CheckThread("UniformListScrollHandle.ScrollToItemStrict");
        Deferred = (ix, strategy, true);
        Base.RevealScrollbar();
        Base.RefreshScroll();
    }
    /// <summary>Index of the first (partially) visible row.</summary>
    public int LogicalScrollTop => ItemHeight > 0 ? (int)MathF.Floor(-Offset.Y / ItemHeight) : 0;
}

/// <summary>Per-frame layout state of a UniformList (the rendered rows, hitbox and style).</summary>
public sealed class UniformListState
{
    internal UniformListState() { }
    internal readonly List<AnyElement> Items = new();
    internal Hitbox? Hitbox;
    internal Style? Style;
}

/// <summary>A virtualized, scrollable list of uniform-height items (GPUI: UniformList).</summary>
public sealed class UniformList : Element<UniformListState, UniformListState>, IStyled, IStatefulInteractiveElement
{
    readonly int _count;
    readonly Func<ItemRange, Window, App, IEnumerable<IIntoElement>> _render;
    readonly UniformListState _state = new();
    UniformListScrollHandle? _handle;
    ListSizingBehavior _sizing = ListSizingBehavior.Infer;
    ListHorizontalSizingBehavior _horizontal = ListHorizontalSizingBehavior.FitList;
    int _measureIndex;
    // Lists built while a component that may keep its render renders (Window.SetMemoRender: Kit's DataGrid) keep their rows:
    // a row still visible on the next frame is kept while nothing its build read changed, as a kept render is (RenderRecord),
    // so a scroll frame builds only the rows that came into view. The measured row is kept the same way. KeptRow
    // also keeps the layout of ordinary rows. Prepaint and paint run every frame.
    readonly bool _keepRows = Window.InKeepableRender;
    RowCache? _rows;

    readonly record struct Measured(float? Width, float Rem, Size Size, RenderRecord Record);

    sealed class RowCache
    {
        public bool Exact;    // every build returned one row per index, so Rows[k] is row First + k
        public int First;
        public List<KeptRow> Rows = new(), Next = new();
        // The measured row per width asked: layout and prepaint may ask with different widths in the same frame.
        public readonly List<Measured> Measures = new(2);
    }

    bool KeepsRows(Window w) => _keepRows && !w.Replay.IsPaintRefreshFrame;

    /// <summary>Creates a list of count rows of equal height; render is called with the visible range only.</summary>
    public UniformList(ElementId id, int count, Func<ItemRange, Window, App, IEnumerable<IIntoElement>> render)
    {
        _count = count; _render = render;
        Interactivity.ElementId = id;
        Interactivity.BaseStyle.OverflowY = Overflow.Scroll;
    }
    /// <summary>Listeners and style of the list container.</summary>
    public Interactivity Interactivity { get; } = new();
    /// <summary>Style of the list container.</summary>
    public StyleRefinement Style => Interactivity.BaseStyle;
    /// <inheritdoc/>
    public override ElementId? ElementId => Interactivity.ElementId;
    /// <summary>Number of items.</summary>
    public int ItemCount => _count;

    /// <summary>Connects a scroll handle (GPUI: .track_scroll(handle)).</summary>
    /// <param name="handle">The handle that reads and sets this list's scroll position; replaces one set earlier.</param>
    /// <returns>This list, for chaining.</returns>
    public UniformList TrackScroll(UniformListScrollHandle handle)
    {
        _handle = handle;
        Interactivity.TrackedScrollHandle = handle.Base;
        return this;
    }

    /// <summary>Sizing (GPUI: with_sizing_behavior). Gpx default: Infer (GPUI's default is Auto).</summary>
    public UniformList WithSizingBehavior(ListSizingBehavior behavior) { _sizing = behavior; return this; }

    /// <summary>Row width (GPUI: with_horizontal_sizing_behavior). Unconstrained also makes the list scroll horizontally.</summary>
    public UniformList WithHorizontalSizingBehavior(ListHorizontalSizingBehavior behavior)
    {
        _horizontal = behavior;
        Interactivity.BaseStyle.OverflowX = behavior == ListHorizontalSizingBehavior.Unconstrained ? Overflow.Scroll : null;
        return this;
    }

    /// <summary>Measures row index (default 0) for the row height and the Unconstrained width (GPUI: with_width_from_item).</summary>
    public UniformList WithWidthFromItem(int? index) { _measureIndex = Math.Max(0, index ?? 0); return this; }

    // Padding plus border: the inset from a list's bounds to its rows (List and UniformList prepaint).
    internal static Edges ContentInsets(Style s, float rem) => new(
        s.PaddingTop.ResolveAbsolute(rem) + s.BorderTop.ResolveAbsolute(rem), s.PaddingRight.ResolveAbsolute(rem) + s.BorderRight.ResolveAbsolute(rem),
        s.PaddingBottom.ResolveAbsolute(rem) + s.BorderBottom.ResolveAbsolute(rem), s.PaddingLeft.ResolveAbsolute(rem) + s.BorderLeft.ResolveAbsolute(rem));

    Size MeasureItem(float? width, Window window, App cx)
    {
        if (_count == 0) return Size.Zero;
        if (!KeepsRows(window)) return MeasureFresh(width, window, cx);
        var c = _rows ??= new();
        int slot = -1;
        for (int k = 0; k < c.Measures.Count; k++) if (c.Measures[k].Width == width) { slot = k; break; }
        if (slot >= 0 && c.Measures[slot] is var kept && kept.Rem == window.RemSize && kept.Record.CanKeep(window))
        {
            kept.Record.Keep(window, cx);
            return kept.Size;
        }
        var record = new RenderRecord();
        var scope = record.Begin(window, cx);
        Size size;
        try { size = MeasureFresh(width, window, cx); }
        finally { record.End(scope, window, cx); }
        var entry = new Measured(width, window.RemSize, size, record);
        if (slot >= 0) c.Measures[slot] = entry;
        else { if (c.Measures.Count == 2) c.Measures.RemoveAt(0); c.Measures.Add(entry); }
        return size;
    }

    Size MeasureFresh(float? width, Window window, App cx)
    {
        int ix = Math.Min(_measureIndex, _count - 1);
        var items = _render(new ItemRange(ix, ix + 1), window, cx).ToList();
        if (items.Count == 0) return Size.Zero;
        var el = items[0].IntoElement();
        var avail = new AvailableSize(width is { } w ? AvailableSpace.Definite(w) : AvailableSpace.MaxContent, AvailableSpace.MinContent);
        return el.LayoutAsRoot(avail, window, cx);
    }

    /// <inheritdoc/>
    public override (LayoutId, UniformListState) RequestLayout(GlobalElementId? id, Window window, App cx)
    {
        var st = _state;
        var layoutId = Interactivity.RequestLayout(id, window, cx, (style, w, c) =>
        {
            st.Style = style;
            if (_sizing == ListSizingBehavior.Auto) return w.RequestLayout(style, [], c);
            return w.RequestMeasuredLayout(style, c, (known, avail, w2, c2) =>
            {
                float? width = known.Width ?? avail.Width.AsDefinite;
                var item = w2.WithTextStyle(style.Text, () => MeasureItem(width, w2, c2));
                float desired = item.Height * _count;
                float height = known.Height ?? (avail.Height.AsDefinite is { } ah ? MathF.Min(desired, ah) : desired);
                return new Size(known.Width ?? item.Width, height);
            });
        });
        return (layoutId, st);
    }

    /// <inheritdoc/>
    public override UniformListState Prepaint(GlobalElementId? id, Bounds bounds, ref UniformListState state, Window window, App cx)
    {
        var st = state;
        st.Items.Clear();
        var style0 = st.Style ?? new Style();
        var pad = ContentInsets(style0, window.RemSize);
        var inner = bounds.Inset(pad);
        bool unconstrained = _horizontal == ListHorizontalSizingBehavior.Unconstrained;
        var itemSize = window.WithTextStyle(style0.Text, () => MeasureItem(unconstrained ? null : inner.Width, window, cx));
        float itemH = itemSize.Height;
        float rowW = unconstrained ? MathF.Max(inner.Width, itemSize.Width) : inner.Width;
        var contentSize = new Size(rowW + pad.Left + pad.Right, itemH * _count + pad.Top + pad.Bottom);
        var handle = _handle;
        var scroll = handle?.Base ?? Interactivity.TrackedScrollHandle;
        if (scroll is not null) { scroll.Window = window; scroll.SetLayout(bounds, contentSize); }
        if (handle is not null)
        {
            handle.ItemHeight = itemH;
            if (handle.Deferred is { } d && itemH > 0)
            {
                handle.Deferred = null;
                float top = d.Index * itemH, viewport = inner.Height;
                float cur = -handle.Base.Offset.Y;
                bool visible = top >= cur && top + itemH <= cur + viewport;
                if (d.Strict || !visible)
                {
                    float target = d.Strategy switch
                    {
                        ScrollStrategy.Center => top - (viewport - itemH) / 2,
                        ScrollStrategy.Bottom => top + itemH - viewport,
                        ScrollStrategy.Nearest => top < cur ? top : top + itemH - viewport,
                        _ => top,
                    };
                    handle.Base.SetOffsetDuringPrepaint(handle.Base.Offset with { Y = -target });
                }
            }
        }
        Interactivity.Prepaint(id, bounds, contentSize, window, cx, (style, scrollOffset, hitbox, w, c) =>
        {
            st.Hitbox = hitbox;
            st.Style = style;
            if (style.Display == Display.None || itemH <= 0 || _count == 0) return;
            float offY = scrollOffset.Y;
            int first = Math.Clamp((int)MathF.Floor(-offY / itemH), 0, _count);
            int last = Math.Clamp((int)MathF.Ceiling((-offY + inner.Height) / itemH), first, _count);
            var range = new ItemRange(first, last);
            if (handle is not null) handle.VisibleRange = range;
            using var opacity = w.PushElementOpacityScope(style.Opacity);
            w.WithTextStyle(style.Text, () =>
                w.WithContentMask(Div.ClipMask(style, bounds, w.RemSize) ?? bounds, () =>
                {
                    int i = first;
                    var available = AvailableSize.Definite(new Size(rowW, itemH));
                    void Place(AnyElement el, KeptRow? kept = null)
                    {
                        var origin = new Point(inner.Left + scrollOffset.X, inner.Top + offY + i * itemH);
                        if (kept is null) el.LayoutAsRoot(available, w, c);
                        else kept.Layout(available, w, c);
                        el.PrepaintAt(origin, w, c);
                        st.Items.Add(el);
                        i++;
                    }
                    if (KeepsRows(w)) foreach (var row in BuildKeptRows(first, last, w, c)) Place(row.Element, row);
                    else
                    {
                        // A RefreshPaint frame builds afresh (the app changed state nothing tracks): what was kept is stale.
                        _rows = null;
                        foreach (var item in _render(range, w, c)) Place(item.IntoElement());
                    }
                }));
        });
        return st;
    }

    // Rows first..last: a row built on the last frame is kept while its record holds; every other row is built on its
    // own, so each kept row replays only its own render effects.
    List<KeptRow> BuildKeptRows(int first, int last, Window w, App cx)
    {
        var c = _rows ??= new();
        bool warm = c.Exact;
        var next = c.Next;
        next.Clear();
        bool exact = true;
        for (int i = first; i < last; i++)
        {
            int k = i - c.First;
            if (warm && (uint)k < (uint)c.Rows.Count && c.Rows[k].Build.CanKeep(w))
            {
                var row = c.Rows[k];
                row.Build.Keep(w, cx);
                next.Add(row);
                continue;
            }
            var record = new RenderRecord();
            var scope = record.Begin(w, cx);
            int added = next.Count;
            try { foreach (var item in _render(new ItemRange(i, i + 1), w, cx)) next.Add(new(item.IntoElement(), record)); }
            finally { record.End(scope, w, cx); }
            exact &= next.Count - added == 1;
        }
        (c.Rows, c.Next) = (next, c.Rows);
        c.Next.Clear();
        c.First = first;
        c.Exact = exact;
        return next;
    }

    /// <inheritdoc/>
    public override void Paint(GlobalElementId? id, Bounds bounds, ref UniformListState layout, ref UniformListState state, Window window, App cx)
    {
        var st = state;
        if (st.Style is { Display: Display.None }) return;
        window.WithElementOpacity(st.Style?.Opacity, () =>
            Interactivity.Paint(id, bounds, st.Hitbox, window, cx, (style, w, c) =>
                w.WithTextStyle(style.Text, () =>
                    w.WithContentMask(Div.ClipMask(style, bounds, w.RemSize) ?? bounds, () =>
                    {
                        foreach (var item in st.Items) item.Paint(w, c);
                    }))));
    }
}
