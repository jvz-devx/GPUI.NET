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
                // Multi-track items do not grow tracks (a documented limit of this grid), so boxes are compared only when every
                // item spans one column; then a shared cell would show as overlapping boxes.
                if (c.Items.Any(it => it.Span > 1)) return;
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
