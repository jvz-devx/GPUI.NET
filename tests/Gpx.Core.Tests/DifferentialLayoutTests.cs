using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential: LayoutEngine keeps a frame's layout when the next frame requests the same tree (LayoutEngine.Reuse.cs), and keeps
// measure-cache entries and placements of clean subtrees in an incremental top-level pass. A long-lived engine laid out frame
// after frame of random edits must give the bounds a new engine gives for the same requests. Nodes are requested in a random
// order that only keeps children before their parent (a custom element may request its children in any order), so a parent can
// list the same number of children with different ids from one frame to the next.
static class DifferentialLayoutTests
{
    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        tests.Test("incremental layout: frames of random edits, request orders, rem, scale and space changes equal a fresh engine", () =>
            Prop.ForAll(g => (Tree: NewTree(g, 3), Edits: g.List(1, 12, g => g.List(0, 3, NextEdit)), Seed: g.NextULong()), c =>
            {
                var engine = new LayoutEngine();
                var root = c.Tree;
                var frame = new FrameArgs(16, 1, AvailableSize.Definite(new Size(300, 200)), false);
                var order = new Gen(c.Seed);
                for (int f = 0; f <= c.Edits.Count; f++)
                {
                    if (f > 0) foreach (var edit in c.Edits[f - 1]) (root, frame) = edit.Apply(root, frame);
                    ulong requestSeed = order.NextULong();
                    var kept = Lay(engine, root, frame, requestSeed);
                    var fresh = Lay(new LayoutEngine(), root, frame, requestSeed);
                    for (int i = 0; i < fresh.Count; i++)
                        if (!fresh[i].Equals(kept[i]))
                            Assert.Fail($"frame {f} ({frame}), node {i} of {fresh.Count}: fresh engine {fresh[i]}, kept engine {kept[i]}\n{Show(root, 0)}");
                }
            }, cases: 150));

        // Text leaves hand the engine the element itself (ILeafMeasure) and window requests store a MeasureFunc as given, with
        // the window and app beside it, instead of a closure per request. A kept engine whose leaves switch between the three
        // kinds from frame to frame (so a reused node changes kind) must give the bounds a fresh engine of closures gives.
        tests.Test("incremental layout: leaves measured through a closure, a MeasureFunc or an ILeafMeasure, switching per frame, equal a fresh engine", () =>
            Prop.ForAll(g => (Tree: NewTree(g, 3), Edits: g.List(1, 10, g => g.List(0, 3, NextEdit)), Seed: g.NextULong()), c =>
            {
                var engine = new LayoutEngine();
                var root = c.Tree;
                var frame = new FrameArgs(16, 1, AvailableSize.Definite(new Size(300, 200)), false);
                var order = new Gen(c.Seed);
                for (int f = 0; f <= c.Edits.Count; f++)
                {
                    if (f > 0) foreach (var edit in c.Edits[f - 1]) (root, frame) = edit.Apply(root, frame);
                    ulong requestSeed = order.NextULong(), kindSeed = order.NextULong();
                    var kept = Lay(engine, root, frame, requestSeed, kindSeed);
                    var fresh = Lay(new LayoutEngine(), root, frame, requestSeed);
                    for (int i = 0; i < fresh.Count; i++)
                        if (!fresh[i].Equals(kept[i]))
                            Assert.Fail($"frame {f} ({frame}), node {i} of {fresh.Count}: closures {fresh[i]}, mixed kinds {kept[i]}\n{Show(root, 0)}");
                }
            }, cases: 100));

