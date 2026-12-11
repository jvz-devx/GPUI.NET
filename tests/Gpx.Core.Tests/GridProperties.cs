using Gpx.Testing;

namespace Gpx.Core.Tests;

// Mutation testing (R11) left 213 of LayoutEngine.Grid.cs's 494 mutants undetected: line resolution, auto placement, track sizing
// and item alignment were reached by a handful of fixed layouts. This property lays out random grids and compares every box with
// the grid subset the file header documents, worked out directly: CSS grid placement (definite items, then items locked to a row,
// then the rest with the sparse cursor), repeat(n, minmax(zero|min-content|max-content, 1fr)) explicit tracks, implicit auto
// tracks between their items' min-content and max-content sizes (base sizes, growth limits and "maximize tracks", CSS grid 11.5
// and 11.6), "find the size of an fr" in definite and indefinite space, stretched auto tracks, and align-self on the margin box,
// and items spanning several tracks (CSS grid 11.5 steps 3 and 4 with extra space distributed as 11.5.1 says, and their share
// of the fr in indefinite space). One limit of the subset is kept: a line before the grid's first line clamps to
// it (no implicit tracks at the start, and line 0 reads as line 1). A grid without children is laid out as a leaf (its padding
// box), as Taffy does. Each case lays out two
// grids on one engine, so scratch buffers left by a larger grid meet a smaller one, and some items are grids themselves.
static class GridProperties
{
    sealed record GItem(GridLine Col, GridLine Row, int? W, int? H, bool Measured, int MinW, int MaxW, int ContentH,
        int Ml, int Mr, int Mt, int Mb, AlignItems? Self, bool Hidden, GGrid? Nested)
    {
        public override string ToString() =>
            $"[col {Show(Col)} row {Show(Row)} w {W?.ToString() ?? "auto"} h {H?.ToString() ?? "auto"}" +
            (Measured ? $" measured {MinW}..{MaxW}x{ContentH}" : "") + $" m {Ml},{Mr},{Mt},{Mb}" +
            (Self is { } a ? $" self {a}" : "") + (Hidden ? " hidden" : "") + (Nested is { } n ? $" nested {n}" : "") + "]";
        static string Show(GridLine l) => $"{Show(l.Start)}/{Show(l.End)}";
        static string Show(GridPlacement p) => p.Kind switch { GridPlacementKind.Line => $"{p.Value}", GridPlacementKind.Span => $"span {p.Value}", _ => "auto" };
    }

    sealed record GGrid(int ExpC, GridTemplateMinSize ColKind, int ExpR, GridTemplateMinSize RowKind, int? W, int? H,
        int Pl, int Pr, int Pt, int Pb, int Bl, int Br, int Bt, int Bb, int GapX, int GapY, AlignItems? Align, List<GItem> Items)
    {
        public override string ToString() =>
            $"{{grid cols {ExpC} {ColKind} rows {ExpR} {RowKind} w {W?.ToString() ?? "auto"} h {H?.ToString() ?? "auto"} " +
            $"pad {Pl},{Pr},{Pt},{Pb} border {Bl},{Br},{Bt},{Bb} gap {GapX},{GapY} align {Align?.ToString() ?? "-"} items {string.Join(" ", Items)}}}";
    }

    static readonly AlignItems?[] Aligns =
        [null, AlignItems.Start, AlignItems.End, AlignItems.Center, AlignItems.Stretch, AlignItems.FlexStart, AlignItems.FlexEnd];
    static readonly GridTemplateMinSize[] Kinds = [GridTemplateMinSize.Zero, GridTemplateMinSize.MinContent, GridTemplateMinSize.MaxContent];

    static GridPlacement Placement(Gen g, int autoWeight) =>
        g.Int(0, autoWeight + 4) switch
        {
            var k when k < autoWeight => GridPlacement.Auto,
            var k when k < autoWeight + 3 => GridPlacement.Line((short)g.Int(-5, 5)),
            _ => GridPlacement.Span((ushort)g.Int(1, 3)),
        };

    static int Side(Gen g) => g.Chance(0.3) ? 0 : g.Int(3, 9);

