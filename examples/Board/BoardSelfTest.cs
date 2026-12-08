using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace BoardExample;

/// <summary>GPX_SELFTEST=1: drags cards with synthesized NSEvents (mouse down, dragged moves, mouse up) through [NSWindow sendEvent:].</summary>
static class BoardSelfTest
{
    public static void Run(SelfTestRunner t, App cx, WindowHandle<BoardView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            BoardView V() => handle.Read(cx);
            async Task F(int n = 1) => await SelfTestRunner.Frames(window, n);
            int Dev(float v) => (int)(v * native.ScaleFactor);
            Bounds B(string probe) => Probe.BoundsOf(probe) ?? throw new InvalidOperationException($"{probe} not painted");
            // a point in a column's empty lower part (cards sit at the top)
            Point Empty(int col) { var b = B($"col-{col}"); return new Point(b.Left + b.Width / 2, b.Top + b.Height - 30); }
            string Cols() => string.Join(" | ", V().Columns.Select(c => string.Join(",", c.Select(x => x.Id))));
            await F(3);
            t.Renderer(native);

            native.SimulateClick(B("card-1").Center);
            await F();
            t.Check("board:click-selects-without-moving", V().SelectedId == 1 && V().ColumnOf(1) == 0 && V().Moves == 0, $"selected {V().SelectedId}; columns {Cols()}");

            // ---- drag card 1 from "To do" to "Doing"
            var start = B("card-1").Center;
            native.SimulateMouseDown(start);
            native.SimulateMouseMove(new Point(start.X + 1, start.Y), MouseButton.Left);
            await F();
            bool belowThreshold = !window.HasActiveDrag;
            var cross = new Point(start.X + 12, start.Y + 4);
            native.SimulateMouseMove(cross, MouseButton.Left);
            await F();
            t.Check("board:drag-starts-past-threshold", belowThreshold && window.HasActiveDrag, $"after 1 px: active={!belowThreshold}; after 12 px: active={window.HasActiveDrag}");
            var offset = cross - B("card-1").Origin;                 // where the preview is held (cursor offset at drag start)
            var over = Empty(1);
            native.SimulateMouseMove(over, MouseButton.Left);
            await F(2);
            var col1 = B("col-1");
            var previewAt = over - offset;
            t.Capture("board-dragging", native,
                new SelfTestRunner.PixelProbe("target-column-highlight", Dev(col1.Left + 6), Dev(col1.Top + col1.Height - 6), BoardView.DropHighlight, 6),
                new SelfTestRunner.PixelProbe("source-column-plain", Dev(B("col-0").Left + 6), Dev(B("col-0").Top + B("col-0").Height - 6), BoardView.ColumnBg, 6),
                new SelfTestRunner.PixelProbe("preview-follows-mouse", Dev(previewAt.X + 8), Dev(previewAt.Y + 4), CardPreview.Color, 8));
            native.SimulateMouseUp(over);
            await F(2);
            t.Check("board:drop-moves-card", V().ColumnOf(1) == 1 && !window.HasActiveDrag && V().Moves == 1, $"card 1 in column {V().ColumnOf(1)}; active drag={window.HasActiveDrag}; columns {Cols()}");

            // ---- drop outside any column: nothing moves, the drag ends
            var s2 = B("card-2").Center;
            native.SimulateMouseDown(s2);
            native.SimulateMouseMove(new Point(s2.X + 20, s2.Y), MouseButton.Left);
            await F();
            var hdr = B("header");
            var outside = new Point(hdr.Left + hdr.Width - 20, hdr.Top + 10);
            native.SimulateMouseMove(outside, MouseButton.Left);
            await F();
            native.SimulateMouseUp(outside);
            await F(2);
            t.Check("board:drop-outside-cancels", V().ColumnOf(2) == 0 && !window.HasActiveDrag && V().Moves == 1, $"card 2 in column {V().ColumnOf(2)}; active drag={window.HasActiveDrag}");

            // ---- the keyboard alternative
            native.SimulateClick(B("card-3").Center);
            await F();
            native.SimulateKeystrokes("secondary-right");
            await F();
            int afterOne = V().ColumnOf(3);
            native.SimulateKeystrokes("secondary-right");
            await F();
            int afterTwo = V().ColumnOf(3);
            native.SimulateKeystrokes("secondary-right");
            await F();
            int afterThree = V().ColumnOf(3);
            native.SimulateKeystrokes("secondary-left");
            await F(2);
            t.Check("board:keyboard-moves-card", afterOne == 1 && afterTwo == 2 && afterThree == 2 && V().ColumnOf(3) == 1,
                $"cmd-right ×3 → columns {afterOne}, {afterTwo}, {afterThree} (stops at the last); cmd-left → {V().ColumnOf(3)}");
            // ---- accessibility: columns are lists, cards are items; pressing a card through NSAccessibility selects it
            native.AccessibilityDump();
            await F(2);
            var dump = native.AccessibilityDump();
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump.txt"), dump);
            bool lists = BoardView.Names.All(n => dump.Contains($"AXList label={n}", StringComparison.Ordinal));
            int items = dump.Split('\n').Count(l => l.Contains("label=", StringComparison.Ordinal) && V().Columns.SelectMany(c => c).Any(c => l.Contains($"label={c.Title} ", StringComparison.Ordinal)));
            int pressed = native.AccessibilityPerform("Set up CI", AccessibilityAction.Click);
            await F();
            t.Check("a11y:board-lists-and-cards", lists && items == 8 && pressed == 1 && V().SelectedId == 8,
                $"three AXList columns={lists}; card elements={items}/8; perform(Set up CI)={pressed} → selected {V().SelectedId}");
            t.Capture("board-final", native,
                new SelfTestRunner.PixelProbe("background", Dev(4), Dev(window.ViewportSize.Height - 4), BoardView.Background, 4));
        }, TimeSpan.FromSeconds(60));
    }
}
