using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.5 grid (expected geometry hand-computed from Taffy/CSS grid semantics).
static class GridTests
{
    static List<Bounds> Lay(Func<Div> build, Size? viewport = null)
    {
        var list = new List<AnyElement>();
        var (cx, h) = H.Window((v, w, c) => build(), viewport?.Width ?? 600, viewport?.Height ?? 400);
        using var _ = cx;
        var insp = new RecordingInspector(true);
        h.Window.Inspector = insp;
        h.Window.Refresh();
        cx.RunUntilParked();
        var nodes = insp.Frames[^1].Nodes;
        // children of the first Div under the view
        var grid = nodes.First(n => n.ElementType == "Div");
        return nodes.Where(n => n.Parent == grid.Index).Select(n => n.Bounds).ToList();
    }

    static Div Cell() => Ui.Div().H(Units.Px(20));

    public static void Register(TestRegistry t) => t.Group("grid", t =>
    {
        t.Test("col_span(2), col_span_full, col_start/col_end", () =>
        {
            var b = Lay(() => Ui.Div().Grid().GridCols(3).Gap(Units.Px(10)).W(Units.Px(320)).Children(
                Cell().ColSpan(2), Cell(), Cell().ColSpanFull(), Cell().ColStart(2).ColEnd(4)));
            Assert.Equal(new Bounds(0, 0, 210, 20), b[0]);
            Assert.Equal(new Bounds(220, 0, 100, 20), b[1]);
            Assert.Equal(new Bounds(0, 30, 320, 20), b[2]);
            Assert.Equal(new Bounds(110, 60, 210, 20), b[3]);
        });

        t.Test("grid_cols_min_content in a content-sized parent keeps min-content columns", () =>
        {
            var b = Lay(() => Ui.Div().Flex().Child(Ui.Div().Grid().GridColsMinContent(2).Children(Ui.Div().W(Units.Px(40)).H(Units.Px(10)), Ui.Div().W(Units.Px(70)).H(Units.Px(10)))));
            // children of the outer flex div: the grid; check via a second lookup
            Assert.True(b.Count == 1 && b[0].Width >= 110, "grid not collapsed: " + (b.Count > 0 ? b[0].ToString() : "none"));
        });

        t.Test("row_start places on a later row; auto items fill before it", () =>
        {
            var b = Lay(() => Ui.Div().Grid().GridCols(2).W(Units.Px(200)).Children(Cell().RowStart(3), Cell(), Cell()));
            // Row 2 (index 1) is an empty implicit auto row: it collapses to 0 (CSS grid / Taffy), so row 3 starts at y=20.
            Assert.Equal(new Bounds(0, 20, 100, 20), b[0]);
            Assert.Equal(new Bounds(0, 0, 100, 20), b[1]);
            Assert.Equal(new Bounds(100, 0, 100, 20), b[2]);
        });

        t.Test("items align within their row (center) and keep their own width", () =>
        {
            var b = Lay(() => Ui.Div().Grid().GridCols(2).ItemsCenter().W(Units.Px(200)).Children(Ui.Div().H(Units.Px(40)), Ui.Div().W(Units.Px(30)).H(Units.Px(10))));
            Assert.Equal(new Bounds(0, 0, 100, 40), b[0]);
            Assert.Equal(new Bounds(100, 15, 30, 10), b[1]);
        });

        // R14 finding 8: track lists beyond repeat(n, minmax(x, 1fr)). Expected sizes are Chromium's (the same trees are hand
        // cases of the layout conformance corpus, "tracks ...").
        t.Test("regress/track lists: a 200 px sidebar, labels beside fields, weighted fr, fixed tracks that do not stretch", () =>
        {
            Div Box(float w) => Ui.Div().W(Units.Px(w)).H(Units.Px(10));
            var sidebar = Lay(() => Ui.Div().Grid().GridCols("200, *").W(Units.Px(500)).Children(Cell(), Cell()));
            Assert.Equal(new Bounds(0, 0, 200, 20), sidebar[0]);
            Assert.Equal(new Bounds(200, 0, 300, 20), sidebar[1]);
            var form = Lay(() => Ui.Div().Grid().GridCols("Auto, *").W(Units.Px(200)).Children(Box(60), Cell()));
            Assert.Equal(new Bounds(0, 0, 60, 10), form[0], "auto column: as wide as the label");
            Assert.Equal(new Bounds(60, 0, 140, 20), form[1], "the fr column takes the rest");
            var weighted = Lay(() => Ui.Div().Grid().GridCols(GridTrack.Fr(1), GridTrack.Fr(2)).W(Units.Px(300)).Children(Cell(), Cell()));
            Assert.Equal(new Bounds(0, 0, 100, 20), weighted[0]);
            Assert.Equal(new Bounds(100, 0, 200, 20), weighted[1]);
            // Items without a width of their own fill their track; their content gives the tracks' content sizes.
            Div Content(float w) => Ui.Div().Children(Box(w));
            var stretch = Lay(() => Ui.Div().Grid().GridCols("auto 100px auto").W(Units.Px(300)).Children(Content(20), Content(10), Content(30)));
            Assert.Equal(new Bounds(0, 0, 95, 10), stretch[0], "auto tracks share the leftover");
            Assert.Equal(new Bounds(95, 0, 100, 10), stretch[1], "a fixed track keeps its size");
            Assert.Equal(new Bounds(195, 0, 105, 10), stretch[2]);
            var range = Lay(() => Ui.Div().Grid().GridCols("minmax(50px, 200px) 1fr").W(Units.Px(300)).Children(Cell(), Cell()));
            Assert.Equal(new Bounds(0, 0, 200, 20), range[0], "minmax grows to its maximum before the fr takes the rest");
            Assert.Equal(new Bounds(200, 0, 100, 20), range[1]);
            var rows = Lay(() => Ui.Div().Grid().GridCols(1).GridRows("Auto, *, Auto").W(Units.Px(100)).H(Units.Px(200))
                .Children(Ui.Div().H(Units.Px(20)), Ui.Div(), Ui.Div().H(Units.Px(25))));
            Assert.Equal(new Bounds(0, 0, 100, 20), rows[0], "header");
            Assert.Equal(new Bounds(0, 20, 100, 155), rows[1], "the body row takes what header and footer leave");
            Assert.Equal(new Bounds(0, 175, 100, 25), rows[2], "footer");
        });

        t.Test("regress/track lists: auto tracks grow toward their content only while free space lasts", () =>
        {
            // Two wrapping rows of boxes in "auto auto", 100 px wide: min-content 50 and 40 (the widest box), max-content 80 and
            // 60 (all boxes on one line). Base sizes 50 and 40, growth limits 80 and 60; the 10 px left is shared equally (CSS
            // Grid 1 §11.6), so 55 and 45. The old engine sized auto tracks at max-content (80 and 60, overflowing the grid).
            Div Box(float w) => Ui.Div().W(Units.Px(w)).H(Units.Px(10)).FlexShrink0();
            var b = Lay(() => Ui.Div().Grid().GridCols("auto auto").W(Units.Px(100)).Children(
                Ui.Div().Flex().FlexWrap().Children(Box(30), Box(50)), Ui.Div().Flex().FlexWrap().Children(Box(20), Box(40))));
            Assert.Equal(55f, b[0].Width, "first column");
            Assert.Equal(55f, b[1].Origin.X, "second column starts after the first");
            Assert.Equal(45f, b[1].Width, "second column");
        });

        t.Test("regress/track lists: a 1fr track does not grow for a scroll container's content", () =>
        {
            // "100px 1fr" in 300 with a 300 px child in the second item (Chromium 156, probed by hand): a plain item's automatic
            // minimum is its content, so the 1fr track overflows to 300; an overflow-hidden item's is 0 (or its min-width), so
            // the track keeps the 200 px left.
            Div Wide() => Ui.Div().W(Units.Px(300)).H(Units.Px(10)).FlexShrink0();
            var plain = Lay(() => Ui.Div().Grid().GridCols("100px 1fr").W(Units.Px(300)).Children(Cell(), Ui.Div().Child(Wide())));
            Assert.Equal(300f, plain[1].Width, "visible overflow: the track grows to the content");
            var clipped = Lay(() => Ui.Div().Grid().GridCols("100px 1fr").W(Units.Px(300)).Children(Cell(), Ui.Div().OverflowHidden().Child(Wide())));
            Assert.Equal(new Bounds(100, 0, 200, 20), clipped[1], "overflow hidden: the track keeps the free space");
            var floor = Lay(() => Ui.Div().Grid().GridCols("100px 1fr").W(Units.Px(300)).Children(Cell(), Ui.Div().OverflowHidden().MinW(Units.Px(150)).Child(Wide())));
            Assert.Equal(200f, floor[1].Width, "a min-width below the free space does not change it");
        });
    });