    static GGrid Grid(Gen g, bool nested)
    {
        int count = nested ? g.Int(1, 4) : g.Int(0, 8);
        var items = new List<GItem>();
        for (int i = 0; i < count; i++)
        {
            GGrid? inner = !nested && g.Chance(0.1) ? Grid(g, nested: true) : null;
            bool measured = inner is null && g.Chance(0.5);
            int minW = g.Int(0, 20);
            items.Add(new GItem(
                new GridLine(Placement(g, 4), Placement(g, 4)), new GridLine(Placement(g, 6), Placement(g, 6)),
                inner?.W ?? (g.Chance(0.35) ? g.Int(0, 50) : null), inner?.H ?? (g.Chance(0.35) ? g.Int(0, 40) : null),
                measured, minW, minW + g.Int(0, 40), g.Int(0, 25),
                Side(g), Side(g), Side(g), Side(g), g.Chance(0.3) ? g.Pick(Aligns) : null, !nested && g.Chance(0.07), inner));
        }
        return new GGrid(g.Int(0, 4), g.Pick(Kinds), g.Int(0, 3), g.Pick(Kinds),
            nested || g.Chance(0.5) ? g.Int(60, 300) : null, nested || g.Chance(0.5) ? g.Int(40, 250) : null,
            Side(g), Side(g), Side(g), Side(g), g.Int(0, 4), g.Int(0, 4), g.Int(0, 4), g.Int(0, 4), Side(g), Side(g),
            g.Pick(Aligns), items);
    }

    // Line resolution: 1-based lines, negative ones counted from the end of the explicit grid; two lines in either order; a line
    // and a span; two spans keep the start's. Lines before the first clamp to it.
    static (int Start, int Span, bool Auto) Resolve(GridLine l, int explicitTracks)
    {
        int Index(GridPlacement p) => Math.Max(0, p.Value > 0 ? p.Value - 1 : p.Value < 0 ? explicitTracks + 1 + p.Value : 0);
        bool sl = l.Start.Kind == GridPlacementKind.Line, el = l.End.Kind == GridPlacementKind.Line;
        int SpanOf(GridPlacement p) => p.Kind == GridPlacementKind.Span ? p.Value : 1;
        if (sl && el)
        {
            int a = Index(l.Start), b = Index(l.End);
            return a == b ? (a, 1, false) : (Math.Min(a, b), Math.Abs(a - b), false);
        }
        if (sl) return (Index(l.Start), SpanOf(l.End), false);
        if (el) { int span = SpanOf(l.Start); return (Math.Max(0, Index(l.End) - span), span, false); }
        return (0, l.Start.Kind == GridPlacementKind.Span ? l.Start.Value : SpanOf(l.End), true);
    }

    sealed class Placed { public int Col, ColSpan, Row, RowSpan; public bool ColAuto, RowAuto; }

    // CSS grid 8.5 (sparse): definite items, then items locked to a row (each past the ones this step put in its row), then the
    // column count, then the rest with the auto-placement cursor.
    static (Placed?[] Items, int Cols, int Rows) Place(GGrid grid)
    {
        var placed = new Placed?[grid.Items.Count];
        var occupied = new HashSet<(int, int)>();
        bool Free(int r, int c, Placed p)
        {
            for (int y = r; y < r + p.RowSpan; y++) for (int x = c; x < c + p.ColSpan; x++) if (occupied.Contains((y, x))) return false;
            return true;
        }
        void Mark(Placed p) { for (int y = p.Row; y < p.Row + p.RowSpan; y++) for (int x = p.Col; x < p.Col + p.ColSpan; x++) occupied.Add((y, x)); }
        for (int i = 0; i < placed.Length; i++)
        {
            var it = grid.Items[i];
            if (it.Hidden) continue;
            var (c, cs, ca) = Resolve(it.Col, grid.ExpC);
            var (r, rs, ra) = Resolve(it.Row, grid.ExpR);
            placed[i] = new Placed { Col = c, ColSpan = cs, ColAuto = ca, Row = r, RowSpan = rs, RowAuto = ra };
        }
        foreach (var p in placed) if (p is { ColAuto: false, RowAuto: false }) Mark(p);
        var rowCursor = new Dictionary<int, int>();
        foreach (var p in placed)
        {
            if (p is not { RowAuto: false, ColAuto: true }) continue;
            int c = rowCursor.GetValueOrDefault(p.Row);
            while (!Free(p.Row, c, p)) c++;
            p.Col = c; rowCursor[p.Row] = c + p.ColSpan;
            Mark(p);
        }
        int cols = Math.Max(1, grid.ExpC);
        foreach (var p in placed)
            if (p is not null) cols = Math.Max(cols, p.ColAuto && p.RowAuto ? p.ColSpan : p.Col + p.ColSpan);
        int curR = 0, curC = 0;
        foreach (var p in placed)
        {
            if (p is not { RowAuto: true }) continue;
            if (!p.ColAuto)
            {
                if (p.Col < curC) curR++;
                curC = p.Col;
                while (!Free(curR, p.Col, p)) curR++;
                p.Row = curR;
            }
            else
            {
                while (true)
                {
                    while (curC + p.ColSpan <= cols && !Free(curR, curC, p)) curC++;
                    if (curC + p.ColSpan <= cols) break;
                    curR++; curC = 0;
                }
                p.Row = curR; p.Col = curC;
            }
            Mark(p);
        }
        int rows = grid.ExpR;
        foreach (var p in placed) if (p is not null) rows = Math.Max(rows, p.Row + p.RowSpan);
        return (placed, cols, rows);
    }

