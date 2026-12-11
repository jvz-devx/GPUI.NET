using Gpx.Testing;

namespace Gpx.Core.Tests;

// Incremental layout: a frame whose tree differs from the previous one keeps the results of unchanged subtrees. Every frame here
// is laid out twice, on an engine that has seen the earlier frames and on a fresh engine, and the bounds must match exactly.
static class LayoutIncrementalTests
{
    sealed class N
    {
        public Style Style = new();
        public List<N> Kids = [];
        public Func<KnownSize, AvailableSize, Size>? Measure;
        public object? Key;
        public N? Alias;   // list an already requested node again instead of requesting a new one
        public LayoutId Id;
    }

    sealed class Frame
    {
        public N Root = new();
        public AvailableSize Available = AvailableSize.Definite(new Size(400, 300));
        public float Rem = 16, Scale = 1;
    }

    static LayoutId Request(LayoutEngine engine, N n, float rem, List<N> all)
    {
        if (n.Alias is { } alias) return alias.Id;
        all.Add(n);
        if (n.Measure is { } measure) return n.Id = engine.RequestMeasuredLayout(n.Style, rem, measure, n.Key);
        var kids = new LayoutId[n.Kids.Count];
        for (int index = 0; index < kids.Length; index++) kids[index] = Request(engine, n.Kids[index], rem, all);
        return n.Id = engine.RequestLayout(n.Style, rem, kids);
    }

    static List<N> Lay(LayoutEngine engine, Frame f)
    {
        engine.Clear();
        var all = new List<N>();
        engine.ComputeLayout(Request(engine, f.Root, f.Rem, all), f.Available, f.Scale);
        return all;
    }

    static List<Bounds> Bounds(LayoutEngine engine, List<N> all) => all.Select(n => engine.LayoutBounds(n.Id)).ToList();

    /// <summary>Lays the frame out on the long-lived engine and on a fresh one; the bounds must be identical.</summary>
    static void Same(LayoutEngine engine, Frame f, string what)
    {
        var kept = Bounds(engine, Lay(engine, f));
        var fresh = new LayoutEngine();
        Assert.SequenceEqual(Bounds(fresh, Lay(fresh, f)), kept, what);
    }

    static N Box(Style style, params N[] kids) => new() { Style = style, Kids = [.. kids] };
    static N Leaf(float w, float h) => new() { Style = new Style { Width = Length.Px(w), Height = Length.Px(h) } };
    static N Words(int seed, int words, bool keyed = true) =>
        new() { Measure = (k, a) => Text(seed, words, k, a), Key = keyed ? (seed, words) : null };

