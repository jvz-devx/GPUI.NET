using System.Runtime.CompilerServices;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Property tests that pin bugs fixed in the layout engine. Each names its fixing commit.</summary>
static class RegressLayoutPropertyTests
{
    public static void Register(TestRegistry tests) => tests.Group("regress", g =>
    {
        // R11-INV counterexample: GridPlacement.Span cast its ushort to short, so ColSpan(32768) and up became a negative span that
        // auto placement treats as 1, while ColSpan(32767) spans the whole grid.
        g.Test("grid-span: an auto-placed item spans min(n, columns) columns for every ushort span n", () => Prop.ForAll(r => (
                Cols: r.Int(1, 6), Span: r.Chance(0.5) ? r.Pick<ushort>(1, 2, 3, 7, 32767, 32768, 40000, 65535) : (ushort)r.Int(1, 65535)),
            c =>
            {
                var engine = new LayoutEngine();
                var span = new GridLine(GridPlacement.Span(c.Span), GridPlacement.Span(c.Span));
                var item = engine.RequestLayout(new Style { GridLocation = new GridLocation(span, GridLine.Auto), Height = Length.Px(10) }, 16, []);
                var root = engine.RequestLayout(new Style { Display = Display.Grid, GridCols = new GridTemplate((ushort)c.Cols), Width = Length.Px(600) }, 16, [item]);
                engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
                Assert.Near(600f * Math.Min(c.Span, c.Cols) / c.Cols, engine.LayoutBounds(item).Width, 0.01f, $"span {c.Span} of {c.Cols} columns");
            }));

        // R11-INV counterexample: an item with a definite row and an auto column searched for a free column forever when its row was
        // full, so more row-pinned items than columns hung the layout.
        g.Test("grid-row-pinned: items pinned to a full row get new columns, never overlap, and layout ends", () => Prop.ForAll(r => (
                Cols: r.Int(1, 4), Items: r.List(1, 9, x => (Row: (short)x.Int(0, 3), Span: (ushort)(x.Chance(0.7) ? 1 : x.Int(2, 3))))),
            c =>
            {
                var engine = new LayoutEngine();
                var items = c.Items.Select(it => engine.RequestLayout(new Style
                {
                    GridLocation = new GridLocation(new GridLine(GridPlacement.Span(it.Span), GridPlacement.Span(it.Span)),
                        it.Row == 0 ? GridLine.Auto : new GridLine(GridPlacement.Line(it.Row), GridPlacement.Auto)),
                    Width = Length.Px(20), Height = Length.Px(10),
                }, 16, [])).ToArray();
                var root = engine.RequestLayout(new Style { Display = Display.Grid, GridCols = new GridTemplate((ushort)c.Cols), Width = Length.Px(400) }, 16, items);
                var done = Task.Run(() => engine.ComputeLayout(root, AvailableSize.MaxContent, 1));
                Assert.True(done.Wait(TimeSpan.FromSeconds(10)), "grid layout did not finish");
                // A shared cell would show as overlapping boxes.
                var boxes = items.Select(engine.LayoutBounds).ToArray();
                for (int i = 0; i < boxes.Length; i++)
                    for (int j = i + 1; j < boxes.Length; j++)
                        Assert.False(boxes[i].Intersects(boxes[j]), $"items {i} {boxes[i]} and {j} {boxes[j]} overlap");
            }, cases: 100));

        // R13-INV2 counterexamples in ResolveFlexible (CSS flexbox §9.7): (a) step 3 counted an item frozen at its max (growing) or
        // min (shrinking) at its flex base size, not its clamped target size, so the "factors sum below 1" rule shared out the wrong
        // initial free space; (b) step 4e froze every item sitting at its min, violation or not, which dropped its factor from the
        // next round's sum and could trigger that rule, overflowing the container.
        g.Test("flex-resolve: main sizes match CSS flexbox §9.7 for items with definite basis, min and max", () =>
        {
            static void Check(float container, float gap, InvariantLayoutProperties.FlexItem[] items)
            {
                var want = InvariantLayoutProperties.SpecFlex(container, gap, items);
                var got = InvariantLayoutProperties.EngineFlex(container, gap, items);
                for (int k = 0; k < want.Length; k++)
                    Assert.Near(want[k], got[k], 0.05f, $"item {k} of {InvariantLayoutProperties.Show(container, gap, items)}: spec [{string.Join(", ", want)}], engine [{string.Join(", ", got)}]");
            }
            float inf = float.PositiveInfinity;
            // (a) A is frozen at max 100 (basis 200 > hypothetical 100); B (grow 0.5) gets half of 300 - 100 = 200, not half of 100.
            Check(300, 0, [new(200, 0, 100, 1, 1, 0), new(0, 0, inf, 0.5f, 1, 0)]);
            // (b) the last item (basis 0) sits at its min without violating it; it stays unfrozen, so the line fills 130.77 px.
            Check(130.76697f, 0, [new(1.3337761f, 0, inf, 0.9617065f, 1.3421196f, 5.7214527f), new(199.80336f, 0, inf, 2.6797428f, 0.04843291f, 0),
                new(178.20682f, 0, inf, 0.5f, 2, 0), new(217.65518f, 0, inf, 1, 2, 0), new(0, 0, inf, 3, 0.441785f, 0)]);
            Prop.ForAll(r => (Container: r.Float(0, 600), Gap: r.Chance(0.3) ? r.Float(0, 20) : 0f, Items: r.List(1, 5, InvariantLayoutProperties.NextItem).ToArray()),
                c => Check(c.Container, c.Gap, c.Items), cases: 400);
        });

        // R14-FLEX: an item sized by its content had a flex base size clamped by its own min/max width, because the content was
        // measured through Compute, which clamps. CSS flexbox §9.2 step 3E clamps only the hypothetical main size. Chromium: in a
        // 300 px row, two grow 1 items around 20 px of content, one with min-width 100, are 150/150 (Gpx was 190/110).
        g.Test("flex-content-basis: an item sized by its content flexes from its unclamped content size, as CSS flexbox §9.7 says", () =>
            Prop.ForAll(r => (Container: r.Float(0, 600), Gap: r.Chance(0.3) ? r.Float(0, 20) : 0f, Items: r.List(1, 5, InvariantLayoutProperties.NextItem).ToArray()), c =>
            {
                var engine = new LayoutEngine();
                // Each item has an auto width and one child as wide as the item's Basis: its flex base size is that content width.
                var ids = c.Items.Select(i => engine.RequestLayout(new Style
                {
                    Display = Display.Flex, MinWidth = Length.Px(i.Min), MaxWidth = float.IsFinite(i.Max) ? Length.Px(i.Max) : Length.Auto,
                    FlexGrow = i.Grow, FlexShrink = i.Shrink, MarginLeft = Length.Px(i.Margin), Height = Length.Px(10),
                }, 16, [engine.RequestLayout(new Style { Width = Length.Px(i.Basis), Height = Length.Px(10), FlexShrink = 0 }, 16, [])])).ToArray();
                var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = Length.Px(c.Container), Height = Length.Px(40), GapX = Length.Px(c.Gap) }, 16, ids);
                engine.ComputeLayout(root, AvailableSize.MaxContent, 64);
                var want = InvariantLayoutProperties.SpecFlex(c.Container, c.Gap, c.Items);
                string what = InvariantLayoutProperties.Show(c.Container, c.Gap, c.Items) + $" (basis = content width): spec [{string.Join(", ", want)}]";
                for (int k = 0; k < ids.Length; k++)
                    Assert.Near(want[k], engine.LayoutBounds(ids[k]).Width, 0.05f, $"item {k}: " + what);
            }, cases: 300));

