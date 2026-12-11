using Gpx.Testing;

namespace Gpx.Core.Tests;

// Layout bugs the R14 review found against Chromium (axis 2), each pinned by a property that holds in CSS. The corpus in
// LayoutConformance/ checks the same behaviour case by case.
static class CssLayoutProperties
{
    static (LayoutEngine Engine, LayoutId Root, LayoutId[] Kids) Lay(Style container, Style[] items, float available = 2000)
    {
        var engine = new LayoutEngine();
        engine.Clear();
        var kids = items.Select(s => engine.RequestLayout(s, 16, Array.Empty<LayoutId>())).ToArray();
        var root = engine.RequestLayout(container, 16, kids);
        engine.ComputeLayout(root, AvailableSize.Definite(new Size(available, available)), 64);
        return (engine, root, kids);
    }

    static Length Margin(Gen g) => g.Chance(0.15) ? Length.Auto : Length.Px(g.Int(0, 15));

    sealed record ReverseCase(bool Row, bool Wrap, JustifyContent Justify, int Width, int Height, List<(int Main, int Cross, float Grow, float Shrink, Length Ms, Length Me, int Cs)> Items)
    {
        public override string ToString() =>
            $"{(Row ? "row" : "column")} {(Wrap ? "wrap" : "nowrap")} {Justify} {Width}x{Height} items " +
            string.Join(" ", Items.Select(i => $"[{i.Main}x{i.Cross} grow {i.Grow} shrink {i.Shrink} margins {i.Ms}/{i.Me} cross {i.Cs}]"));
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", tests =>
    {
        // R14-CORRECT (this commit)
        tests.Test("flex reverse: a row-reverse or column-reverse layout is the mirror of the forward one with each item's main margins swapped", () =>
            Prop.ForAll(g => new ReverseCase(g.Bool(), g.Bool(),
                    g.Pick(JustifyContent.FlexStart, JustifyContent.FlexEnd, JustifyContent.Center, JustifyContent.SpaceBetween, JustifyContent.SpaceAround, JustifyContent.SpaceEvenly),
                    g.Int(60, 400), g.Int(60, 400),
                    g.List(1, 5, g => (g.Int(0, 90), g.Int(0, 40), (float)g.Int(0, 2), (float)g.Int(0, 2), Margin(g), Margin(g), g.Int(0, 10)))),
                c =>
                {
                    Style Item((int Main, int Cross, float Grow, float Shrink, Length Ms, Length Me, int Cs) i, bool swap)
                    {
                        var (start, end) = swap ? (i.Me, i.Ms) : (i.Ms, i.Me);
                        var s = new Style { Display = Display.Flex, FlexGrow = i.Grow, FlexShrink = i.Shrink };
                        if (c.Row) { s.Width = i.Main; s.Height = i.Cross; s.MarginLeft = start; s.MarginRight = end; s.MarginTop = i.Cs; }
                        else { s.Height = i.Main; s.Width = i.Cross; s.MarginTop = start; s.MarginBottom = end; s.MarginLeft = i.Cs; }
                        return s;
                    }
                    Style Container(bool reverse) => new()
                    {
                        Display = Display.Flex, Width = c.Width, Height = c.Height, JustifyContent = c.Justify,
                        FlexWrap = c.Wrap ? FlexWrap.Wrap : FlexWrap.NoWrap,
                        FlexDirection = c.Row ? (reverse ? FlexDirection.RowReverse : FlexDirection.Row) : (reverse ? FlexDirection.ColumnReverse : FlexDirection.Column),
                    };
                    var reversed = Lay(Container(true), c.Items.Select(i => Item(i, false)).ToArray());
                    var forward = Lay(Container(false), c.Items.Select(i => Item(i, true)).ToArray());
                    for (int k = 0; k < c.Items.Count; k++)
                    {
                        var r = reversed.Engine.LayoutBounds(reversed.Kids[k]);
                        var f = forward.Engine.LayoutBounds(forward.Kids[k]);
                        var mirrored = c.Row ? new Bounds(c.Width - f.Left - f.Width, f.Top, f.Width, f.Height) : new Bounds(f.Left, c.Height - f.Top - f.Height, f.Width, f.Height);
                        Assert.Near(mirrored.Left, r.Left, 0.05f, $"item {k} left: forward {f}, reverse {r}");
                        Assert.Near(mirrored.Top, r.Top, 0.05f, $"item {k} top: forward {f}, reverse {r}");
                        Assert.Near(mirrored.Width, r.Width, 0.05f, $"item {k} width");
                        Assert.Near(mirrored.Height, r.Height, 0.05f, $"item {k} height");
                    }
                }));
    });
}