    public static void RegisterTemplates(TestRegistry t) => t.Group("grid-template", t =>
    {
        t.Test("Parse reads CSS and WPF-style track lists", () =>
        {
            Assert.Equal(GridTemplate.Of(GridTrack.Auto, GridTrack.Fr()), GridTemplate.Parse("Auto,*"));
            Assert.Equal(GridTemplate.Of(GridTrack.Px(200), GridTrack.Fr(2)), GridTemplate.Parse("200, 2*"));
            Assert.Equal(GridTemplate.Parse("200,*"), GridTemplate.Parse("200px 1fr"));
            Assert.Equal(GridTemplate.Of(GridTrack.MinMax(100, GridBreadth.Fr()), GridTrack.Auto, GridTrack.Auto), GridTemplate.Parse("minmax(100px, 1fr) repeat(2, auto)"));
            Assert.Equal(GridTemplate.Of(GridTrack.Fixed(Length.Rems(10)), GridTrack.Fixed(Length.Fraction(0.25f)), GridTrack.MinContent, GridTrack.MaxContent),
                GridTemplate.Parse("10rem 25% MIN-CONTENT max-content"));
            Assert.Equal(GridTemplate.Of(GridTrack.Fr(0.5f), GridTrack.Fr(1.5f)), GridTemplate.Parse(" .5fr,1.5*  "));
            Assert.Equal(GridTemplate.Of(GridTrack.Px(1), GridTrack.Px(2), GridTrack.Px(1), GridTrack.Px(2)), GridTemplate.Parse("repeat(2, 1 2)"));
            Assert.Equal(4, GridTemplate.Parse("repeat(4, minmax(0, 1fr))").Count);
        });

        t.Test("Parse rejects what is not a track list, naming the place", () =>
        {
            foreach (var bad in new[] { "", "  ", ",", "abc", "-5", "10em", "1fr)", "minmax(1fr, 100px)", "minmax(10px 20px)", "minmax(10px, 20px",
                         "repeat(0, 1fr)", "repeat(2, )", "repeat(x, 1fr)", "repeat(2 1fr)", "auto (", "NaN", "1e3", "repeat(2, repeat(2, 1fr))",
                         string.Concat(Enumerable.Repeat("repeat(1, ", 100_000)) })
                Assert.Throws<FormatException>(() => GridTemplate.Parse(bad));
            Assert.Throws<ArgumentNullException>(() => GridTemplate.Parse(null!));
            Assert.True(Assert.Throws<FormatException>(() => GridTemplate.Parse("200, 10em")).Message.Contains("10em"), "the message names the token");
        });

        t.Test("Of copies its tracks, rejects a flexible minimum, and templates compare by value", () =>
        {
            var tracks = new[] { GridTrack.Px(200), GridTrack.Fr() };
            var a = GridTemplate.Of(tracks);
            tracks[0] = GridTrack.Auto;
            Assert.Equal(GridTrack.Px(200), a[0], "the template keeps its own copy");
            var b = GridTemplate.Of(GridTrack.Px(200), GridTrack.Fr());
            Assert.True(a == b && a.GetHashCode() == b.GetHashCode(), "separately built equal templates are equal, so a re-render is no style change");
            Assert.True(a != GridTemplate.Of(GridTrack.Px(201), GridTrack.Fr()));
            Assert.True(GridTemplate.Of(GridTrack.Fr()) != new GridTemplate(1), "a list is not the equal-tracks form");
            Assert.Throws<ArgumentException>(() => GridTemplate.Of());
            Assert.Throws<ArgumentException>(() => GridTemplate.Of(new GridTrack(GridBreadth.Fr(), GridBreadth.Fr())));
            Assert.Throws<ArgumentException>(() => GridTrack.MinMax(GridBreadth.Fr(), 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => GridBreadth.Fr(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => GridBreadth.Fr(float.PositiveInfinity));
        });

        t.Test("GridCols(n) keeps the equal-tracks form; ToString gives CSS that parses back", () =>
        {
            var style = Ui.Div().GridCols(3).Style.GridCols!.Value;
            Assert.Equal(new GridTemplate(3), style);
            Assert.Equal(3, style.Count);
            Assert.Equal(GridTrack.MinMax(0, GridBreadth.Fr()), style[0]);
            Assert.Equal(GridTrack.MinMax(GridBreadth.MinContent, GridBreadth.Fr()), new GridTemplate(2, GridTemplateMinSize.MinContent)[1]);
            Assert.Equal("repeat(3, minmax(0, 1fr))", style.ToString());
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = style[3]);
            var list = GridTemplate.Parse("200, auto, minmax(50px, 2fr), 10rem, 25%, min-content, 0.5*");
            Assert.Equal("200px auto minmax(50px, 2fr) 10rem 25% min-content 0.5fr", list.ToString());
            Assert.Equal(list, GridTemplate.Parse(list.ToString()));
            Assert.Equal("1fr", GridTrack.Fr().ToString());
            // Every Style and StyleRefinement holds two templates inline: a track list must not make them bigger than GPUI's form.
            Assert.Equal(8, System.Runtime.CompilerServices.Unsafe.SizeOf<GridTemplate>(), "GridTemplate stays 8 bytes");
            Assert.Equal(new GridTemplate(4, GridTemplateMinSize.MaxContent), list with { Repeat = 4, MinSize = GridTemplateMinSize.MaxContent });
            Assert.Equal(new GridTemplate(0), default(GridTemplate));
        });
    });
}