        // R13-INV2 counterexample: an item's used min main size was not floored at its padding + border, so a shrinking item got a
        // target below its padding; Compute floors the box at padding + border, and the next item was placed from the smaller target,
        // inside it. 60 px row, A (width 100, padding 20 + 20, min-width 0) and B (width 100, shrink 0): A was 0..40 and B 0..100.
        g.Test("flex-padding-floor: items keep their padding and border, never overlap, and match CSS flexbox §9.7 with that floor", () =>
            Prop.ForAll(r =>
            {
                var items = r.List(1, 4, InvariantLayoutProperties.NextItem).ToArray();
                var pad = items.Select(_ => r.Chance(0.6) ? r.Float(0, 30) : 0f).ToArray();
                return (Container: r.Float(0, 400), Gap: r.Chance(0.3) ? r.Float(0, 20) : 0f, Items: items, Pad: pad);
            }, c =>
            {
                var boxes = InvariantLayoutProperties.EngineFlexBoxes(c.Container, c.Gap, c.Items, c.Pad);
                var floored = c.Items.Select((it, k) => it with { Min = MathF.Max(it.Min, 2 * c.Pad[k]) }).ToArray();
                var want = InvariantLayoutProperties.SpecFlex(c.Container, c.Gap, floored, [.. c.Pad.Select(p => 2 * p)]);
                string what = InvariantLayoutProperties.Show(c.Container, c.Gap, c.Items) + $", padding [{string.Join(", ", c.Pad)}]: spec [{string.Join(", ", want)}], boxes [{string.Join(", ", boxes)}]";
                for (int k = 0; k < boxes.Length; k++)
                {
                    Assert.True(boxes[k].Width >= 2 * c.Pad[k] - 0.05f, $"item {k} below its padding: " + what);
                    Assert.Near(want[k], boxes[k].Width, 0.05f, $"item {k}: " + what);
                    if (k > 0) Assert.True(boxes[k].Left >= boxes[k - 1].Right + c.Gap + c.Items[k].Margin - 0.05f, $"item {k} starts inside item {k - 1}: " + what);
                }
            }, cases: 300));

