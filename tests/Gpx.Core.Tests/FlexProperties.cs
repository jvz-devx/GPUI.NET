using Gpx.Testing;

namespace Gpx.Core.Tests;

// Mutation testing (R11) found LayoutEngine.Flex's justify-content and align-content distribution, line breaking, cross alignment,
// margins, grow, shrink and min/max clamping (ResolveFlexible) reached by few tests: a third of its mutants survived. This property
// lays out random flex containers and compares every item's box with the CSS flexbox rules worked out directly: lines broken
// greedily on hypothetical sizes, flexible lengths resolved as in CSS flexbox 9.7 (grow, shrink scaled by the base size, factor sums
// below one, min and max violations freezing items), justify-content per line, align-content across lines and align-items inside
// a line. Every item has a definite min size, so the automatic minimum (min-content) stays out. Wrap-reverse and baseline alignment
// are left out.
static class FlexProperties
{
    sealed record Item(int Main, int Cross, bool AutoCross, float Grow, int MainMargin, int CrossStart, int CrossEnd, float Shrink, int Min, int? Max)
    {
        public float MaxMain => Max is { } m ? Math.Max(m, Min) : float.PositiveInfinity;
        public float Hypo => Math.Clamp(Main, Min, MaxMain);
    }

    static readonly JustifyContent[] Justify =
        [JustifyContent.Start, JustifyContent.End, JustifyContent.Center, JustifyContent.SpaceBetween, JustifyContent.SpaceAround,
         JustifyContent.SpaceEvenly, JustifyContent.FlexStart, JustifyContent.FlexEnd];
    static readonly JustifyContent[] Content = [.. Justify, JustifyContent.Stretch];
    static readonly AlignItems[] Align =
        [AlignItems.Start, AlignItems.End, AlignItems.Center, AlignItems.Stretch, AlignItems.FlexStart, AlignItems.FlexEnd];

    // (start, extra between) for distributing free space over n boxes, as justify-content and align-content do.
    static (float Start, float Between) Distribute(JustifyContent how, float free, int n) => how switch
    {
        JustifyContent.FlexEnd or JustifyContent.End => (free, 0),
        JustifyContent.Center => (free / 2, 0),
        JustifyContent.SpaceBetween when free > 0 && n > 1 => (0, free / (n - 1)),
        JustifyContent.SpaceAround when free > 0 && n > 0 => (free / n / 2, free / n),
        JustifyContent.SpaceEvenly when free > 0 => (free / (n + 1), free / (n + 1)),
        _ => (0, 0),
    };