    // Track sizes along one axis. Explicit tracks are minmax(kind, 1fr). Implicit ones are auto: a base size from their items'
    // min-content contributions (max-content ones in an axis without a definite size, which is sized under a max-content
    // constraint) and a growth limit from their max-content contributions.
    static double[] Tracks(int count, int explicitTracks, GridTemplateMinSize kind, double? space, double gap,
        List<(int Track, int Span, double Min, double Max)> contributions)
    {
        var size = new double[count];
        var limit = Enumerable.Repeat(double.PositiveInfinity, count).ToArray();
        var content = new double[count];
        bool Flex(int t) => t < explicitTracks;
        foreach (var (t, span, min, max) in contributions)
        {
            if (span != 1) continue;
            if (!Flex(t))
            {
                size[t] = Math.Max(size[t], min);
                limit[t] = double.IsPositiveInfinity(limit[t]) ? max : Math.Max(limit[t], max);
            }
            else if (kind == GridTemplateMinSize.MinContent) size[t] = Math.Max(size[t], min);
            else if (kind == GridTemplateMinSize.MaxContent) size[t] = Math.Max(size[t], max);
            content[t] = Math.Max(content[t], max);
        }
        for (int t = 0; t < count; t++) limit[t] = Math.Max(limit[t], size[t]);
        // Spanning items. Spans of implicit tracks only, shorter spans first, in CSS Grid 1 §11.5 step 3's order: base sizes
        // for the items' min-content contributions (and max-content ones without a definite size), then growth limits for the
        // min-content and max-content contributions. Each item shares what it needs beyond the spanned tracks' extent equally
        // among them, up to their growth limits (a finite growth limit has no room unless it was infinite before the min-content
        // step), and shares the rest equally among all of them; each track takes the largest share any item of the group gives it.
        foreach (var group in contributions.Where(c => c.Span > 1 && !Enumerable.Range(c.Track, c.Span).Any(Flex)).GroupBy(c => c.Span).OrderBy(g => g.Key))
        {
            var growable = new bool[count];
            foreach (var step in space is null ? new[] { 0, 2, 3, 4 } : [0, 3, 4])
            {
                bool limits = step >= 3;
                var current = new double[count];
                for (int k = 0; k < count; k++) current[k] = limits && double.IsFinite(limit[k]) ? limit[k] : size[k];
                var grow = new double[count];
                foreach (var (t, span, min, max) in group)
                {
                    double need = (step is 0 or 3 ? min : max) - Extent(current, t, span, gap);
                    if (need <= 0) continue;
                    var share = new double[count];
                    var room = Enumerable.Range(t, span).ToDictionary(k => k,
                        k => (limits ? (double.IsPositiveInfinity(limit[k]) || growable[k] ? double.PositiveInfinity : limit[k]) : limit[k]) - current[k]);
                    var open = new HashSet<int>(Enumerable.Range(t, span));
                    while (need > 0 && open.Count > 0)
                    {
                        double each = need / open.Count;
                        var full = open.Where(k => room[k] - share[k] <= each).ToList();
                        if (full.Count == 0) { foreach (int k in open) share[k] += each; need = 0; break; }
                        foreach (int k in full) { double r = Math.Max(0, room[k] - share[k]); share[k] += r; need -= r; open.Remove(k); }
                    }
                    if (need > 0) for (int k = t; k < t + span; k++) share[k] += need / span;
                    for (int k = t; k < t + span; k++) grow[k] = Math.Max(grow[k], share[k]);
                }
                for (int k = 0; k < count; k++)
                {
                    if (grow[k] == 0) continue;
                    if (!limits) size[k] += grow[k];
                    else if (double.IsPositiveInfinity(limit[k])) { limit[k] = size[k] + grow[k]; growable[k] = step == 3; }
                    else limit[k] += grow[k];
                }
                if (!limits) for (int k = 0; k < count; k++) limit[k] = Math.Max(limit[k], size[k]);
            }
        }
        // The fr an item needs to fit a contribution across its span: implicit tracks keep their size, explicit ones already
        // larger than the share keep theirs.
        double ItemFr(int t, int span, double contribution)
        {
            var keep = new HashSet<int>();
            while (true)
            {
                double left = contribution - gap * (span - 1);
                for (int k = t; k < t + span; k++) if (!Flex(k) || keep.Contains(k)) left -= size[k];
                int shares = Enumerable.Range(t, span).Count(k => Flex(k) && !keep.Contains(k));
                double fr = shares == 0 ? 0 : Math.Max(0, left / shares);
                var bigger = Enumerable.Range(t, span).Where(k => Flex(k) && !keep.Contains(k) && size[k] > fr).ToList();
                if (bigger.Count == 0) return fr;
                keep.UnionWith(bigger);
            }
        }
        // Spans crossing explicit tracks: with a min-content or max-content minimum, the explicit tracks of the span grow to the
        // fr the item needs (smallest first, as Chromium does; all such items at once), first for the min-content contributions,
        // then, with a max-content minimum, for the max-content ones.
        var crossing = contributions.Where(c => c.Span > 1 && Enumerable.Range(c.Track, c.Span).Any(Flex)).ToList();
        foreach (bool useMax in kind == GridTemplateMinSize.Zero ? [] : kind == GridTemplateMinSize.MinContent ? new[] { false } : [false, true])
        {
            var floor = new double[count];
            foreach (var (t, span, min, max) in crossing)
            {
                double fr = ItemFr(t, span, useMax ? max : min);
                for (int k = t; k < t + span; k++) if (Flex(k)) floor[k] = Math.Max(floor[k], fr);
            }
            for (int k = 0; k < count; k++) size[k] = Math.Max(size[k], floor[k]);
        }
        // Implicit tracks grow toward their growth limits (an empty one has none): all the way without a definite size, else by
        // equal shares of the free space, each stopping at its limit.
        for (int t = 0; t < count; t++) if (Flex(t) || double.IsPositiveInfinity(limit[t])) limit[t] = size[t];
        if (space is not { } definite) Array.Copy(limit, size, count);
        else
        {
            double spare = definite - gap * Math.Max(0, count - 1) - size.Sum();
            var open = Enumerable.Range(0, count).Where(t => limit[t] > size[t]).ToHashSet();
            while (spare > 0 && open.Count > 0)
            {
                double each = spare / open.Count;
                var full = open.Where(t => limit[t] - size[t] <= each).ToList();
                if (full.Count == 0) { foreach (int t in open) size[t] += each; break; }
                foreach (int t in full) { spare -= limit[t] - size[t]; size[t] = limit[t]; open.Remove(t); }
            }
        }
        int flexCount = Math.Min(count, explicitTracks);
        if (space is not { } total)
        {
            // Indefinite space: the fr is the largest base size or max-content contribution of a flexible track, and at least
            // what each spanning item needs to fit its max-content contribution across its span (explicit tracks already
            // larger than that share keep their size).
            double fr = 0;
            for (int t = 0; t < flexCount; t++) fr = Math.Max(fr, Math.Max(size[t], content[t]));
            foreach (var (t, span, _, max) in crossing) fr = Math.Max(fr, ItemFr(t, span, max));
            for (int t = 0; t < flexCount; t++) size[t] = fr;
            return size;
        }
        double avail = total - gap * Math.Max(0, count - 1);
        if (flexCount > 0)
        {
            // Find the size of an fr: tracks whose base size exceeds the hypothetical fr are treated as inflexible.
            var inflexible = new bool[count];
            while (true)
            {
                double leftover = avail; int flexible = 0;
                for (int t = 0; t < count; t++) if (!Flex(t) || inflexible[t]) leftover -= size[t]; else flexible++;
                if (flexible == 0) break;
                double fr = leftover / flexible;
                bool again = false;
                for (int t = 0; t < flexCount; t++) if (!inflexible[t] && size[t] > fr) { inflexible[t] = true; again = true; }
                if (again) continue;
                for (int t = 0; t < flexCount; t++) if (!inflexible[t]) size[t] = Math.Max(0, fr);
                break;
            }
            return size;
        }
        double free = avail - size.Sum();
        if (free > 0) for (int t = 0; t < count; t++) size[t] += free / count;
        return size;
    }