        // R13-INV2 counterexample: flex factors near float.MaxValue overflowed the float factor sum (FlexGrow(3e38) on two items: the
        // sum is Inf, the share Inf / Inf = NaN) and gave NaN sizes. Shares depend only on the factors' ratios, so scaling every
        // factor down by 1e30 must give the same sizes.
        g.Test("flex-huge-factors: factors up to float.MaxValue give finite sizes equal to the same factors scaled down", () =>
            Prop.ForAll(r =>
            {
                var items = r.List(1, 4, InvariantLayoutProperties.NextItem).ToArray();
                for (int k = 0; k < items.Length; k++)
                    items[k] = items[k] with { Grow = r.Chance(0.3) ? float.MaxValue : r.Float(1, 3.4f) * 1e38f / r.Pick(1f, 1e4f, 1e8f), Shrink = r.Chance(0.3) ? float.MaxValue : r.Float(1, 3.4f) * 1e38f / r.Pick(1f, 1e4f, 1e8f) };
                return (Container: r.Float(0, 600), Gap: r.Chance(0.3) ? r.Float(0, 20) : 0f, Items: items);
            }, c =>
            {
                var huge = InvariantLayoutProperties.EngineFlex(c.Container, c.Gap, c.Items);
                var scaled = InvariantLayoutProperties.EngineFlex(c.Container, c.Gap, c.Items.Select(i => i with { Grow = i.Grow / 1e30f, Shrink = i.Shrink / 1e30f }).ToArray());
                string what = InvariantLayoutProperties.Show(c.Container, c.Gap, c.Items) + $": huge [{string.Join(", ", huge)}], scaled [{string.Join(", ", scaled)}]";
                for (int k = 0; k < huge.Length; k++)
                {
                    Assert.True(float.IsFinite(huge[k]), $"item {k} is not finite: " + what);
                    Assert.Near(scaled[k], huge[k], 0.05f, $"item {k}: " + what);
                }
            }, cases: 200));

