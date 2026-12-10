using System.Runtime.CompilerServices;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>Property tests that pin bugs fixed in the layout engine. Each names its fixing commit.</summary>
static class RegressLayoutPropertyTests
{
    public static void Register(TestRegistry tests) => tests.Group("regress", g =>
    {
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
                Assert.Throws<ArgumentException>(() => other.LayoutBounds(foreign));
                Assert.Throws<ArgumentException>(() => other.ComputeLayout(foreign, AvailableSize.MaxContent, 1));
                Assert.Throws<ArgumentException>(() => other.RequestLayout(new Style(), 16, [foreign]));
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
