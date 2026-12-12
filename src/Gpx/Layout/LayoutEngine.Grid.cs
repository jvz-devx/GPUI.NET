// CSS grid subset for Display.Grid (GPUI uses Taffy's grid): track lists of fixed (px, rem, %), auto, min-content,
// max-content, fr and minmax() tracks, including GPUI's repeat(n, minmax(zero|min-content|max-content, 1fr)); line/span
// placement, row-major sparse auto placement, implicit auto rows/columns, gaps, stretch/start/center/end item alignment.
// Tracks are sized by CSS Grid 1 §11 (base sizes and growth limits, spanning items by §11.5.1, maximize, fr, stretch auto
// tracks). Items crossing flexible tracks contribute together, including single-track items. Absolutely positioned
// children of flex and grid containers are placed here too (PlaceAbsolutes).
// Known limits: justify-self is not modeled (items stretch horizontally unless they have a width); dense packing,
// fit-content() and named lines are not supported; a percentage track in an axis without a definite size acts as auto (CSS
// resolves it again against the sized grid).
namespace Gpx;

internal sealed partial class LayoutEngine
{
    sealed class GridItem
    {
        public Node Node = null!;
        public int Col, ColSpan = 1, Row, RowSpan = 1;
        public bool ColAuto, RowAuto;
    }

    static (int Start, int Span, bool Auto) ResolveLine(GridLine l, int explicitTracks)
    {
        int lines = explicitTracks + 1;
        int Idx(short v) => v > 0 ? v - 1 : v < 0 ? Math.Max(0, lines + v) : 0;
        var (s, e) = (l.Start, l.End);
        if (s.Kind == GridPlacementKind.Line && e.Kind == GridPlacementKind.Line)
        {
            int a = Idx(s.Value), b = Idx(e.Value);
            if (a == b) b = a + 1;
            return (Math.Min(a, b), Math.Abs(b - a), false);
        }
        if (s.Kind == GridPlacementKind.Line) return (Idx(s.Value), e.Kind == GridPlacementKind.Span ? e.Value : 1, false);
        if (e.Kind == GridPlacementKind.Line)
        {
            int span = s.Kind == GridPlacementKind.Span ? s.Value : 1;
            return (Math.Max(0, Idx(e.Value) - span), span, false);
        }
        int sp = s.Kind == GridPlacementKind.Span ? s.Value : e.Kind == GridPlacementKind.Span ? e.Value : 1;
        return (0, Math.Max(1, sp), true);
    }

    /// <summary>Grid working set. Track arrays are sized to the largest grid seen and used as spans of the current one.</summary>
    sealed class GridScratch : Scratch
    {
        public GridItem[] Items = new GridItem[8];
        public int Count;
        public bool[] Occ = new bool[16];   // row-major cols-wide occupancy rows
        public int OccRows;
        public float[] ColW = new float[4], RowH = new float[4], ItemW = new float[8];
        public TrackDef[] ColDefs = new TrackDef[4], RowDefs = new TrackDef[4];
        // Per-track working arrays of the axis being sized (SizeTracks), shared by columns and rows.
        public float[] Growth = new float[4], Weight = new float[4], Increase = new float[4];
        public bool[] Frozen = new bool[4], InfinitelyGrowable = new bool[4];
        public float[] Base = new float[4];   // track base sizes kept for a redo against min/max size (FitIndefinite)
        public float[] Planned = new float[4]; // per-track increases planned for spanning items (SizeSpanningItems)
        public int[] RowCursor = new int[4];

        public GridItem Add(Node node)
        {
            if (Count == Items.Length) Array.Resize(ref Items, Count * 2);
            var item = Items[Count] ??= new GridItem();
            Count++;
            item.Node = node;
            item.Col = 0; item.ColSpan = 1; item.Row = 0; item.RowSpan = 1;
            item.ColAuto = false; item.RowAuto = false;
            return item;
        }

        public override void Release()
        {
            for (int index = 0; index < Count; index++) Items[index].Node = null!;
            Count = 0; OccRows = 0;
            base.Release();
        }

        public override void Trim(int reserve)
        {
            base.Trim(reserve);
            if (Items.Length > reserve) Array.Resize(ref Items, reserve);
            if (Occ.Length > reserve) Occ = new bool[reserve];
            if (ColW.Length > reserve) { ColW = new float[reserve]; ColDefs = new TrackDef[reserve]; }
            if (RowH.Length > reserve) { RowH = new float[reserve]; RowDefs = new TrackDef[reserve]; }
            if (ItemW.Length > reserve) ItemW = new float[reserve];
            if (Growth.Length > reserve) { Growth = new float[reserve]; Weight = new float[reserve]; Increase = new float[reserve]; }
            if (Frozen.Length > reserve) Frozen = new bool[reserve];
            if (InfinitelyGrowable.Length > reserve) InfinitelyGrowable = new bool[reserve];
            if (Base.Length > reserve) Base = new float[reserve];
            if (Planned.Length > reserve) Planned = new float[reserve];
            if (RowCursor.Length > reserve) RowCursor = new int[reserve];
        }
    }

    /// <summary>The buffer's first length elements, zeroed; grows the buffer when it is too short.</summary>
    static Span<T> Zeroed<T>(ref T[] buffer, int length)
    {
        if (buffer.Length < length) buffer = new T[Math.Max(length, buffer.Length * 2)];
        var span = buffer.AsSpan(0, length);
        span.Clear();
        return span;
    }

    static bool Free(GridScratch g, int cols, int r, int c, int rspan, int cspan)
    {
        if (c + cspan > cols) return false;
        var occ = g.Occ;
        for (int y = r; y < r + rspan; y++)
        {
            if (y >= g.OccRows) continue;
            for (int x = c; x < c + cspan; x++) if (occ[y * cols + x]) return false;
        }
        return true;
    }

    // Re-lays the row-major occupancy out at a larger column count.
    static void Widen(GridScratch g, ref int cols, int wider)
    {
        var occ = new bool[Math.Max(g.OccRows * wider, g.Occ.Length)];
        for (int y = 0; y < g.OccRows; y++) Array.Copy(g.Occ, y * cols, occ, y * wider, cols);
        g.Occ = occ;
        cols = wider;
    }

    static void Mark(GridScratch g, int cols, GridItem it)
    {
        int rows = it.Row + it.RowSpan;
        if (g.OccRows < rows)
        {
            int need = rows * cols;
            if (g.Occ.Length < need) Array.Resize(ref g.Occ, Math.Max(need, g.Occ.Length * 2));
            Array.Clear(g.Occ, g.OccRows * cols, need - g.OccRows * cols);
            g.OccRows = rows;
        }
        for (int y = it.Row; y < it.Row + it.RowSpan; y++) for (int x = it.Col; x < it.Col + it.ColSpan; x++) g.Occ[y * cols + x] = true;
    }