        // R13-INV2 counterexample: with an indefinite size in an axis (auto height; auto width under max-content sizing), fr tracks
        // were sized from their content only and never redone against the container's min or max size (CSS Grid 1 §11.7), and auto
        // tracks did not stretch to a definite min size (§11.8). GridRows(3).MinH(300) with 10 px items gave three 10 px rows in a
        // 300 px grid; GridCols(2).MinW(300) with empty items gave two 0 px columns in a 300 px grid.
        g.Test("grid-min-max: with an indefinite size, fr tracks fill the min size and fit the max size, and auto tracks stretch to the min", () => Prop.ForAll(r => (
                Rows: r.Bool(), N: r.Int(1, 4), Kind: r.Chance(0.25) ? (GridTemplateMinSize?)null : r.Pick(GridTemplateMinSize.Zero, GridTemplateMinSize.MinContent, GridTemplateMinSize.MaxContent),
                Content: r.List(4, 4, x => x.Chance(0.2) ? 0f : x.Float(0, 120)).ToArray(), Gap: r.Chance(0.5) ? r.Float(0, 20) : 0f,
                Min: r.Chance(0.3) ? (float?)null : r.Float(0, 600), Max: r.Chance(0.5) ? (float?)null : r.Float(0, 600), Pad: r.Chance(0.3) ? r.Float(0, 10) : 0f),
            c =>
            {
                // One content item (fixed size in the axis) and one probe (stretched, reads the track) per track.
                var engine = new LayoutEngine();
                var kids = new List<LayoutId>();
                var probes = new LayoutId[c.N];
                for (int k = 0; k < c.N; k++)
                {
                    kids.Add(engine.RequestLayout(c.Rows ? new Style { Height = Length.Px(c.Content[k]), Width = Length.Px(10) } : new Style { Width = Length.Px(c.Content[k]), Height = Length.Px(10) }, 16, []));
                    kids.Add(probes[k] = engine.RequestLayout(c.Rows ? new Style { Width = Length.Px(10) } : new Style { Height = Length.Px(10) }, 16, []));
                }
                var template = c.Kind is { } kind ? new GridTemplate((ushort)c.N, kind) : (GridTemplate?)null;
                var style = new Style { Display = Display.Grid, PaddingTop = Length.Px(c.Pad), PaddingLeft = Length.Px(c.Pad) };
                if (c.Rows)
                {
                    // Columns: two of 10 px; rows: the tracks under test, filled row by row as content, probe.
                    style.GridCols = new GridTemplate(2); style.Width = Length.Px(20 + c.Pad); style.GapY = Length.Px(c.Gap);
                    style.GridRows = template;
                    if (c.Min is { } mn) style.MinHeight = Length.Px(mn);
                    if (c.Max is { } mx) style.MaxHeight = Length.Px(mx);
                }
                else
                {
                    // Columns under test: N of them, content in row 1 and probes in row 2.
                    style.GridCols = template ?? new GridTemplate(0); style.GapX = Length.Px(c.Gap);
                    if (c.Min is { } mn) style.MinWidth = Length.Px(mn);
                    if (c.Max is { } mx) style.MaxWidth = Length.Px(mx);
                }
                if (!c.Rows && template is null) return;   // implicit columns come from placement, not a template: rows cover auto tracks
                // Row-major placement: rows mode puts (content, probe) side by side; columns mode needs content first, then probes.
                IEnumerable<LayoutId> order = c.Rows ? kids : Enumerable.Range(0, c.N).Select(k => kids[2 * k]).Concat(probes);
                var root = engine.RequestLayout(style, 16, order);
                engine.ComputeLayout(root, AvailableSize.MaxContent, 64);

                // Oracle (CSS Grid 1 §11.7, §11.7.1, §11.8; auto tracks have no fr and are only stretched).
                float gaps = c.Gap * (c.N - 1), pad = c.Pad;
                float lo = MathF.Max(0, (c.Min ?? 0) - pad), hi = MathF.Max(0, (c.Max ?? float.PositiveInfinity) - pad);
                var content = c.Content.Take(c.N).ToArray();
                float[] want;
                if (c.Kind is not { } k2)
                {
                    want = content.ToArray();
                    float free = lo - gaps - want.Sum();
                    if (free > 0) for (int i = 0; i < want.Length; i++) want[i] += free / want.Length;
                }
                else
                {
                    var bases = content.Select(h => k2 == GridTemplateMinSize.Zero ? 0f : h).ToArray();
                    float SizeOfFr(float space)
                    {
                        var flexible = Enumerable.Range(0, c.N).ToList();
                        while (true)
                        {
                            float leftover = space - Enumerable.Range(0, c.N).Where(i => !flexible.Contains(i)).Sum(i => bases[i]);
                            float fr = flexible.Count == 0 ? 0 : MathF.Max(0, leftover / flexible.Count);
                            if (flexible.RemoveAll(i => bases[i] > fr) == 0) return fr;
                        }
                    }
                    float fr0 = content.Max();
                    float grid = bases.Sum(b => MathF.Max(b, fr0)) + gaps;
                    float used = grid < lo ? SizeOfFr(lo - gaps) : grid > hi ? SizeOfFr(hi - gaps) : fr0;
                    want = bases.Select(b => MathF.Max(b, used)).ToArray();
                }
                var got = probes.Select(id => c.Rows ? engine.LayoutBounds(id).Height : engine.LayoutBounds(id).Width).ToArray();
                string what = $"{(c.Rows ? "rows" : "columns")} {c.Kind?.ToString() ?? "auto"} x{c.N}, content [{string.Join(", ", content)}], gap {c.Gap}, pad {c.Pad}, min {c.Min}, max {c.Max}: want [{string.Join(", ", want)}], got [{string.Join(", ", got)}]";
                for (int i = 0; i < c.N; i++) Assert.Near(want[i], got[i], 0.05f, $"track {i}: " + what);
            }, cases: 300));

