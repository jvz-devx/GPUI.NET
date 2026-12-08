// Managed flexbox layout. Sizes are border-box, as in GPUI/Taffy.
// Final positions are rounded to device pixels so adjacent edges never overlap or leave gaps.
namespace Gpx;

/// <summary>How much space a layout constraint offers along one axis.</summary>
public enum AvailableSpaceKind { /** <summary>A definite amount of pixels.</summary> */ Definite, /** <summary>Size to min-content.</summary> */ MinContent, /** <summary>Size to max-content.</summary> */ MaxContent }

/// <summary>Space available to a node along one axis (GPUI/Taffy: AvailableSpace).</summary>
public readonly record struct AvailableSpace(AvailableSpaceKind Kind, float Value)
{
    /// <summary>A definite amount of space in logical pixels.</summary>
    public static AvailableSpace Definite(float v) => new(AvailableSpaceKind.Definite, v);
    /// <summary>Size to the smallest content size (min-content).</summary>
    public static readonly AvailableSpace MinContent = new(AvailableSpaceKind.MinContent, 0);
    /// <summary>Size to the largest content size (max-content).</summary>
    public static readonly AvailableSpace MaxContent = new(AvailableSpaceKind.MaxContent, 0);
    /// <summary>True for a definite amount of space.</summary>
    public bool IsDefinite => Kind == AvailableSpaceKind.Definite;
    /// <summary>The definite value, or null for min/max-content.</summary>
    public float? AsDefinite => IsDefinite ? Value : null;
    /// <summary>Definite space reduced by the given amount (not below 0); min/max-content unchanged.</summary>
    public AvailableSpace Shrink(float by) => IsDefinite ? Definite(MathF.Max(0, Value - by)) : this;
    /// <inheritdoc/>
    public override string ToString() => Kind == AvailableSpaceKind.Definite ? Value.ToString() : Kind.ToString();
}

/// <summary>Available space in both axes.</summary>
public readonly record struct AvailableSize(AvailableSpace Width, AvailableSpace Height)
{
    /// <summary>Definite space in both axes.</summary>
    public static AvailableSize Definite(Size s) => new(AvailableSpace.Definite(s.Width), AvailableSpace.Definite(s.Height));
    /// <summary>Max-content in both axes.</summary>
    public static readonly AvailableSize MaxContent = new(AvailableSpace.MaxContent, AvailableSpace.MaxContent);
    /// <summary>Min-content in both axes.</summary>
    public static readonly AvailableSize MinContent = new(AvailableSpace.MinContent, AvailableSpace.MinContent);
}

/// <summary>Content-box dimensions already fixed by the layout (null = to be measured).</summary>
public readonly record struct KnownSize(float? Width, float? Height);

/// <summary>Measures a leaf's content-box size (GPUI: request_measured_layout callback).</summary>
public delegate Size MeasureFunc(KnownSize known, AvailableSize available, Window window, App cx);

internal sealed partial class LayoutEngine
{
    sealed class Node
    {
        public Style Style = null!;
        public float Rem;
        public int[] Children = [];
        public Func<KnownSize, AvailableSize, Size>? Measure;
        public Bounds Rel;     // relative to parent border box
        public Bounds Abs;     // relative to the layout root, rounded to device pixels
        public Dictionary<CacheKey, Size>? Cache;
        public LayoutSig Sig;
        public object? MeasureKey;
        public Bounds PrevRel, PrevAbs;
    }
    readonly record struct CacheKey(float? Kw, float? Kh, AvailableSpace Aw, AvailableSpace Ah, float? Pw, float? Ph, int Ignore);

    static long s_nextOrigin;
    readonly long _origin = Interlocked.Increment(ref s_nextOrigin);
    readonly List<Node> _nodes = new();
    readonly Func<LayoutId, int> _activeIndex;
    readonly Stack<FlexScratch> _flexScratch = new();
    Dictionary<long, RetainedLayout>? _retainedLayouts;
    RetainedLayout? _readingRetained;
    LayoutEngine? _requestTarget;
    int _count;

    public LayoutEngine() => _activeIndex = ActiveIndex;

    internal sealed record RetainedLayout(long Origin, Bounds[] Bounds, Style[] Styles);

    internal RetainedLayout CaptureLayout()
    {
        var bounds = new Bounds[_count];
        var styles = new Style[_count];
        for (int index = 0; index < _count; index++)
        {
            bounds[index] = _nodes[index].Abs;
            styles[index] = _nodes[index].Style;
        }
        return new(_origin, bounds, styles);
    }

    internal void Retain(RetainedLayout layout) => (_retainedLayouts ??= new()).TryAdd(layout.Origin, layout);

    internal LayoutRequestScope RequestInto(LayoutEngine target)
    {
        var scope = new LayoutRequestScope(this, _requestTarget);
        _requestTarget = target;
        return scope;
    }

    internal readonly ref struct LayoutRequestScope(LayoutEngine owner, LayoutEngine? previous)
    {
        public void Dispose() => owner._requestTarget = previous;
    }

    internal RetainedReadScope ReadRetained(RetainedLayout? layout)
    {
        var scope = new RetainedReadScope(this, _readingRetained);
        _readingRetained = layout;
        return scope;
    }