    static double Offset(double[] tracks, int start, double gap) => tracks.Take(start).Sum() + gap * start;
    static double Extent(double[] tracks, int start, int span, double gap) => tracks.Skip(start).Take(span).Sum() + gap * (span - 1);

    static double MinContent(GItem it) => it.W ?? (it.Measured ? it.MinW : 0);
    static double MaxContent(GItem it) => it.W ?? (it.Measured ? it.MaxW : 0);
    static double ContentHeight(GItem it) => it.Measured ? it.ContentH : 0;

    /// <summary>The grid's size and each item's border box relative to the grid's origin (null for a hidden item), with the boxes of
    /// nested grids' items after it in item order.</summary>
    static (double W, double H, List<(string What, double X, double Y, double W, double H)> Boxes) Model(GGrid grid, double? availW)
    {
        double pbw = grid.Pl + grid.Pr + grid.Bl + grid.Br, pbh = grid.Pt + grid.Pb + grid.Bt + grid.Bb;
        double? innerW = grid.W is { } w ? w - pbw : availW is { } a ? Math.Max(0, a - pbw) : null;
        double? innerH = grid.H is { } h ? h - pbh : null;
        if (grid.Items.Count == 0) return (grid.W ?? pbw, grid.H ?? pbh, []);
        var (placed, cols, rows) = Place(grid);
        var colContrib = new List<(int, int, double, double)>();
        for (int i = 0; i < placed.Length; i++)
            if (placed[i] is { } p)
            {
                var it = grid.Items[i];
                colContrib.Add((p.Col, p.ColSpan, MinContent(it) + it.Ml + it.Mr, MaxContent(it) + it.Ml + it.Mr));
            }
        var colW = Tracks(cols, grid.ExpC, grid.ColKind, innerW, grid.GapX, colContrib);
        var itemW = new double[placed.Length];
        var rowContrib = new List<(int, int, double, double)>();
        for (int i = 0; i < placed.Length; i++)
        {
            if (placed[i] is not { } p) continue;
            var it = grid.Items[i];
            itemW[i] = it.W ?? Math.Max(0, Extent(colW, p.Col, p.ColSpan, grid.GapX) - it.Ml - it.Mr);
            double rh = (it.H ?? ContentHeight(it)) + it.Mt + it.Mb;
            rowContrib.Add((p.Row, p.RowSpan, rh, rh));
        }
        var rowH = Tracks(rows, grid.ExpR, grid.RowKind, innerH, grid.GapY, rowContrib);
        double width = grid.W ?? (innerW ?? colW.Sum() + grid.GapX * (cols - 1)) + pbw;
        double height = grid.H ?? rowH.Sum() + grid.GapY * Math.Max(0, rows - 1) + pbh;
        var boxes = new List<(string, double, double, double, double)>();
        var nested = new List<(string, double, double, double, double)>();
        for (int i = 0; i < placed.Length; i++)
        {
            if (placed[i] is not { } p)
            {
                // A hidden item and everything inside it get an empty box at the grid's origin.
                boxes.Add(($"item {i} (hidden)", 0, 0, 0, 0));
                if (grid.Items[i].Nested is { } hidden)
                    for (int k = 0; k < hidden.Items.Count; k++) nested.Add(($"item {i} (hidden) > item {k}", 0, 0, 0, 0));
                continue;
            }
            var it = grid.Items[i];
            double cx = grid.Pl + grid.Bl + Offset(colW, p.Col, grid.GapX), cy = grid.Pt + grid.Bt + Offset(rowH, p.Row, grid.GapY);
            double ch = Extent(rowH, p.Row, p.RowSpan, grid.GapY);
            var align = (it.Self ?? grid.Align ?? AlignItems.Stretch) switch
            {
                AlignItems.FlexStart => AlignItems.Start, AlignItems.FlexEnd => AlignItems.End, var other => other,
            };
            double ih = it.H ?? (align == AlignItems.Stretch ? Math.Max(0, ch - it.Mt - it.Mb) : ContentHeight(it));
            double y = align switch
            {
                AlignItems.End => cy + ch - it.Mb - ih,
                AlignItems.Center => cy + it.Mt + (ch - it.Mt - it.Mb - ih) / 2,
                _ => cy + it.Mt,
            };
            double x = cx + it.Ml;
            string what = $"item {i} at col {p.Col}+{p.ColSpan} row {p.Row}+{p.RowSpan} (cols {string.Join(",", colW)}; rows {string.Join(",", rowH)})";
            boxes.Add((what, x, y, itemW[i], ih));
            if (it.Nested is { } inner)
                foreach (var b in Model(inner, null).Boxes) nested.Add(($"{what} > {b.What}", x + b.X, y + b.Y, b.W, b.H));
        }
        boxes.AddRange(nested);
        return (width, height, boxes);
    }

