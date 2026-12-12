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

    sealed record InsetCase(bool Vertical, bool Grid, int Size, int Padding, int Border, int? Start, int? End, int? Box, int? Min, int? Max, int? MarginStart, int? MarginEnd)
    {
        public override string ToString() =>
            $"{(Vertical ? "vertical" : "horizontal")} in a {(Grid ? "grid" : "flex")} {Size}px container, padding {Padding}, border {Border}; " +
            $"insets {Show(Start)}/{Show(End)}, size {Show(Box)}, min {Show(Min)}, max {Show(Max)}, margins {Show(MarginStart)}/{Show(MarginEnd)}";
        static string Show(int? v) => v is { } x ? $"{x}px" : "auto";
    }

    sealed record StaticCase(FlexDirection Direction, FlexWrap Wrap, JustifyContent? Justify, AlignItems? Items, AlignItems? Self,
        int Width, int Height, int Padding, int Border, int BoxW, int BoxH, int Ml, int Mt, int Mr, int Mb)
    {
        public override string ToString() =>
            $"{Direction} {Wrap} justify {Justify?.ToString() ?? "default"} align-items {Items?.ToString() ?? "default"} align-self {Self?.ToString() ?? "auto"} " +
            $"{Width}x{Height} padding {Padding} border {Border}, box {BoxW}x{BoxH} margins {Ml}/{Mt}/{Mr}/{Mb}";
    }

    public static void Register(TestRegistry tests) => tests.Group("regress", tests =>
    {
        // R14-CORRECT: main margins in reverse directions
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
                    // R14-FLEX: a line that overflows with space-around or space-evenly packs at the start edge in both directions
                    // (Chromium), so it is no mirror; the "space-around" property pins that case.
                    if (c.Justify is JustifyContent.SpaceAround or JustifyContent.SpaceEvenly)
                    {
                        float extent = c.Row ? c.Width : c.Height;
                        for (int k = 0; k < c.Items.Count; k++)
                        {
                            var f = forward.Engine.LayoutBounds(forward.Kids[k]);
                            float start = c.Row ? f.Left : f.Top, end = start + (c.Row ? f.Width : f.Height);
                            // The forward item's main margins are swapped: Me before it, Ms after it (auto ones are 0 on an overflowing line).
                            float before = c.Items[k].Me.IsAuto ? 0 : c.Items[k].Me.Value, after = c.Items[k].Ms.IsAuto ? 0 : c.Items[k].Ms.Value;
                            if (start - before < -0.05f || end + after > extent + 0.05f) return;
                        }
                    }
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
        // R14-CORRECT: absolutely positioned boxes
        tests.Test("absolute: insets, size, min/max and auto margins solve the way CSS 2.1 10.3.7 and 10.6.4 say", () =>
            Prop.ForAll(g =>
                {
                    int? Opt(int min, int max, double auto) => g.Chance(auto) ? null : g.Int(min, max);
                    return new InsetCase(g.Bool(), g.Bool(), g.Int(40, 300), g.Int(0, 12), g.Int(0, 6), Opt(-20, 120, 0.3), Opt(-20, 120, 0.3),
                        Opt(0, 260, 0.4), Opt(0, 150, 0.7), Opt(0, 150, 0.7), Opt(-10, 20, 0.4), Opt(-10, 20, 0.4));
                },
                c =>
                {
                    if (c.Start is null && c.End is null) return; // the static position has its own property
                    static Length L(int? v) => v is { } x ? Length.Px(x) : Length.Auto;
                    var box = new Style { Position = Position.Absolute };
                    var container = new Style { Display = c.Grid ? Display.Grid : Display.Flex, Width = c.Size, Height = c.Size };
                    container.PaddingLeft = container.PaddingTop = container.PaddingRight = container.PaddingBottom = c.Padding;
                    container.BorderLeft = container.BorderTop = container.BorderRight = container.BorderBottom = c.Border;
                    if (c.Vertical)
                    {
                        box.Width = 10; box.InsetLeft = 0;
                        box.InsetTop = L(c.Start); box.InsetBottom = L(c.End); box.Height = L(c.Box);
                        box.MinHeight = c.Min is { } mn ? Length.Px(mn) : Length.Auto; box.MaxHeight = c.Max is { } mx ? Length.Px(mx) : Length.Auto;
                        box.MarginTop = L(c.MarginStart); box.MarginBottom = L(c.MarginEnd);
                    }
                    else
                    {
                        box.Height = 10; box.InsetTop = 0;
                        box.InsetLeft = L(c.Start); box.InsetRight = L(c.End); box.Width = L(c.Box);
                        box.MinWidth = c.Min is { } mn ? Length.Px(mn) : Length.Auto; box.MaxWidth = c.Max is { } mx ? Length.Px(mx) : Length.Auto;
                        box.MarginLeft = L(c.MarginStart); box.MarginRight = L(c.MarginEnd);
                    }
                    // The model: the containing block is the padding box. An auto size between two insets fills them (auto margins
                    // count as 0, and it never goes below 0); otherwise an auto size shrinks to the empty content, 0. min/max
                    // clamp it, min winning. Auto margins share what is left only when the size is not auto (or min/max moved it):
                    // equally, except that horizontally a negative leftover leaves the start margin at 0.
                    float cb = c.Size - 2 * c.Border, ms = c.MarginStart ?? 0, me = c.MarginEnd ?? 0;
                    bool set = c.Box is not null;
                    float size = c.Box ?? (c.Start is { } s0 && c.End is { } e0 ? MathF.Max(0, cb - s0 - e0 - ms - me) : 0);
                    float clamped = MathF.Max(c.Min ?? 0, MathF.Min(size, c.Max ?? float.PositiveInfinity));
                    set |= clamped != size;
                    size = clamped;
                    if (set && c.Start is { } s1 && c.End is { } e1)
                    {
                        // Crossing insets collapse the interval to zero before sharing negative space.
                        float free = MathF.Max(0, cb - s1 - e1) - size - ms - me;
                        if (c.MarginStart is null && c.MarginEnd is null) ms = c.Vertical ? free / 2 : MathF.Max(0, free / 2);
                        else if (c.MarginStart is null) ms = free;
                    }
                    float at = c.Start is { } s2 ? c.Border + s2 + ms : c.Border + cb - c.End!.Value - size - me;
                    var laid = Lay(container, [box]);
                    var b = laid.Engine.LayoutBounds(laid.Kids[0]);
                    Assert.Near(at, c.Vertical ? b.Top : b.Left, 0.05f, $"position, box {b}");
                    Assert.Near(size, c.Vertical ? b.Height : b.Width, 0.05f, $"size, box {b}");
                }));
        tests.Test("absolute: explicit self alignment positions the margin box between vertical insets", () =>
            Prop.ForAll(g => (Height: g.Int(80, 320), Top: g.Int(0, 25), Bottom: g.Int(0, 25),
                Before: g.Int(0, 10), After: g.Int(0, 10), Content: g.Int(0, 360), Auto: g.Bool(),
                Align: g.Pick(AlignItems.Start, AlignItems.Center, AlignItems.End, AlignItems.FlexStart, AlignItems.FlexEnd),
                Direction: g.Pick(FlexDirection.Row, FlexDirection.ColumnReverse), Reverse: g.Bool()), x =>
            {
                var container = new Style { Width = 200, Height = x.Height, FlexDirection = x.Direction,
                    FlexWrap = x.Reverse ? FlexWrap.WrapReverse : FlexWrap.NoWrap, AlignItems = AlignItems.Stretch };
                var box = new Style { Position = Position.Absolute, InsetTop = x.Top, InsetBottom = x.Bottom,
                    AlignSelf = x.Align, Height = x.Auto ? Length.Auto : x.Content, MarginTop = x.Before, MarginBottom = x.After };
                var lay = Lay(container, [box]);
                var actual = lay.Engine.LayoutBounds(lay.Kids[0]);
                int height = x.Auto ? 0 : x.Content, outer = height + x.Before + x.After;
                // With definite insets the alignment is physical, even under wrap-reverse. Overflow first consumes
                // the inset space, then spills past the bottom edge if the box is taller than its container.
                float end = x.Height - x.Bottom - outer;
                float desired = x.Align switch
                {
                    AlignItems.Center => (x.Top + end) / 2,
                    AlignItems.End or AlignItems.FlexEnd => end,
                    _ => x.Top,
                };
                Assert.Near(height, actual.Height);
                Assert.Near(x.Before + Math.Clamp(desired, 0, Math.Max(0, x.Height - outer)), actual.Top);
            }));
        tests.Test("absolute: a box without insets in a flex container sits where it would as the container's only flex item", () =>
            Prop.ForAll(g =>
                {
                    int w = g.Int(20, 300), h = g.Int(20, 300), pad = g.Int(0, 10), border = g.Int(0, 5);
                    w = Math.Max(w, 2 * (pad + border));
                    h = Math.Max(h, 2 * (pad + border));
                    int ml = g.Int(0, 8), mt = g.Int(0, 8), mr = g.Int(0, 8), mb = g.Int(0, 8);
                    int innerW = w - 2 * (pad + border), innerH = h - 2 * (pad + border);
                    AlignItems? Align() => g.Chance(0.25) ? null : g.Pick(AlignItems.Start, AlignItems.End, AlignItems.Center, AlignItems.Stretch, AlignItems.FlexStart, AlignItems.FlexEnd);
                    return new StaticCase(g.Pick(FlexDirection.Row, FlexDirection.Column, FlexDirection.RowReverse, FlexDirection.ColumnReverse),
                        g.Pick(FlexWrap.NoWrap, FlexWrap.Wrap, FlexWrap.WrapReverse),
                        g.Chance(0.2) ? null : g.Pick(JustifyContent.Start, JustifyContent.End, JustifyContent.Center, JustifyContent.FlexStart, JustifyContent.FlexEnd,
                            JustifyContent.SpaceBetween, JustifyContent.SpaceAround, JustifyContent.SpaceEvenly),
                        Align(), g.Chance(0.5) ? null : Align(), w, h, pad, border,
                        g.Int(0, Math.Max(0, innerW - ml - mr)), g.Int(0, Math.Max(0, innerH - mt - mb)), ml, mt, mr, mb);
                },
                c =>
                {
                    // An overflowing in-flow item falls back to safe centering (the start) under space-around and space-evenly;
                    // the static position centers anyway (Chromium agrees with both; hand.json pins the absolute case).
                    bool row = c.Direction is FlexDirection.Row or FlexDirection.RowReverse;
                    float inset = 2 * (c.Padding + c.Border);
                    float mainFree = row ? c.Width - inset - c.BoxW - c.Ml - c.Mr : c.Height - inset - c.BoxH - c.Mt - c.Mb;
                    if (mainFree < 0 && c.Justify is JustifyContent.SpaceAround or JustifyContent.SpaceEvenly) return;
                    Style Container() => new()
                    {
                        Display = Display.Flex, FlexDirection = c.Direction, FlexWrap = c.Wrap, JustifyContent = c.Justify, AlignItems = c.Items,
                        AlignContent = JustifyContent.Stretch, Width = c.Width, Height = c.Height,
                        PaddingLeft = c.Padding, PaddingTop = c.Padding, PaddingRight = c.Padding, PaddingBottom = c.Padding,
                        BorderLeft = c.Border, BorderTop = c.Border, BorderRight = c.Border, BorderBottom = c.Border,
                    };
                    Style Box(bool absolute) => new()
                    {
                        Position = absolute ? Position.Absolute : Position.Relative, Width = c.BoxW, Height = c.BoxH, FlexShrink = 0, AlignSelf = c.Self,
                        MarginLeft = c.Ml, MarginTop = c.Mt, MarginRight = c.Mr, MarginBottom = c.Mb,
                    };
                    var abs = Lay(Container(), [Box(true)]);
                    var flow = Lay(Container(), [Box(false)]);
                    var a = abs.Engine.LayoutBounds(abs.Kids[0]);
                    var f = flow.Engine.LayoutBounds(flow.Kids[0]);
                    // A wrapping line can grow wider/taller than the content box just to fit the margins.
                    // Chrome aligns the absolute child against the content box, not that oversized line.
                    float crossFree = row ? c.Height - inset - c.BoxH - c.Mt - c.Mb : c.Width - inset - c.BoxW - c.Ml - c.Mr;
                    float left = f.Left, top = f.Top;
                    if (crossFree < 0 && c.Wrap != FlexWrap.NoWrap)
                    {
                        bool reversed = c.Wrap == FlexWrap.WrapReverse;
                        float offset = (c.Self ?? c.Items) switch
                        {
                            AlignItems.Center => crossFree / 2,
                            AlignItems.Start => 0,
                            AlignItems.End => crossFree,
                            AlignItems.FlexEnd => reversed ? 0 : crossFree,
                            _ => reversed ? crossFree : 0,
                        };
                        if (row) top = inset / 2 + c.Mt + offset; else left = inset / 2 + c.Ml + offset;
                    }
                    Assert.Near(left, a.Left, 0.05f, $"left: in flow {f}, absolute {a}");
                    Assert.Near(top, a.Top, 0.05f, $"top: in flow {f}, absolute {a}");
                    Assert.Near(f.Width, a.Width, 0.05f, "width");
                    Assert.Near(f.Height, a.Height, 0.05f, "height");
                }));

        // R14-CORRECT: aspect-ratio with both sizes auto
        tests.Test("aspect-ratio: a box with both sizes auto is as wide as its content and as tall as the ratio says, never shorter than its content; a column item's width then follows its height", () =>
            Prop.ForAll(g => (Ratio: g.Pick(0.25f, 0.5f, 1f, 4f / 3f, 2f, 3f), Where: g.Int(0, 2), ContentW: g.Int(1, 150), ContentH: g.Int(1, 150)),
                c =>
                {
                    var engine = new LayoutEngine();
                    var content = engine.RequestLayout(new Style { Width = c.ContentW, Height = c.ContentH, FlexShrink = 0 }, 16, []);
                    var box = new Style { Display = Display.Flex, AspectRatio = c.Ratio, FlexShrink = 0, AlignSelf = AlignItems.Start };
                    if (c.Where == 2) box.Position = Position.Absolute;
                    var id = engine.RequestLayout(box, 16, [content]);
                    // A row, a column, or (absolutely positioned) a row; all 1000 px square, so nothing constrains the box.
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = c.Where == 1 ? FlexDirection.Column : FlexDirection.Row,
                        Width = 1000, Height = 1000 }, 16, [id]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(1000, 1000)), 64);
                    var b = engine.LayoutBounds(id);
                    string where = c.Where switch { 0 => "row", 1 => "column", _ => "absolute" };
                    // The height is the ratio's, or the content's when that is taller. A column item's cross size (its width) is then
                    // worked out from its flexed height through the ratio (Chromium: 4/3 around 88x93 content is 124x93 in a column,
                    // 88x93 in a row or absolutely positioned).
                    float height = MathF.Max(c.ContentW / c.Ratio, c.ContentH), width = c.Where == 1 ? height * c.Ratio : c.ContentW;
                    Assert.Near(width, b.Width, 0.05f, $"{where}, ratio {c.Ratio}, content {c.ContentW}x{c.ContentH}: width of {b}");
                    Assert.Near(height, b.Height, 0.05f, $"{where}, ratio {c.Ratio}, content {c.ContentW}x{c.ContentH}: height of {b}");
                }));

        // R14-FLEX: overflowing space-around and space-evenly
        tests.Test("space-around: space-around and space-evenly share out free space, and pack at the start edge when the items or lines overflow, also in reverse directions and wrap-reverse", () =>
            Prop.ForAll(g => (Direction: g.Pick(FlexDirection.Row, FlexDirection.RowReverse, FlexDirection.Column, FlexDirection.ColumnReverse),
                    Wrap: g.Pick(FlexWrap.NoWrap, FlexWrap.Wrap, FlexWrap.WrapReverse), Evenly: g.Bool(), Main: g.Int(10, 200), Cross: g.Int(10, 200),
                    Sizes: g.List(1, 5, g => g.Int(5, 90))),
                c =>
                {
                    bool row = c.Direction is FlexDirection.Row or FlexDirection.RowReverse;
                    bool reverse = c.Direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
                    bool lines = c.Wrap != FlexWrap.NoWrap;
                    var spacing = c.Evenly ? JustifyContent.SpaceEvenly : JustifyContent.SpaceAround;
                    // Without wrapping the sizes are the items' main sizes on one line; with it each item fills the main size, so it
                    // has a line of its own, and the sizes are the lines' cross sizes.
                    var items = c.Sizes.Select(size => new Style
                    {
                        FlexShrink = 0,
                        Width = row ? (lines ? c.Main : size) : (lines ? size : 10),
                        Height = row ? (lines ? size : 10) : (lines ? c.Main : size),
                    }).ToArray();
                    var laid = Lay(new Style
                    {
                        Display = Display.Flex, FlexDirection = c.Direction, FlexWrap = c.Wrap, JustifyContent = spacing, AlignContent = spacing,
                        AlignItems = AlignItems.FlexStart, Width = row ? c.Main : c.Cross, Height = row ? c.Cross : c.Main,
                    }, items);
                    // CSS Box Alignment 3 §5.3: both fall back to safe center, which is the start edge (left or top) when the content
                    // overflows, also in reverse directions. Chromium: space-around 80 and 60 px items in a 100 px row put the 80 at 0
                    // and the 60 at 80; in row-reverse the 60 is at 0 and the 80 at 60, not mirrored to overflow on the left.
                    float extent = lines ? c.Cross : c.Main, free = extent - c.Sizes.Sum();
                    int n = c.Sizes.Count;
                    bool mirrored = lines ? c.Wrap == FlexWrap.WrapReverse : reverse;
                    // Positions run from the far edge when mirrored, so packing at the start edge there means starting at free.
                    float start = free < 0 ? (mirrored ? free : 0) : c.Evenly ? free / (n + 1) : free / n / 2, between = free < 0 ? 0 : c.Evenly ? free / (n + 1) : free / n;
                    float offset = start;
                    for (int k = 0; k < n; k++)
                    {
                        float expected = mirrored ? extent - offset - c.Sizes[k] : offset;
                        offset += c.Sizes[k] + between;
                        var b = laid.Engine.LayoutBounds(laid.Kids[k]);
                        float actual = lines == row ? b.Top : b.Left;
                        Assert.Near(expected, actual, 0.05f, $"{c.Direction} {c.Wrap} {spacing} {c.Main} main x {c.Cross} cross, sizes [{string.Join(", ", c.Sizes)}]: item {k} at {b}");
                    }
                }));

        // R14-FLEX: a percentage flex-basis in a column of indefinite height
        tests.Test("percentage basis: a percentage flex-basis is content while its column's height is being found, so the item's height property does not size that column", () =>
            Prop.ForAll(g => (Percent: g.Pick(0f, 0.25f, 0.5f, 1f), Height: g.Int(0, 150), Content: g.Int(0, 120), Column: g.Chance(0.3) ? g.Int(0, 200) : (int?)null, Block: g.Chance(0.2)),
                c =>
                {
                    var engine = new LayoutEngine();
                    var content = engine.RequestLayout(new Style { Width = 10, Height = c.Content, FlexShrink = 0 }, 16, []);
                    var item = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, Height = c.Height, FlexBasis = Length.Fraction(c.Percent), FlexShrink = 0 }, 16, [content]);
                    // A block container has no flex items: its child is as tall as its height property (the Flex1 helper sets 0%).
                    var column = c.Block ? new Style { Display = Display.Block } : new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, FlexShrink = 0 };
                    int? fixedHeight = c.Block ? null : c.Column;
                    if (fixedHeight is { } h) column.Height = h;
                    var col = engine.RequestLayout(column, 16, [item]);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, Width = 300, Height = 300 }, 16, [col]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS flexbox §7.2.3: while the auto-height column is measured, the percentage has nothing to resolve against and the
                    // item's base size is its content. The column's flexed height is then definite (§9.8), and the percentage
                    // resolves against it; the automatic minimum is the smaller of the height property and the content (§4.5).
                    // Chromium: height 120 with flex-basis 50% and no content in a content-sized column is 0 tall, and so is the column.
                    float columnHeight = c.Block ? c.Height : fixedHeight ?? c.Content;
                    float expected = c.Block ? c.Height : MathF.Max(c.Percent * columnHeight, MathF.Min(c.Height, c.Content));
                    var b = engine.LayoutBounds(item);
                    string what = $"flex-basis {c.Percent:P0}, height {c.Height}, content {c.Content}, {(c.Block ? "block" : "column")} height {fixedHeight?.ToString() ?? "auto"}";
                    Assert.Near(columnHeight, engine.LayoutBounds(col).Height, 0.05f, $"{what}: column {engine.LayoutBounds(col)}");
                    Assert.Near(expected, b.Height, 0.05f, $"{what}: item {b}");
                }));

        // R14-FLEX: percentage heights inside flex items whose height comes from their content
        tests.Test("percentage height: a percentage height inside a row item resolves only when the item's height is definite (set or stretched), else it acts as auto; a stretched child of such an item is definite", () =>
            Prop.ForAll(g => (Align: g.Pick(AlignItems.Start, AlignItems.Center, AlignItems.End, AlignItems.Stretch), Set: g.Chance(0.3) ? g.Int(10, 150) : (int?)null,
                    Percent: g.Pick(0.25f, 0.5f, 1f), Content: g.Int(0, 80), Height: g.Int(50, 300), Nested: g.Bool()),
                c =>
                {
                    var engine = new LayoutEngine();
                    var fixedKid = engine.RequestLayout(new Style { Width = 10, Height = c.Content, FlexShrink = 0 }, 16, []);
                    var pct = engine.RequestLayout(new Style { Width = 5, Height = Length.Fraction(c.Percent) }, 16, []);
                    // Nested: the percentage sits in an auto-height column that the item (a row) stretches.
                    var wrapper = c.Nested ? engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column }, 16, [pct]) : pct;
                    // The item stretches its children: a percentage height that does not resolve is still not auto, so no stretch.
                    var itemStyle = new Style { Display = Display.Flex, AlignItems = AlignItems.Stretch };
                    if (c.Set is { } set) itemStyle.Height = set;
                    var item = engine.RequestLayout(itemStyle, 16, [fixedKid, wrapper]);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = c.Align, Width = 300, Height = c.Height }, 16, [item]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS flexbox §9.4 step 11 and §9.8, CSS2 §10.5: an item's height is definite when set or stretched; otherwise a
                    // percentage height in it acts as auto (here 0). A child the item stretches is definite even so. Chromium: in an
                    // items-center row, height 100% next to a 40 px box is 0 tall, and 50% inside a stretched column is 20.
                    bool definite = c.Set is not null || c.Align == AlignItems.Stretch;
                    float itemHeight = c.Set ?? (c.Align == AlignItems.Stretch ? c.Height : c.Content);
                    float expected = definite || c.Nested ? c.Percent * itemHeight : 0;
                    var b = engine.LayoutBounds(pct);
                    string what = $"align-items {c.Align}, item height {c.Set?.ToString() ?? "auto"}, {c.Percent:P0} height{(c.Nested ? " in a stretched column" : "")}, content {c.Content}, row {c.Height}";
                    Assert.Near(itemHeight, engine.LayoutBounds(item).Height, 0.05f, $"{what}: item {engine.LayoutBounds(item)}");
                    Assert.Near(expected, b.Height, 0.05f, $"{what}: percentage child {b}");
                }));

        // R14-FLEX: the same for items of a column, and for a block's children
        tests.Test("percentage height: in a column an item's height is definite when the column's height or the item's flex-basis is; a block's auto-height child never is", () =>
            Prop.ForAll(g => (Column: g.Chance(0.5) ? g.Int(150, 250) : (int?)null, Basis: g.Chance(0.5) ? g.Int(40, 140) : (int?)null, Grow: g.Bool(),
                    Block: g.Chance(0.25), Percent: g.Pick(0.25f, 0.5f, 1f), Content: g.Int(0, 80)),
                c =>
                {
                    var engine = new LayoutEngine();
                    var fixedKid = engine.RequestLayout(new Style { Width = 10, Height = c.Content, FlexShrink = 0 }, 16, []);
                    var pct = engine.RequestLayout(new Style { Width = 5, Height = Length.Fraction(c.Percent) }, 16, []);
                    var itemStyle = new Style { Display = Display.Flex, AlignItems = AlignItems.FlexStart };
                    if (!c.Block) { if (c.Basis is { } basis) itemStyle.FlexBasis = basis; if (c.Grow) itemStyle.FlexGrow = 1; }
                    var item = engine.RequestLayout(itemStyle, 16, [fixedKid, pct]);
                    // A block parent always gets a set height here, so only the child's own auto height is in question.
                    var columnStyle = c.Block ? new Style { Display = Display.Block, Height = c.Column ?? 200 } : new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column };
                    if (!c.Block && c.Column is { } h) columnStyle.Height = h;
                    var column = engine.RequestLayout(columnStyle, 16, [item]);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = AlignItems.FlexStart, Width = 300, Height = 300 }, 16, [column]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS flexbox §9.8: a column item is definite when the column's height is (flexed or not) or its flex-basis is.
                    // Chromium: a row item over a 40 px box holds a 50% child of 0 in an auto-height column, 50 with flex-basis
                    // 100px, 20 in a 120 px column, and 60 when it grows there. CSS2 §10.5: a block's auto-height child is
                    // indefinite (not probed in Chromium: the conformance harness has no display: block).
                    float itemHeight = c.Block ? c.Content
                        : c.Column is { } ch && c.Grow ? ch
                        : MathF.Max(c.Basis ?? c.Content, c.Content);
                    bool definite = !c.Block && (c.Column is not null || c.Basis is not null);
                    float expected = definite ? c.Percent * itemHeight : 0;
                    string what = $"{(c.Block ? "block" : "column")} height {c.Column?.ToString() ?? "auto"}, item basis {c.Basis?.ToString() ?? "auto"}{(c.Grow ? " grow" : "")}, {c.Percent:P0} child, content {c.Content}";
                    Assert.Near(itemHeight, engine.LayoutBounds(item).Height, 0.05f, $"{what}: item {engine.LayoutBounds(item)}");
                    Assert.Near(expected, engine.LayoutBounds(pct).Height, 0.05f, $"{what}: percentage child {engine.LayoutBounds(pct)}");
                }));

        // R14-FLEX: a content-sized row's width from its items' contributions
        tests.Test("content-sized row: its width sums the items' max-content contributions, which a definite flex-basis caps when the item cannot grow and floors when it cannot shrink", () =>
            Prop.ForAll(g => (Items: g.List(1, 3, g => (Content: g.Int(0, 100), Basis: g.Chance(0.8) ? g.Int(0, 110) : (int?)null, Grow: g.Bool(), Shrink: g.Bool(), Margin: g.Int(0, 10), MinZero: g.Bool())),
                    Gap: g.Int(0, 8), InRow: g.Bool(), Wrap: g.Bool()),
                c =>
                {
                    var engine = new LayoutEngine();
                    var items = c.Items.Select(i =>
                    {
                        var content = engine.RequestLayout(new Style { Width = i.Content, Height = 10, FlexShrink = 0 }, 16, []);
                        var style = new Style { Display = Display.Flex, FlexGrow = i.Grow ? 1 : 0, FlexShrink = i.Shrink ? 1 : 0, MarginRight = i.Margin };
                        if (i.Basis is { } b) style.FlexBasis = b;
                        if (i.MinZero) style.MinWidth = 0;
                        return engine.RequestLayout(style, 16, [content]);
                    }).ToArray();
                    var row = engine.RequestLayout(new Style { Display = Display.Flex, GapX = c.Gap, FlexWrap = c.Wrap ? FlexWrap.Wrap : FlexWrap.NoWrap }, 16, items);
                    // In a column the row is fit-content wide (here its max-content width, which fits); in a row its max-content
                    // width is its flex base size.
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = c.InRow ? FlexDirection.Row : FlexDirection.Column,
                        AlignItems = AlignItems.FlexStart, Width = 400, Height = 300 }, 16, [row]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS flexbox §9.9.1: a contribution is the max-content size, capped at the flex base size when the item cannot
                    // grow and floored at it when it cannot shrink, then floored at the min-width (automatic: the content here). In a
                    // multi-line row the largest min-content contribution floors the sum. Chromium: a 50px child with
                    // basis 10 and min-width 0 contributes 10 next to a 90px sibling, but makes a 50px row alone.
                    float expected = c.Gap * (c.Items.Count - 1) + c.Items.Sum(i =>
                    {
                        float basis = i.Basis ?? i.Content, mc = i.Content;
                        if (!i.Grow) mc = MathF.Min(mc, basis);
                        if (!i.Shrink) mc = MathF.Max(mc, basis);
                        return MathF.Max(mc, i.MinZero ? 0 : i.Content) + i.Margin;
                    });
                    if (c.Wrap) expected = MathF.Max(expected, c.Items.Max(i => i.Content + i.Margin));
                    string what = $"{(c.InRow ? "row" : "column")} parent, {(c.Wrap ? "wrapping, " : "")}gap {c.Gap}, items [{string.Join(", ", c.Items.Select(i => $"content {i.Content} basis {i.Basis?.ToString() ?? "auto"}{(i.Grow ? " grow" : "")}{(i.Shrink ? "" : " no-shrink")}{(i.MinZero ? " min-width 0" : "")} margin {i.Margin}"))}]";
                    Assert.Near(expected, engine.LayoutBounds(row).Width, 0.05f, $"{what}: row {engine.LayoutBounds(row)}");
                }));

        // R14-FLEX C12: an auto-height column is as tall as its content, whatever height is available
        tests.Test("content-height column: a column without a definite height is as tall as its items, which keep their heights and one line, in a shorter row, absolutely positioned or as the root", () =>
            Prop.ForAll(g => (Items: g.List(1, 4, g => (Height: g.Int(0, 80), Shrink: g.Bool(), MinZero: g.Bool())),
                    Gap: g.Int(0, 8), Wrap: g.Bool(), Space: g.Int(0, 150), Context: g.Int(0, 2), Align: g.Int(0, 2)),
                c =>
                {
                    var engine = new LayoutEngine();
                    var items = c.Items.Select(i => engine.RequestLayout(new Style { Width = 10, Height = i.Height, FlexShrink = i.Shrink ? 1 : 0,
                        MinHeight = i.MinZero ? Length.Px(0) : Length.Auto }, 16, [])).ToArray();
                    var col = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, GapY = c.Gap,
                        FlexWrap = c.Wrap ? FlexWrap.Wrap : FlexWrap.NoWrap, Position = c.Context == 1 ? Position.Absolute : Position.Relative }, 16, items);
                    var align = c.Align switch { 0 => AlignItems.FlexStart, 1 => AlignItems.Center, _ => AlignItems.FlexEnd };
                    if (c.Context == 2) engine.ComputeLayout(col, AvailableSize.Definite(new Size(240, c.Space)), 64);
                    else
                    {
                        var parent = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = align, Width = 240, Height = c.Space }, 16, [col]);
                        engine.ComputeLayout(parent, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    }
                    // CSS2 §10.6.3 and flexbox §9.2/§9.3: the column's height is its content's; the available height neither shrinks
                    // its items nor breaks its lines (Chromium 159: two 80 px items in a 100 px row make a 160 px column).
                    string what = $"{(c.Context switch { 0 => $"in a {c.Space} px row ({align})", 1 => $"absolute in a {c.Space} px box", _ => $"root with {c.Space} px available" })}, " +
                        $"{(c.Wrap ? "wrapping, " : "")}gap {c.Gap}, items [{string.Join(", ", c.Items.Select(i => $"{i.Height}{(i.Shrink ? "" : " no-shrink")}{(i.MinZero ? " min-height 0" : "")}"))}]";
                    float expected = c.Gap * (c.Items.Count - 1) + c.Items.Sum(i => i.Height);
                    Assert.Near(expected, engine.LayoutBounds(col).Height, 0.05f, $"{what}: column {engine.LayoutBounds(col)}");
                    for (int k = 0; k < items.Length; k++)
                    {
                        var b = engine.LayoutBounds(items[k]);
                        Assert.Near(c.Items[k].Height, b.Height, 0.05f, $"{what}: item {k} {b}");
                        Assert.Near(engine.LayoutBounds(items[0]).Origin.X, b.Origin.X, 0.05f, $"{what}: item {k} left its line {b}");
                    }
                }));

        // R14-FLEX C12: max-height and min-height still bound a content-height column, and its items flex into the clamped height
        tests.Test("content-height column: max-height shrinks its items into the clamped height and min-height grows them (Chromium 159)", () =>
        {
            foreach (bool max in new[] { true, false })
            {
                var engine = new LayoutEngine();
                var items = (max ? new[] { 80, 80 } : new[] { 20 }).Select(h => engine.RequestLayout(new Style { Width = 10, Height = max ? h : Length.Auto,
                    MinHeight = 0, FlexBasis = max ? Length.Auto : Length.Px(h), FlexGrow = max ? 0 : 1 }, 16, [])).ToArray();
                var col = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    MaxHeight = max ? 100 : Length.Auto, MinHeight = max ? Length.Auto : 200 }, 16, items);
                var parent = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = AlignItems.FlexStart, Width = 240, Height = 300 }, 16, [col]);
                engine.ComputeLayout(parent, AvailableSize.Definite(new Size(2000, 2000)), 64);
                // Chromium: max-height 100 over two 80 px items makes a 100 px column of two 50 px items; min-height 200 grows a
                // 20 px flex-grow item to 200.
                string what = max ? "max-height 100, two 80 px items" : "min-height 200, one growing 20 px item";
                Assert.Near(max ? 100 : 200, engine.LayoutBounds(col).Height, 0.05f, $"{what}: column {engine.LayoutBounds(col)}");
                foreach (var it in items) Assert.Near(max ? 50 : 200, engine.LayoutBounds(it).Height, 0.05f, $"{what}: item {engine.LayoutBounds(it)}");
            }
        });

        tests.Test("content-height column: root and absolute items flex into a min or max height", () =>
            Prop.ForAll(g => (Height: g.Int(20, 200), Max: g.Bool(), Absolute: g.Bool(), Reverse: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var item = engine.RequestLayout(new Style { Height = c.Max ? c.Height * 2 : 1, MinHeight = 0, FlexGrow = 1 }, 16, []);
                var column = engine.RequestLayout(new Style { Display = Display.Flex,
                    FlexDirection = c.Reverse ? FlexDirection.ColumnReverse : FlexDirection.Column,
                    Position = c.Absolute ? Position.Absolute : Position.Relative,
                    MinHeight = c.Max ? Length.Auto : c.Height, MaxHeight = c.Max ? c.Height : Length.Auto }, 16, [item]);
                var root = c.Absolute ? engine.RequestLayout(new Style { Width = 400, Height = 400 }, 16, [column]) : column;
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near(c.Height, engine.LayoutBounds(column).Height);
                Assert.Near(c.Height, engine.LayoutBounds(item).Height);
                Assert.Near(engine.LayoutBounds(column).Top, engine.LayoutBounds(item).Top);
            }));

        tests.Test("fit-content row: wrapping keeps the available width between the widest item and the sum", () =>
            Prop.ForAll(g => (Item: g.Int(30, 120), Gap: g.Int(0, 10), Spare: g.Int(1, 25), Reverse: g.Bool(), Absolute: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                int available = c.Item + c.Spare;
                LayoutId Item() => engine.RequestLayout(new Style { Width = c.Item, Height = 10, FlexShrink = 0 }, 16, []);
                var first = Item(); var second = Item();
                var row = engine.RequestLayout(new Style { Display = Display.Flex, GapX = c.Gap, JustifyContent = JustifyContent.Center,
                    FlexWrap = c.Reverse ? FlexWrap.WrapReverse : FlexWrap.Wrap,
                    Position = c.Absolute ? Position.Absolute : Position.Relative }, 16, [first, second]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = available, Height = 100,
                    FlexDirection = FlexDirection.Column, AlignItems = AlignItems.Start }, 16, [row]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near(available, engine.LayoutBounds(row).Width);
                Assert.Near(20, engine.LayoutBounds(row).Height);
                Assert.Near(c.Spare / 2f, engine.LayoutBounds(first).Left);
                Assert.Near(c.Reverse ? 10 : 0, engine.LayoutBounds(first).Top);
            }));

        tests.Test("absolute: fit width extends from the static anchor to the opposite padding edge", () =>
            Prop.ForAll(g => (Left: g.Int(0, 40), Right: g.Int(0, 40), Align: g.Pick(JustifyContent.Start, JustifyContent.End, JustifyContent.Center),
                Reverse: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                // Three 100px words, one or two to a line in the available width.
                var item = engine.RequestMeasuredLayout(new Style { Position = Position.Absolute }, 16, (known, available) =>
                {
                    float limit = known.Width ?? (available.Width.IsDefinite ? available.Width.Value :
                        available.Width.Kind == AvailableSpaceKind.MinContent ? 0 : 300);
                    return limit >= 300 ? new Size(300, 10) : limit >= 200 ? new Size(200, 20) : new Size(100, 30);
                });
                var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 200, Height = 50,
                    FlexDirection = c.Reverse ? FlexDirection.RowReverse : FlexDirection.Row,
                    PaddingLeft = c.Left, PaddingRight = c.Right, JustifyContent = c.Align }, 16, [item]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                var b = engine.LayoutBounds(item);
                int spare = c.Align switch { JustifyContent.Start => c.Left, JustifyContent.End => c.Right, _ => Math.Abs(c.Left - c.Right) };
                Assert.Near(200 - spare, b.Width);
                Assert.Near(c.Align == JustifyContent.Start || c.Align == JustifyContent.Center && c.Left > c.Right ? spare : 0, b.Left);
            }));

        tests.Test("wrapping column: an overflowing sibling widens text on its line without changing the flex base height", () =>
            Prop.ForAll(g => (Word: g.Int(20, 60), Margin: g.Int(0, 10), Wrap: g.Bool(), SameLine: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                // Three indivisible words, one per line at the original width, two at the wider sibling's width.
                var text = engine.RequestMeasuredLayout(new Style { MarginLeft = c.Margin }, 16, (known, available) =>
                {
                    float width = known.Width ?? available.Width.AsDefinite ??
                        (available.Width.Kind == AvailableSpaceKind.MinContent ? 0 : 3 * c.Word);
                    return width >= 3 * c.Word ? new Size(3 * c.Word, 10) :
                        width >= 2 * c.Word ? new Size(2 * c.Word, 20) : new Size(c.Word, 30);
                });
                var wide = engine.RequestLayout(new Style { Width = 2 * c.Word + c.Margin, Height = 10, FlexShrink = 0 }, 16, []);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    FlexWrap = c.Wrap ? FlexWrap.Wrap : FlexWrap.NoWrap, AlignItems = AlignItems.Start,
                    Width = c.Word + c.Margin, Height = c.SameLine ? 40 : 30 }, 16, [text, wide]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near(c.Wrap && c.SameLine ? 2 * c.Word : c.Word, engine.LayoutBounds(text).Width);
                Assert.Near(30, engine.LayoutBounds(text).Height);
                Assert.Near(c.Wrap && !c.SameLine ? 0 : 30, engine.LayoutBounds(wide).Top);
            }));

        tests.Test("wrapping column: intrinsic lines use fixed heights but not percentage limits", () =>
            Prop.ForAll(g => (Unit: g.Int(8, 24), Percent: g.Bool(), Reverse: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                int u = c.Unit;
                LayoutId Item(int h) => engine.RequestLayout(new Style { Width = u, Height = h * u }, 16, []);
                var column = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    FlexWrap = c.Reverse ? FlexWrap.WrapReverse : FlexWrap.Wrap, FlexBasis = Length.Fraction(0.25f),
                    Height = c.Percent ? Length.Auto : 5 * u, MaxHeight = c.Percent ? Length.Fraction(1) : Length.Auto },
                    16, [Item(3), Item(3), Item(1)]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    Width = 200, Height = 5 * u }, 16, [column]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                // A fixed limit breaks after the first item. The percentage instead caps the unbroken 7u.
                Assert.Near((c.Percent ? 5 : 4) * u, engine.LayoutBounds(column).Height);
            }));

        tests.Test("aspect-ratio: an unresolved height and a transferred maximum bound a column item's content minimum", () =>
            Prop.ForAll(g => (Width: g.Int(20, 50), Ratio: g.Pick(0.5f, 1f, 2f), Percent: g.Bool(), Fixed: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var content = engine.RequestLayout(new Style { Width = c.Width, Height = 250 }, 16, []);
                var item = engine.RequestLayout(new Style { Display = Display.Flex, AspectRatio = c.Ratio,
                    Width = c.Fixed ? c.Width : Length.Auto, MaxWidth = 2 * c.Width,
                    Height = c.Percent ? Length.Fraction(0.5f) : Length.Auto }, 16, [content]);
                var column = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    Width = 300, AlignItems = AlignItems.Start }, 16, [item]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 400, Height = 400,
                    AlignItems = AlignItems.Start }, 16, [column]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near((c.Percent ? 1 : 2) * c.Width / c.Ratio, engine.LayoutBounds(item).Height);
            }));

        tests.Test("aspect-ratio: a nested row contributes its own height before a column flexes it", () =>
            Prop.ForAll(g => (Width: g.Int(15, 50), Height: g.Int(60, 120), Fixed: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var content = engine.RequestLayout(new Style { Width = c.Width }, 16, []);
                var square = engine.RequestLayout(new Style { Display = Display.Flex, AspectRatio = 1 }, 16, [content]);
                var row = engine.RequestLayout(new Style { Display = Display.Flex, MinHeight = c.Height,
                    Height = c.Fixed ? c.Height : Length.Auto, AlignSelf = AlignItems.Start }, 16, [square]);
                var column = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    FlexBasis = 0 }, 16, [row]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 300, Height = 200 }, 16, [column]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near(c.Fixed ? c.Height : c.Width, engine.LayoutBounds(column).Width);
                Assert.Near(c.Height, engine.LayoutBounds(square).Width);
            }));

        tests.Test("aspect-ratio: a stretched row retains measurements only for unchanged inline sizes", () =>
            Prop.ForAll(g => (Width: g.Int(10, 30), Height: g.Int(80, 140), Grow: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var item = engine.RequestLayout(new Style { Width = c.Width, MarginTop = Length.Fraction(0.25f),
                    FlexGrow = c.Grow ? 1 : 0 }, 16, []);
                var tall = engine.RequestLayout(new Style { Width = c.Width, Height = c.Height }, 16, []);
                var row = engine.RequestLayout(new Style { Display = Display.Flex }, 16, [item, tall]);
                var square = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    AspectRatio = 1 }, 16, [row]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    AlignItems = AlignItems.Start, Width = 200, Height = 200 }, 16, [square]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near(c.Height / 4f, engine.LayoutBounds(item).Top);
                Assert.Near(c.Height - (c.Grow ? c.Height : 2 * c.Width) / 4f, engine.LayoutBounds(item).Height);
            }));

        tests.Test("absolute: opposing insets select the sizing axis for a preferred ratio", () =>
            Prop.ForAll(g => (Width: g.Int(100, 160), Word: g.Int(40, 80), Both: g.Bool(), Fixed: g.Bool(), Stretch: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var word = engine.RequestLayout(new Style { Width = c.Word, FlexShrink = 0 }, 16, []);
                var box = engine.RequestLayout(new Style { Display = Display.Flex, Position = Position.Absolute,
                    AspectRatio = 1, Width = c.Fixed ? 20 : Length.Auto, InsetTop = 0, InsetBottom = 0,
                    AlignSelf = c.Stretch ? AlignItems.Stretch : null, InsetLeft = 0, InsetRight = c.Both ? 0 : Length.Auto }, 16, [word]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = c.Width, Height = 30 }, 16, [box]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                int width = c.Both && !c.Stretch ? (c.Fixed ? 20 : c.Width) : c.Word;
                Assert.Near(width, engine.LayoutBounds(box).Width);
                Assert.Near(c.Stretch ? 30 : width, engine.LayoutBounds(box).Height);
            }));

        tests.Test("aspect-ratio: content can raise a column's height without changing its children's percentage basis", () =>
            Prop.ForAll(g => (Width: g.Int(20, 150), Ratio: g.Pick(0.5f, 1f, 2f), Fraction: g.Pick(0.25f, 0.5f, 1f),
                Fixed: g.Int(10, 200), Absolute: g.Bool(), Clip: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var part = engine.RequestLayout(new Style { Height = Length.Fraction(c.Fraction), FlexShrink = 0 }, 16, []);
                var rest = engine.RequestLayout(new Style { Height = c.Fixed, FlexShrink = 0 }, 16, []);
                var column = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                    Width = c.Width, AspectRatio = c.Ratio, OverflowY = c.Clip ? Overflow.Hidden : Overflow.Visible,
                    Position = c.Absolute ? Position.Absolute : Position.Relative }, 16, [part, rest]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = AlignItems.Start,
                    Width = 400, Height = 600 }, 16, [column]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(600, 600)), 64);
                float preferred = c.Width / c.Ratio, portion = preferred * c.Fraction;
                Assert.Near(c.Clip ? preferred : MathF.Max(preferred, portion + c.Fixed), engine.LayoutBounds(column).Height);
                Assert.Near(portion, engine.LayoutBounds(part).Height);
                Assert.Near(portion, engine.LayoutBounds(rest).Top);
                Assert.Near(c.Fixed, engine.LayoutBounds(rest).Height);
            }));

        tests.Test("aspect-ratio: stretching to a content-height row does not feed its height back into the flex basis", () =>
            Prop.ForAll(g => (Height: g.Int(10, 80), Ratio: g.Pick(0.5f, 1f, 2f), Definite: g.Bool()), c =>
            {
                var engine = new LayoutEngine();
                var spacer = engine.RequestLayout(new Style { Width = 20, Height = c.Height }, 16, []);
                var item = engine.RequestLayout(new Style { AspectRatio = c.Ratio }, 16, []);
                var row = engine.RequestLayout(new Style { Display = Display.Flex,
                    Height = c.Definite ? c.Height : Length.Auto }, 16, [spacer, item]);
                var root = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = AlignItems.Start,
                    Width = 400, Height = 200 }, 16, [row]);
                engine.ComputeLayout(root, AvailableSize.Definite(new Size(400, 400)), 64);
                Assert.Near(c.Height, engine.LayoutBounds(item).Height);
                Assert.Near(c.Definite ? c.Height * c.Ratio : 0, engine.LayoutBounds(item).Width);
            }));

        // R14-FLEX C4b: percentages inside a box that fits its content resolve against the width it ends up with
        tests.Test("fit-content box: its children's percentage widths and margins count as zero for its width, then resolve against it, absolutely positioned or in a start-aligned column", () =>
            Prop.ForAll(g => (Items: g.List(1, 3, g => (Px: g.Chance(0.6) ? g.Int(0, 60) : (int?)null, Pct: g.Int(0, 100), MarginPct: g.Chance(0.5) ? g.Int(0, 50) : 0)),
                    Padding: g.Int(0, 10), Absolute: g.Bool()),
                c =>
                {
                    var engine = new LayoutEngine();
                    var items = c.Items.Select(i => engine.RequestLayout(new Style { Width = i.Px is { } px ? Length.Px(px) : Length.Fraction(i.Pct / 100f),
                        Height = 10, FlexShrink = 0, MarginLeft = Length.Fraction(i.MarginPct / 100f) }, 16, [])).ToArray();
                    var box = engine.RequestLayout(new Style { Display = Display.Flex, PaddingLeft = c.Padding, PaddingRight = c.Padding,
                        Position = c.Absolute ? Position.Absolute : Position.Relative }, 16, items);
                    var parent = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, AlignItems = AlignItems.FlexStart,
                        Width = 400, Height = 300 }, 16, [box]);
                    engine.ComputeLayout(parent, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS Sizing 3 §5.2.1: for the box's own width a percentage margin is zero and a percentage width is auto (no
                    // content: zero). Laid out at that width, both resolve against it (CSS2 §10.2, §8.3). Chromium: an absolutely
                    // positioned row around a margin-left 10% item with 20 px of text is 20 wide with the item at x 2; a width 10%
                    // item there is 5 wide inside a 50 px box.
                    float inner = c.Items.Sum(i => (float)(i.Px ?? 0));
                    string what = $"{(c.Absolute ? "absolute" : "in a start-aligned column")}, padding {c.Padding}, items [{string.Join(", ", c.Items.Select(i => $"{(i.Px is { } px ? $"{px}px" : $"{i.Pct}%")} margin-left {i.MarginPct}%"))}]";
                    var bb = engine.LayoutBounds(box);
                    Assert.Near(inner + 2 * c.Padding, bb.Size.Width, 0.05f, $"{what}: box {bb}");
                    float x = c.Padding;
                    for (int k = 0; k < items.Length; k++)
                    {
                        var i = c.Items[k];
                        float w = i.Px ?? i.Pct / 100f * inner, m = i.MarginPct / 100f * inner;
                        x += m;
                        var b = engine.LayoutBounds(items[k]);
                        Assert.Near(w, b.Size.Width, 0.05f, $"{what}: item {k} width {b}");
                        Assert.Near(bb.Origin.X + x, b.Origin.X, 0.05f, $"{what}: item {k} x {b}");
                        x += w;
                    }
                }));

        // R14-FLEX C3: an auto-width column's aspect-ratio items contribute their own width, not the one their flexed height gives
        tests.Test("aspect-ratio in an auto-width column: an item that flexes to its height adds nothing to the column's width, yet takes its own width from that height when aligned start",
            () => Prop.ForAll(g => (Ratio: g.Pick(0.5f, 1f, 2f), Basis: g.Chance(0.5) ? g.Int(0, 120) : (int?)null, Height: g.Int(40, 300), Sibling: g.Chance(0.5) ? g.Int(1, 80) : (int?)null,
                    Start: g.Bool(), Absolute: g.Bool()),
                c =>
                {
                    var engine = new LayoutEngine();
                    var item = engine.RequestLayout(new Style { AspectRatio = c.Ratio, FlexGrow = c.Basis is null ? 1 : 0, FlexShrink = 0,
                        FlexBasis = c.Basis is { } b0 ? Length.Px(b0) : Length.Auto }, 16, []);
                    LayoutId[] kids = c.Sibling is { } sw ? [item, engine.RequestLayout(new Style { Width = sw, Height = 20, FlexShrink = 0 }, 16, [])] : [item];
                    var column = new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, AlignItems = c.Start ? AlignItems.FlexStart : null };
                    if (c.Absolute) { column.Position = Position.Absolute; column.Height = c.Height; }
                    var col = engine.RequestLayout(column, 16, kids);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = 470, Height = c.Absolute ? 400 : c.Height }, 16, [col]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS flexbox §9.9.1: the column is as wide as its items' max-content contributions, and an aspect-ratio item with
                    // an auto height and no content contributes 0. Chromium: flex-grow 1 with aspect-ratio 1 in a 370 px tall auto-width
                    // column: column 0 wide, item 0x370 stretched or 370x370 aligned start; flex-basis 100px: 100x100 aligned start.
                    float colW = c.Sibling ?? 0;
                    // A sibling can give the column a width. Once stretched, the item's automatic
                    // minimum transfers that width back to height, even for an explicit zero basis.
                    float itemH = MathF.Max(c.Basis ?? c.Height - (c.Sibling is null ? 0 : 20), c.Start ? 0 : colW / c.Ratio);
                    string what = $"{(c.Absolute ? "absolute" : "row-stretched")} column {c.Height} tall{(c.Start ? " aligned start" : "")}, item ratio {c.Ratio} {(c.Basis is { } b1 ? $"basis {b1}" : "grow 1")}, sibling {c.Sibling}";
                    var cb = engine.LayoutBounds(col); var ib = engine.LayoutBounds(item);
                    Assert.Near(colW, cb.Width, 0.05f, $"{what}: column {cb}");
                    Assert.Near(itemH, ib.Height, 0.05f, $"{what}: item height {ib}");
                    Assert.Near(c.Start ? itemH * c.Ratio : colW, ib.Width, 0.05f, $"{what}: item width {ib}");
                }));

        // R14-FLEX C3: the size the ratio starts from is clamped first, and the border box is never below its padding + border
        tests.Test("aspect-ratio from a height: the height is clamped by min/max-height before the ratio converts it, never below padding + border, and the width is at least the content's min-content width when the height property is set",
            () => Prop.ForAll(g => (Ratio: g.Pick(0.5f, 1f, 2f), Height: g.Chance(0.6) ? g.Int(0, 80) : (int?)null, Min: g.Chance(0.3) ? g.Int(0, 60) : (int?)null,
                    Max: g.Chance(0.3) ? g.Int(0, 60) : (int?)null, Padding: g.Int(0, 20), Content: g.Chance(0.5) ? g.Int(1, 120) : (int?)null, Absolute: g.Bool()),
                c =>
                {
                    var engine = new LayoutEngine();
                    // Content only with a set height: with both sizes auto its height would count too.
                    int? content = c.Height is null ? null : c.Content;
                    LayoutId[] kids = content is { } cw ? [engine.RequestLayout(new Style { Width = cw, Height = 10, FlexShrink = 0 }, 16, [])] : [];
                    var style = new Style { Display = Display.Flex, AspectRatio = c.Ratio, PaddingTop = c.Padding, FlexShrink = 0 };
                    if (c.Height is { } h) style.Height = h;
                    if (c.Min is { } mn) style.MinHeight = mn;
                    if (c.Max is { } mx && (c.Min is null || mx >= c.Min)) style.MaxHeight = mx;
                    if (c.Absolute) style.Position = Position.Absolute;
                    var box = engine.RequestLayout(style, 16, kids);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, AlignItems = AlignItems.FlexStart,
                        Width = 400, Height = 300 }, 16, [box]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS Sizing 4 §5: Chromium: height 60 with max-height 0 and aspect-ratio 2 is 0x0; height 10 with min-height 40 is
                    // 80x40; padding-top 10 and aspect-ratio 2 is 20x10 with no height or with height 0; height 0 with aspect-ratio 0.5
                    // around a 60 px word is 60 wide.
                    float? max = style.MaxHeight.IsAuto ? null : c.Max;
                    float hEff = MathF.Max(Math.Clamp(c.Height ?? 0, c.Min ?? 0, max ?? float.PositiveInfinity), c.Padding);
                    float width = MathF.Max(hEff * c.Ratio, content ?? 0);
                    string what = $"{(c.Absolute ? "absolute" : "column item")} ratio {c.Ratio}, height {c.Height}, min {c.Min}, max {max}, padding-top {c.Padding}, content {content}";
                    var b = engine.LayoutBounds(box);
                    Assert.Near(width, b.Width, 0.05f, $"{what}: width of {b}");
                    Assert.Near(hEff, b.Height, 0.05f, $"{what}: height of {b}");
                }));

        // R14-FLEX C3: an absolutely positioned aspect-ratio box sized by a pair of insets
        tests.Test("aspect-ratio between insets: the inset size converts through the ratio, the other axis' min-height or content floors it, and the inset axis then follows the ratio",
            () => Prop.ForAll(g => (Ratio: g.Pick(0.5f, 1f, 2f), Vertical: g.Bool(), Space: g.Int(0, 200), Min: g.Chance(0.5) ? g.Int(1, 150) : (int?)null, Content: g.Chance(0.5) ? g.Int(1, 150) : (int?)null),
                c =>
                {
                    var engine = new LayoutEngine();
                    LayoutId[] kids = c.Vertical && c.Content is { } cw ? [engine.RequestLayout(new Style { Width = cw, Height = 0, FlexShrink = 0 }, 16, [])] : [];
                    var style = new Style { Display = Display.Flex, AspectRatio = c.Ratio, Position = Position.Absolute };
                    if (c.Vertical) { style.InsetTop = 10; style.InsetBottom = 10; }
                    else { style.InsetLeft = 10; style.InsetRight = 10; if (c.Min is { } mn) style.MinHeight = mn; }
                    var box = engine.RequestLayout(style, 16, kids);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, Width = c.Vertical ? 400 : c.Space + 20, Height = c.Vertical ? c.Space + 20 : 400 }, 16, [box]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    // CSS Sizing 4 §5. Chromium: top/bottom insets leaving 90 px, aspect-ratio 0.5 around a 50 px word: 50x100; left/right
                    // insets leaving 80 px, aspect-ratio 2, min-height 60: 120x60.
                    float width = c.Vertical ? MathF.Max(c.Space * c.Ratio, c.Content ?? 0) : MathF.Max(c.Space, (c.Min ?? 0) * c.Ratio);
                    string what = $"{(c.Vertical ? "top/bottom" : "left/right")} insets leaving {c.Space}, ratio {c.Ratio}, min-height {(c.Vertical ? null : c.Min)}, content {(c.Vertical ? c.Content : null)}";
                    var b = engine.LayoutBounds(box);
                    Assert.Near(width, b.Width, 0.05f, $"{what}: width of {b}");
                    Assert.Near(width / c.Ratio, b.Height, 0.05f, $"{what}: height of {b}");
                }));

        // R14-FLEX C3: the content size suggestion of an aspect-ratio item converts its other axis through the ratio
        tests.Test("aspect-ratio automatic minimum: a column item with flex-basis 0 is at least its min-content width converted, or its stretched width converted; max-height converted caps a row item that is not stretched",
            () => Prop.ForAll(g => (Ratio: g.Pick(0.5f, 1f, 2f), Mode: g.Int(0, 2), Size: g.Int(1, 150), Pct: g.Int(10, 100)),
                c =>
                {
                    var engine = new LayoutEngine();
                    LayoutId item; float width, height; string what;
                    if (c.Mode == 0)
                    {
                        // Chromium: flex-basis 0 with aspect-ratio 1 around a 50 px word, aligned start in a column: 50x50.
                        var word = engine.RequestLayout(new Style { Width = c.Size, Height = 10, FlexShrink = 0 }, 16, []);
                        item = engine.RequestLayout(new Style { Display = Display.Flex, AspectRatio = c.Ratio, FlexBasis = Length.Px(0) }, 16, [word]);
                        engine.ComputeLayout(engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, AlignItems = AlignItems.FlexStart,
                            Width = 400, Height = 300 }, 16, [item]), AvailableSize.Definite(new Size(2000, 2000)), 64);
                        height = MathF.Max(c.Size / c.Ratio, 10); width = height * c.Ratio;
                        what = $"basis 0 around {c.Size} px, ratio {c.Ratio}";
                    }
                    else if (c.Mode == 1)
                    {
                        // Chromium: height 75% with flex-basis 0 and aspect-ratio 2 in a 180x120 column: 180x90.
                        item = engine.RequestLayout(new Style { AspectRatio = c.Ratio, FlexBasis = Length.Px(0), Height = Length.Fraction(c.Pct / 100f) }, 16, []);
                        engine.ComputeLayout(engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column,
                            Width = c.Size, Height = 120 }, 16, [item]), AvailableSize.Definite(new Size(2000, 2000)), 64);
                        width = c.Size; height = MathF.Min(c.Pct / 100f * 120, c.Size / c.Ratio);
                        what = $"height {c.Pct}% basis 0 in a {c.Size}x120 column, ratio {c.Ratio}";
                    }
                    else
                    {
                        // Chromium: max-height 0 with aspect-ratio 0.5 around a 40 px word, aligned start in a row: 0x0.
                        var word = engine.RequestLayout(new Style { Width = c.Size, Height = 10, FlexShrink = 0 }, 16, []);
                        item = engine.RequestLayout(new Style { Display = Display.Flex, AspectRatio = c.Ratio, MaxHeight = 0 }, 16, [word]);
                        engine.ComputeLayout(engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = AlignItems.FlexStart, Width = 400, Height = 300 }, 16, [item]),
                            AvailableSize.Definite(new Size(2000, 2000)), 64);
                        width = 0; height = 0;
                        what = $"max-height 0 around {c.Size} px in a row, ratio {c.Ratio}";
                    }
                    var b = engine.LayoutBounds(item);
                    Assert.Near(width, b.Width, 0.05f, $"{what}: width of {b}");
                    Assert.Near(height, b.Height, 0.05f, $"{what}: height of {b}");
                }));

        // R14-FLEX: a leaf's max size never takes its border box below its padding + border
        tests.Test("leaf padding floor: a leaf whose max-width or max-height is below its padding + border is that big, in flow or absolutely positioned", () =>
            Prop.ForAll(g => (Max: g.Int(0, 30), Padding: g.Int(0, 20), Border: g.Int(0, 6), Content: g.Int(0, 40), Vertical: g.Bool(), Absolute: g.Bool(), Measured: g.Bool()),
                c =>
                {
                    var engine = new LayoutEngine();
                    var style = new Style { FlexShrink = 0 };
                    if (c.Absolute) style.Position = Position.Absolute;
                    if (c.Vertical) { style.Width = 10; style.MaxHeight = c.Max; style.PaddingBottom = c.Padding; style.BorderTop = c.Border; }
                    else { style.Height = 10; style.MaxWidth = c.Max; style.PaddingLeft = c.Padding; style.BorderRight = c.Border; }
                    var leaf = c.Measured
                        ? engine.RequestMeasuredLayout(style, 16, (known, avail) => new Size(c.Vertical ? 10 : c.Content, c.Vertical ? c.Content : 10))
                        : engine.RequestLayout(style, 16, []);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, AlignItems = AlignItems.FlexStart, FlexDirection = c.Vertical ? FlexDirection.Row : FlexDirection.Column, Width = 300, Height = 300 }, 16, [leaf]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    var b = engine.LayoutBounds(leaf);
                    // CSS Box Sizing: the border box is at least its padding + border. Chromium: max-height 0 with 10 px of padding,
                    // absolutely positioned or not, is 10 tall.
                    float content = c.Measured ? c.Content : 0;
                    float expected = MathF.Max(MathF.Min(content + c.Padding + c.Border, c.Max), c.Padding + c.Border);
                    string what = $"{(c.Absolute ? "absolute" : "in flow")} {(c.Measured ? "measured" : "empty")} leaf, max {(c.Vertical ? "height" : "width")} {c.Max}, padding {c.Padding}, border {c.Border}, content {c.Content}";
                    Assert.Near(expected, c.Vertical ? b.Height : b.Width, 0.05f, $"{what}: {b}");
                }));

        // R14-FLEX: the cross size an item is aligned by is never below its padding + border
        tests.Test("cross padding floor: an item whose cross size is smaller than its padding + border is that big, and is aligned and stretched as that big", () =>
            Prop.ForAll(g => (Row: g.Bool(), Align: g.Pick(AlignItems.Start, AlignItems.FlexStart, AlignItems.Center, AlignItems.End, AlignItems.FlexEnd, AlignItems.Stretch),
                    Set: g.Chance(0.6) ? g.Int(0, 20) : (int?)null, Padding: g.Int(0, 12), Border: g.Int(0, 6), Cross: g.Int(0, 60)),
                c =>
                {
                    var item = new Style { FlexShrink = 0 };
                    if (c.Row) { item.Width = 10; item.PaddingTop = c.Padding; item.BorderBottom = c.Border; if (c.Set is { } h) item.Height = h; }
                    else { item.Height = 10; item.PaddingLeft = c.Padding; item.BorderRight = c.Border; if (c.Set is { } w) item.Width = w; }
                    var laid = Lay(new Style
                    {
                        Display = Display.Flex, FlexDirection = c.Row ? FlexDirection.Row : FlexDirection.Column, AlignItems = c.Align,
                        Width = c.Row ? 100 : c.Cross, Height = c.Row ? c.Cross : 100,
                    }, [item]);
                    var b = laid.Engine.LayoutBounds(laid.Kids[0]);
                    // CSS Box Sizing: the border box is at least its padding + border, and alignment uses that box. Chromium: width 0
                    // with 10 px of padding centred in a 300 px column is 10 wide at x 145; height 0 with a 5 px bottom border at
                    // flex-end in 100 px is at y 95; stretched into a 0 px line with 6 px of padding it is 6 tall.
                    float floor = c.Padding + c.Border;
                    bool stretched = c.Align == AlignItems.Stretch && c.Set is null;
                    float size = MathF.Max(c.Set ?? (stretched ? c.Cross : 0), floor);
                    float position = c.Align switch
                    {
                        AlignItems.Center => (c.Cross - size) / 2,
                        AlignItems.End or AlignItems.FlexEnd => c.Cross - size,
                        _ => 0,
                    };
                    string what = $"{(c.Row ? "row" : "column")} align-items {c.Align}, cross {c.Cross}, item cross {c.Set?.ToString() ?? "auto"}, padding {c.Padding}, border {c.Border}";
                    Assert.Near(size, c.Row ? b.Height : b.Width, 0.05f, $"{what}: cross size of {b}");
                    Assert.Near(position, c.Row ? b.Top : b.Left, 0.05f, $"{what}: cross position of {b}");
                }));

        // R14-FLEX: the automatic minimum size of an aspect-ratio item, and a min-height transferred to the width
        tests.Test("aspect-ratio: an item with a definite cross size (set or stretched) is at least that size through the ratio and at least its content; a min-height carries through the ratio", () =>
            Prop.ForAll(g => (Ratio: g.Pick(0.25f, 0.5f, 1f, 4f / 3f, 2f, 3f), Where: g.Int(0, 2), Main: g.Int(10, 400), Cross: g.Int(10, 300),
                    Set: g.Chance(0.4) ? g.Int(0, 150) : (int?)null, ContentW: g.Int(0, 200), ContentH: g.Int(0, 200)),
                c =>
                {
                    bool row = c.Where != 1, absolute = c.Where == 2;
                    var engine = new LayoutEngine();
                    // The absolutely positioned box has an explicit min-height, so its height is the ratio's alone: content no taller.
                    var content = engine.RequestLayout(new Style { Width = c.ContentW, Height = absolute ? 0 : c.ContentH, FlexShrink = 0 }, 16, []);
                    var box = new Style { Display = Display.Flex, AspectRatio = c.Ratio };
                    if (absolute) { box.Position = Position.Absolute; box.MinHeight = c.Set ?? 0; }
                    else if (c.Set is { } set) { if (row) box.Height = set; else box.Width = set; }
                    var id = engine.RequestLayout(box, 16, [content]);
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = row ? FlexDirection.Row : FlexDirection.Column,
                        Width = row ? c.Main : c.Cross, Height = row ? c.Cross : c.Main }, 16, [id]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    var b = engine.LayoutBounds(id);
                    // Chromium: aspect-ratio 2 stretched to 100 px in a 150 px row is 200 wide; with 250 px wide content it is 250 wide
                    // (the content is the automatic minimum); height 40 around 30 px of content is 80 wide. A column converts the
                    // other way. An absolutely positioned box with min-height 40 and ratio 2 is 80x40, or 120x60 around 120 px.
                    float width, height;
                    if (absolute) { width = MathF.Max((c.Set ?? 0) * c.Ratio, c.ContentW); height = width / c.Ratio; }
                    else if (row) { height = c.Set ?? c.Cross; width = MathF.Max(height * c.Ratio, c.ContentW); }
                    else { width = c.Set ?? c.Cross; height = MathF.Max(width / c.Ratio, c.ContentH); }
                    string what = $"{(absolute ? "absolute" : row ? "row" : "column")}, ratio {c.Ratio}, container {c.Main} main x {c.Cross} cross, set {c.Set}, content {c.ContentW}x{c.ContentH}";
                    Assert.Near(width, b.Width, 0.05f, $"{what}: width of {b}");
                    Assert.Near(height, b.Height, 0.05f, $"{what}: height of {b}");
                }));

        // R14-FLEX: fit-content width of measured leaves
        tests.Test("fit-content: wrapping text with an auto width in an aligned column or absolutely positioned is min(max-content, max(min-content, available)) wide, its lines wrapped at that width", () =>
            Prop.ForAll(g => (Words: g.List(1, 6, g => g.Int(5, 80)), Width: g.Int(20, 300), Padding: g.Int(0, 12), Max: g.Chance(0.3) ? g.Int(20, 200) : (int?)null,
                    Where: g.Pick(AlignItems.Start, AlignItems.Center, AlignItems.End, AlignItems.Stretch)),
                c =>
                {
                    // Stretch here stands for an absolutely positioned leaf (a stretched column item has a known width instead).
                    bool absolute = c.Where == AlignItems.Stretch;
                    // Greedy lines of 10 px tall inline boxes, as the conformance corpus models text.
                    static (float Width, int Lines) Wrap(List<int> words, float limit)
                    {
                        float line = 0, widest = 0; int lines = 1;
                        foreach (var w in words)
                        {
                            if (line > 0 && line + w > limit + 0.001f) { widest = MathF.Max(widest, line); line = 0; lines++; }
                            line += w;
                        }
                        return (MathF.Max(widest, line), lines);
                    }
                    var engine = new LayoutEngine();
                    engine.Clear();
                    var text = new Style { Display = Display.Flex, PaddingLeft = c.Padding, MaxWidth = c.Max is { } m ? Length.Px(m) : Length.Auto };
                    if (absolute) text.Position = Position.Absolute;
                    var leaf = engine.RequestMeasuredLayout(text, 16, (known, avail) =>
                    {
                        float limit = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : avail.Width.Kind == AvailableSpaceKind.MinContent ? 0 : float.PositiveInfinity);
                        var (w, lines) = Wrap(c.Words, limit);
                        return new Size(w, lines * 10);
                    });
                    var root = engine.RequestLayout(new Style { Display = Display.Flex, FlexDirection = FlexDirection.Column, AlignItems = c.Where, Width = c.Width, Height = 500 }, 16, [leaf]);
                    engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), 64);
                    var b = engine.LayoutBounds(leaf);
                    // CSS Sizing 3 §5.1 (Chromium agrees): the content width is min(max-content, max(min-content, available)), then
                    // max-width clamps the box (never below its padding), and the lines wrap at the resulting content width.
                    float maxContent = c.Words.Sum(), minContent = c.Words.Max();
                    float available = MathF.Max(0, MathF.Min(c.Width, c.Max ?? float.PositiveInfinity) - c.Padding);
                    float box = MathF.Max(c.Padding, MathF.Min(MathF.Min(maxContent, MathF.Max(minContent, available)) + c.Padding, c.Max ?? float.PositiveInfinity));
                    int lines = Wrap(c.Words, box - c.Padding).Lines;
                    string where = absolute ? "absolute" : $"column, align-items {c.Where}";
                    Assert.Near(box, b.Width, 0.05f, $"{where}, words [{string.Join(", ", c.Words)}] in {c.Width} px, padding {c.Padding}, max {c.Max}: width of {b}");
                    Assert.Near(lines * 10, b.Height, 0.05f, $"{where}, words [{string.Join(", ", c.Words)}] in {c.Width} px, padding {c.Padding}, max {c.Max}: height of {b}");
                }));
    });
}