    internal readonly ref struct RetainedReadScope(LayoutEngine owner, RetainedLayout? previous)
    {
        public void Dispose() => owner._readingRetained = previous;
    }

    sealed class FlexScratch
    {
        public readonly List<Item> Items = [];
        public readonly List<Node> Absolutes = [];
        public readonly List<List<Item>> Lines = [];
        readonly Stack<List<Item>> _wrapLines = new();

        public List<Item> RentLine() => _wrapLines.TryPop(out var line) ? line : [];

        public bool Clear()
        {
            foreach (var line in Lines)
            {
                if (ReferenceEquals(line, Items)) continue;
                line.Clear();
                if (line.Capacity <= 128 && _wrapLines.Count < 8) _wrapLines.Push(line);
            }
            Items.Clear();
            Absolutes.Clear();
            Lines.Clear();
            return Items.Capacity <= 512 && Absolutes.Capacity <= 128 && Lines.Capacity <= 128;
        }
    }

    readonly ref struct FlexScratchLease(Stack<FlexScratch> pool)
    {
        public readonly FlexScratch Scratch = pool.TryPop(out var scratch) ? scratch : new();

        public void Dispose()
        {
            if (Scratch.Clear() && pool.Count < 8) pool.Push(Scratch);
        }
    }

    public int NodeCount => _count;
    internal (int Nodes, int Capacity, int Caches) PoolStats =>
        (_nodes.Count, _nodes.Capacity, _nodes.Count(static node => node.Cache is not null));

    public void Clear()
    {
        _retainedLayouts?.Clear();
        if (_computes == 0 && _count != 0)
        {
            DiscardNodes(0, Math.Max(_count, _lastCount));
            _lastCount = -1;
        }
        else DiscardNodes(Math.Max(0, _lastCount), _count);
        ShrinkPool(Math.Max(_count, _lastCount));
        _count = 0; _changed = false; _computes = 0; LastComputeReused = false;
    }

    /// <summary>The style a node was requested with (inspector), or null for a foreign or out-of-range ID.</summary>
    public Style? StyleOf(LayoutId id) => HasLocalOrigin(id)
        ? (uint)id.Value < (uint)_count ? _nodes[id.Value].Style : null
        : _retainedLayouts?.TryGetValue(id.Origin, out var layout) == true && (uint)id.Value < (uint)layout.Styles.Length
            ? layout.Styles[id.Value] : null;
    /// <summary>Paint-only frames: drops nodes allocated after the layout phase; computes in this frame never reuse or record.</summary>
    public void Truncate(int count)
    {
        _retainedLayouts?.Clear();
        DiscardNodes(count, _count);
        _count = Math.Min(_count, count);
        if (_lastCount > _count) _lastCount = -1;
        _computes = 1;
    }

    void DiscardNodes(int start, int end)
    {
        for (int index = start; index < end; index++)
        {
            var node = _nodes[index];
            node.Style = null!;
            node.Children = [];
            node.Measure = null;
            node.MeasureKey = null;
            node.Cache = null;
            node.Sig = default;
        }
    }

    public LayoutId RequestLayout(Style style, float rem, IEnumerable<LayoutId> children)
    {
        if (_requestTarget is { } target) return target.RequestLayout(style, rem, children);
        var kids = children is LayoutId[] { Length: 0 } ? [] : children.Select(_activeIndex).ToArray();
        var n = Next(out var id);
        var sig = LayoutSig.Of(style);
        if (!_changed && !SameAsLastFrame(id, n, sig, rem, kids, null, measured: false)) _changed = true;
        Reset(n);
        n.Style = style; n.Rem = rem; n.Children = kids; n.Measure = null; n.MeasureKey = null; n.Sig = sig;
        return new LayoutId(id, _origin);
    }

    public LayoutId RequestMeasuredLayout(Style style, float rem, Func<KnownSize, AvailableSize, Size> measure, object? reuseKey = null)
    {
        if (_requestTarget is { } target) return target.RequestMeasuredLayout(style, rem, measure, reuseKey);
        var n = Next(out var id);
        var sig = LayoutSig.Of(style);
        if (!_changed && !SameAsLastFrame(id, n, sig, rem, null, reuseKey, measured: true)) _changed = true;
        Reset(n);
        n.Style = style; n.Rem = rem; n.Children = []; n.Measure = measure; n.MeasureKey = reuseKey; n.Sig = sig;
        return new LayoutId(id, _origin);
    }

    public void ComputeLayout(LayoutId root, AvailableSize available, float scale)
    {
        if (_requestTarget is { } target)
        {
            target.ComputeLayout(root, available, scale);
            return;
        }
        var node = ActiveNode(root);
        bool first = _computes == 0;
        if (TryReuse(root, available, scale, out bool isTop)) return;
        if (first)
        {
            DiscardNodes(_count, _lastCount);
            _lastCount = -1;
        }
        ComputeLayoutCore(node, available, scale);
        if (isTop) RecordTop(root, available, scale);
    }

