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

/// <summary>A leaf that measures itself (text): the layout node holds the element, so a request allocates no delegate.</summary>
internal interface ILeafMeasure
{
    Size Measure(KnownSize known, AvailableSize available, Window window, App cx);
}

internal sealed partial class LayoutEngine
{
    sealed class Node
    {
        public Style Style = null!;
        public float Rem;
        public int[] Children = [];
        // A Func<KnownSize, AvailableSize, Size>, or a MeasureFunc or ILeafMeasure called with MeasureWindow and MeasureApp
        // (window requests store the measure as given instead of a closure around it).
        public object? Measure;
        public Window? MeasureWindow;
        public App? MeasureApp;
        public Bounds Rel;     // relative to parent border box
        public Bounds Abs;     // relative to the layout root, rounded to device pixels
        public CacheEntry[]? Cache;  // measure results of this layout pass by normalized key; a few entries, searched linearly
        public int CacheCount;
        public LayoutSig Sig;
        public object? MeasureKey;
        public Bounds PrevRel, PrevAbs;
        public NodeFlags Flags;
        public int Parent = -1;     // index of the node that listed this one as a child in this frame, or -1
        public int TopFrame;        // last frame whose top-level layout included this node (see RequestLayout)
        public int RootFrame;       // last frame in which this node was laid out as a root
        // The last placement pass over this node: its normalized inputs and result. Valid while PerfEpoch == _perfEpoch; the
        // children's Rel then still holds what that pass set (see Compute).
        public CacheKey PerfKey;
        public Size PerfSize;
        public int PerfEpoch;
    }

    /// <summary>What a node's measure result can depend on, fixed when the node is requested (see <see cref="CacheKey"/>).</summary>
    [Flags]
    enum NodeFlags : ushort
    {
        None = 0,
        UsesPw = 1,      // own padding, width, min or max width is a percentage: the width percentage base reaches the result
        UsesPh = 2,      // own height, min or max height is a percentage
        NoAspect = 4,    // no positive aspect ratio
        WidthAuto = 8,
        HeightAuto = 16,
        Plain = 32,      // no children and no measure function: the size comes from the style alone
        Sensitive = 64,  // a measure function or wrapping flex container in the subtree: min- and max-content can differ
        HasMeasure = 128, // a measure function in the subtree
        Clean = 256,     // this node and its subtree were requested exactly as in the previous frame's top-level layout
        VertPct = 512,   // a percentage in the subtree resolves against a height: whether a known height is definite reaches the result
        PctKids = 1024,  // a child's padding, margin, width, min/max width, row flex-basis or left/right inset, or the own column gap, is a
                         // percentage of this node's content width
    }

    /// <summary>
    /// A measure-cache key: <see cref="Compute"/>'s arguments, minus the ones that cannot change this node's result.
    /// <list type="bullet">
    /// <item>A known width replaces the available width (<c>ComputeUncached</c> derives the inner space from <c>sw = kw ?? …</c>),
    /// and a plain leaf never reads available space.</item>
    /// <item>Percentage bases only reach a node's own padding, width and height (children resolve against its content box).</item>
    /// <item>Ignoring the specified width or height (the automatic minimum size pass) changes nothing when that size is auto
    /// or already known and there is no aspect ratio.</item>
    /// <item>Min-content and max-content differ only through measure functions (they read the kind) and wrapping flex containers
    /// (the line limit); everything else treats both as indefinite.</item>
    /// </list>
    /// Floats compare with ==, so +0 and -0 match (as the Dictionary key's float.Equals did) and NaN never matches.
    /// </summary>
    readonly struct CacheKey
    {
        readonly float _kw, _kh, _aw, _ah, _pw, _ph;
        readonly int _bits;

        public CacheKey(Node n, float? kw, float? kh, AvailableSpace aw, AvailableSpace ah, float? pw, float? ph, int ignore, bool hIndef, bool fitWidth = false)
        {
            var f = n.Flags;
            bool plain = (f & NodeFlags.Plain) != 0, noAspect = (f & NodeFlags.NoAspect) != 0;
            int bits = 0;
            if (kw is { } w) { bits |= 1; _kw = w; }
            else if (!plain) bits |= Space(aw, f, out _aw) << 4;
            if (kh is { } h) { bits |= 2; _kh = h; }
            else if (!plain) bits |= Space(ah, f, out _ah) << 6;
            if ((f & NodeFlags.UsesPw) != 0 && pw is { } p) { bits |= 4; _pw = p; }
            if ((f & NodeFlags.UsesPh) != 0 && ph is { } q) { bits |= 8; _ph = q; }
            if (ignore == 1 && noAspect && (kw is not null || (f & NodeFlags.WidthAuto) != 0)) ignore = 0;
            if (ignore == 2 && noAspect && (kh is not null || (f & NodeFlags.HeightAuto) != 0)) ignore = 0;
            // Ignoring min/max changes nothing when they are auto, or when the size is known (the parent's, never clamped).
            if (ignore == 4 && (kw is not null || n.Style.MinWidth.IsAuto && n.Style.MaxWidth.IsAuto)) ignore = 0;
            if (ignore == 5 && (kh is not null || n.Style.MinHeight.IsAuto && n.Style.MaxHeight.IsAuto)) ignore = 0;
            if (ignore == 7 && (kh is not null || (f & NodeFlags.HeightAuto) != 0 && n.Style.MinHeight.IsAuto && n.Style.MaxHeight.IsAuto)) ignore = 0;
            // Compute clears hIndef unless the height is known and some percentage in the subtree can see it.
            _bits = bits | ignore << 8 | (hIndef ? 1 << 11 : 0) | (fitWidth ? 1 << 12 : 0);
        }

        static int Space(AvailableSpace a, NodeFlags f, out float value)
        {
            if (a.Kind == AvailableSpaceKind.Definite) { value = a.Value; return 1; }
            value = 0;
            if ((f & NodeFlags.Sensitive) == 0) return 3;
            value = a.Value;
            return a.Kind == AvailableSpaceKind.MinContent ? 2 : 3;
        }

        public bool Equals(in CacheKey o) =>
            _bits == o._bits && _kw == o._kw && _kh == o._kh && _aw == o._aw && _ah == o._ah && _pw == o._pw && _ph == o._ph;
    }

    struct CacheEntry
    {
        public CacheKey Key;
        public Size Size;
        public int Frame;  // last frame that stored or read this entry
    }

    const int CacheLimit = 32;
    const int InitialCacheSize = 4;

    static long s_nextOrigin;
    readonly long _origin = Interlocked.Increment(ref s_nextOrigin);
    readonly List<Node> _nodes = new();
    readonly Func<LayoutId, int> _activeIndex;
    readonly List<FlexScratch> _flexScratch = new();
    readonly List<GridScratch> _gridScratch = new();
    int _flexDepth, _gridDepth;
    int _frame = 1;        // advanced by Clear
    int _perfEpoch = 1;    // advanced to drop every kept placement at once (see Hazard)
    bool _hazard;          // this frame broke the tree shape kept placements rely on; drop them again at the next Clear
    bool _movedAfterTop;   // a node of the tree was laid out again as a root this frame, so its bounds are not the tree's
    bool _noReuse;         // the last frame ended with such bounds: this frame's top-level pass may not reuse them (TryReuse)
    bool _incremental;     // the running pass reuses clean subtrees (top-level pass only)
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

