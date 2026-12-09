using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// Layout cost. Each step notifies the root view, which rebuilds the element tree with exactly one node changed, so the
/// frame pays for render, the layout pass over a mostly clean tree, prepaint and paint. The resize row lays out everything.
/// Every dirty row takes its checksum with the change applied (one step for the rows that toggle).
/// </summary>
static class LayoutSuite
{
    static readonly Size WindowSize = new(1280, 800);

    public static IEnumerable<Scenario> Scenarios()
    {
        // 4^0 + ... + 4^6 = 5,461 flex nodes, 4,096 of them leaves; leaf 0 is one pixel wider on odd ticks.
        yield return new Scenario("layout", "deep-dirty-5461", () =>
        {
            var stage = Stage.Open(WindowSize, static (view, _, _) => { int leaf = 0; return DivSuite.Deep(6, 4, view.Tick, true, ref leaf); });
            Expect.AtLeast(stage.Scene.Quads.Count, 4096, "deep tree leaf quads");
            return stage.Run(stage.NotifyRoot, canonicalSteps: 1, detail: () => Counters(stage));
        }, divisor: 2);

        yield return new Scenario("layout", "deep-5461-full-frame", () =>
        {
            var stage = Stage.Open(WindowSize, static (_, _, _) => { int leaf = 0; return DivSuite.Deep(6, 4, 0, false, ref leaf); });
            Expect.AtLeast(stage.Scene.Quads.Count, 4096, "deep tree leaf quads");
            return stage.Run(stage.Refresh, detail: () => Counters(stage));
        });

        yield return new Scenario("layout", "wide-flex-1000-dirty", () =>
        {
            var stage = Stage.Open(WindowSize, static (view, _, _) => WideFlex(1000, view.Tick));
            Expect.AtLeast(stage.Scene.Quads.Count, 1000, "flex items");
            return stage.Run(stage.NotifyRoot, detail: () => Counters(stage));
        });

        yield return new Scenario("layout", "wide-flex-1000-resize", () =>
        {
            var stage = Stage.Open(WindowSize, static (_, _, _) => WideFlex(1000, 0));
            Expect.AtLeast(stage.Scene.Quads.Count, 1000, "flex items");
            var platform = stage.Cx.PlatformWindow(stage.Window);
            var cx = stage.Cx;
            Size narrow = new(1040, 800);
            int step = 0;
            // Odd steps go narrow, even steps come back. The checksum is the narrow frame.
            return stage.Run(() =>
            {
                platform.SimulateResize((++step & 1) == 1 ? narrow : WindowSize, 1);
                cx.RunUntilParked();
            }, canonicalSteps: 1, detail: () => Counters(stage));
        });

        // 36 panels of 40 cells: a 6-column grid of 8-column grids, every ninth cell spanning two columns.
        yield return new Scenario("layout", "nested-grid-1440-dirty", () =>
        {
            var stage = Stage.Open(WindowSize, static (view, _, _) => NestedGrid(36, 40, view.Tick));
            Expect.AtLeast(stage.Scene.Quads.Count, 36 + 36 * 40, "grid panels and cells");
            return stage.Run(stage.NotifyRoot, canonicalSteps: 1, detail: () => Counters(stage));
        });
    }

    static string Counters(Stage stage)
    {
        var d = stage.Window.Diagnostics;
        return $"layout_nodes={d.LayoutNodes}";
    }

    /// <summary>One wrapping flex row of growing items; the item picked by the tick is 6 px wider, which re-wraps its line.</summary>
    static IIntoElement WideFlex(int count, int tick)
    {
        int dirty = tick % count;
        var children = new IIntoElement[count];
        for (int i = 0; i < count; i++)
            children[i] = Div().W(i == dirty ? 30 : 24).H(14).FlexGrow().Bg(Sample.Color(i));
        return Div().Flex().FlexWrap().Gap(2).P(4).SizeFull().Children(children);
    }

    static IIntoElement NestedGrid(int panels, int cells, int tick)
    {
        var outer = Div().Grid().GridCols(6).Gap(4).P(4).SizeFull();
        for (int p = 0; p < panels; p++)
        {
            var panel = Div().Grid().GridCols(8).Gap(1).P(2).Bg(Sample.Color(p, 0.25f));
            for (int c = 0; c < cells; c++)
            {
                var cell = Div().H(p == 0 && c == 0 ? 8 + (tick & 1) : 8).Bg(Sample.Color(p * cells + c));
                if (c % 9 == 4) cell.ColSpan(2);
                panel.Child(cell);
            }
            outer.Child(panel);
        }
        return outer;
    }
}