    void ComputeLayoutCore(Node n, AvailableSize available, float scale)
    {
        ClearCaches(n);
        float? kw = null, kh = null;
        var size = Compute(n, kw, kh, available.Width, available.Height, available.Width.AsDefinite, available.Height.AsDefinite, perform: true);
        n.Rel = new Bounds(Point.Zero, size);
        Round(n, 0, 0, scale <= 0 ? 1 : scale);
    }

    /// <summary>
    /// Reads bounds for an active node. A <see cref="LayoutId"/> is local to the window and layout pass that created it.
    /// Origin checks cannot distinguish two passes of the same window that assigned the same index.
    /// </summary>
    public Bounds LayoutBounds(LayoutId id)
    {
        if (HasLocalOrigin(id)) return ActiveNode(id).Abs;
        if (_requestTarget is { } target && target.HasLocalOrigin(id)) return target.ActiveNode(id).Abs;
        if (_readingRetained is { } retained && id.Origin == retained.Origin && (uint)id.Value < (uint)retained.Bounds.Length)
            return retained.Bounds[id.Value];
        if (_retainedLayouts?.TryGetValue(id.Origin, out var layout) == true && (uint)id.Value < (uint)layout.Bounds.Length)
            return layout.Bounds[id.Value];
        return ActiveNode(id).Abs;
    }

    bool HasLocalOrigin(LayoutId id) => id.Origin == 0 || id.Origin == _origin;

    int ActiveIndex(LayoutId id)
    {
        if (!HasLocalOrigin(id)) throw new ArgumentException("LayoutId belongs to a different window.", nameof(id));
        if ((uint)id.Value >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value,
                $"LayoutId is outside the active range [0, {_count}) for the current layout pass. Use an ID from this window and layout pass.");
        return id.Value;
    }

    Node ActiveNode(LayoutId id) => _nodes[ActiveIndex(id)];

    void ClearCaches(Node n)
    {
        n.Cache?.Clear();
        foreach (var c in n.Children) ClearCaches(_nodes[c]);
    }

    void Round(Node n, float parentX, float parentY, float scale)
    {
        float x = parentX + n.Rel.Left, y = parentY + n.Rel.Top;
        float l = MathF.Round(x * scale) / scale, t = MathF.Round(y * scale) / scale;
        float r = MathF.Round((x + n.Rel.Width) * scale) / scale, b = MathF.Round((y + n.Rel.Height) * scale) / scale;
        n.Abs = new Bounds(l, t, r - l, b - t);
        foreach (var c in n.Children) Round(_nodes[c], x, y, scale);
    }

    void Hide(Node n)
    {
        n.Rel = default;
        foreach (var c in n.Children) Hide(_nodes[c]);
    }

    static float Clamp(float v, float min, float max) => MathF.Max(min, MathF.Min(v, max));

    sealed class Item
    {
        public Node Node = null!;
        public float Basis, Hypo, MinMain, MaxMain, Target, Cross, MinCross, MaxCross;
        public float MMainS, MMainE, MCrossS, MCrossE;
        public bool AutoMainS, AutoMainE, AutoCrossS, AutoCrossE, Frozen;
        public float Grow, Shrink;
        public float? CrossStyle;
        public AlignItems Align;
        public float PosMain, PosCross;
        public float OuterHypo => Hypo + MMainS + MMainE;
        public float OuterTarget => Target + MMainS + MMainE;
        public float OuterCross => Cross + MCrossS + MCrossE;
    }

    /// <summary>Computes a node's border-box size. kw/kh: border-box sizes fixed by the parent. pw/ph: percentage bases.</summary>
    Size Compute(Node n, float? kw, float? kh, AvailableSpace aw, AvailableSpace ah, float? pw, float? ph, bool perform, int ignore = 0)
    {
        if (!perform)
        {
            var key = new CacheKey(kw, kh, aw, ah, pw, ph, ignore);
            if (n.Cache is not null && n.Cache.TryGetValue(key, out var cached)) return cached;
            var r = ComputeUncached(n, kw, kh, aw, ah, pw, ph, false, ignore);
            (n.Cache ??= new())[key] = r;
            return r;
        }
        return ComputeUncached(n, kw, kh, aw, ah, pw, ph, true, 0);
    }