    // Words of fixed widths, wrapped greedily: pure in (seed, words, known, available) like a text measure.
    static Size Text(int seed, int words, KnownSize known, AvailableSize avail)
    {
        const float space = 3.5f, lineHeight = 9.5f;
        float maxWord = 0, total = 0;
        for (int i = 0; i < words; i++) { float w = Word(seed, i); maxWord = MathF.Max(maxWord, w); total += w + (i > 0 ? space : 0); }
        float? width = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : avail.Width.Kind == AvailableSpaceKind.MinContent ? maxWord : null);
        int lines = 1; float line = 0, widest = 0;
        if (width is not { } limit) widest = total;
        else
            for (int i = 0; i < words; i++)
            {
                float w = Word(seed, i), add = (line > 0 ? space : 0) + w;
                if (line > 0 && line + add > limit) { widest = MathF.Max(widest, line); lines++; line = w; }
                else line += add;
            }
        widest = MathF.Max(widest, line);
        return new Size(known.Width ?? widest, known.Height ?? lines * lineHeight);
    }

    static float Word(int seed, int i) => 3 + ((seed * 31 + i * 17) % 23) * 1.25f;

    static Style Row(float gap = 2) => new() { Display = Display.Flex, GapX = Length.Px(gap), GapY = Length.Px(gap) };
    static Style Col(float gap = 2) => new() { Display = Display.Flex, FlexDirection = FlexDirection.Column, GapX = Length.Px(gap), GapY = Length.Px(gap) };

    /// <summary>A content-sized column of rows, each with a growing cell, a wrapping text leaf and a fixed box.</summary>
    static Frame Sample()
    {
        var f = new Frame();
        var rows = new List<N>();
        for (int r = 0; r < 4; r++)
            rows.Add(Box(Row(), Box(new Style { Display = Display.Flex, FlexGrow = 1, PaddingLeft = Length.Px(2) }, Leaf(10 + r, 8), Leaf(6, 6)),
                Words(r * 7 + 1, 3 + r), Leaf(20, 10 + r)));
        f.Root = Box(Col(), [.. rows]);
        return f;
    }

    public static void Register(TestRegistry tests) => tests.Group("layout incremental", group =>
    {
        group.Test("randomized frames match a fresh engine (flex, grid, wrap, absolute, measured leaves)", () =>
        {
            for (int seed = 1; seed <= 60; seed++)
            {
                var r = new Random(seed);
                var engine = new LayoutEngine();
                var f = new Frame { Root = RandomTree(r, 4) };
                f.Root.Style.Display = Display.Flex;
                for (int frame = 0; frame < 14; frame++)
                {
                    if (frame > 0)
                        for (int m = r.Next(3); m > 0; m--) Mutate(r, f);
                    Same(engine, f, $"seed {seed} frame {frame}");
                }
            }
        });

        group.Test("a style change deep in the tree, then the original style again", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            var leaf = f.Root.Kids[2].Kids[0].Kids[0];
            var old = leaf.Style;
            leaf.Style = new Style { Width = Length.Px(31), Height = Length.Px(8) };
            Same(engine, f, "leaf wider");
            leaf.Style = old;
            Same(engine, f, "leaf back");
            Same(engine, f, "nothing changed");
        });

        group.Test("children inserted, removed and reordered", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            f.Root.Kids[1].Kids.Insert(1, Leaf(13, 4));
            Same(engine, f, "insert");
            f.Root.Kids[1].Kids.RemoveAt(0);
            Same(engine, f, "remove");
            (f.Root.Kids[0], f.Root.Kids[3]) = (f.Root.Kids[3], f.Root.Kids[0]);
            Same(engine, f, "reorder");
            f.Root.Kids.RemoveAt(2);
            Same(engine, f, "remove a row");
        });

        group.Test("a new reuse key measures the leaf again; a missing key always does", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            f.Root.Kids[0].Kids[1] = Words(99, 12);
            Same(engine, f, "new key, new size");
            f.Root.Kids[3].Kids[1] = Words(5, 2, keyed: false);
            Same(engine, f, "keyless");
            Same(engine, f, "keyless again");
        });

        group.Test("available space, rem and scale changes", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            f.Root.Kids[0].Style = new Style { Display = Display.Flex, PaddingLeft = Length.Rems(0.5f), Width = Length.Fraction(0.75f) };
            Same(engine, f, "first frame");
            f.Available = AvailableSize.Definite(new Size(260, 200));
            Same(engine, f, "narrower");
            f.Available = AvailableSize.MaxContent;
            Same(engine, f, "max-content");
            f.Available = AvailableSize.MinContent;
            Same(engine, f, "min-content");
            f.Available = AvailableSize.Definite(new Size(333.3f, 200));
            f.Rem = 20;
            Same(engine, f, "rem 20");
            f.Scale = 1.5f;
            Same(engine, f, "scale 1.5");
            f.Scale = 2;
            Same(engine, f, "scale 2");
        });

        group.Test("a parent size change moves percent, grow, shrink and absolute children", () =>
        {
            var engine = new LayoutEngine();
            var f = new Frame();
            var holder = Box(new Style { Display = Display.Flex, Width = Length.Px(200), Height = Length.Px(80), PaddingLeft = Length.Px(3) },
                Box(new Style { Width = Length.Fraction(0.25f), Height = Length.Fraction(0.5f) }, Leaf(4, 4)),
                Box(new Style { Display = Display.Flex, FlexGrow = 1 }, Leaf(5, 5)),
                Box(new Style { Display = Display.Flex, FlexBasis = Length.Px(90), FlexShrink = 2 }, Leaf(6, 6)),
                Box(new Style { Position = Position.Absolute, InsetRight = Length.Px(4), InsetBottom = Length.Px(2), Width = Length.Fraction(0.1f), Height = Length.Px(7) }));
            f.Root = Box(Col(), holder, Leaf(30, 10));
            Same(engine, f, "first frame");
            foreach (float width in new[] { 120f, 260f, 90.5f, 200f })
            {
                holder.Style = new Style { Display = Display.Flex, Width = Length.Px(width), Height = Length.Px(width / 2.5f), PaddingLeft = Length.Px(3) };
                Same(engine, f, $"holder {width}");
            }
            holder.Kids[1].Style = new Style { Display = Display.Flex, FlexGrow = 3 };
            Same(engine, f, "sibling grows more");
        });

        group.Test("display none hides a kept subtree and shows it again", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            var row = f.Root.Kids[1];
            var shown = row.Style;
            row.Style = new Style { Display = Display.None };
            Same(engine, f, "hidden");
            Same(engine, f, "still hidden");
            row.Style = shown;
            Same(engine, f, "shown again");
        });

        group.Test("a child listed by two parents", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            // Row 3's cell also lists a leaf of row 0's cell, so row 3's placement of it comes last. When only row 0's cell
            // changes, that leaf must not keep row 0's placement.
            var shared = f.Root.Kids[0].Kids[0].Kids[0];
            var other = f.Root.Kids[3].Kids[0];
            other.Kids.Add(new N { Alias = shared });
            Same(engine, f, "shared");
            for (int frame = 1; frame <= 3; frame++)
            {
                f.Root.Kids[0].Kids[0].Kids[1] = Leaf(6 + frame, 6);
                Same(engine, f, $"row 0 changes, frame {frame}");
            }
            other.Kids.RemoveAt(other.Kids.Count - 1);
            Same(engine, f, "not shared");
            f.Root.Kids[0].Kids[0].Kids[1] = Leaf(6, 6);
            Same(engine, f, "not shared, row 0 changes");
        });

        group.Test("a child laid out again as its own root", () =>
        {
            // After the frame's layout, a leaf inside row 1 is laid out again as a root, which moves it. In later frames only
            // row 3 changes height, so row 1 and its cells keep their inputs; the moved leaf must still be placed again.
            var engine = new LayoutEngine();
            var fresh = new LayoutEngine();
            var f = Sample();
            for (int frame = 0; frame < 5; frame++)
            {
                f.Root.Kids[3].Kids[2] = Leaf(20, 12 + frame);
                bool again = frame is 1 or 2;
                var kept = Lay(engine, f);
                if (again) engine.ComputeLayout(f.Root.Kids[1].Kids[0].Kids[0].Id, AvailableSize.Definite(new Size(70, 30)), f.Scale);
                var keptBounds = Bounds(engine, kept);
                var all = Lay(fresh, f);
                if (again) fresh.ComputeLayout(f.Root.Kids[1].Kids[0].Kids[0].Id, AvailableSize.Definite(new Size(70, 30)), f.Scale);
                Assert.SequenceEqual(Bounds(fresh, all), keptBounds, $"frame {frame}");
                fresh = new LayoutEngine();
            }
        });

        // R14-FLEX: the differential property found this (seed 0xb0ccf4cd877b0cf6, an absolutely positioned grid child).
        group.Test("the frame after a child was laid out again as its own root lays out again instead of reusing that frame's bounds", () =>
        {
            // Nothing changes between frames, so frame 2 asks for exactly the tree of frame 1, whose bounds the engine would
            // reuse. But after frame 1's layout a leaf was laid out again as a root, which moved it: reusing frame 1 would keep
            // the leaf there instead of where the tree puts it.
            var engine = new LayoutEngine();
            var f = Sample();
            for (int frame = 0; frame < 4; frame++)
            {
                bool again = frame == 1;
                var kept = Lay(engine, f);
                if (again) engine.ComputeLayout(f.Root.Kids[1].Kids[0].Kids[0].Id, AvailableSize.Definite(new Size(70, 30)), f.Scale);
                var keptBounds = Bounds(engine, kept);
                var fresh = new LayoutEngine();
                var all = Lay(fresh, f);
                if (again) fresh.ComputeLayout(f.Root.Kids[1].Kids[0].Kids[0].Id, AvailableSize.Definite(new Size(70, 30)), f.Scale);
                Assert.SequenceEqual(Bounds(fresh, all), keptBounds, $"frame {frame}");
            }
            Assert.True(engine.LastComputeReused, "frame 3 asks for frame 2's tree again and reuses it");
        });

        group.Test("a paint-only frame between full frames", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            engine.Truncate(engine.NodeCount);
            var popup = new List<N>();
            var popupRoot = Box(Col(), Words(3, 4), Leaf(8, 8));
            engine.ComputeLayout(Request(engine, popupRoot, f.Rem, popup), AvailableSize.Definite(new Size(60, 40)), f.Scale);
            Same(engine, f, "next full frame");
            f.Root.Kids[0].Kids[2] = Leaf(22, 9);
            Same(engine, f, "then a change");
        });

        group.Test("a measure that throws, then a normal frame", () =>
        {
            var engine = new LayoutEngine();
            var f = Sample();
            Same(engine, f, "first frame");
            var good = f.Root.Kids[2].Kids[1];
            f.Root.Kids[2].Kids[1] = new N { Measure = (_, _) => throw new InvalidOperationException("measure failed"), Key = "boom" };
            Assert.Throws<InvalidOperationException>(() => Lay(engine, f));
            f.Root.Kids[2].Kids[1] = good;
            Same(engine, f, "after the throw");
            Same(engine, f, "and again");
        });

        group.Test("unchanged measured leaves still get their placement call every frame", () =>
        {
            int keptCalls = 0, freshCalls = 0, placements = 0;
            bool counting = true;
            var leaf = new N
            {
                Measure = (k, a) =>
                {
                    if (counting) keptCalls++; else freshCalls++;
                    if (counting && k.Width is not null && k.Height is not null) placements++;
                    return Text(11, 6, k, a);
                },
                Key = "words",
            };
            var f = new Frame();
            var sibling = Leaf(30, 10);
            f.Root = Box(new Style { Display = Display.Flex, AlignItems = AlignItems.Start },
                Box(new Style { Display = Display.Flex, Width = Length.Px(60) }, leaf), sibling);
            var engine = new LayoutEngine();
            for (int frame = 0; frame < 6; frame++)
            {
                sibling.Style = new Style { Width = Length.Px(30), Height = Length.Px(10 + frame) };
                int before = placements;
                counting = true;
                var kept = Bounds(engine, Lay(engine, f));
                Assert.Equal(before + 1, placements, $"frame {frame}: one placement call");
                counting = false;
                var fresh = new LayoutEngine();
                Assert.SequenceEqual(Bounds(fresh, Lay(fresh, f)), kept, $"frame {frame}");
            }
            Assert.True(keptCalls < freshCalls, $"kept measure results are reused across frames ({keptCalls} calls, a fresh engine made {freshCalls})");
        });

        group.Test("the frame after an engine's first pass, cleared or not, measures as little as later frames", () =>
        {
            int calls = 0;
            var leaf = new N { Measure = (k, a) => { calls++; return Text(11, 6, k, a); }, Key = "words" };
            var sibling = Leaf(30, 10);
            var f = new Frame();
            f.Root = Box(new Style { Display = Display.Flex, AlignItems = AlignItems.Start },
                Box(new Style { Display = Display.Flex, Width = Length.Px(60) }, leaf), sibling);
            foreach (bool clearFirst in new[] { false, true })
            {
                var engine = new LayoutEngine();
                var counts = new int[4];
                for (int frame = 0; frame < counts.Length; frame++)
                {
                    sibling.Style = new Style { Width = Length.Px(30), Height = Length.Px(10 + frame) };
                    calls = 0;
                    if (frame == 0 && !clearFirst) engine.ComputeLayout(Request(engine, f.Root, f.Rem, []), f.Available, f.Scale);
                    else Lay(engine, f);
                    counts[frame] = calls;
                }
                Assert.Equal(counts[3], counts[1], $"cleared first: {clearFirst}; measure calls per frame: {string.Join(", ", counts)}");
            }
        });
    });

    static N RandomTree(Random r, int depth)
    {
        if (depth == 0 || r.Next(100) < (depth <= 1 ? 50 : 20))
        {
            var leaf = r.Next(10) switch
            {
                < 4 => Leaf(r.Next(4, 40), r.Next(4, 20)),
                < 8 => Words(r.Next(1000), 1 + r.Next(8)),
                _ => Words(r.Next(1000), 1 + r.Next(8), keyed: false),
            };
            if (leaf.Measure is null && r.Next(3) == 0) leaf.Style.Width = Length.Auto;
            if (r.Next(4) == 0) MutateStyle(r, leaf.Style, true);
            return leaf;
        }
        var box = new N { Style = new Style { Display = r.Next(10) switch { < 6 => Display.Flex, < 8 => Display.Grid, _ => Display.Block } } };
        for (int i = r.Next(4); i > 0; i--) MutateStyle(r, box.Style, false);
        if (box.Style.Display == Display.None) box.Style.Display = Display.Flex;
        for (int i = 1 + r.Next(4); i > 0; i--) box.Kids.Add(RandomTree(r, depth - 1));
        return box;
    }

    static void Mutate(Random r, Frame f)
    {
        var all = new List<(N Node, N? Parent)>();
        void Walk(N n, N? parent) { all.Add((n, parent)); foreach (var k in n.Kids) Walk(k, n); }
        Walk(f.Root, null);
        var (node, parent) = all[r.Next(all.Count)];
        switch (r.Next(100))
        {
            case < 55:
                var style = Copy(node.Style);
                MutateStyle(r, style, node.Kids.Count == 0);
                if (node == f.Root && style.Display == Display.None) style.Display = Display.Flex;
                node.Style = style;
                break;
            case < 65 when node.Measure is not null:
                var (seed, words) = (r.Next(1000), 1 + r.Next(8));
                node.Measure = (k, a) => Text(seed, words, k, a);
                node.Key = node.Key is null ? null : (seed, words);
                break;
            case < 72 when node.Measure is null:
                node.Kids.Insert(r.Next(node.Kids.Count + 1), RandomTree(r, 1));
                break;
            case < 78 when parent is not null:
                parent.Kids.Remove(node);
                break;
            case < 84 when node.Kids.Count > 1:
                int a = r.Next(node.Kids.Count), b = r.Next(node.Kids.Count);
                (node.Kids[a], node.Kids[b]) = (node.Kids[b], node.Kids[a]);
                break;
            case < 90:
                f.Available = r.Next(5) switch
                {
                    0 => AvailableSize.MaxContent,
                    1 => new AvailableSize(AvailableSpace.Definite(150 + r.Next(300)), AvailableSpace.MaxContent),
                    _ => AvailableSize.Definite(new Size(150 + r.Next(300) + 0.5f * r.Next(2), 100 + r.Next(250))),
                };
                break;
            case < 94:
                f.Rem = r.Next(2) == 0 ? 16 : 12 + r.Next(10);
                break;
            case < 97:
                f.Scale = r.Next(3) switch { 0 => 1, 1 => 2, _ => 1.25f };
                break;
        }
    }

    static Style Copy(Style s) => new()
    {
        Display = s.Display, OverflowX = s.OverflowX, OverflowY = s.OverflowY, Position = s.Position, InsetTop = s.InsetTop, InsetRight = s.InsetRight,
        InsetBottom = s.InsetBottom, InsetLeft = s.InsetLeft, Width = s.Width, Height = s.Height, MinWidth = s.MinWidth, MinHeight = s.MinHeight,
        MaxWidth = s.MaxWidth, MaxHeight = s.MaxHeight, AspectRatio = s.AspectRatio, MarginTop = s.MarginTop, MarginRight = s.MarginRight,
        MarginBottom = s.MarginBottom, MarginLeft = s.MarginLeft, PaddingTop = s.PaddingTop, PaddingRight = s.PaddingRight,
        PaddingBottom = s.PaddingBottom, PaddingLeft = s.PaddingLeft, BorderTop = s.BorderTop, BorderRight = s.BorderRight,
        BorderBottom = s.BorderBottom, BorderLeft = s.BorderLeft, AlignItems = s.AlignItems, AlignSelf = s.AlignSelf,
        JustifyContent = s.JustifyContent, AlignContent = s.AlignContent, GapX = s.GapX, GapY = s.GapY, FlexDirection = s.FlexDirection,
        FlexWrap = s.FlexWrap, FlexBasis = s.FlexBasis, FlexGrow = s.FlexGrow, FlexShrink = s.FlexShrink, ScrollbarWidth = s.ScrollbarWidth,
        GridCols = s.GridCols, GridRows = s.GridRows, GridLocation = s.GridLocation,
    };

    static Length Len(Random r, float max) => r.Next(8) switch
    {
        < 3 => Length.Px(r.Next((int)max)),
        3 => Length.Px(r.Next((int)max * 4) / 4f + 0.3f),
        4 => Length.Rems(r.Next(8) / 4f),
        5 => Length.Fraction(r.Next(21) / 20f),
        6 => Length.Zero,
        _ => Length.Auto,
    };

    static Length Small(Random r) => r.Next(6) switch { < 3 => Length.Zero, 3 => Length.Px(r.Next(6)), 4 => Length.Px(r.Next(20) / 4f), _ => Length.Fraction(r.Next(8) / 100f) };

    static T Pick<T>(Random r, params T[] items) => items[r.Next(items.Length)];

    static void MutateStyle(Random r, Style s, bool leaf)
    {
        switch (r.Next(24))
        {
            case 0: s.Display = leaf ? Pick(r, Display.Block, Display.Flex, Display.None) : Pick(r, Display.Flex, Display.Block, Display.Grid, Display.None); break;
            case 1: s.Width = Len(r, 160); break;
            case 2: s.Height = Len(r, 120); break;
            case 3: s.MinWidth = r.Next(2) == 0 ? Length.Auto : Len(r, 80); break;
            case 4: s.MaxWidth = r.Next(2) == 0 ? Length.Auto : Len(r, 200); break;
            case 5: s.MinHeight = r.Next(2) == 0 ? Length.Auto : Len(r, 60); break;
            case 6: s.MaxHeight = r.Next(2) == 0 ? Length.Auto : Len(r, 160); break;
            case 7: s.PaddingLeft = Small(r); s.PaddingTop = Small(r); s.PaddingRight = Small(r); break;
            case 8: s.MarginLeft = r.Next(5) == 0 ? Length.Auto : Small(r); s.MarginTop = Small(r); break;
            case 9: s.FlexGrow = Pick(r, 0f, 1f, 2f, 0.5f); break;
            case 10: s.FlexShrink = Pick(r, 1f, 0f, 2f); break;
            case 11: s.FlexBasis = r.Next(2) == 0 ? Length.Auto : Len(r, 100); break;
            case 12: s.FlexDirection = Pick(r, Enum.GetValues<FlexDirection>()); break;
            case 13: s.FlexWrap = Pick(r, FlexWrap.NoWrap, FlexWrap.Wrap, FlexWrap.WrapReverse); break;
            case 14: s.AlignItems = r.Next(4) == 0 ? null : Pick(r, AlignItems.Start, AlignItems.End, AlignItems.Center, AlignItems.Baseline, AlignItems.Stretch); break;
            case 15: s.JustifyContent = r.Next(4) == 0 ? null : Pick(r, Enum.GetValues<JustifyContent>()); break;
            case 16: s.AlignContent = r.Next(4) == 0 ? null : Pick(r, Enum.GetValues<JustifyContent>()); break;
            case 17: s.GapX = Small(r); s.GapY = Small(r); break;
            case 18:
                s.Position = r.Next(3) == 0 ? Position.Absolute : Position.Relative;
                s.InsetLeft = r.Next(2) == 0 ? Length.Auto : Len(r, 30); s.InsetBottom = r.Next(2) == 0 ? Length.Auto : Len(r, 30);
                break;
            case 19: s.AspectRatio = Pick<float?>(r, null, 1f, 1.5f, 0.75f); break;
            case 20: s.OverflowX = Pick(r, Overflow.Visible, Overflow.Hidden, Overflow.Scroll); s.ScrollbarWidth = r.Next(2) == 0 ? null : Length.Px(6); break;
            case 21: s.GridCols = r.Next(5) == 0 ? null : new GridTemplate((ushort)(1 + r.Next(4)), Pick(r, Enum.GetValues<GridTemplateMinSize>())); break;
            case 22: s.GridRows = r.Next(3) == 0 ? null : new GridTemplate((ushort)(1 + r.Next(3)), Pick(r, Enum.GetValues<GridTemplateMinSize>())); break;
            case 23:
                // Never a definite row with an auto column (sparse placement does not terminate on a full row).
                s.GridLocation = r.Next(3) switch
                {
                    0 => null,
                    1 => new GridLocation(new GridLine(GridPlacement.Line((short)(1 + r.Next(3))), GridPlacement.Auto), GridLine.Auto),
                    _ => new GridLocation(new GridLine(GridPlacement.Auto, GridPlacement.Span((ushort)(1 + r.Next(2)))), GridLine.Auto),
                };
                break;
        }
    }
}