        // The measure cache keys a node with a percentage min or max height by its parent's height. In a column flex container
        // with a definite height, an auto-height child's basis is measured with max-content available height, so the parent
        // height reaches the key only through that dimension: a clean child kept across frames must not return the size it had
        // under the old parent height.
        tests.Test("incremental layout: a percentage min- or max-height child of a column whose height changes equals a fresh engine", () =>
            Prop.ForAll(g => new HeightCase(g.List(2, 6, g => g.Pick(60f, 100f, 160f, 240f, 300f)), g.Bool(), g.Pick(0.25f, 0.5f, 0.75f),
                                            g.Pick(10f, 40f, 100f), g.NextULong()), c =>
            {
                var engine = new LayoutEngine();
                var content = new N { Style = new Style { Width = Length.Px(50), Height = Length.Px(c.Content), FlexShrink = 0 } };
                var child = new N { Style = new Style { Display = Display.Flex, FlexShrink = 0 }, Kids = [content] };
                if (c.Min) child.Style.MinHeight = Length.Fraction(c.Fraction); else child.Style.MaxHeight = Length.Fraction(c.Fraction);
                var sibling = new N { Style = new Style { Width = Length.Px(20), Height = Length.Px(20), FlexShrink = 0 } };
                var frame = new FrameArgs(16, 1, AvailableSize.Definite(new Size(300, 400)), false);
                var order = new Gen(c.Seed);
                foreach (float h in c.Heights)
                {
                    var root = new N { Style = new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, Width = Length.Px(200), Height = Length.Px(h) },
                                       Kids = [child, sibling] };
                    ulong requestSeed = order.NextULong();
                    var kept = Lay(engine, root, frame, requestSeed);
                    var fresh = Lay(new LayoutEngine(), root, frame, requestSeed);
                    for (int i = 0; i < fresh.Count; i++)
                        if (!fresh[i].Equals(kept[i]))
                            Assert.Fail($"parent height {h} after {string.Join(", ", c.Heights)}, node {i}: fresh engine {fresh[i]}, kept engine {kept[i]}");
                }
            }, cases: 100));
    });

    sealed record HeightCase(List<float> Heights, bool Min, float Fraction, float Content, ulong Seed)
    {
        public override string ToString() =>
            $"parent heights [{string.Join(", ", Heights)}], child {(Min ? "min" : "max")}-height {Fraction:P0}, content {Content}px, seed {Seed:x}";
    }

    // ---------------------------------------------------------------- tree model

    sealed class N
    {
        public Style Style = new();
        public List<N> Kids = [];
        public int Words = -1;        // >= 0: a measured leaf of this many words
        public int Seed;
        public bool Keyed;
    }

    readonly record struct FrameArgs(float Rem, float Scale, AvailableSize Available, bool SecondRoot);

    // Requests every node, children before parents, picking the next ready node at random; returns bounds in tree order.
    // With kindSeed, each measured leaf is requested at random as a closure, a MeasureFunc or an ILeafMeasure.
    static List<Bounds> Lay(LayoutEngine engine, N root, FrameArgs f, ulong seed, ulong? kindSeed = null)
    {
        engine.Clear();
        var g = new Gen(seed);
        var kinds = kindSeed is { } k ? new Gen(k) : null;
        var all = new List<N>();
        void Walk(N n) { all.Add(n); foreach (var k in n.Kids) Walk(k); }
        Walk(root);
        var ids = new Dictionary<N, LayoutId>(ReferenceEqualityComparer.Instance);
        var ready = all.Where(n => n.Kids.Count == 0).ToList();
        while (ready.Count > 0)
        {
            int pick = g.Int(0, ready.Count - 1);
            var n = ready[pick];
            ready.RemoveAt(pick);
            ids[n] = n.Words >= 0 ? RequestLeaf(engine, n, f.Rem, kinds?.Int(0, 2) ?? 0)
                : engine.RequestLayout(n.Style, f.Rem, n.Kids.Select(k => ids[k]).ToArray());
            foreach (var parent in all)
                if (parent.Kids.Contains(n) && !ids.ContainsKey(parent) && parent.Kids.All(ids.ContainsKey) && !ready.Contains(parent)) ready.Add(parent);
        }
        engine.ComputeLayout(ids[root], f.Available, f.Scale);
        // A list or a popover lays a subtree out again as its own root after the frame's top-level pass.
        if (f.SecondRoot && root.Kids.Count > 0) engine.ComputeLayout(ids[root.Kids[^1]], AvailableSize.Definite(new Size(80, 60)), f.Scale);
        return all.Select(n => engine.LayoutBounds(ids[n])).ToList();
    }

    static LayoutId RequestLeaf(LayoutEngine engine, N n, float rem, int kind)
    {
        var measure = Measure(n.Seed, n.Words);
        object? key = n.Keyed ? (n.Seed, n.Words) : null;
        return kind switch
        {
            1 => engine.RequestMeasuredLayout(n.Style, rem, (MeasureFunc)((known, avail, _, _) => measure(known, avail)), null!, null!, key),
            2 => engine.RequestMeasuredLayout(n.Style, rem, new Leaf(measure), null!, null!, key),
            _ => engine.RequestMeasuredLayout(n.Style, rem, measure, key),
        };
    }

    sealed class Leaf(Func<KnownSize, AvailableSize, Size> measure) : ILeafMeasure
    {
        public Size Measure(KnownSize known, AvailableSize available, Window window, App cx) => measure(known, available);
    }

    // Words of fixed widths wrapped greedily, pure in its arguments like a text measure.
    static Func<KnownSize, AvailableSize, Size> Measure(int seed, int words) => (known, avail) =>
    {
        float limit = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : avail.Width.Kind == AvailableSpaceKind.MinContent ? 0 : float.PositiveInfinity);
        float line = 0, widest = 0; int lines = 1;
        for (int i = 0; i < words; i++)
        {
            float w = 4 + (seed * 13 + i * 7) % 19 * 1.5f, add = line > 0 ? w + 3 : w;
            if (line > 0 && line + add > limit) { widest = MathF.Max(widest, line); lines++; line = w; }
            else line += add;
        }
        return new Size(known.Width ?? MathF.Max(widest, line), known.Height ?? lines * 10.5f);
    };

    static N NewTree(Gen g, int depth)
    {
        if (depth == 0 || g.Chance(0.3))
        {
            var leaf = g.Chance(0.5) ? new N { Words = g.Int(0, 8), Seed = g.Int(0, 99), Keyed = g.Chance(0.7) } : new N();
            for (int i = g.Int(0, 3); i > 0; i--) RandomStyle(g, leaf.Style);
            return leaf;
        }
        var box = new N { Style = new Style { Display = g.Pick(Display.Flex, Display.Flex, Display.Grid, Display.Block) } };
        for (int i = g.Int(0, 4); i > 0; i--) RandomStyle(g, box.Style);
        if (box.Style.Display == Display.None) box.Style.Display = Display.Flex;
        for (int i = g.Int(1, 4); i > 0; i--) box.Kids.Add(NewTree(g, depth - 1));
        return box;
    }

    static Length Len(Gen g) => g.Int(0, 6) switch
    {
        0 => Length.Auto,
        1 => Length.Px(g.Int(0, 80)),
        2 => Length.Px(g.Int(0, 160) / 4f + 0.3f),
        3 or 4 => Length.Rems(g.Int(0, 12) / 4f),
        5 => Length.Fraction(g.Int(0, 20) / 20f),
        _ => Length.Zero,
    };

    static void RandomStyle(Gen g, Style s)
    {
        switch (g.Int(0, 17))
        {
            case 0: s.Width = Len(g); break;
            case 1: s.Height = Len(g); break;
            case 2: s.MinWidth = Len(g); break;
            case 3: s.MaxWidth = g.Bool() ? Length.Auto : Len(g); break;
            case 4: s.PaddingLeft = s.PaddingTop = Len(g) is { IsAuto: false } p ? p : Length.Zero; break;
            case 5: s.GapX = s.GapY = Length.Rems(g.Int(0, 4) / 4f); break;
            case 6: s.FlexDirection = g.Pick(FlexDirection.Row, FlexDirection.Column, FlexDirection.RowReverse); break;
            case 7: s.FlexWrap = g.Pick(FlexWrap.NoWrap, FlexWrap.Wrap); break;
            case 8: s.FlexGrow = g.Pick(0f, 1f, 2f); break;
            case 9: s.FlexShrink = g.Pick(0f, 1f); break;
            case 10: s.FlexBasis = Len(g); break;
            case 11: s.AlignItems = g.Pick(AlignItems.Start, AlignItems.Center, AlignItems.Stretch, AlignItems.End); break;
            case 12: s.JustifyContent = g.Pick(JustifyContent.Start, JustifyContent.Center, JustifyContent.SpaceBetween); break;
            case 13: s.AspectRatio = g.Bool() ? null : g.Pick(0.5f, 1f, 2f); break;
            case 14: s.Position = Position.Absolute; s.InsetLeft = Len(g); s.InsetTop = Len(g); break;
            case 15: s.MarginLeft = Len(g); s.MarginTop = Length.Rems(g.Int(-2, 2) / 2f); break;
            case 16: s.GridCols = new GridTemplate((ushort)g.Int(1, 3)); break;
            default: s.Display = g.Pick(Display.Flex, Display.Block, Display.Grid, Display.None); break;
        }
    }

    // ---------------------------------------------------------------- edits

    abstract record EditOp
    {
        public abstract (N Root, FrameArgs Frame) Apply(N root, FrameArgs frame);
        // Nodes in tree order with their parent; the op's index picks one modulo the count.
        protected static List<(N Node, N? Parent)> Nodes(N root)
        {
            var all = new List<(N, N?)>();
            void Walk(N n, N? p) { all.Add((n, p)); foreach (var k in n.Kids) Walk(k, n); }
            Walk(root, null);
            return all;
        }
    }

    // Restyle replaces the node's Style with an edited copy (elements build new styles every frame).
    sealed record Restyle(int At, ulong Seed) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame)
        {
            var (node, _) = Nodes(root)[At % Nodes(root).Count];
            var style = node.Style.Clone();
            RandomStyle(new Gen(Seed), style);
            if (node == root && style.Display == Display.None) style.Display = Display.Flex;
            node.Style = style;
            return (root, frame);
        }
    }

    // Gives a node one definite side and the other auto, then sets or clears its aspect ratio: only then does the ratio decide
    // the auto side, so a change of the ratio alone must lay the node out again.
    sealed record AspectFlip(int At, bool Wide, float? Ratio) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame)
        {
            var (node, _) = Nodes(root)[At % Nodes(root).Count];
            var style = node.Style.Clone();
            if (Wide) { style.Width = Length.Px(40); style.Height = Length.Auto; }
            else { style.Height = Length.Px(30); style.Width = Length.Auto; }
            style.AspectRatio = Ratio;
            if (style.Display == Display.None) style.Display = Display.Flex;
            node.Style = style;
            return (root, frame);
        }
    }

    sealed record Remeasure(int At, int Seed, int Words) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame)
        {
            var leaves = Nodes(root).Where(x => x.Node.Words >= 0).ToList();
            if (leaves.Count > 0) { var n = leaves[At % leaves.Count].Node; n.Seed = Seed; n.Words = Words; }
            return (root, frame);
        }
    }

    sealed record Insert(int At, ulong Seed) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame)
        {
            var boxes = Nodes(root).Where(x => x.Node.Words < 0).ToList();
            if (boxes.Count == 0) return (root, frame);
            var box = boxes[At % boxes.Count].Node;
            box.Kids.Insert(At % (box.Kids.Count + 1), NewTree(new Gen(Seed), 1));
            return (root, frame);
        }
    }

    sealed record Remove(int At) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame)
        {
            var nodes = Nodes(root);
            if (nodes[At % nodes.Count] is (var n, { } p)) p.Kids.Remove(n);
            return (root, frame);
        }
    }

    sealed record Swap(int At, int A, int B) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame)
        {
            var boxes = Nodes(root).Where(x => x.Node.Kids.Count > 1).ToList();
            if (boxes.Count == 0) return (root, frame);
            var kids = boxes[At % boxes.Count].Node.Kids;
            int a = A % kids.Count, b = B % kids.Count;
            (kids[a], kids[b]) = (kids[b], kids[a]);
            return (root, frame);
        }
    }

    sealed record SetFrame(float Rem, float Scale, float W, float H, bool SecondRoot) : EditOp
    {
        public override (N, FrameArgs) Apply(N root, FrameArgs frame) =>
            (root, new FrameArgs(Rem, Scale, W < 0 ? AvailableSize.MaxContent : AvailableSize.Definite(new Size(W, H)), SecondRoot));
    }

    static EditOp NextEdit(Gen g) => g.Int(0, 14) switch
    {
        14 => new AspectFlip(g.Int(0, 999), g.Bool(), g.Chance(0.3) ? null : g.Pick(0.5f, 1f, 2f)),
        < 5 => new Restyle(g.Int(0, 999), g.NextULong()),
        5 => new Remeasure(g.Int(0, 999), g.Int(0, 99), g.Int(0, 8)),
        6 => new Insert(g.Int(0, 999), g.NextULong()),
        7 => new Remove(g.Int(0, 999)),
        8 => new Swap(g.Int(0, 999), g.Int(0, 9), g.Int(0, 9)),
        // Each frame argument alone, so a frame can differ from the last in nothing but rem or scale.
        9 => new SetFrame(g.Pick(12f, 16f, 20f), 1, 300, 200, false),
        10 => new SetFrame(16, g.Pick(1f, 1.25f, 2f), 300, 200, false),
        11 => new SetFrame(16, 1, 300, 200, true),
        _ => new SetFrame(g.Pick(12f, 16f), g.Pick(1f, 1.5f), g.Pick(-1f, 150.5f, 300f), g.Pick(100f, 200f), g.Bool()),
    };

    static string Show(N n, int depth) =>
        new string(' ', depth * 2) + (n.Words >= 0 ? $"text({n.Seed},{n.Words}{(n.Keyed ? ",keyed" : "")})" : $"box {n.Style.Display}")
        + $" w={n.Style.Width} h={n.Style.Height} pos={n.Style.Position}\n" + string.Concat(n.Kids.Select(k => Show(k, depth + 1)));
}