    // ignore = 1/2: ignore the node's own specified width/height (content-based minimum size, CSS flexbox §4.5).
    Size ComputeUncached(Node n, float? kw, float? kh, AvailableSpace aw, AvailableSpace ah, float? pw, float? ph, bool perform, int ignore)
    {
        var s = n.Style; float rem = n.Rem;
        if (s.Display == Display.None) { if (perform) foreach (var c in n.Children) Hide(_nodes[c]); return Size.Zero; }

        float pl = s.PaddingLeft.Resolve(rem, pw) ?? 0, pr = s.PaddingRight.Resolve(rem, pw) ?? 0;
        float pt = s.PaddingTop.Resolve(rem, pw) ?? 0, pb = s.PaddingBottom.Resolve(rem, pw) ?? 0;
        float bl = s.BorderLeft.ResolveAbsolute(rem), br = s.BorderRight.ResolveAbsolute(rem);
        float bt = s.BorderTop.ResolveAbsolute(rem), bb = s.BorderBottom.ResolveAbsolute(rem);
        // Scrollbar gutters (Taffy: overflow Scroll on one axis reserves scrollbar_width on the other axis' far edge).
        if (s.ScrollbarWidth is { } sbw)
        {
            float g = sbw.ResolveAbsolute(rem);
            if (s.OverflowY == Overflow.Scroll) pr += g;
            if (s.OverflowX == Overflow.Scroll) pb += g;
        }
        float pbw = pl + pr + bl + br, pbh = pt + pb + bt + bb;

        float minW = s.MinWidth.Resolve(rem, pw) ?? 0, maxW = s.MaxWidth.Resolve(rem, pw) ?? float.PositiveInfinity;
        float minH = s.MinHeight.Resolve(rem, ph) ?? 0, maxH = s.MaxHeight.Resolve(rem, ph) ?? float.PositiveInfinity;
        float? sw = kw ?? (ignore == 1 ? null : s.Width.Resolve(rem, pw));
        float? sh = kh ?? (ignore == 2 ? null : s.Height.Resolve(rem, ph));
        if (s.AspectRatio is { } ar && ar > 0 && ignore == 0)
        {
            if (sw is null && sh is { } h0) sw = h0 * ar;
            else if (sh is null && sw is { } w0) sh = w0 / ar;
        }
        if (kw is null && sw is { } swv) sw = Clamp(swv, minW, maxW);
        if (kh is null && sh is { } shv) sh = Clamp(shv, minH, maxH);
        if (sw is { } a) sw = MathF.Max(a, pbw);
        if (sh is { } b) sh = MathF.Max(b, pbh);

        // Inner (content-box) available space.
        var iaw = sw is { } dw ? AvailableSpace.Definite(MathF.Max(0, dw - pbw)) : aw.Shrink(pbw);
        var iah = sh is { } dh ? AvailableSpace.Definite(MathF.Max(0, dh - pbh)) : ah.Shrink(pbh);
        if (iaw.IsDefinite && sw is null) iaw = AvailableSpace.Definite(Clamp(iaw.Value, MathF.Max(0, minW - pbw), MathF.Max(0, maxW - pbw)));

        if (n.Children.Length == 0)
        {
            var content = n.Measure is { } m
                ? m(new KnownSize(sw is { } x ? x - pbw : null, sh is { } y ? y - pbh : null), new AvailableSize(iaw, iah))
                : Size.Zero;
            float w = sw ?? Clamp(content.Width + pbw, minW, maxW);
            float h = sh ?? Clamp(content.Height + pbh, minH, maxH);
            return new Size(w, h);
        }
        if (s.Display == Display.Grid) return Grid(n, s, rem, sw, sh, iaw, iah, pl, pt, bl, bt, pbw, pbh, minW, maxW, minH, maxH, perform);
        return Flex(n, s, rem, sw, sh, iaw, iah, pl, pt, bl, bt, pbw, pbh, minW, maxW, minH, maxH, perform);
    }