    // Requests the grid under the given style; ids gets its items in order, then the items of nested grids in item order.
    static LayoutId Request(LayoutEngine engine, GGrid grid, Style gridStyle, List<LayoutId> ids)
    {
        var kids = new LayoutId[grid.Items.Count];
        var nestedIds = new List<LayoutId>();
        for (int i = 0; i < kids.Length; i++)
        {
            var it = grid.Items[i];
            var style = it.Nested is { } inner ? GridStyle(inner) : new Style();
            style.GridLocation = new GridLocation(it.Col, it.Row);
            style.AlignSelf = it.Self;
            style.MarginLeft = it.Ml; style.MarginRight = it.Mr; style.MarginTop = it.Mt; style.MarginBottom = it.Mb;
            if (it.W is { } w) style.Width = w;
            if (it.H is { } h) style.Height = h;
            if (it.Hidden) style.Display = Display.None;
            if (it.Nested is { } nested) kids[i] = Request(engine, nested, style, nestedIds);
            else if (it.Measured)
            {
                var item = it;
                kids[i] = engine.RequestMeasuredLayout(style, 16, (known, avail) => new Size(
                    known.Width ?? avail.Width.Kind switch
                    {
                        AvailableSpaceKind.MinContent => item.MinW,
                        AvailableSpaceKind.MaxContent => item.MaxW,
                        _ => Math.Clamp(avail.Width.Value, item.MinW, item.MaxW),
                    },
                    known.Height ?? item.ContentH));
            }
            else kids[i] = engine.RequestLayout(style, 16, []);
        }
        ids.AddRange(kids);
        ids.AddRange(nestedIds);
        return engine.RequestLayout(gridStyle, 16, kids);
    }

