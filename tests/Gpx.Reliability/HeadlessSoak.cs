using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Reliability;

sealed class SoakView(Func<Window, Context<SoakView>, IIntoElement> render) : IRender<SoakView>
{
    public IIntoElement Render(Window window, Context<SoakView> cx) => render(window, cx);
}

/// <summary>Rows 0..n-1 keyed by index (synthetic 100k-row data, nothing materialized).</summary>
sealed class IndexRows(int count) : IGridRows<int>
{
    public int Count => count;
    public int KeyAt(int index) => index;
    public int IndexOf(int key) => key >= 0 && key < count ? key : -1;
}

/// <summary>Headless soaks (no window server, no GPU): the 100k-row Kit DataGrid under long scroll/keyboard/selection churn, and
/// window open/close cycles with a DataGrid inside. Checks: layout nodes stay bounded, entities return to baseline, memory bounded.</summary>
static class HeadlessSoak
{
    static TestAppContext Open(Func<Window, App, IIntoElement> body, Size size)
    {
        TextInput.DefaultBlinkInterval = null;
        var cx = TestAppContext.New(size);
        cx.OpenWindow(() => new SoakView((w, c) => Kit.Root(body(w, c))));
        cx.SimulateWindowActivation(true);
        return cx;
    }

    static IIntoElement Grid(string id, DataGridState<int> state, int rows, KitAnchor a) =>
        Kit.DataGrid(id, state, new IndexRows(rows))
            .Column("Id", k => k.ToString())
            .Column("Name", k => "Row " + k, c => c.Editable(static (_, _, _, _) => { }))
            .Column("Value", k => (k * 7 % 1000).ToString(), c => c.RightAligned())
            .AnchoredBy(a);

    public static void Register(TestRegistry t) => t.Group("headless", t =>
    {
        t.Test("datagrid 100k: long scroll/keyboard/selection soak keeps nodes and memory bounded", () =>
        {
            const int N = 100_000;
            int steps = Mem.Scaled(4000);
            var state = new DataGridState<int>();
            var a = new KitAnchor();
            using var cx = Open((w, app) => Div().P(10).Child(Grid("big", state, N, a)), new Size(900, 700));
            var series = new Series("headless-datagrid-100k");
            var rng = new Random(42);
            int maxNodes = 0;
            var b = a.Bounds ?? throw new AssertionException("grid not laid out");
            var center = b.Center;
            for (int i = 0; i < steps; i++)
            {
                switch (i % 10)
                {
                    case 0: cx.SimulateClick(new Point(b.Left + 70, b.Top + 60)); break;
                    case 1: cx.SimulateKeystrokes(rng.Next(2) == 0 ? "cmd-down" : "cmd-up"); break;
                    case 2: cx.SimulateKeystrokes("shift-down shift-down shift-right"); break;
                    case 3: cx.SimulateKeystrokes("pagedown"); break;
                    case 4: cx.SimulateKeystrokes("pageup"); break;
                    default: cx.SimulateScroll(center, new Point(0, rng.Next(-1200, 1200))); break;
                }
                cx.RunUntilParked();
                maxNodes = Math.Max(maxNodes, cx.Window!.Diagnostics.LayoutNodes);
                if (i % Math.Max(1, steps / 32) == 0) series.Sample(i);
            }
            series.Sample(steps);
            Console.WriteLine($"    steps {steps}, max layout nodes {maxNodes}, cursor row {state.Selection.Cursor?.Row}");
            Assert.True(maxNodes < 300, $"layout nodes peaked at {maxNodes} (must not scale with 100k rows)");
            series.AssertBounded(footprintLimitMiB: 16, managedLimitMiB: 4);
        });

        t.Test("window cycles: open/draw/close windows with a 10k-row grid return entities and memory to baseline", () =>
        {
            int cycles = Mem.Scaled(400);
            using var cx = Open((w, app) => Div().Child("main"), new Size(400, 300));
            cx.RunUntilParked();
            int entities0 = cx.App.EntityCount, windows0 = cx.App.Windows.Count;
            var series = new Series("headless-window-cycles");
            for (int i = 0; i < cycles; i++)
            {
                var state = new DataGridState<int>(); var a = new KitAnchor();
                var h = cx.OpenWindow(() => new SoakView((w, c) => Kit.Root(Div().P(4).Child(Grid("g" + i, state, 10_000, a)))));
                cx.RunUntilParked();
                cx.SimulateScroll(new Point(100, 100), new Point(0, -300));
                cx.RunUntilParked();
                // Exercise the real editor, including closing a window with an edit still in progress.
                cx.SimulateWindowActivation(true);
                var b = a.Bounds ?? throw new AssertionException("grid not laid out");
                cx.SimulateClick(new Point(b.Left + 210, b.Top + 60));
                cx.SimulateKeystrokes("f2");
                Assert.True(state.EditingCell is { Column: 1 }, "grid editor opened");
                if (i % 3 != 0) cx.SimulateKeystrokes(i % 3 == 1 ? "enter" : "escape");
                h.Window.Close();
                cx.RunUntilParked();
                Assert.Null(state.EditingCell);
                Assert.Equal(entities0, cx.App.EntityCount, "closing the grid released its editor");
                if (i % Math.Max(1, cycles / 32) == 0) series.Sample(i);
            }
            series.Sample(cycles);
            Assert.Equal(windows0, cx.App.Windows.Count, "windows back to baseline");
            Assert.Equal(entities0, cx.App.EntityCount, "entities back to baseline");
            series.AssertBounded(footprintLimitMiB: 16, managedLimitMiB: 4);
        });
    });
}
