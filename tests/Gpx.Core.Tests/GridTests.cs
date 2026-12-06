using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// PARITY 2.5 grid (expected geometry hand-computed from Taffy/CSS grid semantics; same cases as S's coord/issues/S-B-style-model.md #6).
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
        t.Test("grid_cols(3) with gap places 4 items row-major", () =>
        {
            var b = Lay(() => Ui.Div().Grid().GridCols(3).Gap(Units.Px(10)).W(Units.Px(320)).Children(Cell(), Cell(), Cell(), Cell()));
            Assert.SequenceEqual(new[] { new Bounds(0, 0, 100, 20), new Bounds(110, 0, 100, 20), new Bounds(220, 0, 100, 20), new Bounds(0, 30, 100, 20) }, b);
        });

        t.Test("col_span(2), col_span_full, col_start/col_end", () =>
        {
            var b = Lay(() => Ui.Div().Grid().GridCols(3).Gap(Units.Px(10)).W(Units.Px(320)).Children(
                Cell().ColSpan(2), Cell(), Cell().ColSpanFull(), Cell().ColStart(2).ColEnd(4)));
            Assert.Equal(new Bounds(0, 0, 210, 20), b[0]);
            Assert.Equal(new Bounds(220, 0, 100, 20), b[1]);
            Assert.Equal(new Bounds(0, 30, 320, 20), b[2]);
            Assert.Equal(new Bounds(110, 60, 210, 20), b[3]);
        });

        t.Test("grid_rows(2) with definite height splits rows", () =>
        {
            var b = Lay(() => Ui.Div().Grid().GridRows(2).Gap(Units.Px(10)).W(Units.Px(100)).H(Units.Px(100)).Children(Ui.Div(), Ui.Div()));
            Assert.Equal(new Bounds(0, 0, 100, 45), b[0]);
            Assert.Equal(new Bounds(0, 55, 100, 45), b[1]);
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
    });
}