    // CSS flexbox 9.7, written from the spec: the main sizes of one line's items (outer sizes add the margins on both sides).
    static float[] Resolve(List<Item> items, float avail, float gaps)
    {
        int n = items.Count;
        float Outer(int k, float size) => size + 2 * items[k].MainMargin;
        bool growing = gaps + Enumerable.Range(0, n).Sum(k => Outer(k, items[k].Hypo)) < avail;
        float Factor(int k) => growing ? items[k].Grow : items[k].Shrink;
        var target = items.Select(it => it.Hypo).ToArray();
        var frozen = Enumerable.Range(0, n).Select(k => Factor(k) == 0 || growing && items[k].Main > items[k].Hypo || !growing && items[k].Main < items[k].Hypo).ToArray();
        float Used() => gaps + Enumerable.Range(0, n).Sum(k => Outer(k, frozen[k] ? target[k] : items[k].Main));
        float initialFree = avail - Used();
        while (frozen.Contains(false))
        {
            var open = Enumerable.Range(0, n).Where(k => !frozen[k]).ToList();
            float free = avail - Used(), sumFactor = open.Sum(Factor), sumScaled = open.Sum(k => items[k].Shrink * items[k].Main);
            if (sumFactor < 1 && MathF.Abs(initialFree * sumFactor) < MathF.Abs(free)) free = initialFree * sumFactor;
            float violation = 0;
            var clampedUp = new HashSet<int>(); var clampedDown = new HashSet<int>();
            foreach (int k in open)
            {
                var it = items[k];
                float t = it.Main + (growing ? (sumFactor > 0 ? free * it.Grow / sumFactor : 0) : (sumScaled > 0 ? free * it.Shrink * it.Main / sumScaled : 0));
                float c = Math.Clamp(t, it.Min, it.MaxMain);
                if (c > t) clampedUp.Add(k); else if (c < t) clampedDown.Add(k);
                violation += c - t;
                target[k] = c;
            }
            foreach (int k in open)
                if (violation == 0 || violation > 0 && clampedUp.Contains(k) || violation < 0 && clampedDown.Contains(k)) frozen[k] = true;
        }
        return target;
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/flex: items in random containers land where line breaking, grow, justify-content, align-content and align-items put them", () =>
            Prop.ForAll(g => (Direction: g.Pick(FlexDirection.Row, FlexDirection.Column, FlexDirection.RowReverse, FlexDirection.ColumnReverse),
                Wrap: g.Bool(), Justify: g.Pick(Justify), Content: g.Pick(Content), Align: g.Pick(Align),
                W: g.Pick(200, 137), H: g.Pick(160, 91), Pad: g.Pick(0, 4), Border: g.Pick(0, 2), GapMain: g.Pick(0, 3), GapCross: g.Pick(0, 5),
                Items: g.List(0, 8, g2 =>
                {
                    int main = g2.Int(5, 70);
                    return new Item(main, g2.Int(5, 40), g2.Chance(0.25), g2.Pick(0f, 0f, 1f, 2f, 0.25f), g2.Pick(0, 3), g2.Pick(0, 2, 5), g2.Pick(0, 2, 5),
                        g2.Pick(0f, 0f, 1f, 2f, 0.5f), g2.Pick(0, 0, main / 2, main + 6), g2.Pick<int?>(null, null, main + 8, main / 2 + 1));
                })), x =>
            {
                bool row = x.Direction is FlexDirection.Row or FlexDirection.RowReverse;
                bool reverse = x.Direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
                int inset = x.Pad + x.Border;
                float mainSize = (row ? x.W : x.H) - 2 * inset, crossSize = (row ? x.H : x.W) - 2 * inset;

                var engine = new LayoutEngine();
                var ids = new List<LayoutId>();
                foreach (var it in x.Items)
                {
                    var s = new Style { FlexShrink = it.Shrink, FlexGrow = it.Grow };
                    Length min = it.Min, max = it.Max is { } m ? m : Length.Auto;
                    if (row) (s.MinWidth, s.MaxWidth) = (min, max); else (s.MinHeight, s.MaxHeight) = (min, max);
                    Length cross = it.AutoCross ? Length.Auto : it.Cross;
                    (s.Width, s.Height) = row ? ((Length)it.Main, cross) : (cross, (Length)it.Main);
                    if (row) (s.MarginLeft, s.MarginRight, s.MarginTop, s.MarginBottom) = (it.MainMargin, it.MainMargin, it.CrossStart, it.CrossEnd);
                    else (s.MarginTop, s.MarginBottom, s.MarginLeft, s.MarginRight) = (it.MainMargin, it.MainMargin, it.CrossStart, it.CrossEnd);
                    ids.Add(engine.RequestLayout(s, 16, []));
                }
                var container = new Style
                {
                    Display = Display.Flex, FlexDirection = x.Direction, FlexWrap = x.Wrap ? FlexWrap.Wrap : FlexWrap.NoWrap,
                    JustifyContent = x.Justify, AlignContent = x.Content, AlignItems = x.Align, Width = x.W, Height = x.H,
                    PaddingTop = x.Pad, PaddingRight = x.Pad, PaddingBottom = x.Pad, PaddingLeft = x.Pad,
                    BorderTop = x.Border, BorderRight = x.Border, BorderBottom = x.Border, BorderLeft = x.Border,
                };
                (container.GapX, container.GapY) = row ? ((Length)x.GapMain, (Length)x.GapCross) : (x.GapCross, x.GapMain);
                var root = engine.RequestLayout(container, 16, ids);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 1);

                // Lines: greedy on outer main sizes; one line without wrap.
                var lines = new List<List<int>>();
                float lineUsed = 0;
                for (int i = 0; i < x.Items.Count; i++)
                {
                    float outer = x.Items[i].Hypo + 2 * x.Items[i].MainMargin;
                    if (lines.Count == 0 || x.Wrap && lines[^1].Count > 0 && lineUsed + x.GapMain + outer > mainSize) { lines.Add([]); lineUsed = -x.GapMain; }
                    lines[^1].Add(i);
                    lineUsed += x.GapMain + outer;
                }
                float OuterCross(int i) => (x.Items[i].AutoCross ? 0 : x.Items[i].Cross) + x.Items[i].CrossStart + x.Items[i].CrossEnd;
                var lineCross = lines.Select(l => !x.Wrap ? crossSize : l.Max(OuterCross)).ToArray();
                float crossStart = 0, crossBetween = x.GapCross;
                if (x.Wrap && lines.Count > 0)
                {
                    float crossFree = crossSize - lineCross.Sum() - x.GapCross * (lines.Count - 1);
                    if (x.Content == JustifyContent.Stretch && crossFree > 0) for (int l = 0; l < lines.Count; l++) lineCross[l] += crossFree / lines.Count;
                    var (cs, cb) = Distribute(x.Content, crossFree, lines.Count);
                    crossStart = cs; crossBetween += cb;
                }

                // Writing-mode Start and End name the physical edges, so in reverse directions they mean the flex end and start.
                var justify = x.Justify switch
                {
                    JustifyContent.Start => reverse ? JustifyContent.FlexEnd : JustifyContent.FlexStart,
                    JustifyContent.End => reverse ? JustifyContent.FlexStart : JustifyContent.FlexEnd,
                    var other => other,
                };
                float linePos = crossStart;
                for (int l = 0; l < lines.Count; l++)
                {
                    var line = lines[l];
                    var size = Resolve(line.Select(i => x.Items[i]).ToList(), mainSize, x.GapMain * (line.Count - 1));
                    float free = mainSize - x.GapMain * (line.Count - 1) - line.Select((i, k) => size[k] + 2 * x.Items[i].MainMargin).Sum();
                    // R14-FLEX: an overflowing space-around or space-evenly line falls back to safe center, which is the writing-mode
                    // Start (CSS Box Alignment 3 §5.3, and Chromium), so the flex end in reverse directions.
                    var how = free < 0 && justify is JustifyContent.SpaceAround or JustifyContent.SpaceEvenly ? (reverse ? JustifyContent.FlexEnd : JustifyContent.FlexStart) : justify;
                    var (start, between) = Distribute(how, free, line.Count);
                    float pos = start;
                    foreach (var (i, k) in line.Select((i, k) => (i, k)))
                    {
                        var it = x.Items[i];
                        pos += it.MainMargin;
                        float main = reverse ? mainSize - pos - size[k] : pos;
                        pos += size[k] + it.MainMargin + x.GapMain + between;

                        float cross = it.AutoCross && x.Align == AlignItems.Stretch ? lineCross[l] - it.CrossStart - it.CrossEnd : it.AutoCross ? 0 : it.Cross;
                        float outerCross = cross + it.CrossStart + it.CrossEnd;
                        float offset = x.Align switch
                        {
                            AlignItems.End or AlignItems.FlexEnd => lineCross[l] - outerCross,
                            AlignItems.Center => (lineCross[l] - outerCross) / 2,
                            _ => 0,
                        } + it.CrossStart;
                        var expected = row
                            ? new Bounds(inset + main, inset + linePos + offset, size[k], cross)
                            : new Bounds(inset + linePos + offset, inset + main, cross, size[k]);
                        var got = engine.LayoutBounds(ids[i]);
                        string at = $"item {i} of line {l} ({string.Join(",", line)}): expected {expected}, got {got}";
                        Assert.Near(expected.Left, got.Left, 1.01f, at);
                        Assert.Near(expected.Top, got.Top, 1.01f, at);
                        Assert.Near(expected.Width, got.Width, 1.01f, at);
                        Assert.Near(expected.Height, got.Height, 1.01f, at);
                    }
                    linePos += lineCross[l] + crossBetween;
                }
            }, cases: 600));

        t.Test("regress/flex resolve: small whole-pixel rows, where min and max violations of one pixel are common, match CSS flexbox 9.7", () =>
            Prop.ForAll(g => (W: g.Int(0, 80), Gap: g.Pick(0, 0, 1), Items: g.List(1, 4, g2 =>
                {
                    int main = g2.Int(0, 20);
                    return new Item(main, 10, false, g2.Pick(0f, 1f, 1f, 2f, 0.5f), g2.Pick(0, 0, 1), 0, 0, g2.Pick(0f, 1f, 1f, 2f, 0.5f),
                        Math.Max(0, g2.Pick(0, main - 1, main + 1, g2.Int(0, 30))), g2.Pick<int?>(null, main + 1, Math.Max(0, main - 1), g2.Int(0, 30)));
                })), x =>
            {
                var engine = new LayoutEngine();
                var ids = x.Items.Select(it => engine.RequestLayout(new Style
                {
                    Width = it.Main, Height = 10, FlexGrow = it.Grow, FlexShrink = it.Shrink, MinWidth = it.Min,
                    MaxWidth = it.Max is { } m ? m : Length.Auto, MarginLeft = it.MainMargin, MarginRight = it.MainMargin,
                }, 16, [])).ToArray();
                var root = engine.RequestLayout(new Style
                {
                    Display = Display.Flex, Width = x.W, Height = 10, GapX = x.Gap, AlignItems = AlignItems.Start,
                }, 16, ids);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 1);
                var size = Resolve(x.Items, x.W, x.Gap * (x.Items.Count - 1));
                float left = 0;
                for (int i = 0; i < ids.Length; i++)
                {
                    left += x.Items[i].MainMargin;
                    var got = engine.LayoutBounds(ids[i]);
                    string at = $"item {i}: expected left {left} width {size[i]} (sizes {string.Join(", ", size)}), got {got}";
                    Assert.Near(left, got.Left, 0.51f, at);
                    Assert.Near(left + size[i], got.Left + got.Width, 0.51f, at);
                    left += size[i] + x.Items[i].MainMargin + x.Gap;
                }
            }, cases: 3000));

        t.Test("regress/flex: an item frozen by its max size counts at that size in the initial free space, so grow factors below one still grow", () =>
        {
            // Hypothetical sizes 50 + 10 leave 40 px. B's base size (40) is above its max (10), so B is frozen at 10 from the start;
            // A's grow factor 0.5 takes half of the 40 px initial free space. Counting B at its base size made that 10 px and
            // A grew by 5 instead of 20.
            var engine = new LayoutEngine();
            var a = engine.RequestLayout(new Style { Width = 50, Height = 10, FlexGrow = 0.5f, FlexShrink = 0, MinWidth = 0 }, 16, []);
            var b = engine.RequestLayout(new Style { Width = 40, MaxWidth = 10, Height = 10, FlexGrow = 1, FlexShrink = 0, MinWidth = 0 }, 16, []);
            var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 100, Height = 10 }, 16, [a, b]);
            engine.ComputeLayout(root, AvailableSize.Definite(new Size(100, 10)), 1);
            Assert.Equal(new Bounds(0, 0, 70, 10), engine.LayoutBounds(a), "A");
            Assert.Equal(new Bounds(70, 0, 10, 10), engine.LayoutBounds(b), "B");
        });

        t.Test("regress/flex: only items clamped by their min freeze, so an item already at its min keeps its shrink factor", () =>
        {
            // 10 + 20 + 0 px in 20 px: P shrinks to 5, below its min of 8, and freezes there. Z (0 px) is at its min but was not
            // clamped, so it stays flexible and C's shrink factor 0.5 is not the only one left: C takes the whole remaining 8 px
            // overflow and ends at 12. Freezing Z as well left a factor sum below one and C at 15, overflowing the row by 3 px.
            var engine = new LayoutEngine();
            var p = engine.RequestLayout(new Style { Width = 10, MinWidth = 8, FlexShrink = 1, Height = 10 }, 16, []);
            var c = engine.RequestLayout(new Style { Width = 20, MinWidth = 0, FlexShrink = 0.5f, Height = 10 }, 16, []);
            var z = engine.RequestLayout(new Style { Width = 0, MinWidth = 0, FlexShrink = 1, Height = 10 }, 16, []);
            var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 20, Height = 10 }, 16, [p, c, z]);
            engine.ComputeLayout(root, AvailableSize.Definite(new Size(20, 10)), 1);
            Assert.Equal(new Bounds(0, 0, 8, 10), engine.LayoutBounds(p), "P");
            Assert.Equal(new Bounds(8, 0, 12, 10), engine.LayoutBounds(c), "C");
            Assert.Equal(new Bounds(20, 0, 0, 10), engine.LayoutBounds(z), "Z");
        });

        t.Test("regress/flex resolve: a pass whose open items all have no base size, and a slightly negative mixed violation, follow CSS 9.7", () =>
        {
            // Z (0 px, shrink 1) is the only flexible item in an overflowing row, so its scaled shrink factor sums to zero and it
            // keeps its 0 px instead of dividing by that sum.
            var engine = new LayoutEngine();
            var p = engine.RequestLayout(new Style { Width = 10, MinWidth = 0, FlexShrink = 0, Height = 10 }, 16, []);
            var z = engine.RequestLayout(new Style { Width = 0, MinWidth = 0, FlexShrink = 1, Height = 10 }, 16, []);
            var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 5, Height = 10 }, 16, [p, z]);
            engine.ComputeLayout(root, AvailableSize.Definite(new Size(5, 10)), 1);
            Assert.Equal(new Bounds(0, 0, 10, 10), engine.LayoutBounds(p), "P");
            Assert.Equal(new Bounds(10, 0, 0, 10), engine.LayoutBounds(z), "Z");

            // 40 px shared by A (max 10) and B (min 29.2): A is clamped down by 10 and B up by 9.2, a total of -0.8, so only A
            // freezes. B then takes the 30 px A leaves; freezing B at its min as well left it at 29.2.
            engine = new LayoutEngine();
            var a = engine.RequestLayout(new Style { Width = 0, MinWidth = 0, MaxWidth = 10, FlexGrow = 1, Height = 10 }, 16, []);
            var b = engine.RequestLayout(new Style { Width = 0, MinWidth = 29.2f, FlexGrow = 1, Height = 10 }, 16, []);
            root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 40, Height = 10 }, 16, [a, b]);
            engine.ComputeLayout(root, AvailableSize.Definite(new Size(40, 10)), 1);
            Assert.Equal(new Bounds(0, 0, 10, 10), engine.LayoutBounds(a), "A");
            Assert.Equal(new Bounds(10, 0, 30, 10), engine.LayoutBounds(b), "B");
        });

        t.Test("regress/layout: padding wider than the available space hands a measured child zero space, never negative", () =>
        {
            foreach (var direction in new[] { FlexDirection.Row, FlexDirection.Column })
            {
                var seen = new List<AvailableSize>();
                var engine = new LayoutEngine();
                var leaf = engine.RequestMeasuredLayout(new Style(), 16, (_, avail) => { seen.Add(avail); return new Size(5, 5); });
                var root = engine.RequestLayout(new Style
                {
                    Display = Display.Flex, FlexDirection = direction,
                    PaddingLeft = 15, PaddingRight = 15, PaddingTop = 15, PaddingBottom = 15,
                }, 16, [leaf]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(10, 10)), 1);
                var definite = seen.SelectMany(a => new[] { a.Width, a.Height }).Where(s => s.IsDefinite).ToList();
                string all = string.Join("; ", seen);
                Assert.True(definite.Any(s => s.Value == 0), $"{direction}: the content box (10 - 30 px) gives the measure zero space: {all}");
                Assert.True(definite.All(s => s.Value >= 0), $"{direction}: available space handed to the measure: {all}");
            }
        });
    }
}