    Size Flex(Node n, Style s, float rem, float? sw, float? sh, AvailableSpace iaw, AvailableSpace iah,
              float pl, float pt, float bl, float bt, float pbw, float pbh, float minW, float maxW, float minH, float maxH, bool perform)
    {
        bool block = s.Display == Display.Block;
        var dir = block ? FlexDirection.Column : s.FlexDirection;
        bool row = dir is FlexDirection.Row or FlexDirection.RowReverse;
        bool reverse = dir is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        var wrap = block ? FlexWrap.NoWrap : s.FlexWrap;

        float? innerW = sw is { } w0 ? w0 - pbw : null;
        float? innerH = sh is { } h0 ? h0 - pbh : null;
        float? innerMainDef = row ? innerW : innerH;
        float? innerCrossDef = row ? innerH : innerW;
        var mainAvail = row ? iaw : iah;
        var crossAvail = row ? iah : iaw;
        float gapMain = (row ? s.GapX : s.GapY).Resolve(rem, innerMainDef) ?? 0;
        float gapCross = (row ? s.GapY : s.GapX).Resolve(rem, innerCrossDef) ?? 0;
        // Percentages of children resolve against this node's content box when it is definite.
        float? cpw = innerW;
        float? cph = innerH;
        if (block && cpw is null && iaw.IsDefinite) cpw = iaw.Value; // block children stretch to the available width

        using var lease = new FlexScratchLease(_flexScratch);
        var scratch = lease.Scratch;
        var items = scratch.Items;
        var absolutes = scratch.Absolutes;
        foreach (var ci in n.Children)
        {
            var c = _nodes[ci];
            var cs = c.Style;
            if (cs.Display == Display.None) { if (perform) Hide(c); continue; }
            if (cs.Position == Position.Absolute) { absolutes.Add(c); continue; }
            var it = new Item { Node = c };
            float crem = c.Rem;
            float ml = cs.MarginLeft.Resolve(crem, cpw) ?? 0, mr = cs.MarginRight.Resolve(crem, cpw) ?? 0;
            float mt = cs.MarginTop.Resolve(crem, cpw) ?? 0, mb = cs.MarginBottom.Resolve(crem, cpw) ?? 0;
            if (row)
            {
                it.MMainS = ml; it.MMainE = mr; it.MCrossS = mt; it.MCrossE = mb;
                it.AutoMainS = cs.MarginLeft.IsAuto; it.AutoMainE = cs.MarginRight.IsAuto; it.AutoCrossS = cs.MarginTop.IsAuto; it.AutoCrossE = cs.MarginBottom.IsAuto;
            }
            else
            {
                it.MMainS = mt; it.MMainE = mb; it.MCrossS = ml; it.MCrossE = mr;
                it.AutoMainS = cs.MarginTop.IsAuto; it.AutoMainE = cs.MarginBottom.IsAuto; it.AutoCrossS = cs.MarginLeft.IsAuto; it.AutoCrossE = cs.MarginRight.IsAuto;
            }
            it.Align = (block ? (cs.AlignSelf ?? AlignItems.Stretch) : (cs.AlignSelf ?? s.AlignItems ?? AlignItems.Stretch)) switch
            {
                // Within a line offsets are physical (top/left); flex-start/end follow the line's cross direction.
                AlignItems.FlexStart => wrap == FlexWrap.WrapReverse ? AlignItems.End : AlignItems.Start,
                AlignItems.FlexEnd => wrap == FlexWrap.WrapReverse ? AlignItems.Start : AlignItems.End,
                var a => a,
            };
            it.Grow = block ? 0 : cs.FlexGrow;
            it.Shrink = block ? 0 : cs.FlexShrink;
            float? pMain = row ? cpw : cph, pCross = row ? cph : cpw;
            it.MinCross = (row ? cs.MinHeight : cs.MinWidth).Resolve(crem, pCross) ?? 0;
            it.MaxCross = (row ? cs.MaxHeight : cs.MaxWidth).Resolve(crem, pCross) ?? float.PositiveInfinity;
            it.CrossStyle = (row ? cs.Height : cs.Width).Resolve(crem, pCross);
            if (it.CrossStyle is { } csv) it.CrossStyle = Clamp(csv, it.MinCross, it.MaxCross);
            float? knownCross = it.CrossStyle;
            // Only a single-line (nowrap) container stretches items to its own cross size; in a multi-line container items
            // stretch to their line, which is known only after the lines are built (CSS flexbox §9.4 / Taffy).
            if (knownCross is null && wrap == FlexWrap.NoWrap && it.Align == AlignItems.Stretch && innerCrossDef is { } icd && !it.AutoCrossS && !it.AutoCrossE)
                knownCross = Clamp(MathF.Max(0, icd - it.MCrossS - it.MCrossE), it.MinCross, it.MaxCross);

            var contentMainAvail = innerMainDef is not null ? AvailableSpace.MaxContent
                : mainAvail.IsDefinite ? AvailableSpace.MaxContent : mainAvail;
            var crossAvailForItem = knownCross is { } kc ? AvailableSpace.Definite(kc) : crossAvail.Shrink(it.MCrossS + it.MCrossE);

            float? basis = cs.FlexBasis.Resolve(crem, innerMainDef);
            float? mainStyle = (row ? cs.Width : cs.Height).Resolve(crem, pMain);
            if (mainStyle is null && cs.AspectRatio is { } ar && knownCross is { } kc2) mainStyle = row ? kc2 * ar : kc2 / ar;
            basis ??= mainStyle;
            if (basis is null)
            {
                var sz = row
                    ? Compute(c, null, knownCross, contentMainAvail, crossAvailForItem, cpw, cph, false)
                    : Compute(c, knownCross, null, crossAvailForItem, contentMainAvail, cpw, cph, false);
                basis = row ? sz.Width : sz.Height;
            }
            it.Basis = basis.Value;
            float? minMainStyle = (row ? cs.MinWidth : cs.MinHeight).Resolve(crem, pMain);
            var ownOverflow = row ? cs.OverflowX : cs.OverflowY;
            if (minMainStyle is null && !block && ownOverflow == Overflow.Visible)
            {
                // Automatic minimum size (CSS flexbox §4.5): min-content, capped by a definite specified size.
                var sz = row
                    ? Compute(c, null, knownCross, AvailableSpace.MinContent, crossAvailForItem, cpw, cph, false, ignore: 1)
                    : Compute(c, knownCross, null, crossAvailForItem, AvailableSpace.MinContent, cpw, cph, false, ignore: 2);
                float mc = row ? sz.Width : sz.Height;
                it.MinMain = mainStyle is { } ms ? MathF.Min(ms, mc) : mc;
            }
            else it.MinMain = minMainStyle ?? 0;
            it.MaxMain = (row ? cs.MaxWidth : cs.MaxHeight).Resolve(crem, pMain) ?? float.PositiveInfinity;
            if (it.MinMain > it.MaxMain) it.MaxMain = it.MinMain;
            it.Hypo = Clamp(it.Basis, it.MinMain, it.MaxMain);
            items.Add(it);
        }

        // Collect lines.
        float? lineLimit = innerMainDef ?? (mainAvail.IsDefinite ? mainAvail.Value : mainAvail.Kind == AvailableSpaceKind.MinContent ? 0 : null);
        var lines = scratch.Lines;
        if (wrap == FlexWrap.NoWrap || lineLimit is null) lines.Add(items);
        else
        {
            var cur = scratch.RentLine(); float acc = 0;
            foreach (var it in items)
            {
                float add = it.OuterHypo + (cur.Count > 0 ? gapMain : 0);
                if (cur.Count > 0 && acc + add > lineLimit.Value + 0.001f) { lines.Add(cur); cur = scratch.RentLine(); acc = 0; add = it.OuterHypo; }
                cur.Add(it); acc += add;
            }
            if (cur.Count > 0 || lines.Count == 0) lines.Add(cur);
        }

        // Resolve flexible lengths per line.
        float usedMain = 0;
        foreach (var line in lines)
        {
            float gaps = gapMain * Math.Max(0, line.Count - 1);
            float sumHypo = gaps; foreach (var it in line) sumHypo += it.OuterHypo;
            float? lineMain = innerMainDef ?? (mainAvail.IsDefinite ? MathF.Min(sumHypo, mainAvail.Value) : null);
            if (lineMain is null) { foreach (var it in line) it.Target = it.Hypo; }
            else ResolveFlexible(line, lineMain.Value, gaps);
            float sum = gaps; foreach (var it in line) sum += it.OuterTarget;
            usedMain = MathF.Max(usedMain, sum);
        }
        float innerMain = innerMainDef ?? Clamp(usedMain, MathF.Max(0, (row ? minW : minH) - (row ? pbw : pbh)), MathF.Max(0, (row ? maxW : maxH) - (row ? pbw : pbh)));

        // Cross sizes of items (before stretch) and lines.
        var lineCross = new float[lines.Count];
        var lineBaseline = new float[lines.Count];
        for (int li = 0; li < lines.Count; li++)
        {
            float lc = 0;
            foreach (var it in lines[li])
            {
                if (it.CrossStyle is { } cs0) it.Cross = cs0;
                else
                {
                    var c = it.Node;
                    var ca = crossAvail.Shrink(it.MCrossS + it.MCrossE);
                    if (wrap == FlexWrap.NoWrap && it.Align == AlignItems.Stretch && innerCrossDef is { } icd && !it.AutoCrossS && !it.AutoCrossE)
                        it.Cross = Clamp(MathF.Max(0, icd - it.MCrossS - it.MCrossE), it.MinCross, it.MaxCross);
                    else
                    {
                        var sz = row
                            ? Compute(c, it.Target, null, AvailableSpace.Definite(it.Target), ca, cpw, cph, false)
                            : Compute(c, null, it.Target, ca, AvailableSpace.Definite(it.Target), cpw, cph, false);
                        it.Cross = Clamp(row ? sz.Height : sz.Width, it.MinCross, it.MaxCross);
                    }
                }
                lc = MathF.Max(lc, it.OuterCross);
            }
            // Baseline alignment (rows only; Taffy treats it as flex-start in columns). Measured leaves report no baseline,
            // so, as in Taffy, an item's baseline is the bottom of its box; items share the line's largest one.
            if (row)
            {
                float mb = 0, below = 0; bool anyB = false;
                foreach (var it in lines[li])
                    if (it.Align == AlignItems.Baseline && !it.AutoCrossS && !it.AutoCrossE)
                    { anyB = true; mb = MathF.Max(mb, it.MCrossS + it.Cross); below = MathF.Max(below, it.MCrossE); }
                if (anyB) { lc = MathF.Max(lc, mb + below); lineBaseline[li] = mb; }
            }
            lineCross[li] = lc;
        }
        if (wrap == FlexWrap.NoWrap && innerCrossDef is { } single) lineCross[0] = single;
        float sumCross = gapCross * Math.Max(0, lines.Count - 1); foreach (var lc in lineCross) sumCross += lc;
        float innerCross = innerCrossDef ?? Clamp(sumCross, MathF.Max(0, (row ? minH : minW) - (row ? pbh : pbw)), MathF.Max(0, (row ? maxH : maxW) - (row ? pbh : pbw)));
        if (innerCrossDef is null && wrap == FlexWrap.NoWrap) lineCross[0] = innerCross;

        // align-content: distribute extra cross space between lines.
        // Writing-mode Start/End are expressed in flex-relative terms here (line positions are mirrored for wrap-reverse below).
        var ac = (s.AlignContent ?? JustifyContent.Stretch) switch
        {
            JustifyContent.Start => wrap == FlexWrap.WrapReverse ? JustifyContent.FlexEnd : JustifyContent.FlexStart,
            JustifyContent.End => wrap == FlexWrap.WrapReverse ? JustifyContent.FlexStart : JustifyContent.FlexEnd,
            var other => other,
        };
        float crossFree = innerCross - sumCross;
        float crossStart = 0, crossBetween = gapCross;
        if (lines.Count > 1 || wrap != FlexWrap.NoWrap)
        {
            switch (ac)
            {
                case JustifyContent.Stretch when crossFree > 0: for (int i = 0; i < lineCross.Length; i++) lineCross[i] += crossFree / lineCross.Length; break;
                case JustifyContent.FlexEnd: crossStart = crossFree; break;
                case JustifyContent.Center: crossStart = crossFree / 2; break;
                case JustifyContent.SpaceBetween when crossFree > 0 && lines.Count > 1: crossBetween += crossFree / (lines.Count - 1); break;
                case JustifyContent.SpaceAround when crossFree > 0: crossStart = crossFree / lines.Count / 2; crossBetween += crossFree / lines.Count; break;
                case JustifyContent.SpaceEvenly when crossFree > 0: crossStart = crossFree / (lines.Count + 1); crossBetween += crossFree / (lines.Count + 1); break;
            }
        }

        // Stretch.
        for (int li = 0; li < lines.Count; li++)
            foreach (var it in lines[li])
                if (it.Align == AlignItems.Stretch && it.CrossStyle is null && !it.AutoCrossS && !it.AutoCrossE)
                    it.Cross = Clamp(MathF.Max(0, lineCross[li] - it.MCrossS - it.MCrossE), it.MinCross, it.MaxCross);

        float width = sw ?? Clamp((row ? innerMain : innerCross) + pbw, minW, maxW);
        float height = sh ?? Clamp((row ? innerCross : innerMain) + pbh, minH, maxH);
        if (!perform) return new Size(width, height);

        float contentMain = row ? width - pbw : height - pbh;
        float contentCross = row ? height - pbh : width - pbw;
        float originX = pl + bl, originY = pt + bt;

        // Main-axis placement.
        float crossPos = crossStart;
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            float gaps = gapMain * Math.Max(0, line.Count - 1);
            float used = gaps; foreach (var it in line) used += it.OuterTarget;
            float free = contentMain - used;
            int autoMargins = 0; foreach (var it in line) { if (it.AutoMainS) autoMargins++; if (it.AutoMainE) autoMargins++; }
            float start = 0, between = gapMain, autoShare = 0;
            if (autoMargins > 0 && free > 0) { autoShare = free / autoMargins; free = 0; }
            // Positions are computed flex-relative and mirrored for reverse directions, so writing-mode Start/End swap there.
            var jc = (s.JustifyContent ?? JustifyContent.FlexStart) switch
            {
                JustifyContent.Start => reverse ? JustifyContent.FlexEnd : JustifyContent.FlexStart,
                JustifyContent.End => reverse ? JustifyContent.FlexStart : JustifyContent.FlexEnd,
                var other => other,
            };
            switch (jc)
            {
                case JustifyContent.FlexEnd: start = free; break;
                case JustifyContent.Center: start = free / 2; break;
                case JustifyContent.SpaceBetween when free > 0 && line.Count > 1: between += free / (line.Count - 1); break;
                case JustifyContent.SpaceAround when free > 0 && line.Count > 0: start = free / line.Count / 2; between += free / line.Count; break;
                case JustifyContent.SpaceEvenly when free > 0: start = free / (line.Count + 1); between += free / (line.Count + 1); break;
            }
            float pos = start;
            foreach (var it in line)
            {
                pos += it.MMainS + (it.AutoMainS ? autoShare : 0);
                it.PosMain = pos;
                pos += it.Target + it.MMainE + (it.AutoMainE ? autoShare : 0) + between;
            }
            // Cross-axis placement within the line.
            float lc = lineCross[li];
            foreach (var it in line)
            {
                float freeC = lc - it.OuterCross;
                float off;
                if (it.AutoCrossS || it.AutoCrossE)
                {
                    int k = (it.AutoCrossS ? 1 : 0) + (it.AutoCrossE ? 1 : 0);
                    off = it.AutoCrossS ? MathF.Max(0, freeC) / k : 0;
                }
                else off = it.Align switch
                {
                    AlignItems.End => freeC,
                    AlignItems.Center => freeC / 2,
                    AlignItems.Baseline when row => lineBaseline[li] - it.MCrossS - it.Cross,
                    _ => 0,
                };
                float linePos = wrap == FlexWrap.WrapReverse ? contentCross - crossPos - lc : crossPos;
                it.PosCross = linePos + off + it.MCrossS;
            }
            crossPos += lc + crossBetween;
        }

