// CSS grid subset for Display.Grid (GPUI uses Taffy's grid; behavior mirrored for the templates GPUI can express:
// repeat(n, minmax(zero|min-content|max-content, 1fr)) columns/rows, line/span placement, row-major sparse auto placement,
// implicit auto rows/columns sized to content, gaps, stretch/start/center/end item alignment). Absolutely positioned children
// of flex and grid containers are placed here too (PlaceAbsolutes).
// Items spanning several tracks grow them as CSS Grid 1 §11.5 steps 3-4 and §11.7 say (auto tracks share extra space
// equally; flexible ones are filled smallest first, as Chromium does).
// Known limits: justify-self is not modeled (items stretch horizontally unless they have a width); dense packing is not
// supported.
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
        public float[] ColW = new float[4], FlexContent = new float[4], RowH = new float[4], RowContent = new float[4], ItemW = new float[8];
        public bool[] ColFlex = new bool[4], RowFlex = new bool[4], Frozen = new bool[4];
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
            if (ColW.Length > reserve) { ColW = new float[reserve]; FlexContent = new float[reserve]; ColFlex = new bool[reserve]; }
            if (RowH.Length > reserve) { RowH = new float[reserve]; RowContent = new float[reserve]; RowFlex = new bool[reserve]; }
            if (ItemW.Length > reserve) ItemW = new float[reserve];
            if (Frozen.Length > reserve) Frozen = new bool[reserve];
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
        int expCols = s.GridCols?.Repeat ?? 0, expRows = s.GridRows?.Repeat ?? 0;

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
        var colFlex = Zeroed(ref g.ColFlex, cols);
        for (int c = 0; c < cols; c++) colFlex[c] = c < expCols;
        var colMinKind = s.GridCols?.MinSize ?? GridTemplateMinSize.Zero;
        var flexContent = Zeroed(ref g.FlexContent, cols); // all zero reads the same as "no content contributions"
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            if (it.ColSpan != 1) continue;
            int c = it.Col;
            bool flex = colFlex[c];
            bool needMin = flex && colMinKind == GridTemplateMinSize.MinContent;
            bool needMax = (flex && (colMinKind == GridTemplateMinSize.MaxContent || innerW is null)) || !flex;
            if (!needMin && !needMax) continue;
            float mw = it.Node.Style.MarginLeft.Resolve(it.Node.Rem, innerW) ?? 0, mr = it.Node.Style.MarginRight.Resolve(it.Node.Rem, innerW) ?? 0;
            if (needMin) colW[c] = MathF.Max(colW[c], Compute(it.Node, null, null, AvailableSpace.MinContent, AvailableSpace.MinContent, null, null, false).Width + mw + mr);
            if (needMax)
            {
                float maxc = Compute(it.Node, null, null, AvailableSpace.MaxContent, AvailableSpace.MaxContent, null, null, false).Width + mw + mr;
                if (!flex || colMinKind == GridTemplateMinSize.MaxContent) colW[c] = MathF.Max(colW[c], maxc);
                else flexContent[c] = MathF.Max(flexContent[c], maxc);
            }
        }
        SizeSpanningItems(g, true, colW, colFlex, flexContent, gapX, colMinKind, innerW is null, innerW, innerH, default, 0, default);
        colW.CopyTo(Zeroed(ref g.Base, cols));
        SizeFlexTracks(colW, colFlex, innerW is { } iw ? iw - gapX * (cols - 1) : null, flexContent, Zeroed(ref g.Frozen, cols));
        if (innerW is { } iw2) StretchAutoTracks(colW, colFlex, iw2 - gapX * (cols - 1));
        else if (iaw.Kind != AvailableSpaceKind.MinContent)   // under a min-content constraint the fr is not redone (CSS Grid 1 §11.7)
            FitIndefinite(colW, g.Base.AsSpan(0, cols), colFlex, gapX * (cols - 1), MathF.Max(0, minW - pbw), MathF.Max(0, maxW - pbw), Zeroed(ref g.Frozen, cols));

        // ---- row sizing (items laid out at their column width) ----
        var rowH = Zeroed(ref g.RowH, rows);
        var rowFlex = Zeroed(ref g.RowFlex, rows);
        for (int r = 0; r < rows; r++) rowFlex[r] = r < expRows;
        var rowMinKind = s.GridRows?.MinSize ?? GridTemplateMinSize.Zero;
        var rowContent = Zeroed(ref g.RowContent, rows);
        var itemW = Zeroed(ref g.ItemW, count);
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            float cw = Span(colW, it.Col, it.ColSpan, gapX);
            var st = it.Node.Style; float crem = it.Node.Rem;
            float ml = st.MarginLeft.Resolve(crem, cw) ?? 0, mr = st.MarginRight.Resolve(crem, cw) ?? 0;
            float mt = st.MarginTop.Resolve(crem, cw) ?? 0, mb = st.MarginBottom.Resolve(crem, cw) ?? 0;
            float w = st.Width.Resolve(crem, cw) is { } ow ? ow : MathF.Max(0, cw - ml - mr);
            itemW[i] = w;
            if (it.RowSpan != 1) continue;
            float h = Compute(it.Node, w, null, AvailableSpace.Definite(w), innerH is null ? AvailableSpace.MaxContent : AvailableSpace.Definite(innerH.Value), cw, innerH, false).Height + mt + mb;
            int r = it.Row;
            if (!rowFlex[r] || rowMinKind != GridTemplateMinSize.Zero) rowH[r] = MathF.Max(rowH[r], h);
            if (rowFlex[r] && innerH is null) rowContent[r] = MathF.Max(rowContent[r], h);
        }
        SizeSpanningItems(g, false, rowH, rowFlex, rowContent, gapY, rowMinKind, innerH is null, innerW, innerH, colW, gapX, itemW);
        rowH.CopyTo(Zeroed(ref g.Base, rows));
        SizeFlexTracks(rowH, rowFlex, innerH is { } ih ? ih - gapY * Math.Max(0, rows - 1) : null, rowContent, Zeroed(ref g.Frozen, rows));
        if (innerH is { } ih2) StretchAutoTracks(rowH, rowFlex, ih2 - gapY * Math.Max(0, rows - 1));
        else FitIndefinite(rowH, g.Base.AsSpan(0, rows), rowFlex, gapY * Math.Max(0, rows - 1), MathF.Max(0, minH - pbh), MathF.Max(0, maxH - pbh), Zeroed(ref g.Frozen, rows));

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

    /// <summary>
    /// Items spanning several tracks of one axis (CSS Grid 1 §11.5 steps 3 and 4, and "find the size of an fr" in §11.7). Spans
    /// that cross only auto tracks, shortest first, grow those tracks by equal shares of what the item's contribution exceeds
    /// (auto tracks here take max-content sizes, as for single-track items). Spans that cross a flexible track grow only the
    /// flexible ones: their base sizes when the template's minimum is min-content or max-content, and, when the axis has no
    /// definite size, the fr size the item needs (frContent, read by SizeFlexTracks). size, flex and frContent are the axis'
    /// tracks; colW, gapX and itemW are only read for rows (an item's height is measured at its laid-out width).
    /// Step 4 fills the smallest flexible tracks first, as Chromium does, instead of the spec's equal split.
    /// </summary>
    void SizeSpanningItems(GridScratch g, bool columns, Span<float> size, ReadOnlySpan<bool> flex, Span<float> frContent, float gap,
        GridTemplateMinSize minKind, bool indefinite, float? innerW, float? innerH, ReadOnlySpan<float> colW, float gapX, ReadOnlySpan<float> itemW)
    {
        var items = g.Items; int count = g.Count, maxSpan = 1;
        for (int i = 0; i < count; i++) maxSpan = Math.Max(maxSpan, columns ? items[i].ColSpan : items[i].RowSpan);
        if (maxSpan == 1) return;
        var planned = Zeroed(ref g.Planned, size.Length);

        // Step 3: spans of auto tracks only, grouped by span size, the increases of one group applied together.
        for (int n = 2; n <= maxSpan; n++)
        {
            bool any = false;
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                int start = columns ? it.Col : it.Row, span = columns ? it.ColSpan : it.RowSpan;
                if (span != n || FlexIn(flex, start, span) > 0) continue;
                float extra = Contribution(it, i, columns, false, innerW, innerH, colW, gapX, itemW) - Span(size, start, span, gap);
                if (extra <= 0) continue;
                for (int t = start; t < start + span; t++) planned[t] = MathF.Max(planned[t], extra / span);
                any = true;
            }
            if (any) for (int t = 0; t < size.Length; t++) { size[t] += planned[t]; planned[t] = 0; }
        }

        // Step 4: spans crossing flexible tracks, all together. Their extra goes to the flexible tracks only, filling the smallest
        // first: each spanned flexible track grows to the fr the item needs (Chromium; the spec's equal split would leave the
        // tracks uneven). Only tracks with a min-content or max-content minimum grow here.
        if (minKind != GridTemplateMinSize.Zero)
        {
            bool min = columns && minKind == GridTemplateMinSize.MinContent;
            for (int i = 0; i < count; i++)
            {
                var it = items[i];
                int start = columns ? it.Col : it.Row, span = columns ? it.ColSpan : it.RowSpan;
                if (span == 1 || FlexIn(flex, start, span) == 0) continue;
                float fr = ItemFr(size, flex, start, span, gap, Contribution(it, i, columns, min, innerW, innerH, colW, gapX, itemW));
                for (int t = start; t < start + span; t++) if (flex[t]) planned[t] = MathF.Max(planned[t], fr);
            }
            for (int t = 0; t < size.Length; t++) { size[t] = MathF.Max(size[t], planned[t]); planned[t] = 0; }
        }

        // §11.7, indefinite free space: the fr size is at least what each spanning item needs to fit its max-content
        // contribution across its span.
        if (!indefinite) return;
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            int start = columns ? it.Col : it.Row, span = columns ? it.ColSpan : it.RowSpan;
            if (span == 1 || FlexIn(flex, start, span) == 0) continue;
            float fr = ItemFr(size, flex, start, span, gap, Contribution(it, i, columns, false, innerW, innerH, colW, gapX, itemW));
            for (int t = start; t < start + span; t++) if (flex[t]) frContent[t] = MathF.Max(frContent[t], fr);
        }
    }

    /// <summary>"Find the size of an fr" (CSS Grid 1 §11.7.1) over the tracks one item spans, with its contribution as the space to
    /// fill: auto tracks keep their size, and flexible tracks already larger than the hypothetical fr are treated as inflexible.</summary>
    static float ItemFr(ReadOnlySpan<float> size, ReadOnlySpan<bool> flex, int start, int span, float gap, float contribution)
    {
        float leftover = contribution - gap * (span - 1);
        for (int t = start; t < start + span; t++) if (!flex[t]) leftover -= size[t];
        // The fr only falls as tracks turn inflexible, so "larger than the current fr" marks them without a separate set.
        float fr = float.PositiveInfinity;
        while (true)
        {
            float rest = leftover; int k = 0;
            for (int t = start; t < start + span; t++) if (flex[t]) { if (size[t] > fr) rest -= size[t]; else k++; }
            float next = k == 0 ? 0 : MathF.Max(0, rest / k);
            bool changed = false;
            for (int t = start; t < start + span; t++) if (flex[t] && size[t] <= fr && size[t] > next) changed = true;
            fr = next;
            if (!changed) return fr;
        }
    }

    static int FlexIn(ReadOnlySpan<bool> flex, int start, int span)
    {
        int n = 0; for (int t = start; t < start + span && t < flex.Length; t++) if (flex[t]) n++;
        return n;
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

    /// <summary>CSS grid "stretch auto tracks": with definite space and no flexible tracks, leftover space is shared equally
    /// by the auto (implicit) tracks, so e.g. grid_rows(2) items fill the container width.</summary>
    static void StretchAutoTracks(Span<float> size, ReadOnlySpan<bool> flex, float space)
    {
        int nauto = 0; float used = 0;
        for (int i = 0; i < size.Length; i++) { used += size[i]; if (!flex[i]) nauto++; }
        for (int i = 0; i < flex.Length; i++) if (flex[i]) return; // fr tracks already took the free space
        float free = space - used;
        if (nauto == 0 || free <= 0) return;
        for (int i = 0; i < size.Length; i++) size[i] += free / nauto;
    }

    /// <summary>Tracks sized against indefinite free space, then fitted to the container's min/max inner size (CSS Grid 1 §11.7:
    /// "If using this flex fraction would cause the grid to be smaller than the grid container's min-width/height (or larger than
    /// the grid container's max-width/height), then redo this step, treating the free space as definite"; min wins, as in Taffy),
    /// and auto tracks stretched to a definite min size (§11.8: "If the free space is indefinite, but the grid container has a
    /// definite min-width/height, use that size to calculate the free space for this step instead"). bases: the sizes before the
    /// first SizeFlexTracks pass. frozen: zeroed, size.Length long.</summary>
    static void FitIndefinite(Span<float> size, ReadOnlySpan<float> bases, ReadOnlySpan<bool> flex, float gaps, float min, float max, Span<bool> frozen)
    {
        float grid = Sum(size) + gaps;
        float? space = grid < min ? min : grid > max ? max : null;
        if (space is { } fill)
        {
            bases.CopyTo(size);
            SizeFlexTracks(size, flex, fill - gaps, default, frozen);
        }
        StretchAutoTracks(size, flex, min - gaps);
    }

    static float Offset(ReadOnlySpan<float> tracks, int start, float gap) { float o = 0; for (int i = 0; i < start && i < tracks.Length; i++) o += tracks[i] + gap; return o; }
    static float Span(ReadOnlySpan<float> tracks, int start, int span, float gap)
    {
        float w = 0; int end = Math.Min(tracks.Length, start + span);
        for (int i = start; i < end; i++) w += tracks[i];
        return w + gap * Math.Max(0, end - start - 1);
    }

    /// <summary>Sizes 1fr tracks: with definite space, equal shares of what fixed/base sizes leave (tracks whose base exceeds
    /// the share keep their base); with indefinite space, every flexible track gets the largest content contribution
    /// (CSS grid "find the size of an fr"). frozen: zeroed, size.Length long.</summary>
    static void SizeFlexTracks(Span<float> size, ReadOnlySpan<bool> flex, float? space, ReadOnlySpan<float> content, Span<bool> frozen)
    {
        int nflex = 0; for (int i = 0; i < flex.Length; i++) if (flex[i]) nflex++;
        if (nflex == 0) return;
        if (space is not { } avail)
        {
            float fr = 0;
            for (int i = 0; i < size.Length; i++) if (flex[i]) fr = MathF.Max(fr, MathF.Max(size[i], content[i]));
            for (int i = 0; i < size.Length; i++) if (flex[i]) size[i] = fr;
            return;
        }
        float fixedSum = 0; for (int i = 0; i < size.Length; i++) if (!flex[i]) fixedSum += size[i];
        while (true)
        {
            float rest = avail - fixedSum; int count = 0;
            for (int i = 0; i < size.Length; i++) if (flex[i] && !frozen[i]) count++; else if (flex[i]) rest -= size[i];
            if (count == 0) break;
            float share = MathF.Max(0, rest / count);
            bool changed = false;
            for (int i = 0; i < size.Length; i++) if (flex[i] && !frozen[i] && size[i] > share) { frozen[i] = true; changed = true; }
            if (changed) continue;
            for (int i = 0; i < size.Length; i++) if (flex[i] && !frozen[i]) size[i] = share;
            break;
        }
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
            if (ar > 0 && w is null && h is { } h0) w = h0 * ar;
            else if (ar > 0 && h is null && w is { } w0) h = w0 / ar;
            // Auto margins share the leftover only on an axis whose size is not auto: set, from the aspect ratio, or moved by min/max.
            bool wSet = w is not null, hSet = h is not null;
            if (w is null && l is { } l0 && r is { } r0) w = MathF.Max(0, cbw - l0 - r0 - ml - mr);
            if (h is null && t is { } t0 && b is { } b0) h = MathF.Max(0, cbh - t0 - b0 - mt - mb);
            if (ar > 0 && h is null && w is { } w1) { h = w1 / ar; hSet = true; }
            else if (ar > 0 && w is null && h is { } h1) { w = h1 * ar; wSet = true; }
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
            var aW = AvailableSpace.Definite(w ?? MathF.Max(0, cbw - (l ?? 0) - (r ?? 0) - ml - mr));
            var aH = AvailableSpace.Definite(h ?? MathF.Max(0, cbh - (t ?? 0) - (b ?? 0) - mt - mb));
            var size = Compute(c, w, h, aW, aH, cbw, cbh, true);
            if (wSet && l is { } lx && r is { } rx)
            {
                float free = cbw - lx - rx - size.Width - ml - mr;
                if (cs.MarginLeft.IsAuto && cs.MarginRight.IsAuto) ml = MathF.Max(0, free / 2);
                else if (cs.MarginLeft.IsAuto) ml = free;
            }
            if (hSet && t is { } ty && b is { } by)
            {
                float free = cbh - ty - by - size.Height - mt - mb;
                if (cs.MarginTop.IsAuto && cs.MarginBottom.IsAuto) mt = free / 2;
                else if (cs.MarginTop.IsAuto) mt = free;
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
        float fx = row ? main : cross, fy = row ? cross : main;
        return (originX + (contentW - size.Width - ml - mr) * fx + ml, originY + (contentH - size.Height - mt - mb) * fy + mt);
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
