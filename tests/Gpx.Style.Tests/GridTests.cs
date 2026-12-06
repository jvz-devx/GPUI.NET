using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// CSS-grid subset that GPUI exposes (styled.rs grid_cols/grid_rows/col_*/row_*, Taffy grid). Upstream tracks are
/// repeat(n, minmax(0, 1fr)) (style.rs GridTemplate → taffy), so columns share the free space equally regardless of content.
/// Expectations are hand-computed: gap_2 = 8px at rem 16; W(316) leaves 300px for 3 columns.
/// </summary>
static class GridTests
{
    static Div Cell(int i) => Ui.Div().H(20).Bg(C(i));

    public static void Register(TestRegistry t) => t.Group("grid", t =>
    {
        t.Test("grid_cols(3) + gap_2: equal columns, auto-placed rows", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(3).Gap2().W(316).Child(Cell(1)).Child(Cell(2)).Child(Cell(3)).Child(Cell(4)));
            Eq(new Bounds(0, 0, 100, 20), at(1)); Eq(new Bounds(108, 0, 100, 20), at(2));
            Eq(new Bounds(216, 0, 100, 20), at(3)); Eq(new Bounds(0, 28, 100, 20), at(4));
        });
        t.Test("col_span(2) covers two tracks and the gap between them", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(3).Gap2().W(316).Child(Cell(1).ColSpan(2)).Child(Cell(2)));
            Eq(new Bounds(0, 0, 208, 20), at(1)); Eq(new Bounds(216, 0, 100, 20), at(2));
        });
        t.Test("col_span_full spans every column; the next item starts a new row", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(3).Gap2().W(316).Child(Cell(1).ColSpanFull()).Child(Cell(2)));
            Eq(new Bounds(0, 0, 316, 20), at(1)); Eq(new Bounds(0, 28, 100, 20), at(2));
        });
        t.Test("col_start(2) + col_end(4) places the item on lines 2..4", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(3).Gap2().W(316).Child(Cell(1).ColStart(2).ColEnd(4)));
            Eq(new Bounds(108, 0, 208, 20), at(1));
        });
        t.Test("grid_rows(2) splits a definite height into equal rows", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(1).GridRows(2).Gap2().W(100).H(100)
                .Child(Ui.Div().Bg(C(1))).Child(Ui.Div().Bg(C(2))));
            Eq(new Bounds(0, 0, 100, 46), at(1)); Eq(new Bounds(0, 54, 100, 46), at(2));
        });
        t.Gap("implicit auto column stretches to the container width (no grid_cols)", "coord/issues/S-B-style-model.md#grid-auto-stretch", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridRows(2).Gap2().W(100).H(100)
                .Child(Ui.Div().Bg(C(1))).Child(Ui.Div().Bg(C(2))));
            Eq(new Bounds(0, 0, 100, 46), at(1)); Eq(new Bounds(0, 54, 100, 46), at(2));
        });
        t.Test("grid_cols uses minmax(0, 1fr): a wide item does not widen its column", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(2).Gap2().W(316)
                .Child(Ui.Div().W(200).H(20).Bg(C(1))).Child(Cell(2)));
            Eq(new Bounds(0, 0, 200, 20), at(1), "the item keeps its own width and overflows its cell");
            Eq(new Bounds(162, 0, 154, 20), at(2), "second column starts at (316 - 8) / 2 + 8");
        });
        t.Test("row_span(2) + explicit rows: item covers both rows", () =>
        {
            var at = Layout(() => Ui.Div().Grid().GridCols(2).GridRows(2).Gap2().W(208).H(108)
                .Child(Ui.Div().RowSpan(2).Bg(C(1))).Child(Ui.Div().Bg(C(2))).Child(Ui.Div().Bg(C(3))));
            Eq(new Bounds(0, 0, 100, 108), at(1)); Eq(new Bounds(108, 0, 100, 50), at(2)); Eq(new Bounds(108, 58, 100, 50), at(3));
        });
    });
}