    /// <summary>Per-call working set of flex or grid. Calls nest (a child's measure runs inside its parent's pass), so each
    /// nesting depth owns one scratch; items are reused objects, and release drops their node references.</summary>
    abstract class Scratch
    {
        public Node[] Absolutes = new Node[4];
        public int AbsCount;

        public void AddAbsolute(Node node)
        {
            if (AbsCount == Absolutes.Length) Array.Resize(ref Absolutes, AbsCount * 2);
            Absolutes[AbsCount++] = node;
        }

        public virtual void Release()
        {
            Array.Clear(Absolutes, 0, AbsCount);
            AbsCount = 0;
        }

        public virtual void Trim(int reserve)
        {
            if (Absolutes.Length > reserve) Absolutes = new Node[reserve];
        }
    }

    sealed class FlexScratch : Scratch
    {
        public Item[] Items = new Item[8];
        public int Count;
        public int[] LineEnds = new int[4];   // exclusive end index of each line in Items
        public float[] LineCross = new float[4], LineBaseline = new float[4];

        public Item Add(Node node)
        {
            if (Count == Items.Length) Array.Resize(ref Items, Count * 2);
            var item = Items[Count] ??= new Item();
            Count++;
            item.Reset(node);
            return item;
        }

        public void EnsureLines(int lines)
        {
            if (LineEnds.Length >= lines) return;
            int size = Math.Max(lines, LineEnds.Length * 2);
            LineEnds = new int[size]; LineCross = new float[size]; LineBaseline = new float[size];
        }

        public override void Release()
        {
            for (int index = 0; index < Count; index++) Items[index].Node = null!;
            Count = 0;
            base.Release();
        }

        public override void Trim(int reserve)
        {
            base.Trim(reserve);
            if (Items.Length > reserve) Array.Resize(ref Items, reserve);
            if (LineEnds.Length > reserve) { LineEnds = new int[reserve]; LineCross = new float[reserve]; LineBaseline = new float[reserve]; }
        }
    }

    /// <summary>Takes the scratch of the next nesting depth from pool until disposed.</summary>
    readonly ref struct Lease<T> where T : Scratch, new()
    {
        readonly ref int _depth;
        public readonly T Scratch;

        public Lease(List<T> pool, ref int depth)
        {
            _depth = ref depth;
            if (depth == pool.Count) pool.Add(new());
            Scratch = pool[depth++];
        }

        public void Dispose()
        {
            Scratch.Release();
            _depth--;
        }
    }

    public int NodeCount => _count;
    /// <summary>New nodes go to another engine, or bounds are read from a retained layout (a cached view's subtree).</summary>
    internal bool IsRedirected => _requestTarget is not null || _readingRetained is not null;
    /// <summary>The bounds of node index of this engine's own pass (index below NodeCount).</summary>
    internal Bounds NodeBounds(int index) => _nodes[index].Abs;
    internal (int Nodes, int Capacity, int Caches) PoolStats =>
        (_nodes.Count, _nodes.Capacity, _nodes.Count(static node => node.Cache is not null));