    static Style GridStyle(GGrid grid)
    {
        var s = new Style
        {
            Display = Display.Grid, AlignItems = grid.Align,
            GridCols = grid.ExpC > 0 ? new GridTemplate((ushort)grid.ExpC, grid.ColKind) : null,
            GridRows = grid.ExpR > 0 ? new GridTemplate((ushort)grid.ExpR, grid.RowKind) : null,
            PaddingLeft = grid.Pl, PaddingRight = grid.Pr, PaddingTop = grid.Pt, PaddingBottom = grid.Pb,
            BorderLeft = grid.Bl, BorderRight = grid.Br, BorderTop = grid.Bt, BorderBottom = grid.Bb,
            GapX = grid.GapX, GapY = grid.GapY,
        };
        if (grid.W is { } w) s.Width = w;
        if (grid.H is { } h) s.Height = h;
        return s;
    }

    static void Check(LayoutEngine engine, GGrid grid, int? availW, string which)
    {
        engine.Clear();
        var ids = new List<LayoutId>();
        var root = Request(engine, grid, GridStyle(grid), ids);
        var available = new AvailableSize(availW is { } a ? AvailableSpace.Definite(a) : AvailableSpace.MaxContent, AvailableSpace.Definite(500));
        engine.ComputeLayout(root, available, 1);
        var (w, h, boxes) = Model(grid, availW);
        Edges(which + " grid", (0, 0, w, h), engine.LayoutBounds(root));
        for (int i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            Edges($"{which} {b.What}", (b.X, b.Y, b.W, b.H), engine.LayoutBounds(ids[i]));
        }
    }

