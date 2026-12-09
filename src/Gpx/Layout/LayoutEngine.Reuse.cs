// Layout reuse across frames (GPUI always re-lays out a dirty
// window and relies on Taffy's per-node cache). When a full frame requests the same layout tree as the previous frame (same
// node order, layout-relevant style fields, rem size, children, and measure keys), with the same root space and scale, the
// previous frame's bounds are reused and the layout pass is skipped. A measured node joins only when its element passes a
// reuse key (equal keys promise equal measure results); a measured node without a key always forces a real layout pass.
namespace Gpx;

/// <summary>The style fields the layout engine reads (paint-only fields such as colors, radii, shadows are left out).</summary>
internal readonly record struct LayoutSig
{
    public Display Display { get; init; }
    public Overflow OverflowX { get; init; }
    public Overflow OverflowY { get; init; }
    public Position Position { get; init; }
    public Length InsetTop { get; init; }
    public Length InsetRight { get; init; }
    public Length InsetBottom { get; init; }
    public Length InsetLeft { get; init; }
    public Length Width { get; init; }
    public Length Height { get; init; }
    public Length MinWidth { get; init; }
    public Length MinHeight { get; init; }
    public Length MaxWidth { get; init; }
    public Length MaxHeight { get; init; }
    public float? AspectRatio { get; init; }
    public Length MarginTop { get; init; }
    public Length MarginRight { get; init; }
    public Length MarginBottom { get; init; }
    public Length MarginLeft { get; init; }
    public Length PaddingTop { get; init; }
    public Length PaddingRight { get; init; }
    public Length PaddingBottom { get; init; }
    public Length PaddingLeft { get; init; }
    public Length BorderTop { get; init; }
    public Length BorderRight { get; init; }
    public Length BorderBottom { get; init; }
    public Length BorderLeft { get; init; }
    public AlignItems? AlignItems { get; init; }
    public AlignItems? AlignSelf { get; init; }
    public JustifyContent? JustifyContent { get; init; }
    public JustifyContent? AlignContent { get; init; }
    public Length GapX { get; init; }
    public Length GapY { get; init; }
    public FlexDirection FlexDirection { get; init; }
    public FlexWrap FlexWrap { get; init; }
    public Length FlexBasis { get; init; }
    public float FlexGrow { get; init; }
    public float FlexShrink { get; init; }
    public Length? ScrollbarWidth { get; init; }
    public GridTemplate? GridCols { get; init; }
    public GridTemplate? GridRows { get; init; }
    public GridLocation? GridLocation { get; init; }

    public static LayoutSig Of(Style s) => new() { Display = s.Display, OverflowX = s.OverflowX, OverflowY = s.OverflowY, Position = s.Position, InsetTop = s.InsetTop, InsetRight = s.InsetRight, InsetBottom = s.InsetBottom, InsetLeft = s.InsetLeft, Width = s.Width, Height = s.Height, MinWidth = s.MinWidth, MinHeight = s.MinHeight, MaxWidth = s.MaxWidth, MaxHeight = s.MaxHeight, AspectRatio = s.AspectRatio, MarginTop = s.MarginTop, MarginRight = s.MarginRight, MarginBottom = s.MarginBottom, MarginLeft = s.MarginLeft, PaddingTop = s.PaddingTop, PaddingRight = s.PaddingRight, PaddingBottom = s.PaddingBottom, PaddingLeft = s.PaddingLeft, BorderTop = s.BorderTop, BorderRight = s.BorderRight, BorderBottom = s.BorderBottom, BorderLeft = s.BorderLeft, AlignItems = s.AlignItems, AlignSelf = s.AlignSelf, JustifyContent = s.JustifyContent, AlignContent = s.AlignContent, GapX = s.GapX, GapY = s.GapY, FlexDirection = s.FlexDirection, FlexWrap = s.FlexWrap, FlexBasis = s.FlexBasis, FlexGrow = s.FlexGrow, FlexShrink = s.FlexShrink, ScrollbarWidth = s.ScrollbarWidth, GridCols = s.GridCols, GridRows = s.GridRows, GridLocation = s.GridLocation };
}

internal sealed partial class LayoutEngine
{
    const int PoolReserve = 256;
    const int PoolShrinkFrames = 8;
    int _underusedFrames;
    bool _changed;
    int _computes;
    int _lastCount = -1, _lastRoot = -1;
    AvailableSize _lastAvail;
    float _lastScale;

    /// <summary>True when the last top-level ComputeLayout of this frame reused the previous frame's bounds.</summary>
    public bool LastComputeReused { get; private set; }
    internal bool IsFirstCompute => _computes == 0;
    internal bool BlockTopReuse { get; set; }

    Node Next(out int id)
    {
        id = _count++;
        if (id == _nodes.Count) _nodes.Add(new Node());
        return _nodes[id];
    }

    void ShrinkPool(int retained)
    {
        if (_nodes.Capacity <= PoolReserve || retained > _nodes.Capacity / 4)
        {
            _underusedFrames = 0;
            return;
        }
        if (++_underusedFrames < PoolShrinkFrames) return;
        _underusedFrames = 0;
        int reserve = Math.Max(PoolReserve, retained * 2);
        if (_nodes.Count > reserve) _nodes.RemoveRange(reserve, _nodes.Count - reserve);
        _nodes.Capacity = reserve;
        foreach (var scratch in _flexScratch) scratch.Trim(reserve);
        foreach (var scratch in _gridScratch) scratch.Trim(reserve);
    }

    // A clean node (see RequestLayout) keeps its Rel, measure-cache entries and last placement pass for the incremental pass.
    static void Reset(Node n, bool clean)
    {
        n.PrevRel = n.Rel; n.PrevAbs = n.Abs;
        n.Abs = default;
        n.Parent = -1;
        if (clean) return;
        n.Rel = default; n.CacheCount = 0; n.PerfEpoch = 0;
    }

    bool SameAsLastFrame(int id, Node n, in LayoutSig sig, float rem, int[]? children, object? measureKey, bool measured)
    {
        if (id >= _lastCount || n.Rem != rem || !n.Sig.Equals(sig)) return false;
        if (measured) return measureKey is not null && n.Measure is not null && Equals(n.MeasureKey, measureKey);
        return n.Measure is null && n.Children.AsSpan().SequenceEqual(children);
    }

    /// <summary>True (and the previous bounds restored) when this top-level compute can reuse the last frame's layout.</summary>
    bool TryReuse(LayoutId root, AvailableSize available, float scale, out bool isTop)
    {
        bool first = _computes++ == 0;
        isTop = first && root.Value == _count - 1;
        if (!first) return false;
        LastComputeReused = false;
        if (!isTop || BlockTopReuse || _changed || _count != _lastCount || root.Value != _lastRoot || available != _lastAvail || scale != _lastScale) return false;
        for (int i = 0; i < _count; i++)
        {
            var n = _nodes[i];
            n.Rel = n.PrevRel; n.Abs = n.PrevAbs;
            if (n.TopFrame != 0 && n.TopFrame == _frame - 1) n.TopFrame = _frame; // still part of the top-level layout
        }
        LastComputeReused = true;
        return true;
    }

    void RecordTop(LayoutId root, AvailableSize available, float scale)
    {
        _lastCount = _count; _lastRoot = root.Value; _lastAvail = available; _lastScale = scale;
    }
}