    public void Clear()
    {
        _frame++;
        if (_hazard) { _hazard = false; _perfEpoch++; }
        _noReuse = _movedAfterTop; _movedAfterTop = false;
        _retainedLayouts?.Clear();
        if (_computes == 0 && _count != 0)
        {
            DiscardNodes(0, Math.Max(_count, _lastCount));
            _lastCount = -1;
        }
        // The tail past the last top-level compute holds nodes requested after layout (prepaint: list rows), which the next
        // frame requests again, so their child arrays and small measure-cache arrays (emptied) stay instead of being reallocated
        // every frame. Both hold only ints and floats, so keeping them retains nothing.
        else DiscardNodes(Math.Max(0, _lastCount), _count, keepArrays: true);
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

    void DiscardNodes(int start, int end, bool keepArrays = false)
    {
        for (int index = start; index < end; index++)
        {
            var node = _nodes[index];
            node.Style = null!;
            if (!keepArrays) node.Children = [];
            node.Measure = null;
            node.MeasureWindow = null;
            node.MeasureApp = null;
            node.MeasureKey = null;
            if (!keepArrays || node.Cache is { Length: > InitialCacheSize }) node.Cache = null;
            node.CacheCount = 0;
            node.Sig = default;
            node.Flags = NodeFlags.None;
            node.Parent = -1;
            node.TopFrame = 0;
            node.RootFrame = 0;
            node.PerfEpoch = 0;
        }
    }

    public LayoutId RequestLayout(Style style, float rem, IEnumerable<LayoutId> children)
    {
        if (children is LayoutId[] array) return RequestLayout(style, rem, array.AsSpan());
        if (_requestTarget is { } target) return target.RequestLayout(style, rem, children);
        return Request(style, rem, children.Select(_activeIndex).ToArray(), null, null);
    }

    /// <summary>Requests a node with these children. When the pooled node this request lands on already lists the same
    /// children (the usual case from frame to frame), its child array is kept instead of allocating a new one.</summary>
    public LayoutId RequestLayout(Style style, float rem, ReadOnlySpan<LayoutId> children)
    {
        if (_requestTarget is { } target) return target.RequestLayout(style, rem, children);
        if (children.Length == 0) return Request(style, rem, [], null, null);
        Span<int> kids = children.Length <= 64 ? stackalloc int[children.Length] : new int[children.Length];
        for (int index = 0; index < kids.Length; index++) kids[index] = ActiveIndex(children[index]);
        int[]? previous = _count < _nodes.Count ? _nodes[_count].Children : null;
        return Request(style, rem, previous is not null && previous.AsSpan().SequenceEqual(kids) ? previous : kids.ToArray(), null, null);
    }

    public LayoutId RequestMeasuredLayout(Style style, float rem, Func<KnownSize, AvailableSize, Size> measure, object? reuseKey = null) =>
        _requestTarget is { } target ? target.RequestMeasuredLayout(style, rem, measure, reuseKey) : Request(style, rem, [], measure, reuseKey);

    /// <summary>A leaf measured by a <see cref="MeasureFunc"/> or <see cref="ILeafMeasure"/>, called with window and cx.</summary>
    public LayoutId RequestMeasuredLayout(Style style, float rem, object measure, Window window, App cx, object? reuseKey)
    {
        if (_requestTarget is { } target) return target.RequestMeasuredLayout(style, rem, measure, window, cx, reuseKey);
        var id = Request(style, rem, [], measure, reuseKey);
        var n = _nodes[id.Value];
        n.MeasureWindow = window;
        n.MeasureApp = cx;
        return id;
    }

    static Size RunMeasure(Node n, KnownSize known, AvailableSize available) => n.Measure switch
    {
        ILeafMeasure leaf => leaf.Measure(known, available, n.MeasureWindow!, n.MeasureApp!),
        MeasureFunc measure => measure(known, available, n.MeasureWindow!, n.MeasureApp!),
        Func<KnownSize, AvailableSize, Size> measure => measure(known, available),
        _ => Size.Zero,
    };

    LayoutId Request(Style style, float rem, int[] kids, object? measure, object? reuseKey)
    {
        bool measured = measure is not null;
        var n = Next(out var id);
        var sig = LayoutSig.Of(style);
        bool same = SameAsLastFrame(id, n, sig, rem, kids, reuseKey, measured);
        if (!same) _changed = true;
        var flags = FlagsOf(style, kids, id, measured, ref same);
        bool clean = same && n.TopFrame != 0 && n.TopFrame == _frame - 1;
        Reset(n, clean);
        n.Style = style; n.Rem = rem; n.Children = kids; n.Measure = measure; n.MeasureWindow = null; n.MeasureApp = null; n.MeasureKey = reuseKey; n.Sig = sig;
        n.Flags = clean ? flags | NodeFlags.Clean : flags;
        return new LayoutId(id, _origin);
    }

    /// <summary>
    /// Flags for a node being requested as index id; also links its children to it. clean is cleared when a child is not
    /// clean or was laid out as a root this frame (its Rel no longer holds what this node's last placement pass set).
    /// </summary>
    NodeFlags FlagsOf(Style s, int[] kids, int id, bool measured, ref bool clean)
    {
        var flags = NodeFlags.None;
        if (s.PaddingLeft.IsFraction || s.PaddingRight.IsFraction || s.PaddingTop.IsFraction || s.PaddingBottom.IsFraction
            || s.Width.IsFraction || s.MinWidth.IsFraction || s.MaxWidth.IsFraction) flags |= NodeFlags.UsesPw;
        if (s.Height.IsFraction || s.MinHeight.IsFraction || s.MaxHeight.IsFraction) flags |= NodeFlags.UsesPh | NodeFlags.VertPct;
        if (s.FlexBasis.IsFraction || s.InsetTop.IsFraction || s.InsetBottom.IsFraction || s.GapY.IsFraction) flags |= NodeFlags.VertPct;
        if (!(s.AspectRatio is { } ar && ar > 0)) flags |= NodeFlags.NoAspect;
        if (s.Width.IsAuto) flags |= NodeFlags.WidthAuto;
        if (s.Height.IsAuto) flags |= NodeFlags.HeightAuto;
        if (!measured && kids.Length == 0) flags |= NodeFlags.Plain;
        bool rowFlex = s.Display == Display.Flex && s.FlexDirection is FlexDirection.Row or FlexDirection.RowReverse;
        if (s.GapX.IsFraction) flags |= NodeFlags.PctKids;
        if (measured || (s.Display == Display.Flex && s.FlexWrap != FlexWrap.NoWrap)) flags |= NodeFlags.Sensitive;
        if (measured) flags |= NodeFlags.HasMeasure;
        foreach (var kid in kids)
        {
            var c = _nodes[kid];
            flags |= c.Flags & (NodeFlags.Sensitive | NodeFlags.HasMeasure | NodeFlags.VertPct);
            var cs = c.Style;
            if ((c.Flags & NodeFlags.UsesPw) != 0 || cs.MarginLeft.IsFraction || cs.MarginRight.IsFraction || cs.MarginTop.IsFraction
                || cs.MarginBottom.IsFraction || cs.InsetLeft.IsFraction || cs.InsetRight.IsFraction || rowFlex && cs.FlexBasis.IsFraction)
                flags |= NodeFlags.PctKids;
            if ((c.Flags & NodeFlags.Clean) == 0 || c.RootFrame == _frame) clean = false;
            if (c.Parent >= 0) Hazard(); // a second parent (or the same child listed twice): placements no longer form a tree
            c.Parent = id;
        }
        return flags;
    }

    /// <summary>Drops every kept placement (perform-pass results), now and again at the next Clear, and makes this frame's
    /// top-level pass a full one. Measure-cache entries stay valid: they depend only on a subtree's requests.</summary>
    void Hazard()
    {
        _hazard = true;
        _perfEpoch++;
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
        ComputeLayoutCore(node, available, scale, isTop);
        if (isTop) RecordTop(root, available, scale);
    }

    /// <summary>
    /// The top-level pass of a frame is incremental: clean subtrees (see RequestLayout) keep their measure-cache entries from
    /// earlier frames, and a clean subtree without measure functions whose placement inputs match its last placement pass
    /// keeps that pass's placements. Other passes (nested, paint-time, a changed scale, a blocked or hazardous frame) start
    /// from empty caches and place every node, as before.
    /// </summary>
    void ComputeLayoutCore(Node n, AvailableSize available, float scale, bool isTop)
    {
        // Laying out a child as a root moves it: its ancestors' kept placements are stale, and so are the bounds the next frame
        // would reuse.
        if (n.Parent >= 0) { Hazard(); _movedAfterTop = true; }
        n.RootFrame = _frame;
        bool saved = _incremental;
        _incremental = isTop && !BlockTopReuse && !_hazard && scale == _lastScale;
        try
        {
            if (!_incremental) ClearCaches(n);
            float? kw = null, kh = null;
            var size = Compute(n, kw, kh, available.Width, available.Height, available.Width.AsDefinite, available.Height.AsDefinite, perform: true);
            n.Rel = new Bounds(Point.Zero, size);
            Round(n, 0, 0, scale <= 0 ? 1 : scale, isTop ? _frame : 0);
        }
        finally { _incremental = saved; }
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
        n.CacheCount = 0;
        foreach (var c in n.Children) ClearCaches(_nodes[c]);
    }

    // topFrame: nonzero for the top-level pass, which marks the nodes it laid out.
    void Round(Node n, float parentX, float parentY, float scale, int topFrame)
    {
        float x = parentX + n.Rel.Left, y = parentY + n.Rel.Top;
        float l = MathF.Round(x * scale) / scale, t = MathF.Round(y * scale) / scale;
        float r = MathF.Round((x + n.Rel.Width) * scale) / scale, b = MathF.Round((y + n.Rel.Height) * scale) / scale;
        n.Abs = new Bounds(l, t, r - l, b - t);
        if (topFrame != 0) n.TopFrame = topFrame;
        foreach (var c in n.Children) Round(_nodes[c], x, y, scale, topFrame);
    }

    void Hide(Node n)
    {
        n.Rel = default;
        n.PerfEpoch = 0;
        foreach (var c in n.Children) Hide(_nodes[c]);
    }

    static float Clamp(float v, float min, float max) => MathF.Max(min, MathF.Min(v, max));

    sealed class Item
    {
        public Node Node = null!;
        public float Basis, Hypo, MinMain, MaxMain, Target, Cross, MinCross, MaxCross;
        /// <summary>The max-content contribution to a content-sized row (CSS flexbox §9.9.1); equals <see cref="Hypo"/> unless the
        /// item has a definite flex-basis.</summary>
        public float Contrib;
        public float PbMain;   // padding + border along the main axis
        /// <summary>The inner (content-box) flex base size, which weights flex-shrink (CSS flexbox §9.7 step 4c).</summary>
        public float InnerBasis => MathF.Max(0, Basis - PbMain);
        public float MMainS, MMainE, MCrossS, MCrossE;
        public bool AutoMainS, AutoMainE, AutoCrossS, AutoCrossE, Frozen;
        /// <summary>The height this item gets is not definite for its children's percentages (see <see cref="Compute"/>).</summary>
        public bool HIndef;
        /// <summary>The cross size property is auto, so align-self: stretch may stretch the item (a percentage that does not
        /// resolve leaves the size to the content, but it is not auto: Chromium does not stretch height: 100% in a row of
        /// indefinite height).</summary>
        public bool CrossAuto;
        public float Grow, Shrink, Violation;
        public float? CrossStyle;
        public AlignItems Align;
        public float PosMain, PosCross;
        public float OuterHypo => Hypo + MMainS + MMainE;
        public float OuterContrib => Contrib + MMainS + MMainE;
        public float OuterTarget => Target + MMainS + MMainE;
        public float OuterCross => Cross + MCrossS + MCrossE;

        public void Reset(Node node)
        {
            Node = node;
            Basis = Hypo = MinMain = MaxMain = Target = Cross = MinCross = MaxCross = PbMain = 0;
            MMainS = MMainE = MCrossS = MCrossE = 0;
            AutoMainS = AutoMainE = AutoCrossS = AutoCrossE = Frozen = HIndef = CrossAuto = false;
            Grow = Shrink = Violation = 0;
            CrossStyle = null;
            Align = default;
            PosMain = PosCross = 0;
        }
    }

    /// <summary>
    /// Computes a node's border-box size. kw/kh: border-box sizes fixed by the parent. pw/ph: percentage bases. hIndef: kh is
    /// the size the box gets but not a definite height for its children's percentages (CSS flexbox §9.8: a flex item whose
    /// height comes from its content, as in a row that does not stretch it or a column of indefinite height), so their
    /// percentage heights act as auto (Chromium: height 100% in an items-center row's item is 0 tall). A height from the
    /// node's own style is definite anyway.
    /// </summary>
    Size Compute(Node n, float? kw, float? kh, AvailableSpace aw, AvailableSpace ah, float? pw, float? ph, bool perform, int ignore = 0, bool hIndef = false,
                 bool fitWidth = false)
    {
        hIndef &= kh is not null && (n.Flags & NodeFlags.VertPct) != 0;
        fitWidth &= kw is null && (n.Flags & NodeFlags.PctKids) != 0;
        if (!perform)
        {
            var key = new CacheKey(n, kw, kh, aw, ah, pw, ph, ignore, hIndef, fitWidth);
            var cache = n.Cache;
            for (int index = 0, count = n.CacheCount; index < count; index++)
            {
                ref var entry = ref cache![index];
                if (entry.Key.Equals(key)) { entry.Frame = _frame; return entry.Size; }
            }
            var r = ComputeUncached(n, kw, kh, aw, ah, pw, ph, false, ignore, hIndef, fitWidth);
            Store(n, key, r, _frame);
            return r;
        }
        var placed = new CacheKey(n, kw, kh, aw, ah, pw, ph, 0, hIndef);
        // A clean subtree placed before with the same inputs: its children's Rel still holds that pass's result. Subtrees
        // with measure functions are placed again, because measuring text also shapes it for paint.
        if (_incremental && n.PerfEpoch == _perfEpoch && (n.Flags & NodeFlags.HasMeasure) == 0 && n.PerfKey.Equals(placed))
            return n.PerfSize;
        n.PerfEpoch = 0;
        var size = ComputeUncached(n, kw, kh, aw, ah, pw, ph, true, 0, hIndef, false);
        n.PerfKey = placed; n.PerfSize = size; n.PerfEpoch = _perfEpoch;
        return size;
    }

    static void Store(Node n, in CacheKey key, Size size, int frame)
    {
        var cache = n.Cache ??= new CacheEntry[InitialCacheSize];
        int index = n.CacheCount;
        if (index == cache.Length)
        {
            // Drop entries no pass used this frame or the last (a clean node keeps its entries across frames).
            int kept = 0;
            for (int i = 0; i < index; i++) if (cache[i].Frame >= frame - 1) cache[kept++] = cache[i];
            index = kept;
            if (index == cache.Length)
            {
                if (index < CacheLimit) Array.Resize(ref n.Cache, index * 2);
                else index = 0; // a node asked under this many constraints at once: start over rather than grow
                cache = n.Cache!;
            }
        }
        cache[index] = new CacheEntry { Key = key, Size = size, Frame = frame };
        n.CacheCount = index + 1;
    }

    // ignore = 1/2: ignore the node's own specified width/height (content-based minimum size, CSS flexbox §4.5); 3: keep both but
    // skip the aspect ratio (the content measurement for a box whose sizes are both auto); 4/5: ignore the node's own min and max
    // width/height (a flex base size measured from content is not clamped, CSS flexbox §9.2 step 3E; only the hypothetical size is);
    // 7: both 2 and 5, keeping the aspect ratio (flex-basis: content in a column, which ignores the height property as well).
    Size ComputeUncached(Node n, float? kw, float? kh, AvailableSpace aw, AvailableSpace ah, float? pw, float? ph, bool perform, int ignore, bool hIndef,
                         bool fitWidth)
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

        float minW = ignore == 4 ? 0 : s.MinWidth.Resolve(rem, pw) ?? 0, maxW = ignore == 4 ? float.PositiveInfinity : s.MaxWidth.Resolve(rem, pw) ?? float.PositiveInfinity;
        float minH = ignore is 5 or 7 ? 0 : s.MinHeight.Resolve(rem, ph) ?? 0, maxH = ignore is 5 or 7 ? float.PositiveInfinity : s.MaxHeight.Resolve(rem, ph) ?? float.PositiveInfinity;
        float? sw = kw ?? (ignore == 1 ? null : s.Width.Resolve(rem, pw));
        float? sh = kh ?? (ignore is 2 or 7 ? null : s.Height.Resolve(rem, ph));
        if (s.AspectRatio is { } ar && ar > 0 && ignore is 0 or 4 or 5 or 7)
        {
            // A height worked out from the width through the ratio never goes below the content's height while min-height is auto
            // and it does not scroll (CSS Sizing 4: the automatic minimum size in the ratio-dependent axis). Chromium: aspect-ratio
            // 4/3 at width 88 around 93 px tall content is 93 tall, not 66. A width worked out from a height is not floored at the
            // content's min-content width: Chromium lets a column item's content overflow there (corpus flex/shallow-118).
            if (sw is null && sh is { } h0) sw = h0 * ar;
            else if (sh is null && sw is { } w0)
            {
                sh = w0 / ar;
                if (s.MinHeight.IsAuto && s.OverflowY == Overflow.Visible && (n.Children.Length > 0 || n.Measure is not null))
                    sh = MathF.Max(sh.Value, Compute(n, w0, null, AvailableSpace.Definite(w0), ah, pw, ph, false, ignore: 3).Height);
            }
            else if (sw is null && sh is null)
            {
                // Both auto (CSS Sizing 4 aspect-ratio): the width is sized as usual, here to the content within the available
                // width, and the height follows from the ratio, never below the content's height (the automatic minimum size in
                // the ratio-dependent axis). Chromium: an auto-sized box with aspect-ratio 0.5 around 80x34 content is 80x160.
                // A min-height converted through the ratio is a min-width too (CSS Sizing 4 §5.2 transferred minimum; Chromium:
                // min-height 100, aspect-ratio 1, no content: 100x100).
                var content = Compute(n, null, null, aw, ah, pw, ph, false, ignore: 3);
                sw = MathF.Max(content.Width, minH * ar);
                sh = content.Width / ar;
                if (s.MinHeight.IsAuto && s.OverflowY == Overflow.Visible) sh = MathF.Max(sh.Value, content.Height);
            }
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
            var known = new KnownSize(sw is { } x ? x - pbw : null, sh is { } y ? y - pbh : null);
            var content = n.Measure is not null
                ? sw is null && iaw.IsDefinite ? FitContent(n, known, iaw.Value, maxW - pbw, iah) : RunMeasure(n, known, new AvailableSize(iaw, iah))
                : Size.Zero;
            // A max size below the padding + border still leaves the border box that big (Chromium: max-height 0 with 10 px of
            // padding is 10 tall), as a specified size does above.
            float w = sw ?? MathF.Max(Clamp(content.Width + pbw, minW, maxW), pbw);
            float h = sh ?? MathF.Max(Clamp(content.Height + pbh, minH, maxH), pbh);
            return new Size(w, h);
        }
        // A child's percentage padding, margin or width resolves against this box's content width (CSS2 §10.2, §8.3-8.4). A box
        // that fits its content into a definite space (absolutely positioned, or an item its column does not stretch) first finds
        // that width with those percentages cyclic: zero, or auto for a width (CSS Sizing 3 §5.2.1, fitWidth). Then it lays out at
        // that width, which they resolve against. Chromium: an absolutely positioned row around a margin-left 10% item with 20 px
        // of text is 20 wide and the item sits at x 2; a width 10% item there is 5 wide inside a 50 px box.
        if (sw is null && !fitWidth && aw.IsDefinite && (n.Flags & NodeFlags.PctKids) != 0 && s.Display != Display.Grid)
        {
            sw = Compute(n, null, kh, aw, ah, pw, ph, false, ignore, hIndef, fitWidth: true).Width;
            iaw = AvailableSpace.Definite(MathF.Max(0, sw.Value - pbw));
        }
        // Flex and Grid measure passes return (sw, sh) when both are known; their children only matter when placing them.
        if (!perform && sw is { } knownW && sh is { } knownH) return new Size(knownW, knownH);
        if (s.Display == Display.Grid) return Grid(n, s, rem, sw, sh, iaw, iah, pl, pt, bl, bt, pbw, pbh, minW, maxW, minH, maxH, perform);
        // The height is definite for the children unless it is only the indefinite one the parent handed down; a height from
        // the width through an aspect ratio is definite (Chromium: an aspect-ratio 1 item 120 wide under flex-end gives a 75%
        // child 90 px).
        bool heightDefinite = !hIndef || s.Height.Resolve(rem, ph) is not null || s.AspectRatio is > 0;
        return Flex(n, s, rem, sw, sh, heightDefinite, iaw, iah, pl, pt, bl, bt, pbw, pbh, minW, maxW, minH, maxH, perform);
    }