    // Layout rounds each edge to a whole pixel at scale 1, so every edge is within half a pixel of the exact one.
    static void Edges(string what, (double X, double Y, double W, double H) want, Bounds got)
    {
        string at = $"{what}: expected [{want.X},{want.Y} {want.W}x{want.H}], got {got}";
        Assert.Near((float)want.X, got.Left, 0.51f, at);
        Assert.Near((float)want.Y, got.Top, 0.51f, at);
        Assert.Near((float)(want.X + want.W), got.Left + got.Width, 0.51f, at);
        Assert.Near((float)(want.Y + want.H), got.Top + got.Height, 0.51f, at);
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/grid: items in random grids land where placement, track sizing and alignment put them, also on a reused engine", () =>
            Prop.ForAll(g => (First: Grid(g, nested: false), FirstAvail: g.Chance(0.25) ? (int?)null : g.Int(50, 320),
                    Second: Grid(g, nested: false), SecondAvail: g.Chance(0.25) ? (int?)null : g.Int(50, 320)),
                x =>
                {
                    var engine = new LayoutEngine();
                    Check(engine, x.First, x.FirstAvail, "first");
                    Check(engine, x.Second, x.SecondAvail, "second");
                }, cases: 600));

        t.Test("regress/grid placement: items locked to a row go before auto items, each past the last one in its row, and an auto span adds columns", () =>
        {
            static GridLine At(short line) => new(GridPlacement.Line(line), GridPlacement.Auto);
            static GridLine Spans(ushort n) => new(GridPlacement.Span(n), GridPlacement.Span(n));
            LayoutId Item(LayoutEngine e, GridLine col, GridLine row, float? w = 10) =>
                e.RequestLayout(new Style { GridLocation = new GridLocation(col, row), Width = w is { } v ? v : Length.Auto, Height = 10 }, 16, []);
            Bounds[] Lay(int cols, float gapX, Func<LayoutEngine, LayoutId[]> items)
            {
                var e = new LayoutEngine();
                var kids = items(e);
                var root = e.RequestLayout(new Style { Display = Display.Grid, GridCols = new GridTemplate((ushort)cols), Width = 90 + gapX, GapX = gapX }, 16, kids);
                e.ComputeLayout(root, AvailableSize.Definite(new Size(500, 500)), 1);
                return [.. kids.Select(e.LayoutBounds)];
            }

            // A comes first but is auto-placed; B is locked to row 1, so B takes column 1 and A the next one.
            var first = Lay(2, 0, e => [Item(e, GridLine.Auto, GridLine.Auto), Item(e, GridLine.Auto, At(1))]);
            Assert.Equal(45f, first[0].Left, "the auto item after the row-locked one");
            Assert.Equal(0f, first[1].Left, "the row-locked item");

            // D sits in column 2 of row 1. L1 (span 2) does not fit before it and lands in columns 3-4; L2 goes past L1 to column 5
            // instead of back to the free column 1. Columns 1-3 are 1fr, 4 is empty and 5 holds L2 (10 px): 80 / 3 each.
            var second = Lay(3, 0, e => [Item(e, At(2), At(1)), Item(e, Spans(2), At(1), null), Item(e, GridLine.Auto, At(1))]);
            Assert.Near(53.33f, second[1].Left, 0.51f, "L1");
            Assert.Near(80f, second[2].Left, 0.51f, "L2");

            // A spans 2 columns of a 1-column grid, so the grid has an implicit second column (empty, 0 px) after a 10 px gap, and
            // B on the next row fills the 1fr column alone: 90 px, not the whole 100.
            var third = Lay(1, 10, e => [Item(e, Spans(2), GridLine.Auto, null), Item(e, GridLine.Auto, GridLine.Auto, null)]);
            Assert.Equal(new Bounds(0, 0, 100, 10), third[0], "A");
            Assert.Equal(new Bounds(0, 10, 90, 10), third[1], "B");
        });