    /// <summary>Sum accumulated in double and rounded once, as Enumerable.Sum(float[]) does.</summary>
    static float Sum(ReadOnlySpan<float> values)
    {
        double sum = 0;
        foreach (float v in values) sum += v;
        return (float)sum;
    }

    Size Grid(Node n, Style s, float rem, float? sw, float? sh, AvailableSpace iaw, AvailableSpace iah,
              float pl, float pt, float bl, float bt, float pbw, float pbh, float minW, float maxW, float minH, float maxH, bool perform)
    {
        float? innerW = sw is { } w0 ? w0 - pbw : iaw.AsDefinite;
        float? innerH = sh is { } h0 ? h0 - pbh : null;
        float gapX = s.GapX.Resolve(rem, innerW) ?? 0, gapY = s.GapY.Resolve(rem, innerH) ?? 0;
        int expCols = s.GridCols?.Count ?? 0, expRows = s.GridRows?.Count ?? 0;

        // ---- placement ----
        using var lease = new Lease<GridScratch>(_gridScratch, ref _gridDepth);
        var g = lease.Scratch;
        foreach (var ci in n.Children)
        {
            var c = _nodes[ci];
            if (c.Style.Display == Display.None) { if (perform) Hide(c); continue; }
            if (c.Style.Position == Position.Absolute) { g.AddAbsolute(c); continue; }
            var loc = c.Style.GridLocation ?? GridLocation.Auto;
            var (cs, cspan, cauto) = ResolveLine(loc.Column, expCols);
            var (rs, rspan, rauto) = ResolveLine(loc.Row, expRows);
            var item = g.Add(c);
            item.Col = cs; item.ColSpan = cspan; item.ColAuto = cauto; item.Row = rs; item.RowSpan = rspan; item.RowAuto = rauto;
        }
        var items = g.Items;
        int count = g.Count;
        // Columns: the explicit ones, every definite column and the widest auto-placed span (CSS grid 8.5 step 3).
        int cols = Math.Max(1, expCols), lockedRows = 0;
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            cols = Math.Max(cols, it.ColAuto ? it.ColSpan : it.Col + it.ColSpan);
            if (it.ColAuto && !it.RowAuto) lockedRows = Math.Max(lockedRows, it.Row + 1);
        }