        // 59fef0a
        g.Test("layout-id: an id past the active pass range throws instead of reading a pooled node", () => Prop.ForAll(r => (
                First: r.Int(1, 30), Keep: r.Int(0, 30), Truncate: r.Bool()),
            c =>
            {
                var engine = new LayoutEngine();
                var ids = Enumerable.Range(0, c.First).Select(_ => engine.RequestLayout(new Style(), 16, [])).ToArray();
                int keep = Math.Min(c.Keep, c.First - 1);
                if (c.Truncate) engine.Truncate(keep);
                else
                {
                    engine.Clear();
                    for (int i = 0; i < keep; i++) engine.RequestLayout(new Style(), 16, []);
                }
                foreach (var stale in ids.Skip(keep))
                {
                    var error = Assert.Throws<ArgumentOutOfRangeException>(() => engine.LayoutBounds(stale));
                    Assert.Equal("id", error.ParamName);
                    Assert.Equal("id", Assert.Throws<ArgumentOutOfRangeException>(() => engine.ComputeLayout(stale, AvailableSize.MaxContent, 1)).ParamName);
                }
            }));

        // f5bade8
        g.Test("layout-id: an id issued by another engine is rejected and adds no node", () => Prop.ForAll(r => (
                Owner: r.Int(1, 12), Other: r.Int(1, 12), Pick: r.Int(0, 11)),
            c =>
            {
                var owner = new LayoutEngine();
                var other = new LayoutEngine();
                var ids = Enumerable.Range(0, c.Owner).Select(_ => owner.RequestLayout(new Style(), 16, [])).ToArray();
                for (int i = 0; i < c.Other; i++) other.RequestLayout(new Style(), 16, []);
                var foreign = ids[c.Pick % ids.Length];
                Assert.Null(other.StyleOf(foreign));
                // Exactly the foreign-id error: a range check's ArgumentOutOfRangeException is an ArgumentException too.
                static void Foreign(Action call)
                {
                    var error = Assert.Throws<ArgumentException>(call);
                    Assert.Equal(typeof(ArgumentException), error.GetType(), error.Message);
                    Assert.True(error.Message.Contains("different window", StringComparison.Ordinal), error.Message);
                }
                Foreign(() => other.LayoutBounds(foreign));
                Foreign(() => other.ComputeLayout(foreign, AvailableSize.MaxContent, 1));
                Foreign(() => other.RequestLayout(new Style(), 16, [foreign]));
                Assert.Equal(c.Other, other.NodeCount);
            }));

        // 94301a2
        g.Test("layout-pool: nodes dropped by a smaller frame or a truncate release their style, measure and reuse key", () => Prop.ForAll(r => (
                Frames: r.List(1, 4, x => (Nodes: x.Int(0, 12), PaintOnly: x.Int(0, 6))),
                Last: r.Int(0, 12)),
            c =>
            {
                var engine = new LayoutEngine();
                var dropped = new List<WeakReference<object>>();
                foreach (var (nodes, paintOnly) in c.Frames)
                {
                    engine.Clear();
                    dropped.AddRange(Frame(engine, nodes));
                    int count = engine.NodeCount;
                    for (int i = 0; i < paintOnly; i++) dropped.AddRange(Measured(engine));
                    engine.Truncate(count);
                }
                engine.Clear();
                var live = Frame(engine, c.Last);
                ForceCollection();
                Assert.Equal(0, dropped.Count(w => w.TryGetTarget(out _)), "payloads of nodes no longer in the layout");
                GC.KeepAlive(live);
            }, cases: 40));
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<WeakReference<object>> Frame(LayoutEngine engine, int nodes)
    {
        var refs = new List<WeakReference<object>>();
        var children = new LayoutId[nodes];
        for (int i = 0; i < nodes; i++)
        {
            refs.AddRange(Measured(engine));
            children[i] = new LayoutId(engine.NodeCount - 1);
        }
        var root = engine.RequestLayout(new Style { Display = Display.Flex }, 16, children);
        engine.ComputeLayout(root, AvailableSize.MaxContent, 1);
        return refs;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference<object>[] Measured(LayoutEngine engine)
    {
        var style = new Style();
        var payload = new byte[64];
        var reuseKey = new object();
        engine.RequestMeasuredLayout(style, 16, (_, _) => new Size(1, payload.Length), reuseKey);
        return [new(style), new(payload), new(reuseKey)];
    }

    static void ForceCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