    /// <summary>
    /// A measured leaf with an auto width in a definite available width takes the fit-content width (CSS Sizing 3 §5.1:
    /// min(max-content, max(min-content, available))), not the width of the lines it wraps into. Chromium: text 60 60 60 in a
    /// 160 px wide items-start column is 160 wide (two lines), not 120. Text that fits is measured once, at max-content; text
    /// that wraps keeps the available width, and text whose widest unbreakable piece overflows it is laid out again at that
    /// width (up to the max-width, cap), so its lines pack as they will be painted.
    /// </summary>
    static Size FitContent(Node n, KnownSize known, float available, float cap, AvailableSpace ah)
    {
        var max = RunMeasure(n, known, new AvailableSize(AvailableSpace.MaxContent, ah));
        if (max.Width <= available) return max;
        var wrapped = RunMeasure(n, known, new AvailableSize(AvailableSpace.Definite(available), ah));
        if (wrapped.Width <= available) return wrapped with { Width = available };
        float width = MathF.Min(wrapped.Width, cap);
        return width <= available || width >= max.Width ? wrapped : RunMeasure(n, known, new AvailableSize(AvailableSpace.Definite(width), ah));
    }

    Size Flex(Node n, Style s, float rem, float? sw, float? sh, bool heightDefinite, AvailableSpace iaw, AvailableSpace iah,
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
        // Percentages of the content box: its width always, its height only when definite (see Compute).
        float? pctH = heightDefinite ? innerH : null;
        float? pctMain = row ? innerW : pctH;
        float gapMain = (row ? s.GapX : s.GapY).Resolve(rem, pctMain) ?? 0;
        float gapCross = (row ? s.GapY : s.GapX).Resolve(rem, row ? pctH : innerW) ?? 0;
        // Percentages of children resolve against this node's content box when it is definite.
        float? cpw = innerW;
        float? cph = pctH;
        if (block && cpw is null && iaw.IsDefinite) cpw = iaw.Value; // block children stretch to the available width

        using var lease = new Lease<FlexScratch>(_flexScratch, ref _flexDepth);
        var scratch = lease.Scratch;
        // A content-sized row is as wide as its items' max-content (min-content) contributions (CSS flexbox §9.9.1), and those
        // ignore a definite flex-basis except as a cap on an item that cannot grow and a floor on one that cannot shrink.
        bool contribRow = row && innerMainDef is null;
        bool minContent = mainAvail.Kind == AvailableSpaceKind.MinContent;
        bool anyContrib = false;
        foreach (var ci in n.Children)
        {
            var c = _nodes[ci];
            var cs = c.Style;
            if (cs.Display == Display.None) { if (perform) Hide(c); continue; }
            if (cs.Position == Position.Absolute) { scratch.AddAbsolute(c); continue; }
            var it = scratch.Add(c);
            float crem = c.Rem;
            float ml = cs.MarginLeft.Resolve(crem, cpw) ?? 0, mr = cs.MarginRight.Resolve(crem, cpw) ?? 0;
            float mt = cs.MarginTop.Resolve(crem, cpw) ?? 0, mb = cs.MarginBottom.Resolve(crem, cpw) ?? 0;
            // Main positions are computed flex-relative and mirrored for reverse directions (below), so there the main-start
            // margin is the physical right (bottom) one: margins stay on their physical side.
            if (row)
            {
                it.MMainS = reverse ? mr : ml; it.MMainE = reverse ? ml : mr; it.MCrossS = mt; it.MCrossE = mb;
                it.AutoMainS = (reverse ? cs.MarginRight : cs.MarginLeft).IsAuto; it.AutoMainE = (reverse ? cs.MarginLeft : cs.MarginRight).IsAuto;
                it.AutoCrossS = cs.MarginTop.IsAuto; it.AutoCrossE = cs.MarginBottom.IsAuto;
            }
            else
            {
                it.MMainS = reverse ? mb : mt; it.MMainE = reverse ? mt : mb; it.MCrossS = ml; it.MCrossE = mr;
                it.AutoMainS = (reverse ? cs.MarginBottom : cs.MarginTop).IsAuto; it.AutoMainE = (reverse ? cs.MarginTop : cs.MarginBottom).IsAuto;
                it.AutoCrossS = cs.MarginLeft.IsAuto; it.AutoCrossE = cs.MarginRight.IsAuto;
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
            // A border box is never smaller than its padding + border, so neither is the cross size it is aligned by (Chromium:
            // width 0 with 10 px of padding, centred in a 300 px column, is 10 wide at x 145).
            it.MinCross = MathF.Max((row ? cs.MinHeight : cs.MinWidth).Resolve(crem, pCross) ?? 0, MainPaddingBorder(cs, crem, cpw, !row));
            it.MaxCross = (row ? cs.MaxHeight : cs.MaxWidth).Resolve(crem, pCross) ?? float.PositiveInfinity;
            it.CrossStyle = (row ? cs.Height : cs.Width).Resolve(crem, pCross);
            it.CrossAuto = (row ? cs.Height : cs.Width).IsAuto;
            if (it.CrossStyle is { } csv) it.CrossStyle = Clamp(csv, it.MinCross, it.MaxCross);
            float? knownCross = it.CrossStyle;
            // Only a single-line (nowrap) container stretches items to its own cross size; in a multi-line container items
            // stretch to their line, which is known only after the lines are built (CSS flexbox §9.4 / Taffy).
            if (knownCross is null && wrap == FlexWrap.NoWrap && it.Align == AlignItems.Stretch && it.CrossAuto && innerCrossDef is { } icd && !it.AutoCrossS && !it.AutoCrossE)
                knownCross = Clamp(MathF.Max(0, icd - it.MCrossS - it.MCrossE), it.MinCross, it.MaxCross);

            var contentMainAvail = innerMainDef is not null ? AvailableSpace.MaxContent
                : mainAvail.IsDefinite ? AvailableSpace.MaxContent : mainAvail;
            var crossAvailForItem = knownCross is { } kc ? AvailableSpace.Definite(kc) : crossAvail.Shrink(it.MCrossS + it.MCrossE);

            // flex-basis applies to flex items only: a block's children are as tall as their height property (Taffy's block layout too).
            float? basis = block ? null : cs.FlexBasis.Resolve(crem, pctMain);
            bool propBasis = basis is not null;
            // An item's height is definite for its children when a row stretches it (§9.4 step 11, even in a line of
            // indefinite height) or, in a column, when the column's height or the item's flex-basis is definite (§9.8). A
            // block's children are only as definite as their own height property.
            it.HIndef = row
                ? !(it.Align == AlignItems.Stretch && it.CrossAuto && !it.AutoCrossS && !it.AutoCrossE)
                : block || !(heightDefinite && innerH is not null || basis is not null);
            float? specifiedMain = (row ? cs.Width : cs.Height).Resolve(crem, pMain), mainStyle = specifiedMain, transferred = null;
            float ratio = cs.AspectRatio is { } ar && ar > 0 ? ar : 0;
            if (mainStyle is null && ratio > 0 && knownCross is { } kc2) mainStyle = transferred = row ? kc2 * ratio : kc2 / ratio;
            // A percentage flex-basis of an indefinite column is content (CSS flexbox §7.2.3), so the height property does not
            // apply; the aspect ratio still does (§9.2 step 3B). Chromium: height 120 with flex-basis 50% and no content in a
            // content-sized column is 0 tall. Rows do not need this: Chromium sizes a content-sized row from its items' max-content
            // contributions, where flex-basis plays no part, and lays it out at a definite width.
            bool contentBasis = !row && !block && basis is null && cs.FlexBasis.IsFraction;
            if (!contentBasis) basis ??= mainStyle;
            if (basis is null)
            {
                var sz = row
                    ? Compute(c, null, knownCross, contentMainAvail, crossAvailForItem, cpw, cph, false, ignore: 4)
                    : Compute(c, knownCross, null, crossAvailForItem, contentMainAvail, cpw, cph, false, ignore: contentBasis ? 7 : 5);
                basis = row ? sz.Width : sz.Height;
            }
            // Sizes here are border boxes, and a border box is never smaller than its padding + border: flex-basis: 0 on a
            // padded item gives a flex base size of its padding + border (CSS flexbox §9.2 step 3 with box-sizing: border-box).
            it.PbMain = MainPaddingBorder(cs, crem, cpw, row);
            it.Basis = MathF.Max(basis.Value, it.PbMain);
            float? minMainStyle = (row ? cs.MinWidth : cs.MinHeight).Resolve(crem, pMain);
            var ownOverflow = row ? cs.OverflowX : cs.OverflowY;
            if (minMainStyle is null && !block && ownOverflow == Overflow.Visible)
            {
                // Automatic minimum size (CSS flexbox §4.5): min-content, capped by a definite specified size.
                var sz = row
                    ? Compute(c, null, knownCross, AvailableSpace.MinContent, crossAvailForItem, cpw, cph, false, ignore: 1)
                    : Compute(c, knownCross, null, crossAvailForItem, AvailableSpace.MinContent, cpw, cph, false, ignore: 2);
                float mc = row ? sz.Width : sz.Height;
                if (ratio > 0)
                {
                    // With an aspect ratio the min-content size is at least the definite cross size (stretched too) converted through
                    // the ratio, and at least the min cross size converted (CSS flexbox §4.5, CSS Sizing 4 §5). Chromium: aspect-ratio
                    // 2 stretched to 230 px in a 160 px row stays 460 wide; height 0 around 50 px of text is 50 wide.
                    float ToMain(float cross) => row ? cross * ratio : cross / ratio;
                    if (transferred is { } t) mc = MathF.Max(mc, t);
                    mc = MathF.Min(MathF.Max(mc, ToMain(it.MinCross)), (row ? cs.MaxWidth : cs.MaxHeight).Resolve(crem, pMain) ?? float.PositiveInfinity);
                }
                // The specified size suggestion is the main size property alone, not a size transferred through the ratio.
                it.MinMain = specifiedMain is { } ms ? MathF.Min(ms, mc) : mc;
            }
            else it.MinMain = minMainStyle ?? 0;
            // The used min main size never lets the content box go negative (CSS flexbox §9.7 step 4d "floor its content-box size
            // at zero"; Taffy floors the resolved minimum at padding + border). Compute floors the box itself, so a smaller target
            // placed the next item inside this one.
            it.MinMain = MathF.Max(it.MinMain, it.PbMain);
            it.MaxMain = (row ? cs.MaxWidth : cs.MaxHeight).Resolve(crem, pMain) ?? float.PositiveInfinity;
            if (it.MinMain > it.MaxMain) it.MaxMain = it.MinMain;
            it.Hypo = Clamp(it.Basis, it.MinMain, it.MaxMain);
            it.Contrib = it.Hypo;
            if (contribRow && propBasis)
            {
                // Chromium: flex-basis 70px around 20 px of text in a content-sized row is 20 wide, as is the row. In a multi-line
                // row the contribution is never below the min-content contribution: flex-basis 0 with width 80 makes a 0 px
                // row, but an 80 px row when it wraps.
                float mc = mainStyle ?? Compute(c, null, knownCross, minContent ? AvailableSpace.MinContent : AvailableSpace.MaxContent, crossAvailForItem, cpw, cph, false, ignore: 4).Width;
                if (it.Grow <= 0) mc = MathF.Min(mc, it.Basis);
                if (it.Shrink <= 0) mc = MathF.Max(mc, it.Basis);
                if (wrap != FlexWrap.NoWrap)
                    mc = MathF.Max(mc, mainStyle ?? Compute(c, null, knownCross, AvailableSpace.MinContent, crossAvailForItem, cpw, cph, false, ignore: 4).Width);
                it.Contrib = Clamp(MathF.Max(mc, it.PbMain), it.MinMain, it.MaxMain);
                anyContrib |= it.Contrib != it.Hypo;
            }
        }
        var items = scratch.Items;
        int count = scratch.Count;

        // A row without a definite width is fit-content: its available width breaks its lines and bounds its flexing. A column
        // without a definite height is as tall as its content (CSS2 §10.6.3; flexbox §9.2 step 2 and §9.3), whatever height
        // is available: Chromium lets its items overflow that space rather than shrink them, and keeps a wrapping column on
        // one line.
        bool availBounds = row && mainAvail.IsDefinite;

        // Collect lines: consecutive runs of items, each ending at LineEnds[line].
        float? lineLimit = innerMainDef ?? (availBounds ? mainAvail.Value : mainAvail.Kind == AvailableSpaceKind.MinContent ? 0 : null);
        float? contribMain = null;
        if (anyContrib)
        {
            // A multi-line row's min-content size is its largest contribution: every item may start a line.
            float sumContrib = gapMain * Math.Max(0, count - 1), maxContrib = 0;
            for (int i = 0; i < count; i++) { sumContrib += items[i].OuterContrib; maxContrib = MathF.Max(maxContrib, items[i].OuterContrib); }
            contribMain = lineLimit = mainAvail.IsDefinite ? MathF.Min(sumContrib, mainAvail.Value)
                : minContent && wrap != FlexWrap.NoWrap ? maxContrib : sumContrib;
        }
        scratch.EnsureLines(Math.Max(1, count));
        var lineEnds = scratch.LineEnds;
        int lineCount = 0;
        if (wrap == FlexWrap.NoWrap || lineLimit is null) lineEnds[lineCount++] = count;
        else
        {
            int lineStart = 0; float acc = 0;
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                bool started = i > lineStart;
                float add = it.OuterHypo + (started ? gapMain : 0);
                if (started && acc + add > lineLimit.Value + 0.001f) { lineEnds[lineCount++] = i; lineStart = i; acc = 0; add = it.OuterHypo; }
                acc += add;
            }
            if (count > lineStart || lineCount == 0) lineEnds[lineCount++] = count;
        }

        // Resolve flexible lengths per line.
        float usedMain = 0;
        for (int li = 0, from = 0; li < lineCount; from = lineEnds[li++])
        {
            int to = lineEnds[li];
            float gaps = gapMain * Math.Max(0, to - from - 1);
            float sumHypo = gaps; for (int i = from; i < to; i++) sumHypo += items[i].OuterHypo;
            float? lineMain = innerMainDef ?? contribMain ?? (availBounds ? MathF.Min(sumHypo, mainAvail.Value) : null);
            if (lineMain is null) { for (int i = from; i < to; i++) items[i].Target = items[i].Hypo; }
            else ResolveFlexible(items, from, to, lineMain.Value, gaps);
            float sum = gaps; for (int i = from; i < to; i++) sum += items[i].OuterTarget;
            usedMain = MathF.Max(usedMain, MathF.Max(sum, contribMain ?? 0));
        }
        float innerMain = innerMainDef ?? Clamp(usedMain, MathF.Max(0, (row ? minW : minH) - (row ? pbw : pbh)), MathF.Max(0, (row ? maxW : maxH) - (row ? pbw : pbh)));

        // Cross sizes of items (before stretch) and lines.
        var lineCross = scratch.LineCross;
        var lineBaseline = scratch.LineBaseline;
        Array.Clear(lineCross, 0, lineCount);
        Array.Clear(lineBaseline, 0, lineCount);
        for (int li = 0, from = 0; li < lineCount; from = lineEnds[li++])
        {
            int to = lineEnds[li];
            float lc = 0;
            for (int i = from; i < to; i++)
            {
                var it = items[i];
                if (it.CrossStyle is { } cs0) it.Cross = cs0;
                else
                {
                    var c = it.Node;
                    var ca = crossAvail.Shrink(it.MCrossS + it.MCrossE);
                    if (wrap == FlexWrap.NoWrap && it.Align == AlignItems.Stretch && it.CrossAuto && innerCrossDef is { } icd && !it.AutoCrossS && !it.AutoCrossE)
                        it.Cross = Clamp(MathF.Max(0, icd - it.MCrossS - it.MCrossE), it.MinCross, it.MaxCross);
                    else
                    {
                        var sz = row
                            ? Compute(c, it.Target, null, AvailableSpace.Definite(it.Target), ca, cpw, cph, false)
                            : Compute(c, null, it.Target, ca, AvailableSpace.Definite(it.Target), cpw, cph, false, hIndef: it.HIndef);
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
                for (int i = from; i < to; i++)
                {
                    var it = items[i];
                    if (it.Align == AlignItems.Baseline && !it.AutoCrossS && !it.AutoCrossE)
                    { anyB = true; mb = MathF.Max(mb, it.MCrossS + it.Cross); below = MathF.Max(below, it.MCrossE); }
                }
                if (anyB) { lc = MathF.Max(lc, mb + below); lineBaseline[li] = mb; }
            }
            lineCross[li] = lc;
        }
        if (wrap == FlexWrap.NoWrap && innerCrossDef is { } single) lineCross[0] = single;
        float sumCross = gapCross * Math.Max(0, lineCount - 1); for (int li = 0; li < lineCount; li++) sumCross += lineCross[li];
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
        // space-around and space-evenly fall back to safe center, which is the start edge (the top or left, also for wrap-reverse)
        // when the lines overflow (CSS Box Alignment 3 §5.3; Chromium agrees, while space-between falls back to flex-start).
        if (crossFree < 0 && ac is JustifyContent.SpaceAround or JustifyContent.SpaceEvenly) ac = wrap == FlexWrap.WrapReverse ? JustifyContent.FlexEnd : JustifyContent.FlexStart;
        float crossStart = 0, crossBetween = gapCross;
        if (lineCount > 1 || wrap != FlexWrap.NoWrap)
        {
            switch (ac)
            {
                case JustifyContent.Stretch when crossFree > 0: for (int i = 0; i < lineCount; i++) lineCross[i] += crossFree / lineCount; break;
                case JustifyContent.FlexEnd: crossStart = crossFree; break;
                case JustifyContent.Center: crossStart = crossFree / 2; break;
                case JustifyContent.SpaceBetween when crossFree > 0 && lineCount > 1: crossBetween += crossFree / (lineCount - 1); break;
                case JustifyContent.SpaceAround when crossFree > 0: crossStart = crossFree / lineCount / 2; crossBetween += crossFree / lineCount; break;
                case JustifyContent.SpaceEvenly when crossFree > 0: crossStart = crossFree / (lineCount + 1); crossBetween += crossFree / (lineCount + 1); break;
            }
        }

        // Stretch.
        for (int li = 0, from = 0; li < lineCount; from = lineEnds[li++])
            for (int i = from, to = lineEnds[li]; i < to; i++)
            {
                var it = items[i];
                if (it.Align == AlignItems.Stretch && it.CrossAuto && !it.AutoCrossS && !it.AutoCrossE)
                    it.Cross = Clamp(MathF.Max(0, lineCross[li] - it.MCrossS - it.MCrossE), it.MinCross, it.MaxCross);
            }

        float width = sw ?? Clamp((row ? innerMain : innerCross) + pbw, minW, maxW);
        float height = sh ?? Clamp((row ? innerCross : innerMain) + pbh, minH, maxH);
        if (!perform) return new Size(width, height);

        float contentMain = row ? width - pbw : height - pbh;
        float contentCross = row ? height - pbh : width - pbw;
        float originX = pl + bl, originY = pt + bt;

        // Main-axis placement.
        float crossPos = crossStart;
        for (int li = 0, from = 0; li < lineCount; from = lineEnds[li++])
        {
            int to = lineEnds[li], lineItems = to - from;
            float gaps = gapMain * Math.Max(0, lineItems - 1);
            float used = gaps; for (int i = from; i < to; i++) used += items[i].OuterTarget;
            float free = contentMain - used;
            int autoMargins = 0;
            for (int i = from; i < to; i++) { if (items[i].AutoMainS) autoMargins++; if (items[i].AutoMainE) autoMargins++; }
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
                case JustifyContent.SpaceBetween when free > 0 && lineItems > 1: between += free / (lineItems - 1); break;
                // Overflowing space-around and space-evenly fall back to safe center: the start edge, which in a reverse direction
                // is the far end of the line (Chromium: 80 and 60 px items in a 100 px row-reverse put the 60 at 0, the 80 at 60).
                case JustifyContent.SpaceAround or JustifyContent.SpaceEvenly when free < 0: start = reverse ? free : 0; break;
                case JustifyContent.SpaceAround when free > 0 && lineItems > 0: start = free / lineItems / 2; between += free / lineItems; break;
                case JustifyContent.SpaceEvenly when free > 0: start = free / (lineItems + 1); between += free / (lineItems + 1); break;
            }
            float pos = start;
            for (int i = from; i < to; i++)
            {
                var it = items[i];
                pos += it.MMainS + (it.AutoMainS ? autoShare : 0);
                it.PosMain = pos;
                pos += it.Target + it.MMainE + (it.AutoMainE ? autoShare : 0) + between;
            }
            // Cross-axis placement within the line.
            float lc = lineCross[li];
            for (int i = from; i < to; i++)
            {
                var it = items[i];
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
                    // An item that stretch does not fill (a set cross size, or max-size) sits at the line's flex-start,
                    // which wrap-reverse moves to the far side.
                    AlignItems.Stretch when wrap == FlexWrap.WrapReverse => freeC,
                    _ => 0,
                };
                float linePos = wrap == FlexWrap.WrapReverse ? contentCross - crossPos - lc : crossPos;
                it.PosCross = linePos + off + it.MCrossS;
            }
            crossPos += lc + crossBetween;
        }

        // Lines are consecutive runs of items, so this visits every item in line order.
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            float m = reverse ? contentMain - it.PosMain - it.Target : it.PosMain;
            float cw = row ? it.Target : it.Cross, ch = row ? it.Cross : it.Target;
            var size = Compute(it.Node, cw, ch, AvailableSpace.Definite(cw), AvailableSpace.Definite(ch), cpw, cph, true, hIndef: it.HIndef);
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
        PlaceAbsolutes(scratch.Absolutes, scratch.AbsCount, s, rem, width, height, pl, pt, bl, bt, pbw, pbh);
        return new Size(width, height);
    }