        // CSS grid 8.5, sparse, as Taffy does: items with a definite row and column first, then the items locked to a row, each
        // past the ones this step put in its row, then the rest in order with the auto-placement cursor.
        for (int i = 0; i < count; i++) { var it = items[i]; if (!it.ColAuto && !it.RowAuto) Mark(g, cols, it); }
        var rowCursor = Zeroed(ref g.RowCursor, lockedRows);
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            if (it.RowAuto || !it.ColAuto) continue;
            // A full row gets new implicit columns (CSS grid does the same) rather than a search that never ends.
            int c = rowCursor[it.Row];
            if (c + it.ColSpan > cols) Widen(g, ref cols, c + it.ColSpan);
            while (!Free(g, cols, it.Row, c, it.RowSpan, it.ColSpan))
                if (++c + it.ColSpan > cols) Widen(g, ref cols, c + it.ColSpan);
            it.Col = c;
            rowCursor[it.Row] = c + it.ColSpan;
            Mark(g, cols, it);
        }
        int curR = 0, curC = 0;
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            if (!it.RowAuto) continue;
            if (!it.ColAuto)
            {
                int r = it.Col < curC ? curR + 1 : curR;
                while (!Free(g, cols, r, it.Col, it.RowSpan, it.ColSpan)) r++;
                it.Row = r; curR = r; curC = it.Col + it.ColSpan;
            }
            else
            {
                int r = curR, c = curC;
                while (!Free(g, cols, r, c, it.RowSpan, it.ColSpan)) { c++; if (c + it.ColSpan > cols) { c = 0; r++; } }
                it.Row = r; it.Col = c; curR = r; curC = c + it.ColSpan;
            }
            Mark(g, cols, it);
        }
        int rows = Math.Max(expRows, g.OccRows);

        // ---- column sizing ----
        var colW = Zeroed(ref g.ColW, cols);
        var colDefs = Zeroed(ref g.ColDefs, cols);
        ResolveTracks(s.GridCols, colDefs, rem, innerW);
        SizeTracks(g, true, colW, colDefs, gapX, innerW, iaw.Kind == AvailableSpaceKind.MinContent, MathF.Max(0, minW - pbw), MathF.Max(0, maxW - pbw),
            innerW, innerH, default, 0, default);

        // ---- row sizing (items laid out at their column width) ----
        var itemW = Zeroed(ref g.ItemW, count);
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            float cw = Span(colW, it.Col, it.ColSpan, gapX);
            var st = it.Node.Style; float crem = it.Node.Rem;
            float ml = st.MarginLeft.Resolve(crem, cw) ?? 0, mr = st.MarginRight.Resolve(crem, cw) ?? 0;
            itemW[i] = st.Width.Resolve(crem, cw) is { } ow ? ow : MathF.Max(0, cw - ml - mr);
        }
        var rowH = Zeroed(ref g.RowH, rows);
        var rowDefs = Zeroed(ref g.RowDefs, rows);
        ResolveTracks(s.GridRows, rowDefs, rem, innerH);
        SizeTracks(g, false, rowH, rowDefs, gapY, innerH, false, MathF.Max(0, minH - pbh), MathF.Max(0, maxH - pbh), innerW, innerH, colW, gapX, itemW);

        float contentW = Sum(colW) + gapX * Math.Max(0, cols - 1);
        float contentH = Sum(rowH) + gapY * Math.Max(0, rows - 1);
        float width = sw ?? Clamp((iaw.IsDefinite ? iaw.Value : contentW) + pbw, minW, maxW);
        float height = sh ?? Clamp(contentH + pbh, minH, maxH);
        if (!perform) return new Size(width, height);

        float ox = pl + bl, oy = pt + bt;
        for (int i = 0; i < count; i++)
        {
            var it = items[i]; var st = it.Node.Style; float crem = it.Node.Rem;
            float cx = ox + Offset(colW, it.Col, gapX), cy = oy + Offset(rowH, it.Row, gapY);
            float cw = Span(colW, it.Col, it.ColSpan, gapX), ch = Span(rowH, it.Row, it.RowSpan, gapY);
            float ml = st.MarginLeft.Resolve(crem, cw) ?? 0, mt = st.MarginTop.Resolve(crem, cw) ?? 0, mb = st.MarginBottom.Resolve(crem, cw) ?? 0;
            var align = (st.AlignSelf ?? s.AlignItems ?? AlignItems.Stretch) switch { AlignItems.FlexStart => AlignItems.Start, AlignItems.FlexEnd => AlignItems.End, var a => a };
            float? oh = st.Height.Resolve(crem, ch);
            float w = itemW[i];
            float h = oh ?? (align == AlignItems.Stretch
                ? MathF.Max(0, ch - mt - mb)
                : Compute(it.Node, w, null, AvailableSpace.Definite(w), AvailableSpace.Definite(ch), cw, ch, false).Height);
            var size = Compute(it.Node, w, h, AvailableSpace.Definite(w), AvailableSpace.Definite(h), cw, ch, true);
            float y = align switch
            {
                AlignItems.End => cy + ch - size.Height - mb,
                AlignItems.Center => cy + mt + (ch - mt - mb - size.Height) / 2, // centers the margin box, as flex does
                _ => cy + mt,
            };
            it.Node.Rel = new Bounds(cx + ml, y, size.Width, size.Height);
        }
        PlaceAbsolutes(g.Absolutes, g.AbsCount, s, rem, width, height, pl, pt, bl, bt, pbw, pbh);
        return new Size(width, height);
    }

    /// <summary>What one end of a track's size is, after lengths are resolved.</summary>
    enum TrackKind : byte { Fixed, Auto, MinContent, MaxContent, Fr }

    /// <summary>A track's sizing function with its lengths in pixels: minimum Min (MinV when Fixed), maximum Max (MaxV when Fixed,
    /// flex factor Fr when Fr).</summary>
    struct TrackDef
    {
        public TrackKind Min, Max;
        public float MinV, MaxV, Fr;
        public readonly bool Flexible => Max == TrackKind.Fr;
        public readonly bool IntrinsicMin => Min is TrackKind.Auto or TrackKind.MinContent or TrackKind.MaxContent;
        public readonly bool IntrinsicMax => Max is TrackKind.Auto or TrackKind.MinContent or TrackKind.MaxContent;
    }

    /// <summary>The axis' tracks: the template's, then implicit ones (auto). Lengths resolve against the inner size; a percentage
    /// of an indefinite size acts as auto (CSS Grid 1 §7.2.1). The equal-tracks form is minmax(0 | min-content | max-content, 1fr).</summary>
    static void ResolveTracks(GridTemplate? template, Span<TrackDef> defs, float rem, float? inner)
    {
        int explicitCount = template?.Count ?? 0;
        var list = template?.Tracks;
        var minSize = template?.MinSize ?? GridTemplateMinSize.Zero;
        for (int t = 0; t < defs.Length; t++)
        {
            ref var d = ref defs[t];
            if (t >= explicitCount) { d = new TrackDef { Min = TrackKind.Auto, Max = TrackKind.Auto }; continue; }
            if (list is null)
            {
                d = new TrackDef { Max = TrackKind.Fr, Fr = 1,
                    Min = minSize switch { GridTemplateMinSize.MinContent => TrackKind.MinContent, GridTemplateMinSize.MaxContent => TrackKind.MaxContent, _ => TrackKind.Fixed } };
                continue;
            }
            var track = list[t];
            (d.Min, d.MinV) = Breadth(track.Min, rem, inner);
            if (d.Min == TrackKind.Fr) d.Min = TrackKind.Auto; // not valid as a minimum; GridTemplate rejects it, a default struct does not
            (d.Max, d.MaxV) = Breadth(track.Max, rem, inner);
            d.Fr = d.Max == TrackKind.Fr ? track.Max.Factor : 0;
        }
    }

    static (TrackKind, float) Breadth(GridBreadth b, float rem, float? inner) => b.Kind switch
    {
        GridBreadthKind.Length => b.Length.Resolve(rem, inner) is { } v ? (TrackKind.Fixed, MathF.Max(0, v)) : (TrackKind.Auto, 0),
        GridBreadthKind.MinContent => (TrackKind.MinContent, 0),
        GridBreadthKind.MaxContent => (TrackKind.MaxContent, 0),
        GridBreadthKind.Fr => (TrackKind.Fr, 0),
        _ => (TrackKind.Auto, 0),
    };

    /// <summary>
    /// The track sizing algorithm for one axis (CSS Grid 1 §11.4-11.8). Base sizes start at fixed minimums and growth limits at
    /// fixed maximums; single-track items raise base sizes of tracks with an intrinsic minimum and growth limits of tracks with an
    /// intrinsic maximum; spanning items follow (SizeSpanningItems); tracks then grow toward their growth limits while free space
    /// lasts, flexible tracks take an fr share of what remains (SizeFlexTracks), and auto-maximum tracks share any rest.
    /// inner: the axis' definite inner size, or null. minContent: the container is sized under a min-content constraint (columns
    /// only), so tracks stay at their base sizes and the flex fraction is zero. minInner/maxInner: the container's min and max inner size, for the indefinite
    /// case. colW, gapX and itemW are only read for rows (an item's height is measured at its laid-out width).
    /// </summary>
    void SizeTracks(GridScratch g, bool columns, Span<float> size, ReadOnlySpan<TrackDef> defs, float gap, float? inner, bool minContent,
        float minInner, float maxInner, float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW)
    {
        int tracks = size.Length;
        bool indefinite = inner is null;
        var growth = Zeroed(ref g.Growth, tracks);
        for (int t = 0; t < tracks; t++)
        {
            var d = defs[t];
            size[t] = d.Min == TrackKind.Fixed ? d.MinV : 0;
            growth[t] = d.Max == TrackKind.Fixed ? MathF.Max(d.MaxV, size[t]) : float.PositiveInfinity;
        }

        // §11.5 step 2: items in one track.
        var items = g.Items;
        int count = g.Count, maxSpan = 1;
        for (int i = 0; i < count; i++) maxSpan = Math.Max(maxSpan, columns ? items[i].ColSpan : items[i].RowSpan);
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            if ((columns ? it.ColSpan : it.RowSpan) != 1) continue;
            int t = columns ? it.Col : it.Row;
            var d = defs[t];
            if (maxSpan > 1 && d.Flexible && d.Min is TrackKind.MinContent or TrackKind.MaxContent) continue;
            bool wantMin = d.Min == TrackKind.MinContent || d.Max == TrackKind.MinContent || (d.Min == TrackKind.Auto && indefinite);
            bool wantMax = d.Min == TrackKind.MaxContent || d.Max is TrackKind.Auto or TrackKind.MaxContent;
            if (!wantMin && !wantMax && d.Min != TrackKind.Auto) continue;
            // A row's contributions are all the item's height at its width.
            float minc = 0, maxc = 0;
            if (!columns) { if (wantMin || wantMax) minc = maxc = Contribution(it, i, false, false, innerW, innerH, colW, gapX, itemW); }
            else
            {
                if (wantMin) minc = Contribution(it, i, true, true, innerW, innerH, colW, gapX, itemW);
                if (wantMax) maxc = Contribution(it, i, true, false, innerW, innerH, colW, gapX, itemW);
            }
            switch (d.Min)
            {
                case TrackKind.Auto:
                    float least = MinimumContribution(it, i, columns, innerW, innerH, colW, gapX, itemW, (columns ? wantMin : wantMin || wantMax) ? minc : float.NaN);
                    // Under a min- or max-content constraint, the limited min-content contribution (§11.5 step 2).
                    if (indefinite) least = MathF.Max(least, d.Max == TrackKind.Fixed ? MathF.Min(minc, d.MaxV) : minc);
                    else if (d.Max == TrackKind.Fixed) least = MathF.Min(least, MathF.Max(d.MaxV, size[t]));
                    size[t] = MathF.Max(size[t], least);
                    break;
                case TrackKind.MinContent: size[t] = MathF.Max(size[t], minc); break;
                case TrackKind.MaxContent: size[t] = MathF.Max(size[t], maxc); break;
            }
            float limit = d.Max switch { TrackKind.MinContent => minc, TrackKind.Auto or TrackKind.MaxContent => maxc, _ => float.NaN };
            if (!float.IsNaN(limit)) growth[t] = float.IsPositiveInfinity(growth[t]) ? limit : MathF.Max(growth[t], limit);
        }
        for (int t = 0; t < tracks; t++) if (growth[t] < size[t]) growth[t] = size[t];

        if (maxSpan > 1) SizeSpanningItems(g, columns, size, growth, defs, gap, indefinite, indefinite && !minContent, innerW, innerH, colW, gapX, itemW, maxSpan);

        // §11.5 step 5: a growth limit still infinite (no items, or a flexible track) becomes the base size.
        for (int t = 0; t < tracks; t++) if (float.IsPositiveInfinity(growth[t]) || defs[t].Flexible) growth[t] = size[t];

        // §11.6 maximize tracks: free space goes to the base sizes, equally, up to the growth limits. Indefinite space is infinite
        // under a max-content constraint and zero under a min-content one.
        float gaps = gap * Math.Max(0, tracks - 1);
        if (inner is { } avail) GrowToLimits(size, growth, avail - gaps - Sum(size), Zeroed(ref g.Frozen, tracks));
        else if (!minContent) growth.CopyTo(size);
        // §11.7: under a min-content constraint the flex fraction is zero, so flexible tracks keep their base sizes.
        if (indefinite && minContent) return;
        float content = indefinite ? ContentFr(g, columns, size, defs, gap, innerW, innerH, colW, gapX, itemW) : 0;

        // §11.7 flexible tracks, §11.8 auto tracks.
        size.CopyTo(Zeroed(ref g.Base, tracks));
        SizeFlexTracks(size, defs, inner is { } i0 ? i0 - gaps : null, content);
        if (inner is { } i1) StretchAutoTracks(size, defs, i1 - gaps);
        else FitIndefinite(size, g.Base.AsSpan(0, tracks), defs, gaps, minInner, maxInner);
    }

    /// <summary>Shares free space equally among the tracks below their growth limits, each stopping at its limit (§11.6).</summary>
    static void GrowToLimits(Span<float> size, ReadOnlySpan<float> growth, float free, Span<bool> frozen)
    {
        while (free > 0)
        {
            int open = 0;
            for (int t = 0; t < size.Length; t++) if (!frozen[t] && growth[t] > size[t]) open++; else frozen[t] = true;
            if (open == 0) return;
            float share = free / open;
            bool froze = false;
            for (int t = 0; t < size.Length; t++)
                if (!frozen[t] && growth[t] - size[t] <= share) { free -= growth[t] - size[t]; size[t] = growth[t]; frozen[t] = true; froze = true; }
            if (froze) continue;
            for (int t = 0; t < size.Length; t++) if (!frozen[t]) size[t] += share;
            return;
        }
    }

    /// <summary>
    /// Items spanning several tracks of one axis (CSS Grid 1 §11.5 steps 3 and 4).
    /// Step 3, spans that cross no flexible track, shortest first: base sizes grow for the items' minimum, min-content and
    /// max-content contributions, then growth limits for their min-content and max-content contributions, each as §11.5.1
    /// distributes extra space (equal shares up to the limits, then beyond them). Step 4, spans that cross flexible tracks: only
    /// the flexible tracks grow, sharing each item's deficit in proportion to their flex factors.
    /// indefinite: the axis has no definite size, so intrinsic minimums use limited
    /// min-content contributions. maxContent: the container is sized under a max-content constraint, so auto minimums also take
    /// max-content contributions.
    /// </summary>
    void SizeSpanningItems(GridScratch g, bool columns, Span<float> size, Span<float> growth, ReadOnlySpan<TrackDef> defs,
        float gap, bool indefinite, bool maxContent, float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW, int maxSpan)
    {
        var items = g.Items; int count = g.Count, tracks = size.Length;
        var planned = Zeroed(ref g.Planned, tracks);
        var increase = Zeroed(ref g.Increase, tracks);
        var infinitelyGrowable = Zeroed(ref g.InfinitelyGrowable, tracks);

        // Step 3, one span size at a time; the increases of one step and span size are applied together.
        for (int n = 2; n <= maxSpan; n++)
        {
            bool anySpan = false;
            for (int i = 0; i < count && !anySpan; i++)
            {
                var it = items[i];
                anySpan = (columns ? it.ColSpan : it.RowSpan) == n && !Crosses(defs, columns ? it.Col : it.Row, n);
            }
            if (!anySpan) continue;
            infinitelyGrowable.Clear();
            for (int step = 0; step < 5; step++)
            {
                bool growthStep = step >= 3, any = false;
                for (int i = 0; i < count; i++)
                {
                    var it = items[i];
                    int start = columns ? it.Col : it.Row, span = columns ? it.ColSpan : it.RowSpan;
                    if (span != n || Crosses(defs, start, span)) continue;
                    int affected = 0;
                    for (int t = start; t < start + span; t++) if (Affected(defs[t], step, maxContent)) affected++;
                    if (affected == 0) continue;
                    float contribution = step switch
                    {
                        0 => SpanMinimum(it, i, columns, defs, start, span, gap, indefinite, innerW, innerH, colW, gapX, itemW),
                        1 or 3 => Contribution(it, i, columns, true, innerW, innerH, colW, gapX, itemW),
                        _ => Contribution(it, i, columns, false, innerW, innerH, colW, gapX, itemW),
                    };
                    float used = gap * (span - 1);
                    for (int t = start; t < start + span; t++) used += growthStep && float.IsFinite(growth[t]) ? growth[t] : size[t];
                    if (contribution - used <= 0) continue;
                    Distribute(contribution - used, size, growth, defs, infinitelyGrowable, start, span, step, maxContent, increase, g);
                    for (int t = start; t < start + span; t++) { planned[t] = MathF.Max(planned[t], increase[t]); increase[t] = 0; }
                    any = true;
                }
                if (any)
                    for (int t = 0; t < tracks; t++)
                    {
                        if (planned[t] == 0) continue;
                        if (!growthStep) size[t] += planned[t];
                        else if (float.IsPositiveInfinity(growth[t])) { growth[t] = size[t] + planned[t]; if (step == 3) infinitelyGrowable[t] = true; }
                        else growth[t] += planned[t];
                        planned[t] = 0;
                    }
                if (step == 2) for (int t = 0; t < tracks; t++) if (growth[t] < size[t]) growth[t] = size[t];
            }
        }

        // Step 4: single and spanning items plan increases against the same bases in each phase.
        // A wide single item must not absorb another track's share of a spanning item's minimum.
        var weight = Zeroed(ref g.Weight, tracks);
        for (int step = 0; step <= 2; step++)
        {
            bool any = false;
            for (int t = 0; t < tracks; t++) { weight[t] = defs[t].Flexible && Affected(defs[t], step, maxContent) ? MathF.Max(defs[t].Fr, 0) : 0; any |= weight[t] > 0; }
            if (!any) continue;
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                int start = columns ? it.Col : it.Row, span = columns ? it.ColSpan : it.RowSpan;
                float factors = Sum(weight.Slice(start, span));
                if (factors <= 0) continue;
                float contribution = step == 0
                    ? MinimumContribution(it, i, columns, innerW, innerH, colW, gapX, itemW, flexible: true)
                    : Contribution(it, i, columns, step == 1, innerW, innerH, colW, gapX, itemW);
                float extra = (contribution - Span(size, start, span, gap)) / factors;
                for (int t = start; t < start + span; t++) planned[t] = MathF.Max(planned[t], extra * weight[t]);
            }
            for (int t = 0; t < tracks; t++) { size[t] += planned[t]; planned[t] = 0; }
        }
    }

    // Under indefinite space the largest max-content fraction needed by any item applies to the whole axis.
    float ContentFr(GridScratch g, bool columns, ReadOnlySpan<float> size, ReadOnlySpan<TrackDef> defs, float gap,
        float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW)
    {
        float fr = 0;
        for (int i = 0; i < g.Count; i++)
        {
            var it = g.Items[i];
            int start = columns ? it.Col : it.Row, span = columns ? it.ColSpan : it.RowSpan;
            if (!Crosses(defs, start, span)) continue;
            float max = Contribution(it, i, columns, false, innerW, innerH, colW, gapX, itemW);
            fr = MathF.Max(fr, FindFr(size, defs, start, span, gap, max));
        }
        return fr;
    }

    /// <summary>Whether a track's size changes in a §11.5 step: 0 intrinsic minimums, 1 content-based minimums, 2 max-content
    /// minimums (base sizes); 3 intrinsic maximums, 4 max-content maximums (growth limits).</summary>
    static bool Affected(TrackDef d, int step, bool maxContent) => step switch
    {
        0 => d.IntrinsicMin,
        1 => d.Min is TrackKind.MinContent or TrackKind.MaxContent,
        2 => d.Min == TrackKind.MaxContent || (maxContent && d.Min == TrackKind.Auto),
        3 => d.IntrinsicMax,
        _ => d.Max is TrackKind.Auto or TrackKind.MaxContent,
    };

    /// <summary>§11.5.1 for one item: shares space among the affected tracks of its span, each up to its limit (a base size up to
    /// its growth limit; a growth limit only when infinite or infinitely growable), then the rest beyond the limits: for base
    /// sizes to the tracks whose maximum also takes that contribution (all affected tracks if none does), for growth limits to all
    /// affected tracks. Writes the item's increase per track into increase.</summary>
    static void Distribute(float space, ReadOnlySpan<float> size, ReadOnlySpan<float> growth, ReadOnlySpan<TrackDef> defs, ReadOnlySpan<bool> infinitelyGrowable,
        int start, int span, int step, bool maxContent, Span<float> increase, GridScratch g)
    {
        bool growthStep = step >= 3;
        var frozen = Zeroed(ref g.Frozen, start + span);
        while (space > 0)
        {
            int open = 0;
            for (int t = start; t < start + span; t++) if (!frozen[t] && Affected(defs[t], step, maxContent)) open++;
            if (open == 0) break;
            float share = space / open;
            bool froze = false;
            for (int t = start; t < start + span; t++)
            {
                if (frozen[t] || !Affected(defs[t], step, maxContent)) continue;
                float current = growthStep && float.IsFinite(growth[t]) ? growth[t] : size[t];
                float limit = !growthStep ? growth[t] : float.IsPositiveInfinity(growth[t]) || infinitelyGrowable[t] ? float.PositiveInfinity : growth[t];
                float room = limit - (current + increase[t]);
                if (room > share) continue;
                room = MathF.Max(0, room);
                increase[t] += room; space -= room; frozen[t] = true; froze = true;
            }
            if (froze) continue;
            for (int t = start; t < start + span; t++) if (!frozen[t] && Affected(defs[t], step, maxContent)) increase[t] += share;
            space = 0;
        }
        if (space <= 0) return;
        int beyond = 0;
        for (int t = start; t < start + span; t++) if (Affected(defs[t], step, maxContent) && Beyond(defs[t], step)) beyond++;
        bool all = beyond == 0;
        if (all) for (int t = start; t < start + span; t++) if (Affected(defs[t], step, maxContent)) beyond++;
        for (int t = start; t < start + span; t++)
            if (Affected(defs[t], step, maxContent) && (all || Beyond(defs[t], step))) increase[t] += space / beyond;
    }

    static bool Beyond(TrackDef d, int step) => step switch
    {
        0 or 1 => d.IntrinsicMax,
        2 => d.Max is TrackKind.Auto or TrackKind.MaxContent,
        _ => true,
    };

    static bool Crosses(ReadOnlySpan<TrackDef> defs, int start, int span)
    {
        for (int t = start; t < start + span && t < defs.Length; t++) if (defs[t].Flexible) return true;
        return false;
    }

    /// <summary>A spanning item's contribution for intrinsic minimums: its minimum contribution, or under a min- or max-content
    /// constraint its limited min-content contribution (its min-content contribution capped by the span's fixed maximums when
    /// every spanned track has one, and at least its minimum contribution).</summary>
    float SpanMinimum(GridItem it, int index, bool columns, ReadOnlySpan<TrackDef> defs, int start, int span, float gap, bool indefinite,
        float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW)
    {
        float least = MinimumContribution(it, index, columns, innerW, innerH, colW, gapX, itemW);
        float fixedMax = gap * (span - 1);
        for (int t = start; t < start + span; t++) fixedMax = defs[t].Max == TrackKind.Fixed ? fixedMax + defs[t].MaxV : float.PositiveInfinity;
        if (indefinite) return MathF.Max(least, MathF.Min(Contribution(it, index, columns, true, innerW, innerH, colW, gapX, itemW), fixedMax));
        return MathF.Min(least, fixedMax);
    }

    /// <summary>An item's minimum contribution (CSS Grid 1 §6.6): its outer min-width or min-height when set; otherwise 0 for a
    /// scroll container and its min-content contribution (the automatic minimum size) for everything else. minContent: that
    /// contribution when the caller already measured it.</summary>
    float MinimumContribution(GridItem it, int index, bool columns, float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW,
        float minContent = float.NaN, bool flexible = false)
    {
        var st = it.Node.Style; float crem = it.Node.Rem;
        float margins = columns
            ? (st.MarginLeft.Resolve(crem, innerW) ?? 0) + (st.MarginRight.Resolve(crem, innerW) ?? 0)
            : (st.MarginTop.Resolve(crem, Span(colW, it.Col, it.ColSpan, gapX)) ?? 0) + (st.MarginBottom.Resolve(crem, Span(colW, it.Col, it.ColSpan, gapX)) ?? 0);
        if (flexible && (columns ? st.Width : st.Height).Resolve(crem, null) is not null)
            return Contribution(it, index, columns, true, innerW, innerH, colW, gapX, itemW);
        if ((columns ? st.MinWidth : st.MinHeight).Resolve(crem, columns ? innerW : innerH) is { } min) return min + margins;
        if (flexible) return margins;
        if ((columns ? st.OverflowX : st.OverflowY) != Overflow.Visible) return margins;
        return float.IsNaN(minContent) ? Contribution(it, index, columns, true, innerW, innerH, colW, gapX, itemW) : minContent;
    }

    /// <summary>"Find the size of an fr" (CSS Grid 1 §11.7.1) over the tracks an item or grid spans, with its contribution as the space to
    /// fill. Tracks larger than their share are treated as inflexible, and a flex factor sum below 1 counts as 1.</summary>
    static float FindFr(ReadOnlySpan<float> size, ReadOnlySpan<TrackDef> defs, int start, int span, float gap, float contribution)
    {
        float leftover = contribution - gap * (span - 1);
        for (int t = start; t < start + span; t++) if (defs[t].Fr <= 0) leftover -= size[t];
        // The fr only falls as tracks turn inflexible, so "larger than the current share" marks them without a separate set.
        float fr = float.PositiveInfinity;
        while (true)
        {
            float rest = leftover, factors = 0;
            for (int t = start; t < start + span; t++) if (defs[t].Fr > 0) { if (size[t] > fr * defs[t].Fr) rest -= size[t]; else factors += defs[t].Fr; }
            float next = factors == 0 ? 0 : MathF.Max(0, rest / MathF.Max(1, factors));
            bool changed = false;
            for (int t = start; t < start + span; t++) if (defs[t].Fr > 0 && size[t] <= fr * defs[t].Fr && size[t] > next * defs[t].Fr) changed = true;
            fr = next;
            if (!changed) return fr;
        }
    }

    /// <summary>An item's outer size contribution to a column (min- or max-content width) or to a row (its height at its width).</summary>
    float Contribution(GridItem it, int index, bool columns, bool min, float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW)
    {
        var st = it.Node.Style; float crem = it.Node.Rem;
        if (columns)
        {
            var avail = min ? AvailableSpace.MinContent : AvailableSpace.MaxContent;
            float ml = st.MarginLeft.Resolve(crem, innerW) ?? 0, mr = st.MarginRight.Resolve(crem, innerW) ?? 0;
            return Compute(it.Node, null, null, avail, avail, null, null, false).Width + ml + mr;
        }
        float cw = Span(colW, it.Col, it.ColSpan, gapX), w = itemW[index];
        float mt = st.MarginTop.Resolve(crem, cw) ?? 0, mb = st.MarginBottom.Resolve(crem, cw) ?? 0;
        return Compute(it.Node, w, null, AvailableSpace.Definite(w), innerH is null ? AvailableSpace.MaxContent : AvailableSpace.Definite(innerH.Value), cw, innerH, false).Height + mt + mb;
    }

    /// <summary>CSS Grid 1 §11.8 "stretch auto tracks": with definite space and no flexible tracks, leftover space is shared
    /// equally by the tracks with an auto maximum (implicit tracks are auto), so e.g. grid_rows(2) items fill the container
    /// width. Fixed, min-content and max-content tracks keep their size.</summary>
    static void StretchAutoTracks(Span<float> size, ReadOnlySpan<TrackDef> defs, float space)
    {
        int nauto = 0; float used = 0;
        for (int i = 0; i < size.Length; i++)
        {
            if (defs[i].Flexible) return; // fr tracks already took the free space
            used += size[i];
            if (defs[i].Max == TrackKind.Auto) nauto++;
        }
        float free = space - used;
        if (nauto == 0 || free <= 0) return;
        for (int i = 0; i < size.Length; i++) if (defs[i].Max == TrackKind.Auto) size[i] += free / nauto;
    }

    /// <summary>Tracks sized against indefinite free space, then fitted to the container's min/max inner size (CSS Grid 1 §11.7:
    /// "If using this flex fraction would cause the grid to be smaller than the grid container's min-width/height (or larger than
    /// the grid container's max-width/height), then redo this step, treating the free space as definite"; min wins, as in Taffy),
    /// and auto tracks stretched to a definite min size (§11.8: "If the free space is indefinite, but the grid container has a
    /// definite min-width/height, use that size to calculate the free space for this step instead"). bases: the sizes before the
    /// first SizeFlexTracks pass.</summary>
    static void FitIndefinite(Span<float> size, ReadOnlySpan<float> bases, ReadOnlySpan<TrackDef> defs, float gaps, float min, float max)
    {
        float grid = Sum(size) + gaps;
        float? space = grid < min ? min : grid > max ? max : null;
        if (space is { } fill)
        {
            bases.CopyTo(size);
            SizeFlexTracks(size, defs, fill - gaps);
        }
        StretchAutoTracks(size, defs, min - gaps);
    }

    static float Offset(ReadOnlySpan<float> tracks, int start, float gap) { float o = 0; for (int i = 0; i < start && i < tracks.Length; i++) o += tracks[i] + gap; return o; }
    static float Span(ReadOnlySpan<float> tracks, int start, int span, float gap)
    {
        float w = 0; int end = Math.Min(tracks.Length, start + span);
        for (int i = start; i < end; i++) w += tracks[i];
        return w + gap * Math.Max(0, end - start - 1);
    }

    // §11.7: in definite space, use the whole grid's fraction. Otherwise honor the largest
    // item fraction and each flexible track's own base (divided by its factor if above one).
    static void SizeFlexTracks(Span<float> size, ReadOnlySpan<TrackDef> defs, float? space, float content = 0)
    {
        float fr = content;
        if (space is { } avail) fr = FindFr(size, defs, 0, size.Length, 0, avail);
        else
            for (int i = 0; i < size.Length; i++)
                if (defs[i].Flexible) fr = MathF.Max(fr, size[i] / MathF.Max(1, defs[i].Fr));
        for (int i = 0; i < size.Length; i++)
            if (defs[i].Flexible) size[i] = MathF.Max(size[i], fr * defs[i].Fr);
    }

    /// <summary>
    /// Absolutely positioned children (CSS Position 3 §4, shared by flex and grid). The containing block is the padding box.
    /// Sizes from the style, the aspect ratio or both insets are clamped by min/max; a box with both insets and a size on an
    /// axis gives the leftover to its auto margins (equal halves, but in the horizontal axis never a negative left margin), and
    /// otherwise auto margins are 0. An axis without insets uses the static position: in a flex container where the box would sit
    /// as the only item (justify-content, then align-self or align-items, CSS Flexbox §4.1); in a grid at the start of the padding
    /// box, aligned by align-self or align-items vertically. pbw/pbh: the container's padding + border per axis.
    /// </summary>
    void PlaceAbsolutes(Node[] absolutes, int count, Style s, float rem, float width, float height, float pl, float pt, float bl, float bt, float pbw, float pbh)
    {
        if (count == 0) return;
        float cbw = width - bl - s.BorderRight.ResolveAbsolute(rem), cbh = height - bt - s.BorderBottom.ResolveAbsolute(rem);
        for (int index = 0; index < count; index++)
        {
            var c = absolutes[index];
            var cs = c.Style; float crem = c.Rem;
            float? l = cs.InsetLeft.Resolve(crem, cbw), r = cs.InsetRight.Resolve(crem, cbw);
            float? t = cs.InsetTop.Resolve(crem, cbh), b = cs.InsetBottom.Resolve(crem, cbh);
            // Margins: auto is null here; percentages resolve against the containing block's width.
            float ml = cs.MarginLeft.Resolve(crem, cbw) ?? 0, mr = cs.MarginRight.Resolve(crem, cbw) ?? 0;
            float mt = cs.MarginTop.Resolve(crem, cbw) ?? 0, mb = cs.MarginBottom.Resolve(crem, cbw) ?? 0;
            float? w = cs.Width.Resolve(crem, cbw), h = cs.Height.Resolve(crem, cbh);
            float ar = cs.AspectRatio is { } a && a > 0 ? a : 0;
            // A specified dimension wins over opposite insets. Leave the dependent dimension
            // auto for Compute so the ratio uses the clamped size and the content minimum.
            bool inlineInsets = l is not null && r is not null;
            // With both pairs of insets, normal alignment stretches the inline axis
            // and lets the ratio determine the block size. Explicit stretch overrides it.
            if (ar > 0 && h is null && cs.AlignSelf == AlignItems.Stretch && t is { } top && b is { } bottom)
            {
                h = MathF.Max(0, cbh - top - bottom - mt - mb);
                float min = MathF.Max(cs.MinHeight.Resolve(crem, cbh) ?? 0, MainPaddingBorder(cs, crem, cbw, false));
                w ??= Clamp(h.Value, min, cs.MaxHeight.Resolve(crem, cbh) ?? float.PositiveInfinity) * ar;
            }
            bool ratioWidth = ar > 0 && h is not null && w is null;
            bool ratioHeight = ar > 0 && (w is not null || inlineInsets) && h is null;
            // A definite block size (including the space between block insets) protects
            // the content's inline minimum when the inline axis isn't stretched.
            bool blockSized = h is not null || t is not null && b is not null && !inlineInsets && cs.AlignSelf is null;
            if (ar > 0 && w is { } specified && blockSized && cs.MinWidth.IsAuto && cs.OverflowX == Overflow.Visible
                && (c.Children.Length > 0 || c.Measure is not null))
                w = MathF.Max(specified, Compute(c, null, h, AvailableSpace.MinContent, AvailableSpace.MaxContent, cbw, cbh, false, mode: MeasureMode.ContentWidth).Width);
            // Auto margins share the leftover only on an axis whose size is not auto: set, from the aspect ratio, or moved by min/max.
            // With both vertical insets, align-self works on the physical block axis, even in a column or
            // wrap-reverse flexbox. Only auto/stretch fills the interval; an explicit alignment fits content.
            bool fitHeight = cs.AlignSelf is not (null or AlignItems.Stretch);
            bool wSet = w is not null || ratioWidth, hSet = h is not null || ratioHeight || fitHeight;
            if (!wSet && l is { } l0 && r is { } r0) w = MathF.Max(0, cbw - l0 - r0 - ml - mr);
            if (!hSet && t is { } t0 && b is { } b0) h = MathF.Max(0, cbh - t0 - b0 - mt - mb);
            if (ar > 0 && !wSet && w is { } insetWidth && h is null)
            {
                // With only horizontal insets, min/max-height transfer back to the available width.
                float min = MathF.Max(cs.MinHeight.Resolve(crem, cbh) ?? 0, MainPaddingBorder(cs, crem, cbw, false));
                w = Clamp(insetWidth, min * ar, (cs.MaxHeight.Resolve(crem, cbh) ?? float.PositiveInfinity) * ar);
                wSet = w != insetWidth;
                hSet = true;
            }
            else if (ar > 0 && !hSet && h is { } insetHeight && w is null)
            {
                // With only vertical insets, a min-content floor can widen the box. Recompute
                // height from that width (90px available at 1:2 around a 50px word gives 50x100).
                float min = MathF.Max(cs.MinHeight.Resolve(crem, cbh) ?? 0, MainPaddingBorder(cs, crem, cbw, false));
                w = Clamp(insetHeight, min, cs.MaxHeight.Resolve(crem, cbh) ?? float.PositiveInfinity) * ar;
                if (cs.MinWidth.IsAuto && cs.OverflowX == Overflow.Visible && (c.Children.Length > 0 || c.Measure is not null))
                    w = MathF.Max(w.Value, Compute(c, null, null, AvailableSpace.MinContent, AvailableSpace.MaxContent, cbw, cbh, false, mode: MeasureMode.WithoutRatio).Width);
                h = null;
                wSet = hSet = true;
            }
            if (w is { } wc)
            {
                w = Clamp(wc, cs.MinWidth.Resolve(crem, cbw) ?? 0, cs.MaxWidth.Resolve(crem, cbw) ?? float.PositiveInfinity);
                wSet |= w != wc;
            }
            if (h is { } hc)
            {
                h = Clamp(hc, cs.MinHeight.Resolve(crem, cbh) ?? 0, cs.MaxHeight.Resolve(crem, cbh) ?? float.PositiveInfinity);
                hSet |= h != hc;
            }
            // With no horizontal inset, fit from the static anchor in the content box to
            // the opposite padding edge. A centered box gets equal space on both sides.
            float fitW = cbw - (l ?? 0) - (r ?? 0);
            if (w is null && l is null && r is null && s.Display == Display.Flex)
            {
                float pr = cbw - (width - pbw) - pl;
                fitW -= FlexStaticAlignment(s, cs).X switch { 0 => pl, 1 => pr, _ => MathF.Abs(pl - pr) };
            }
            var aW = AvailableSpace.Definite(w ?? MathF.Max(0, fitW - ml - mr));
            var aH = AvailableSpace.Definite(h ?? MathF.Max(0, cbh - (t ?? 0) - (b ?? 0) - mt - mb));
            var size = Compute(c, w, h, aW, aH, cbw, cbh, true);
            if (wSet && l is { } lx && r is { } rx)
            {
                float free = MathF.Max(0, cbw - lx - rx) - size.Width - ml - mr;
                if (cs.MarginLeft.IsAuto && cs.MarginRight.IsAuto) ml = MathF.Max(0, free / 2);
                else if (cs.MarginLeft.IsAuto) ml = free;
            }
            if (t is { } ty && b is { } by && (hSet || cs.AlignSelf is not null))
            {
                float interval = cbh - ty - by;
                float outer = size.Height + mt + mb;
                // Crossing insets leave a zero-sized alignment area, not negative space.
                float free = MathF.Max(0, interval) - outer;
                if (cs.MarginTop.IsAuto || cs.MarginBottom.IsAuto)
                {
                    if (hSet && cs.MarginTop.IsAuto) mt = cs.MarginBottom.IsAuto ? free / 2 : free;
                }
                else if (cs.AlignSelf is { } align)
                {
                    // Overflow may consume the insets before it spills past the containing block. Negative
                    // insets already extend the alignment area. If the box cannot fit, preserve its start.
                    float offset = align switch { AlignItems.End or AlignItems.FlexEnd => free, AlignItems.Center => free / 2, _ => 0 };
                    mt += free >= 0 ? offset : Clamp(offset, -MathF.Max(0, ty), MathF.Max(0, MathF.Max(cbh - ty, interval)) - outer);
                }
            }
            float x = l is { } lx2 ? bl + lx2 + ml : r is { } rx2 ? bl + cbw - rx2 - size.Width - mr : float.NaN;
            float y = t is { } ty2 ? bt + ty2 + mt : b is { } by2 ? bt + cbh - by2 - size.Height - mb : float.NaN;
            if (float.IsNaN(x) || float.IsNaN(y))
            {
                var (sx, sy) = s.Display == Display.Grid
                    ? GridStaticPosition(s, cs, size, cbh, bl, bt, ml, mt, mb)
                    : FlexStaticPosition(s, cs, size, width - pbw, height - pbh, pl + bl, pt + bt, ml, mr, mt, mb);
                if (float.IsNaN(x)) x = sx;
                if (float.IsNaN(y)) y = sy;
            }
            c.Rel = new Bounds(x, y, size.Width, size.Height);
        }
    }

    /// <summary>Where an absolutely positioned box without insets sits in a flex container: as its only flex item, by margin box,
    /// in the content box (CSS Flexbox §4.1). space-between packs like flex-start, space-around and space-evenly center, and
    /// stretch and baseline align like flex-start.</summary>
    static (float X, float Y) FlexStaticPosition(Style s, Style cs, Size size, float contentW, float contentH, float originX, float originY,
        float ml, float mr, float mt, float mb)
    {
        var (fx, fy) = FlexStaticAlignment(s, cs);
        return (originX + (contentW - size.Width - ml - mr) * fx + ml, originY + (contentH - size.Height - mt - mb) * fy + mt);
    }

    static (float X, float Y) FlexStaticAlignment(Style s, Style cs)
    {
        bool block = s.Display == Display.Block;
        var dir = block ? FlexDirection.Column : s.FlexDirection;
        bool row = dir is FlexDirection.Row or FlexDirection.RowReverse;
        bool reverse = dir is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        bool wrapReverse = !block && s.FlexWrap == FlexWrap.WrapReverse;
        // Fractions of the free space before the margin box, along the main axis flex-relative, along the cross axis physical.
        float main = (block ? JustifyContent.FlexStart : s.JustifyContent ?? JustifyContent.FlexStart) switch
        {
            JustifyContent.FlexEnd => 1,
            JustifyContent.Center or JustifyContent.SpaceAround or JustifyContent.SpaceEvenly => 0.5f,
            JustifyContent.Start => reverse ? 1 : 0,
            JustifyContent.End => reverse ? 0 : 1,
            _ => 0,
        };
        if (reverse) main = 1 - main;
        float cross = (block ? AlignItems.Start : cs.AlignSelf ?? s.AlignItems ?? AlignItems.Stretch) switch
        {
            AlignItems.Start => 0,
            AlignItems.End => 1,
            AlignItems.Center => 0.5f,
            AlignItems.FlexEnd => wrapReverse ? 0 : 1,
            _ => wrapReverse ? 1 : 0, // flex-start, stretch, baseline
        };
        return row ? (main, cross) : (cross, main);
    }

    /// <summary>Where an absolutely positioned box without insets sits in a grid: in a grid area that is the padding box, at its
    /// left (justify-self is not modeled) and aligned by align-self or align-items vertically.</summary>
    static (float X, float Y) GridStaticPosition(Style s, Style cs, Size size, float cbh, float bl, float bt, float ml, float mt, float mb)
    {
        float fy = (cs.AlignSelf ?? s.AlignItems ?? AlignItems.Stretch) switch
        {
            AlignItems.End or AlignItems.FlexEnd => 1,
            AlignItems.Center => 0.5f,
            _ => 0,
        };
        return (bl + ml, bt + (cbh - size.Height - mt - mb) * fy + mt);
    }
}
