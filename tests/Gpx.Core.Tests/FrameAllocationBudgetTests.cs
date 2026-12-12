namespace Gpx.Core.Tests;

// Steady-state allocation budgets for a frame, per element. A data grid redraws hundreds of cells per frame, and the cell recipe
// below is the one Kit's DataGrid builds: an id, a grid role and position, selection, a mouse and an accessibility handler,
// whitespace-nowrap text and its label. Each test measures the difference between 300 and 100 elements, so the window's fixed
// cost per frame drops out. The console line prints the measured values; the budgets sit a little above them, so a field or a
// list that goes back to being allocated eagerly per element fails here.
static class FrameAllocationBudgetTests
{
    static readonly string[] Labels = Enumerable.Range(0, 300).Select(index => "cell " + index).ToArray();
    static readonly Action<MouseDownEvent, Window, App> s_down = static (_, _, _) => { };
    static readonly Action<Window, App> s_click = static (_, _) => { };

    static Div Cell(int index) => Ui.Div().Id(index).Flex().ItemsCenter().W(40).FlexShrink0().H(Length.Full).Px(2)
        .OverflowHidden().WhitespaceNowrap().Border(1).BorderColor(Rgba.Transparent)
        .Role(AccessibilityRole.Cell).AriaGridPosition(1, index).AriaSelected(false).AriaActiveDescendant(false)
        .OnAccessibilityAction(AccessibilityAction.Click, s_click)
        .AriaLabel(Labels[index]).Child(Labels[index])
        .OnMouseDown(MouseButton.Left, s_down);

    static Div Row(int index) => Ui.Div().Id(index).Flex().FlexRow().H(4).Role(AccessibilityRole.Row).AriaGridPosition(row: index + 1)
        .Child(Cell(index));

    internal static Div Wrap(int count, Func<int, IIntoElement> element)
    {
        var root = Ui.Div().Flex().FlexWrap().SizeFull();
        for (int index = 0; index < count; index++) root.Child(element(index));
        return root;
    }

    // 24 frames of 300 grid elements allocate about 17-25 MB, so use a larger no-GC region.
    static double PerElement(Func<int, IIntoElement> root) =>
        MeasureFrames(root, clock: false, paintOnly: false, requireEveryFrame: true, regionBytes: 64L << 20);

    internal static double MeasureFrames(Func<int, IIntoElement> root, bool clock, bool paintOnly,
        bool requireEveryFrame = false, long regionBytes = Alloc.DefaultRegionBytes)
    {
        long Measure(int count)
        {
            using var cx = TestAppContext.New(new Size(2000, 2000));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => root(count))).Window;
            void Frame()
            {
                if (clock) cx.AdvanceClock(TimeSpan.FromMilliseconds(16));
                else cx.UpdateAndDrain(_ => { if (paintOnly) window.RefreshPaint(); else window.Refresh(); });
            }
            const int steps = 24;
            for (int warmup = 0; warmup < steps; warmup++) Frame();
            long drawn = 0;
            long allocated = Alloc.Measure(() => { for (int index = 0; index < steps; index++) Frame(); },
                setup: () => drawn = window.FrameCount, regionBytes: regionBytes);
            long frames = window.FrameCount - drawn;
            if (requireEveryFrame) Assert.Equal(steps, (int)frames, "every refresh draws a frame");
            // The headless window paces animation frames, so a clock step does not always draw one.
            else Assert.True(frames >= steps / 4, $"{frames} frames in {steps} steps");
            return allocated / frames;
        }
        return (Measure(300) - Measure(100)) / 200.0;
    }

    // Measured on Linux x64 with .NET 11 when the budgets were set, B per element and frame: a plain div with the cell's box styles
    // 563, a grid cell 1,764 and a list row with one cell 2,760. Wrapping button filters in closures cost 56 B per cell.
    // Before text style refinements kept their rarely set fields (line
    // height, decorations, alignment, clamp and others) in a lazily created object the cell and row were 1,980 and 2,968; before
    // style refinements did the same (insets, margins, max sizes, grid, scrollbar and others) all three were 723, 2,139 and
    // 3,288; before text leaves were measured without a per-frame delegate and closure the cell and row were 2,300 and 3,448;
    // before the lazy rare interactivity fields, shared plain text runs and reused list-row layout arrays 2,980 and 4,952. These
    // budgets reject all of them. Each window is measured through Alloc.Measure (a no-GC region), like every other allocation
    // assertion.
    const double PlainDivBytes = 620;
    const double CellBytes = 1_810;
    const double ListRowBytes = 2_800;

    public static void Register(TestRegistry tests) => tests.Group("frame allocation budget", group =>
    {
        group.Test("a data grid cell stays within its per-frame allocation budget", () =>
        {
            double plain = PerElement(count => Wrap(count, _ => Ui.Div().W(40).H(4).Px(2).Border(1).BorderColor(Rgba.Transparent)));
            double cell = PerElement(count => Wrap(count, Cell));
            Console.WriteLine($"frame allocation budget, B per element and frame: plain div {plain:F0} (budget {PlainDivBytes:F0}), grid cell {cell:F0} (budget {CellBytes:F0})");
            Assert.True(plain <= PlainDivBytes, $"a plain div allocated {plain:F0} B per frame, the budget is {PlainDivBytes:F0} B");
            Assert.True(cell <= CellBytes, $"a grid cell allocated {cell:F0} B per frame, the budget is {CellBytes:F0} B");
        });

        group.Test("a uniform list row with a grid cell stays within its per-frame allocation budget", () =>
        {
            double row = PerElement(count => Ui.Div().SizeFull().Child(
                Ui.UniformList("rows", count, static (range, _, _) =>
                {
                    var rows = new List<Div>(range.Count);
                    for (int index = range.Start; index < range.End; index++) rows.Add(Row(index));
                    return rows;
                }).SizeFull()));
            Console.WriteLine($"frame allocation budget, B per list row and frame: {row:F0} (budget {ListRowBytes:F0})");
            Assert.True(row <= ListRowBytes, $"a list row allocated {row:F0} B per frame, the budget is {ListRowBytes:F0} B");
        });
    });
}
