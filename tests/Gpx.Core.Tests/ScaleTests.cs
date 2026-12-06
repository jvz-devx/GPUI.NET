using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// DX12 groundwork: a 100k-row virtualized grid keeps layout nodes and element state bounded by the viewport, and reuses
// per-row element state while a row stays visible (recycling by id).
static class ScaleTests
{
    sealed class Probe { public int Row; }

    // A cell that keeps per-element state (like a DataGrid cell editor/hover state would).
    sealed class StateProbe(int row, Action created) : Element<bool, bool>
    {
        public override ElementId? ElementId => new("probe");
        public override (LayoutId, bool) RequestLayout(GlobalElementId? id, Window window, App cx)
            => (window.RequestLayout(new Style { Width = 20, Height = 20 }, [], cx), true);
        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref bool l, Window window, App cx)
        {
            window.WithElementState<Probe, int>(id!, (s, w) => { if (s is null) { created(); s = new Probe { Row = row }; } return (s.Row, s); });
            return true;
        }
        public override void Paint(GlobalElementId? id, Bounds bounds, ref bool l, ref bool p, Window window, App cx) { }
    }

    public static void Register(TestRegistry t) => t.Group("scale", t =>
    {
        t.Test("100k-row grid: layout nodes and element states stay bounded while scrolling; visible rows keep their state", () =>
        {
            const int Rows = 100_000, Cols = 6;
            int created = 0;
            var handle = new UniformListScrollHandle();
            var (cx, h) = H.Window((v, w, c) => Ui.UniformList("grid", Rows, (range, w2, c2) => range.Select(i =>
                Ui.Div().Id(("row", i)).H(20).Flex().FlexRow().Hover(s => s.Bg(Rgba.FromRgb(0xeeeeee)))
                    .Child(new StateProbe(i, () => created++))
                    .Children(Enumerable.Range(0, Cols).Select(cIx => Ui.Div().W(40).Child($"{i}:{cIx}")))))
                .TrackScroll(handle).SizeFull(), 300, 200);
            using var _ = cx;
            var d = h.Window.Diagnostics;
            int visible = handle.VisibleRange.Count;
            Assert.Equal(10, visible);
            Assert.Equal(visible, created, "one state per visible row");
            int maxNodes = d.LayoutNodes, maxStates = d.ElementStates;
            var rng = new Random(7);
            for (int step = 0; step < 300; step++)
            {
                handle.ScrollToItem(rng.Next(Rows));
                cx.RunUntilParked();
                maxNodes = Math.Max(maxNodes, d.LayoutNodes);
                maxStates = Math.Max(maxStates, d.ElementStates);
            }
            Assert.Equal(1L, d.LayoutPasses, "scrolling never re-lays out the window");
            // per row: row div + probe + 6 cells with a text child = 14 nodes; rows = visible + 1 partly visible + 1 measured for item height
            Assert.True(maxNodes <= 4 + (visible + 2) * (Cols * 2 + 2), "layout nodes bounded by the viewport: " + maxNodes);
            Assert.True(maxStates <= 4 + (visible + 1) * 3, "element states bounded by the viewport: " + maxStates);

            // Scroll by exactly one row: only the row that enters creates state; the other 9 reuse theirs.
            handle.Offset = new Point(0, -20 * 500);
            cx.RunUntilParked();
            int before = created;
            handle.Offset = new Point(0, -20 * 501);
            cx.RunUntilParked();
            Assert.Equal(before + 1, created, "rows that stay visible keep their element state");
        });
    });
}