        t.Test("regress/grid edges: hidden items leave no rows and take what they hold with them; implicit columns wider than the grid keep their size", () =>
        {
            // Every child hidden: no rows, so no row gap either, and the grid is as tall as its padding.
            var e = new LayoutEngine();
            var hidden = e.RequestLayout(new Style { Display = Display.None, Width = 10, Height = 10 }, 16, []);
            var root = e.RequestLayout(new Style { Display = Display.Grid, Width = 50, GapY = 5, PaddingTop = 3, PaddingBottom = 3 }, 16, [hidden]);
            e.ComputeLayout(root, AvailableSize.Definite(new Size(100, 100)), 1);
            Assert.Equal(new Bounds(0, 0, 50, 6), e.LayoutBounds(root), "grid of hidden items");

            // X holds L in frame 1; in frame 2 X is hidden and L is unchanged, so L's kept box must not survive.
            e = new LayoutEngine();
            LayoutId Frame(Display display, out LayoutId leaf)
            {
                e.Clear();
                leaf = e.RequestLayout(new Style { Width = 10, Height = 10 }, 16, []);
                var x = e.RequestLayout(new Style { Display = display, PaddingLeft = 4, PaddingTop = 4 }, 16, [leaf]);
                var grid = e.RequestLayout(new Style { Display = Display.Grid, Width = 50, Height = 50 }, 16, [x]);
                e.ComputeLayout(grid, AvailableSize.Definite(new Size(50, 50)), 1);
                return x;
            }
            Frame(Display.Flex, out var shown);
            Assert.Equal(new Bounds(4, 4, 10, 10), e.LayoutBounds(shown), "L while X shows");
            Frame(Display.None, out var gone);
            Assert.Equal(new Bounds(0, 0, 0, 0), e.LayoutBounds(gone), "L once X is hidden");

            // Implicit columns of 10.6 and 5 px overflow a 15 px grid by 0.6 px; they keep their size rather than share the overflow.
            e = new LayoutEngine();
            var first = e.RequestLayout(new Style { Width = 10.6f, Height = 10 }, 16, []);
            var second = e.RequestLayout(new Style
            {
                Width = 5, Height = 10, GridLocation = new GridLocation(new GridLine(GridPlacement.Line(2), GridPlacement.Auto), GridLine.Auto),
            }, 16, []);
            root = e.RequestLayout(new Style { Display = Display.Grid, Width = 15 }, 16, [first, second]);
            e.ComputeLayout(root, AvailableSize.Definite(new Size(100, 100)), 1);
            Assert.Equal(11f, e.LayoutBounds(second).Left, "the second column starts after 10.6 px");
        });

        t.Test("regress/grid align: a centered item centers its margin box in the row, as in flex", () =>
        {
            // The row is 40 px; the item is 10 px with 4 px above and 16 px below, so its margin box (30 px) starts at 5 and the
            // item at 9. Centering the border box alone put it at 15.
            var e = new LayoutEngine();
            var item = e.RequestLayout(new Style { Width = 10, Height = 10, MarginTop = 4, MarginBottom = 16, AlignSelf = AlignItems.Center }, 16, []);
            var root = e.RequestLayout(new Style { Display = Display.Grid, GridRows = new GridTemplate(1), Width = 50, Height = 40 }, 16, [item]);
            e.ComputeLayout(root, AvailableSize.Definite(new Size(50, 40)), 1);
            Assert.Equal(new Bounds(0, 9, 10, 10), e.LayoutBounds(item));
        });
    }
}