    /// <summary>Padding + border (+ scrollbar gutter) of a box along the flex main axis, as ComputeUncached sums them for its pbw/pbh;
    /// padding percentages resolve against the containing block's width.</summary>
    static float MainPaddingBorder(Style s, float rem, float? pw, bool row)
    {
        float sum = row
            ? (s.PaddingLeft.Resolve(rem, pw) ?? 0) + (s.PaddingRight.Resolve(rem, pw) ?? 0) + s.BorderLeft.ResolveAbsolute(rem) + s.BorderRight.ResolveAbsolute(rem)
            : (s.PaddingTop.Resolve(rem, pw) ?? 0) + (s.PaddingBottom.Resolve(rem, pw) ?? 0) + s.BorderTop.ResolveAbsolute(rem) + s.BorderBottom.ResolveAbsolute(rem);
        if (s.ScrollbarWidth is { } sbw && (row ? s.OverflowY : s.OverflowX) == Overflow.Scroll) sum += sbw.ResolveAbsolute(rem);
        return sum;
    }

    /// <summary>CSS flexbox §9.7 "Resolving Flexible Lengths" for the line items[from..to).</summary>
    static void ResolveFlexible(Item[] items, int from, int to, float containerMain, float gaps)
    {
        float sumHypo = gaps; for (int i = from; i < to; i++) sumHypo += items[i].OuterHypo;
        bool growing = sumHypo < containerMain;
        for (int i = from; i < to; i++)
        {
            var it = items[i];
            it.Target = it.Hypo;
            float factor = growing ? it.Grow : it.Shrink;
            it.Frozen = factor == 0 || (growing && it.Basis > it.Hypo) || (!growing && it.Basis < it.Hypo);
        }
        // Step 3: frozen items (also those frozen at a min or max that differs from their basis) count their outer target size.
        float initialFree = containerMain - gaps;
        for (int i = from; i < to; i++) { var it = items[i]; initialFree -= it.Frozen ? it.OuterTarget : it.Basis + it.MMainS + it.MMainE; }
        for (int iter = 0; iter <= to - from; iter++)
        {
            bool anyUnfrozen = false; for (int i = from; i < to; i++) if (!items[i].Frozen) { anyUnfrozen = true; break; }
            if (!anyUnfrozen) break;
            float used = gaps, sumFactor = 0, sumScaled = 0;
            double sumFactorWide = 0, sumScaledWide = 0;   // for factors whose float sums or products overflow (see below)
            for (int i = from; i < to; i++)
            {
                var it = items[i];
                if (it.Frozen) used += it.OuterTarget;
                else
                {
                    used += it.Basis + it.MMainS + it.MMainE; sumFactor += growing ? it.Grow : it.Shrink; sumScaled += it.Shrink * it.InnerBasis;
                    sumFactorWide += growing ? it.Grow : it.Shrink; sumScaledWide += (double)it.Shrink * it.InnerBasis;
                }
            }
            float free = containerMain - used;
            if (sumFactor < 1)
            {
                // Sum of unfrozen flex factors below 1: only that fraction of the initial free space is distributed.
                float scaled = initialFree * sumFactor;
                if (MathF.Abs(scaled) < MathF.Abs(free)) free = scaled;
            }
            float totalViolation = 0;
            for (int i = from; i < to; i++)
            {
                var it = items[i];
                if (it.Frozen) continue;
                float t;
                if (growing) t = it.Basis + (sumFactor > 0 ? free * it.Grow / sumFactor : 0);
                else t = it.Basis + (sumScaled > 0 ? free * (it.Shrink * it.InnerBasis) / sumScaled : 0);
                // Factors near float.MaxValue overflow the float sums or products (Inf / Inf = NaN, or x / Inf = 0); redo the share in
                // double then. Finite sums and results keep the float arithmetic above, so ordinary layouts stay bit-identical.
                if (!float.IsFinite(t) || !float.IsFinite(growing ? sumFactor : sumScaled))
                    t = it.Basis + (float)(growing ? (sumFactorWide > 0 ? free * (double)it.Grow / sumFactorWide : 0)
                        : (sumScaledWide > 0 ? free * ((double)it.Shrink * it.InnerBasis) / sumScaledWide : 0));
                float c = Clamp(t, it.MinMain, it.MaxMain);
                totalViolation += c - t;
                it.Target = c;
                it.Violation = c - t;
            }
            // Step 4e freezes only the items that violated their min (positive total) or max (negative total); an item that merely
            // sits at its min keeps its flex factor in the next round's sum.
            for (int i = from; i < to; i++)
            {
                var it = items[i];
                if (it.Frozen) continue;
                if (totalViolation == 0) it.Frozen = true;
                else if (totalViolation > 0 && it.Violation > 0) it.Frozen = true;
                else if (totalViolation < 0 && it.Violation < 0) it.Frozen = true;
            }
            if (totalViolation == 0) break;
        }
    }
}
