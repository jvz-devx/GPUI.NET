// CSS grid subset for Display.Grid (GPUI uses Taffy's grid; behavior mirrored for the templates GPUI can express:
// repeat(n, minmax(zero|min-content|max-content, 1fr)) columns/rows, line/span placement, row-major auto placement,
// implicit auto rows/columns sized to content, gaps, stretch/start/center/end item alignment).
// Known limits: items spanning several tracks do not grow tracks; justify-self is not
// modeled (items stretch horizontally unless they have a width); dense packing is not supported.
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

    /// <summary>Per-call grid working set, one per nesting depth (a grid item's measure can run another grid).
    /// Track arrays are sized to the largest grid seen and used as spans of the current one.</summary>
    sealed class GridScratch
    {
        public GridItem[] Items = new GridItem[8];
        public int Count;
        public Node[] Absolutes = new Node[4];
        public int AbsCount;
        public bool[] Occ = new bool[16];   // row-major cols-wide occupancy rows
        public int OccRows;
        public float[] ColW = new float[4], FlexContent = new float[4], RowH = new float[4], RowContent = new float[4], ItemW = new float[8];
        public bool[] ColFlex = new bool[4], RowFlex = new bool[4], Frozen = new bool[4];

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

        public void AddAbsolute(Node node)
        {
            if (AbsCount == Absolutes.Length) Array.Resize(ref Absolutes, AbsCount * 2);
            Absolutes[AbsCount++] = node;
        }

        public void Release()
        {
            for (int index = 0; index < Count; index++) Items[index].Node = null!;
            Array.Clear(Absolutes, 0, AbsCount);
            Count = 0; AbsCount = 0; OccRows = 0;
        }

        public void Trim(int reserve)
        {
            if (Items.Length > reserve) Array.Resize(ref Items, reserve);
            if (Absolutes.Length > reserve) Absolutes = new Node[reserve];
            if (Occ.Length > reserve) Occ = new bool[reserve];
            if (ColW.Length > reserve) { ColW = new float[reserve]; FlexContent = new float[reserve]; ColFlex = new bool[reserve]; }
            if (RowH.Length > reserve) { RowH = new float[reserve]; RowContent = new float[reserve]; RowFlex = new bool[reserve]; }
            if (ItemW.Length > reserve) ItemW = new float[reserve];
            if (Frozen.Length > reserve) Frozen = new bool[reserve];
        }
    }

    readonly ref struct GridLease
    {
        readonly LayoutEngine _owner;
        public readonly GridScratch Scratch;

        public GridLease(LayoutEngine owner)
        {
            _owner = owner;
            int depth = owner._gridDepth++;
            if (depth == owner._gridScratch.Count) owner._gridScratch.Add(new());
            Scratch = owner._gridScratch[depth];
        }

        public void Dispose()
        {
            Scratch.Release();
            _owner._gridDepth--;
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
        using var lease = new GridLease(this);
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
        int cols = Math.Max(1, expCols);
        for (int i = 0; i < count; i++) { var it = items[i]; if (!it.ColAuto) cols = Math.Max(cols, it.Col + it.ColSpan); }
        for (int i = 0; i < count; i++) { var it = items[i]; if (it.ColAuto) it.ColSpan = Math.Min(it.ColSpan, cols); }

        // Items with a definite row and column first, then the rest in order (row-major, sparse).
        for (int i = 0; i < count; i++) { var it = items[i]; if (!it.ColAuto && !it.RowAuto) Mark(g, cols, it); }
        int curR = 0, curC = 0;
        for (int i = 0; i < count; i++)
        {
            var it = items[i];
            if (!it.ColAuto && !it.RowAuto) continue;
            if (!it.RowAuto)
            {
                int c = 0; while (!Free(g, cols, it.Row, c, it.RowSpan, it.ColSpan)) c++;
                it.Col = c;
            }
            else if (!it.ColAuto)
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
        if (count == 0) rows = Math.Max(rows, 0);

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
        SizeFlexTracks(colW, colFlex, innerW is { } iw ? iw - gapX * (cols - 1) : null, flexContent, Zeroed(ref g.Frozen, cols));
        if (innerW is { } iw2) StretchAutoTracks(colW, colFlex, iw2 - gapX * (cols - 1));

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
        SizeFlexTracks(rowH, rowFlex, innerH is { } ih ? ih - gapY * Math.Max(0, rows - 1) : null, rowContent, Zeroed(ref g.Frozen, rows));
        if (innerH is { } ih2) StretchAutoTracks(rowH, rowFlex, ih2 - gapY * Math.Max(0, rows - 1));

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
                AlignItems.Center => cy + (ch - size.Height) / 2,
                _ => cy + mt,
            };
            it.Node.Rel = new Bounds(cx + ml, y, size.Width, size.Height);
        }
        PlaceAbsolutes(g.Absolutes, g.AbsCount, s, rem, width, height, pl, pt, bl, bt);
        return new Size(width, height);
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

    /// <summary>Absolutely positioned children: containing block is the padding box (shared by flex and grid).</summary>
    void PlaceAbsolutes(Node[] absolutes, int count, Style s, float rem, float width, float height, float pl, float pt, float bl, float bt)
    {
        if (count == 0) return;
        float cbw = width - bl - s.BorderRight.ResolveAbsolute(rem), cbh = height - bt - s.BorderBottom.ResolveAbsolute(rem);
        float originX = pl + bl, originY = pt + bt;
        for (int index = 0; index < count; index++)
        {
            var c = absolutes[index];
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
}