        foreach (var line in lines)
            foreach (var it in line)
            {
                float m = reverse ? contentMain - it.PosMain - it.Target : it.PosMain;
                float cw = row ? it.Target : it.Cross, ch = row ? it.Cross : it.Target;
                var size = Compute(it.Node, cw, ch, AvailableSpace.Definite(cw), AvailableSpace.Definite(ch), cpw, cph, true);
                float x = row ? m : it.PosCross, y = row ? it.PosCross : m;
                // Relative positioning: insets shift the box after layout without moving siblings (left wins over right,
                // top over bottom; Taffy semantics, gpui/src/taffy.rs maps Position::Relative + inset straight through).
                var ns = it.Node.Style;
                if (ns.Position == Position.Relative)
                {
                    float nr = it.Node.Rem;
                    if (ns.InsetLeft.Resolve(nr, cpw) is { } il) x += il; else if (ns.InsetRight.Resolve(nr, cpw) is { } ir) x -= ir;
                    if (ns.InsetTop.Resolve(nr, cph) is { } it0) y += it0; else if (ns.InsetBottom.Resolve(nr, cph) is { } ib) y -= ib;
                }
                it.Node.Rel = new Bounds(originX + x, originY + y, size.Width, size.Height);
            }

        // Absolutely positioned children: containing block is the padding box.
        if (absolutes.Count > 0)
        {
            float cbw = width - bl - (s.BorderRight.ResolveAbsolute(rem)), cbh = height - bt - (s.BorderBottom.ResolveAbsolute(rem));
            foreach (var c in absolutes)
            {
                var cs = c.Style; float crem = c.Rem;
                float? l = cs.InsetLeft.Resolve(crem, cbw), r = cs.InsetRight.Resolve(crem, cbw);
                float? t = cs.InsetTop.Resolve(crem, cbh), b = cs.InsetBottom.Resolve(crem, cbh);
                float ml = cs.MarginLeft.Resolve(crem, cbw) ?? 0, mr = cs.MarginRight.Resolve(crem, cbw) ?? 0;
                float mt = cs.MarginTop.Resolve(crem, cbw) ?? 0, mb = cs.MarginBottom.Resolve(crem, cbw) ?? 0;
                float? w = cs.Width.Resolve(crem, cbw), h = cs.Height.Resolve(crem, cbh);
                if (w is null && l is { } l0 && r is { } r0) w = MathF.Max(0, cbw - l0 - r0 - ml - mr);
                if (h is null && t is { } t0 && b is { } b0) h = MathF.Max(0, cbh - t0 - b0 - mt - mb);
                var aW = w is { } ww ? AvailableSpace.Definite(ww) : AvailableSpace.Definite(MathF.Max(0, cbw - (l ?? 0) - (r ?? 0) - ml - mr));
                var aH = h is { } hh ? AvailableSpace.Definite(hh) : AvailableSpace.Definite(MathF.Max(0, cbh - (t ?? 0) - (b ?? 0) - mt - mb));
                var size = Compute(c, w, h, aW, aH, cbw, cbh, true);
                float x = l is { } lx ? bl + lx + ml : r is { } rx ? bl + cbw - rx - size.Width - mr : originX + ml;
                float y = t is { } ty ? bt + ty + mt : b is { } by ? bt + cbh - by - size.Height - mb : originY + mt;
                c.Rel = new Bounds(x, y, size.Width, size.Height);
            }
        }
        return new Size(width, height);
    }

    /// <summary>CSS flexbox §9.7 "Resolving Flexible Lengths".</summary>
    static void ResolveFlexible(List<Item> line, float containerMain, float gaps)
    {
        float sumHypo = gaps; foreach (var it in line) sumHypo += it.OuterHypo;
        bool growing = sumHypo < containerMain;
        float initialFree = containerMain - gaps;
        foreach (var it in line) initialFree -= (it.Grow == 0 && growing) || (it.Shrink == 0 && !growing) ? it.OuterHypo : it.Basis + it.MMainS + it.MMainE;
        foreach (var it in line)
        {
            it.Target = it.Hypo;
            float factor = growing ? it.Grow : it.Shrink;
            it.Frozen = factor == 0 || (growing && it.Basis > it.Hypo) || (!growing && it.Basis < it.Hypo);
        }
        for (int iter = 0; iter <= line.Count; iter++)
        {
            bool anyUnfrozen = false; foreach (var it in line) if (!it.Frozen) { anyUnfrozen = true; break; }
            if (!anyUnfrozen) break;
            float used = gaps, sumFactor = 0, sumScaled = 0;
            foreach (var it in line)
            {
                if (it.Frozen) used += it.OuterTarget;
                else { used += it.Basis + it.MMainS + it.MMainE; sumFactor += growing ? it.Grow : it.Shrink; sumScaled += it.Shrink * it.Basis; }
            }
            float free = containerMain - used;
            if (sumFactor < 1)
            {
                // Sum of unfrozen flex factors below 1: only that fraction of the initial free space is distributed.
                float scaled = initialFree * sumFactor;
                if (MathF.Abs(scaled) < MathF.Abs(free)) free = scaled;
            }
            float totalViolation = 0;
            foreach (var it in line)
            {
                if (it.Frozen) continue;
                float t;
                if (growing) t = it.Basis + (sumFactor > 0 ? free * it.Grow / sumFactor : 0);
                else t = it.Basis + (sumScaled > 0 ? free * (it.Shrink * it.Basis) / sumScaled : 0);
                float c = Clamp(t, it.MinMain, it.MaxMain);
                totalViolation += c - t;
                it.Target = c;
            }
            foreach (var it in line)
            {
                if (it.Frozen) continue;
                float raw = it.Target;
                if (totalViolation == 0) it.Frozen = true;
                else if (totalViolation > 0 && raw <= it.MinMain + 1e-4f) it.Frozen = true;
                else if (totalViolation < 0 && raw >= it.MaxMain - 1e-4f) it.Frozen = true;
            }
            if (totalViolation == 0) break;
        }
    }
}
