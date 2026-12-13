using Gpx.Testing;

namespace Gpx.Input.Tests;

// Pointer input on the overlay scrollbar of a scroll container (Interactivity's Scrollbars.cs).
static class ScrollbarTests
{
    // A 100 x 100 container at the window's origin with 20 rows of 30 px: content 600, range 500. Track 2..98 (96 px), thumb
    // max(16, 96 * 100 / 600) = 16 px, so the thumb moves over 80 px: 1 px of thumb is 6.25 px of content. The hit strip is
    // x 86..100.
    const float StripX = 95;

    sealed class Probe
    {
        public readonly ScrollHandle Scroll = new();
        public FocusHandle? Focus;
        public int RowPresses, RowClicks, RowMoves;
    }

    static TestAppContext Open(Probe p) => Harness.Open((_, c) =>
    {
        p.Focus ??= c.FocusHandle().TabStop(true);
        return Div().Flex().FlexCol()
            .Child(Div().Id("other").W(100).H(20).TrackFocus(p.Focus))
            .Child(Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(p.Scroll).Flex().FlexCol()
                .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().Id(i).H(30).W(100).FlexNone().CursorText()
                    .OnMouseDown(MouseButton.Left, (_, _, _) => p.RowPresses++)
                    .OnMouseDown(MouseButton.Right, (_, _, _) => p.RowPresses++)
                    .OnMouseMove((e, _, _) => { if (e.PressedButton is not null) p.RowMoves++; })
                    .OnClick((_, _, _) => p.RowClicks++))));
    });

    // The container sits below a 20 px row; Y converts a container-relative y to window coordinates.
    static Point At(float x, float y) => new(x, 20 + y);

    // The painted thumb (alpha 0.35 idle, 0.55 hovered or dragged) in logical px, or null.
    static Bounds? Thumb(TestAppContext cx)
    {
        float s = cx.Window!.ScaleFactor;
        foreach (var q in cx.Scene()!.Quads.AsSpan())
        {
            float a = q.Background.Color0.A;
            if (q.Background.Color0.R == 0 && (MathF.Abs(a - 0.35f) < 0.01f || MathF.Abs(a - 0.55f) < 0.01f))
                return new Bounds(q.Bounds.Origin.X / s, q.Bounds.Origin.Y / s, q.Bounds.Size.Width / s, q.Bounds.Size.Height / s);
        }
        return null;
    }

    static TestAppContext Variable(ListState list, Action? press = null) =>
        Harness.Open((_, _) => Ui.List(list, (i, _, _) => Div().Id(i).W(100).H(i % 2 == 0 ? 20 : 30)
            .OnMouseDown(MouseButton.Left, (_, _, _) => press?.Invoke())).W(100).H(100));

    public static void Register(TestRegistry t) => t.Group("scrollbar", t =>
    {
        t.Test("variable list drag reaches the last row after reveal and splice", () =>
        {
            var list = new ListState(5000);
            using var cx = Variable(list);
            list.ScrollToRevealItem(3000);
            list.Splice(0, 100, 400);
            cx.RunUntilParked();
            Assert.True(list.VisibleRange.Contains(3000));
            var thumb = Thumb(cx);
            Assert.True(thumb is { Top: > 40 and < 55 }, $"thumb after reveal: {thumb}");
            cx.SimulateMouseDown(thumb!.Value.Center);
            cx.SimulateMouseMove(new Point(-50, 500), MouseButton.Left);
            cx.SimulateMouseUp(new Point(-50, 500));
            Assert.Equal(5300, list.VisibleRange.End);
            Assert.Equal(100f, list.BoundsForItem(5299)!.Value.Bottom);
            list.Splice(2, 5298, 0);
            cx.RunUntilParked();
            Assert.Null(Thumb(cx));
        });

        t.Test("variable list track pages and wheel works over the strip", () =>
        {
            var list = new ListState(5000);
            using var cx = Variable(list);
            cx.SimulateClick(new Point(StripX, 75));
            Assert.Equal(new ListOffset(4, 0), list.LogicalScrollTop);
            cx.SimulateScroll(new Point(StripX, 75), new Point(0, -50));
            Assert.Equal(new ListOffset(6, 0), list.LogicalScrollTop);
        });

        t.Test("variable list thumb tracks the pointer as new heights change the estimate", () =>
        {
            var list = new ListState(5000);
            using var cx = Harness.Open((_, _) => Ui.List(list, (i, _, _) =>
                Div().W(100).H(i < 1000 ? 10 : 120)).W(100).H(100));
            cx.SimulateMouseDown(new Point(StripX, 10));
            for (int y = 11; y <= 90; y++)
            {
                cx.SimulateMouseMove(new Point(20, y), MouseButton.Left);
                var thumb = Thumb(cx);
                Assert.True(thumb is not null, "missing thumb");
                Assert.Near(y - 8, thumb!.Value.Top, 0.01f, $"pointer at {y}");
            }
            Assert.True(list.MeasuredCount > 100);
            Assert.Equal(100f, list.BoundsForItem(4999)!.Value.Bottom);
        });

        t.Test("variable list widens on hover and shields exactly the edge strip from row presses", () =>
        {
            int presses = 0;
            using var cx = Variable(new ListState(5000), () => presses++);
            // Idle (thin 6 px thumb, 10 px hit strip at x 90..100): x=89 reaches the row.
            cx.SimulateClick(new Point(89, 60));
            Assert.Equal(1, presses, "idle strip is 10 px, so x=89 clicks the row");
            Assert.Equal(6f, Thumb(cx)!.Value.Width, "still idle");
            // Hovering inside the 10 px idle strip widens the thumb to 10 px and the strip to 14 px (86..100).
            cx.SimulateMouseMove(new Point(92, 60));
            Assert.Equal(10f, Thumb(cx)!.Value.Width, "hovered");
            cx.SimulateClick(new Point(87, 60));
            Assert.Equal(1, presses, "expanded 14 px strip shields x=87 while hovered");
            Assert.Equal(10f, Thumb(cx)!.Value.Width);
            cx.SimulateClick(new Point(85, 60));
            Assert.Equal(2, presses, "outside the 14 px strip reaches the row");
            Assert.Equal(6f, Thumb(cx)!.Value.Width);
        });

        t.Test("dragging the thumb scrolls proportionally and keeps tracking outside the container and the window", () =>
        {
            var p = new Probe();
            using var cx = Open(p);
            cx.Update(_ => p.Focus!.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.SimulateMouseMove(At(StripX, 10));
            cx.SimulateMouseDown(At(StripX, 10)); // 8 px into the thumb (2..18)
            Assert.Equal(0f, p.Scroll.Offset.Y, "pressing the thumb does not scroll");
            cx.SimulateMouseMove(At(StripX, 50), MouseButton.Left); // thumb start 42: (42 - 2) / 80 of 500
            Assert.Near(-250f, p.Scroll.Offset.Y, 0.01f, "thumb moved 40 of 80 px");
            cx.SimulateMouseMove(At(-300, 50), MouseButton.Left); // sideways off the container and the window: only y counts
            Assert.Near(-250f, p.Scroll.Offset.Y, 0.01f, "leaving the track sideways keeps the position");
            cx.SimulateMouseMove(new Point(StripX, 5000), MouseButton.Left); // far below the window
            Assert.Equal(-500f, p.Scroll.Offset.Y, "dragged past the end: exactly the bottom");
            cx.SimulateMouseMove(new Point(StripX, -5000), MouseButton.Left);
            Assert.Equal(0f, p.Scroll.Offset.Y, "dragged past the start: the top");
            cx.SimulateMouseMove(At(StripX, 26), MouseButton.Left);
            Assert.Near(-100f, p.Scroll.Offset.Y, 0.01f, "back inside: thumb start 18 is 16 of 80 px");
            cx.SimulateMouseUp(new Point(StripX, 5000));
            cx.SimulateMouseMove(new Point(StripX, 5000), MouseButton.Left);
            Assert.Near(-100f, p.Scroll.Offset.Y, 0.01f, "after the release, moves don't scroll");
            Assert.Equal(0, p.RowPresses + p.RowClicks + p.RowMoves, "rows under the scrollbar saw no press, click or drag");
            Assert.True(p.Focus!.IsFocused(cx.Window!), "focus stayed where it was");
        });

        t.Test("a move without the button pressed ends a drag whose release the window never saw", () =>
        {
            var p = new Probe();
            using var cx = Open(p);
            cx.SimulateMouseMove(At(StripX, 10));
            cx.SimulateMouseDown(At(StripX, 10));
            cx.SimulateMouseMove(At(StripX, 50), MouseButton.Left);
            cx.SimulateMouseMove(At(StripX, 90));
            Assert.Near(-250f, p.Scroll.Offset.Y, 0.01f, "the unpressed move ends the drag");
            cx.SimulateMouseMove(At(StripX, 90), MouseButton.Left);
            Assert.Near(-250f, p.Scroll.Offset.Y, 0.01f, "no drag after it");
        });

        t.Test("a press on the track pages one viewport toward the pointer", () =>
        {
            var p = new Probe();
            using var cx = Open(p);
            cx.SimulateClick(At(StripX, 80));
            Assert.Equal(-100f, p.Scroll.Offset.Y, "below the thumb: one page down");
            cx.SimulateClick(At(StripX, 80), button: MouseButton.Left);
            Assert.Equal(-200f, p.Scroll.Offset.Y, "again");
            cx.SimulateClick(At(StripX, 5)); // thumb now at 2 + 80 * 200 / 500 = 34
            Assert.Equal(-100f, p.Scroll.Offset.Y, "above the thumb: one page up");
            cx.SimulateClick(At(StripX, 3));
            cx.SimulateClick(At(StripX, 3));
            Assert.Equal(0f, p.Scroll.Offset.Y, "clamped at the top");
            Assert.Equal(0, p.RowPresses + p.RowClicks, "the rows under the track saw no press or click");
        });

        t.Test("presses on the scrollbar don't reach the content under it or move focus; presses beside it do", () =>
        {
            var p = new Probe();
            using var cx = Open(p);
            cx.Update(_ => p.Focus!.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.SimulateClick(At(StripX, 10));
            cx.SimulateClick(At(StripX, 10), button: MouseButton.Right);
            cx.SimulateClick(At(StripX, 60));
            Assert.Equal(0, p.RowPresses + p.RowClicks, "nothing reached the rows");
            Assert.True(p.Focus!.IsFocused(cx.Window!), "focus did not move");
            cx.SimulateClick(At(80, 60)); // left of the 14 px strip
            Assert.Equal(1, p.RowPresses, "a row next to the strip gets its press");
            Assert.Equal(1, p.RowClicks, "and its click");
        });

        t.Test("the cursor is an arrow over the scrollbar and while dragging; the wheel still scrolls over it", () =>
        {
            var p = new Probe();
            using var cx = Open(p);
            cx.SimulateMouseMove(At(50, 50));
            Assert.Equal(CursorStyle.IBeam, cx.Window!.CurrentCursorStyle, "the rows' text cursor");
            cx.SimulateMouseMove(At(StripX, 50));
            Assert.Equal(CursorStyle.Arrow, cx.Window!.CurrentCursorStyle, "over the strip");
            cx.SimulateScroll(At(StripX, 50), new Point(0, -40));
            Assert.Equal(-40f, p.Scroll.Offset.Y, "the wheel over the strip scrolls the container");
            var thumb = Thumb(cx)!.Value;
            cx.SimulateMouseDown(new Point(StripX, thumb.Top + 4));
            cx.SimulateMouseMove(At(50, 60), MouseButton.Left);
            Assert.Equal(CursorStyle.Arrow, cx.Window!.CurrentCursorStyle, "dragging over the rows");
            cx.SimulateMouseUp(At(50, 60));
            cx.SimulateMouseMove(At(50, 61));
            Assert.Equal(CursorStyle.IBeam, cx.Window!.CurrentCursorStyle, "after the drag");
        });

        t.Test("the thumb widens and darkens while hovered or dragged", () =>
        {
            var p = new Probe();
            using var cx = Open(p);
            cx.SimulateMouseMove(At(50, 50));
            Assert.Near(6f, Thumb(cx)!.Value.Width, 0.01f, "idle");
            cx.SimulateMouseMove(At(StripX, 50));
            Assert.Near(10f, Thumb(cx)!.Value.Width, 0.01f, "hovered");
            cx.SimulateMouseDown(At(StripX, 10));
            cx.SimulateMouseMove(At(50, 30), MouseButton.Left);
            Assert.Near(10f, Thumb(cx)!.Value.Width, 0.01f, "dragged with the pointer off the strip");
            cx.SimulateMouseUp(At(50, 30));
            Assert.Near(6f, Thumb(cx)!.Value.Width, 0.01f, "released off the strip");
        });

        t.Test("a horizontal scrollbar drags and pages along x; ScrollbarHidden leaves the edge to the content", () =>
        {
            var h = new ScrollHandle();
            bool hide = false;
            int presses = 0;
            using var cx = Harness.Open((_, _) => Div().Id("h").W(100).H(40).OverflowXScroll().When(hide, d => d.ScrollbarHidden())
                .TrackScroll(h).Flex().FlexRow()
                .Children(Enumerable.Range(0, 10).Select(i => (IIntoElement)Div().Id(i).W(60).H(40).FlexNone()
                    .OnMouseDown(MouseButton.Left, (_, _, _) => presses++))));
            // Range 500, track 96, thumb max(16, 96 * 100 / 600) = 16.
            cx.SimulateMouseMove(new Point(10, 35));
            cx.SimulateMouseDown(new Point(10, 35));
            cx.SimulateMouseMove(new Point(50, 0), MouseButton.Left);
            cx.SimulateMouseUp(new Point(50, 0));
            Assert.Near(-250f, h.Offset.X, 0.01f, "dragged 40 of 80 px");
            cx.SimulateClick(new Point(5, 35));
            Assert.Near(-150f, h.Offset.X, 0.01f, "left of the thumb: one page left");
            Assert.Equal(0, presses, "the cells under the strip saw no press");
            hide = true; cx.Window!.Refresh(); cx.RunUntilParked();
            cx.SimulateClick(new Point(5, 35));
            Assert.Equal(1, presses, "hidden scrollbar: the cell gets the press");
            Assert.Near(-150f, h.Offset.X, 0.01f, "and nothing scrolls");
        });

        t.Test("an invisible scroll container leaves no scrollbar strip over what is behind it", () =>
        {
            int presses = 0;
            using var cx = Harness.Open((_, _) => Div().Relative().W(100).H(100)
                .Child(Div().Id("below").Size(Length.Full).OnMouseDown(MouseButton.Left, (_, _, _) => presses++))
                .Child(Div().Id("v").Absolute().Top(0).Left(0).W(100).H(100).Invisible().OverflowYScroll().Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone()))));
            cx.SimulateClick(new Point(StripX, 50));
            Assert.Equal(1, presses, "the div behind the invisible container's edge gets the press");
        });

        t.Test("nested containers: the inner scrollbar drags the inner container only", () =>
        {
            var outer = new ScrollHandle(); var inner = new ScrollHandle();
            using var cx = Harness.Open((_, _) => Div().Id("outer").W(200).H(200).OverflowYScroll().TrackScroll(outer).Flex().FlexCol()
                .Child(Div().Id("inner").W(100).H(100).FlexNone().OverflowYScroll().TrackScroll(inner).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().H(30).W(100).FlexNone())))
                .Child(Div().H(400).W(200).FlexNone()));
            cx.SimulateMouseMove(new Point(StripX, 10));
            cx.SimulateMouseDown(new Point(StripX, 10));
            cx.SimulateMouseMove(new Point(StripX, 50), MouseButton.Left);
            cx.SimulateMouseUp(new Point(StripX, 50));
            Assert.Near(-250f, inner.Offset.Y, 0.01f, "inner dragged");
            Assert.Equal(0f, outer.Offset.Y, "outer untouched");
            cx.SimulateScroll(new Point(StripX, 50), new Point(0, -40));
            Assert.Near(-290f, inner.Offset.Y, 0.01f, "the wheel over the inner strip scrolls the inner container");
        });

        t.Test("edge content is clickable when auto-hide bar is idle, and in the 10-14 px band when always-visible", () =>
        {
            var scroll = new ScrollHandle();
            int closeClicks = 0, bandClicks = 0;
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow(() => new TestView((_, _) =>
                Div().Id("scroller").W(100).H(100).OverflowYScroll().TrackScroll(scroll).Flex().FlexCol()
                    .Child(Div().Id("r0").W(100).H(30).FlexNone().Relative()
                        .Child(Div().Id("band-btn").Absolute().Left(86).Top(4).W(4).H(20)
                            .Role(AccessibilityRole.Button).AriaLabel("Band")
                            .OnClick((_, _, _) => bandClicks++))
                        .Child(Div().Id("close-btn").Absolute().Left(88).Top(4).W(10).H(20)
                            .Role(AccessibilityRole.Button).AriaLabel("Close")
                            .OnClick((_, _, _) => closeClicks++)))
                    .Children(Enumerable.Range(1, 19).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone()))));
            using var ui = UiSession.Headless(cx);
            Assert.Null(Thumb(cx), "auto-hide bar starts hidden");
            ui.GetByRole(AccessibilityRole.Button, "Close").Click();
            Assert.Equal(1, closeClicks, "edge button at x=88..98 is clickable while auto-hide bar is idle");

            // Reveal by scrolling, then wait past the auto-hide timeout: edge button becomes clickable again.
            ui.Mouse.Wheel(new Point(40, 50), 0, 20);
            Assert.True(Thumb(cx) is not null, "scrolling reveals the bar");
            ui.AdvanceClock(TimeSpan.FromMilliseconds(1300));
            Assert.Null(Thumb(cx), "auto-hide hides the bar again after idle delay");
            ui.GetByRole(AccessibilityRole.Button, "Close").Click();
            Assert.Equal(2, closeClicks, "edge button clickable again after bar auto-hides");

            // Always-visible mode: the 10..14 px band (x=86..90) outside the 10 px idle strip stays clickable.
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.Page));
            ui.Settle();
            Assert.True(Thumb(cx) is not null, "always-visible shows thumb");
            ui.Mouse.Move(new Point(40, 50));
            ui.GetByRole(AccessibilityRole.Button, "Band").Click();
            Assert.Equal(1, bandClicks, "10..14 px edge band stays clickable while always-visible thumb is idle");
        });

        t.Test("auto-hide scrollbar strip is grabbable when visible and stays visible while hovered or dragged", () =>
        {
            var scroll = new ScrollHandle();
            int rowClicks = 0;
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow(() => new TestView((_, _) =>
                Div().Id("scroller").W(100).H(100).OverflowYScroll().TrackScroll(scroll).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone()
                        .OnClick((_, _, _) => rowClicks++)))));
            using var ui = UiSession.Headless(cx);
            Assert.Null(Thumb(cx), "starts hidden");

            // Reveal via wheel scroll.
            ui.Mouse.Wheel(new Point(40, 50), 0, 10);
            var revealed = Thumb(cx);
            Assert.True(revealed is not null, "thumb painted after scroll");

            // Hovering the strip widens it and pauses auto-hide past the timeout.
            ui.Mouse.Move(new Point(StripX, 50));
            Assert.Near(10f, Thumb(cx)!.Value.Width, 0.01f, "widened on hover");
            ui.AdvanceClock(TimeSpan.FromMilliseconds(2500));
            Assert.True(Thumb(cx) is not null, "stays visible while hovered");

            // Drag the thumb to the bottom; content behind sees no click.
            var thumb = Thumb(cx)!.Value;
            cx.SimulateMouseDown(new Point(StripX, thumb.Center.Y));
            cx.SimulateMouseMove(new Point(20, 500), MouseButton.Left);
            ui.AdvanceClock(TimeSpan.FromMilliseconds(2500));
            Assert.True(Thumb(cx) is not null, "stays visible while dragging off-strip");
            Assert.Equal(-500f, scroll.Offset.Y, "dragged to exact bottom");
            cx.SimulateMouseUp(new Point(20, 500));
            Assert.Equal(0, rowClicks, "dragging the visible strip leaked no clicks");

            // Released off-strip: auto-hides after the delay.
            ui.AdvanceClock(TimeSpan.FromMilliseconds(1300));
            Assert.Null(Thumb(cx), "hides after drag release off-strip");
        });

        t.Test("no scrollbar thumb or hit strip when content does not overflow", () =>
        {
            int edgeClicks = 0, bottomClicks = 0, tinyClicks = 0;
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow(() => new TestView((_, _) =>
                Div().Flex().FlexCol().Gap(10)
                    .Child(Div().Id("fits").W(100).H(100).OverflowScroll().Relative()
                        .Child(Div().Id("edge").Absolute().Left(90).Top(10).W(10).H(20)
                            .Role(AccessibilityRole.Button).AriaLabel("RightEdge")
                            .OnClick((_, _, _) => edgeClicks++))
                        .Child(Div().Id("bottom").Absolute().Left(10).Top(90).W(20).H(10)
                            .Role(AccessibilityRole.Button).AriaLabel("BottomEdge")
                            .OnClick((_, _, _) => bottomClicks++)))
                    .Child(Div().Id("tiny").W(100).H(14).OverflowYScroll().Flex().FlexCol()
                        .Child(Div().Id("t0").W(100).H(24).FlexNone().Relative()
                            .Child(Div().Id("tiny-btn").Absolute().Left(90).Top(0).W(10).H(14)
                                .Role(AccessibilityRole.Button).AriaLabel("TinyEdge")
                                .OnClick((_, _, _) => tinyClicks++))))));
            using var ui = UiSession.Headless(cx);
            Assert.Null(Thumb(cx), "no thumb without overflow or when track has no travel");
            ui.GetByRole(AccessibilityRole.Button, "RightEdge").Click();
            ui.GetByRole(AccessibilityRole.Button, "BottomEdge").Click();
            ui.GetByRole(AccessibilityRole.Button, "TinyEdge").Click();
            Assert.Equal(1, edgeClicks, "right edge clickable when no overflow");
            Assert.Equal(1, bottomClicks, "bottom edge clickable when no overflow");
            Assert.Equal(1, tinyClicks, "tiny container without thumb travel inserts no strip");
        });

        t.Test("track click follows JumpToClick vs Page platform setting", () =>
        {
            var scroll = new ScrollHandle();
            var list = new ListState(200);
            using var cx = TestAppContext.New(new Size(240, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow(() => new TestView((_, _) =>
                Div().Flex().FlexRow().Gap(20)
                    .Child(Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(scroll).Flex().FlexCol()
                        .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone())))
                    .Child(Ui.List(list, (i, _, _) => Div().Id(("l", i)).W(100).H(20)).W(100).H(100))));
            using var ui = UiSession.Headless(cx);

            // Page mode: clicking at y=80 (below the 2..18 thumb) scrolls by one viewport (-100), not to y=80.
            ui.Mouse.Click(new Point(StripX, 80));
            Assert.Equal(-100f, scroll.Offset.Y, "Page mode scrolls one viewport");

            // JumpToClick mode: clicking at track center y=50 centers the 16 px thumb at 42..58 -> -250.
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.JumpToClick));
            ui.Settle();
            ui.Mouse.Click(new Point(StripX, 50));
            Assert.Near(-250f, scroll.Offset.Y, 0.01f, "JumpToClick centers thumb at track midpoint");
            ui.Mouse.Click(new Point(StripX, 95));
            Assert.Equal(-500f, scroll.Offset.Y, "JumpToClick near end reaches bottom");
            ui.Mouse.Click(new Point(StripX, 5));
            Assert.Equal(0f, scroll.Offset.Y, "JumpToClick near start reaches top");

            // Ui.List also jumps to the clicked spot (x=120..220, strip at x=215).
            ui.Mouse.Click(new Point(215, 95));
            Assert.Equal(200, list.VisibleRange.End, "Ui.List JumpToClick near end reaches last row");
        });

        t.Test("Alt-clicking the track inverts Page and JumpToClick modes", () =>
        {
            var scroll = new ScrollHandle();
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow(() => new TestView((_, _) =>
                Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(scroll).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone()))));
            using var ui = UiSession.Headless(cx);

            // Page mode + Alt -> JumpToClick (y=50 -> -250).
            ui.Mouse.Click(new Point(StripX, 50), new ClickOptions { Modifiers = new Modifiers(Alt: true) });
            Assert.Near(-250f, scroll.Offset.Y, 0.01f, "Alt-click in Page mode jumps to spot");

            // JumpToClick mode + Alt -> Page (y=90 below thumb -> one page down to -350).
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.JumpToClick));
            ui.Settle();
            ui.Mouse.Click(new Point(StripX, 90), new ClickOptions { Modifiers = new Modifiers(Alt: true) });
            Assert.Near(-350f, scroll.Offset.Y, 0.01f, "Alt-click in JumpToClick mode pages one viewport");
        });

        t.Test("always-visible setting keeps scrollbars painted indefinitely", () =>
        {
            var scroll = new ScrollHandle();
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow(() => new TestView((_, _) =>
                Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(scroll).Flex().FlexCol()
                    .Children(Enumerable.Range(0, 20).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone()))));
            using var ui = UiSession.Headless(cx);
            Assert.True(Thumb(cx) is not null, "painted on initial frame without scrolling");
            ui.Mouse.Wheel(new Point(40, 50), 0, 50);
            ui.AdvanceClock(TimeSpan.FromSeconds(10));
            Assert.True(Thumb(cx) is not null, "still painted long after scroll in always-visible mode");
        });

        t.Test("runtime platform scrollbar settings change updates cached views immediately", () =>
        {
            var scroll = new ScrollHandle();
            int edgeClicks = 0;
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.Page));
            Entity<TestView>? child = null;
            cx.OpenWindow((_, c) =>
            {
                child = c.New(() => new TestView((_, _) =>
                    Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(scroll).Flex().FlexCol()
                        .Child(Div().Id("r0").W(100).H(30).FlexNone().Relative()
                            .Child(Div().Id("edge-btn").Absolute().Left(88).Top(4).W(10).H(20)
                                .Role(AccessibilityRole.Button).AriaLabel("Edge")
                                .OnClick((_, _, _) => edgeClicks++)))
                        .Children(Enumerable.Range(1, 19).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone()))));
                return c.New(() => new TestView((_, _) => Div().Child(child)));
            });
            using var ui = UiSession.Headless(cx);
            Assert.Null(Thumb(cx), "hidden initially under AutoHide=true");

            // Switch to always-visible + JumpToClick at runtime without notifying any view manually.
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: false, TrackClick: ScrollbarTrackClick.JumpToClick));
            ui.Settle();
            Assert.True(Thumb(cx) is not null, "cached view repainted thumb immediately on AutoHide=false");
            ui.Mouse.Click(new Point(StripX, 50));
            Assert.Near(-250f, scroll.Offset.Y, 0.01f, "new JumpToClick setting took effect at runtime");

            // Switch back to AutoHide=true + Page at runtime.
            ui.Mouse.Move(new Point(40, 50));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.Page));
            ui.Settle();
            Assert.Null(Thumb(cx), "idle thumb hides immediately on AutoHide=true");
            scroll.ScrollToTop();
            ui.AdvanceClock(TimeSpan.FromMilliseconds(1300));
            Assert.Null(Thumb(cx));
            ui.GetByRole(AccessibilityRole.Button, "Edge").Click();
            Assert.Equal(1, edgeClicks, "edge button clickable again after switching back to AutoHide=true");
        });

        t.Test("focused scroll containers handle PageDown, PageUp, Home and End without overriding child handlers", () =>
        {
            var scroll = new ScrollHandle();
            var list = new ListState(100);
            FocusHandle? divFocus = null, listFocus = null, childFocus = null;
            int childKeys = 0;
            using var cx = TestAppContext.New(new Size(320, 200));
            cx.Platform.SimulateScrollbarSettingsChange(new ScrollbarSettings(AutoHide: true, TrackClick: ScrollbarTrackClick.Page));
            cx.OpenWindow((_, c) =>
            {
                divFocus = c.FocusHandle().TabStop(true);
                listFocus = c.FocusHandle().TabStop(true);
                childFocus = c.FocusHandle().TabStop(true);
                return c.New(() => new TestView((_, _) =>
                    Div().Flex().FlexRow().Gap(10)
                        .Child(Div().Id("v").W(100).H(100).OverflowYScroll().TrackScroll(scroll).TrackFocus(divFocus).Flex().FlexCol()
                            .Child(Div().Id("child-trap").W(100).H(30).FlexNone().TrackFocus(childFocus)
                                .OnKeyDown((e, _, app) => { if (e.Keystroke.Key == "pagedown") { childKeys++; app.StopPropagation(); } }))
                            .Children(Enumerable.Range(1, 19).Select(i => (IIntoElement)Div().Id(i).W(100).H(30).FlexNone())))
                        .Child(Ui.List(list, (i, _, _) => Div().Id(("l", i)).W(100).H(20)).W(100).H(100).TrackFocus(listFocus))));
            });
            using var ui = UiSession.Headless(cx);
            Assert.Null(Thumb(cx), "starts hidden");

            // Focused scrollable Div: PageDown reveals scrollbar and scrolls one page, End/PageUp/Home work.
            cx.Update(_ => divFocus!.Focus(cx.Window!));
            ui.Settle();
            ui.Keyboard.Press("pagedown");
            Assert.Equal(-100f, scroll.Offset.Y, "PageDown scrolls one viewport");
            Assert.True(Thumb(cx) is not null, "keyboard scroll reveals auto-hide scrollbar");
            ui.Keyboard.Press("end");
            Assert.Equal(-500f, scroll.Offset.Y, "End scrolls to bottom");
            ui.Keyboard.Press("pageup");
            Assert.Equal(-400f, scroll.Offset.Y, "PageUp scrolls up one viewport");
            ui.Keyboard.Press("home");
            Assert.Equal(0f, scroll.Offset.Y, "Home scrolls to top");

            // Focused child that stops propagation prevents the scroll container from scrolling.
            cx.Update(_ => childFocus!.Focus(cx.Window!));
            ui.Settle();
            ui.Keyboard.Press("pagedown");
            Assert.Equal(1, childKeys, "child handler received PageDown");
            Assert.Equal(0f, scroll.Offset.Y, "scroll container respected StopPropagation");

            // Focused Ui.List: PageDown, End, PageUp, Home.
            cx.Update(_ => listFocus!.Focus(cx.Window!));
            ui.Settle();
            ui.Keyboard.Press("pagedown");
            Assert.Equal(new ListOffset(5, 0), list.LogicalScrollTop, "Ui.List PageDown");
            ui.Keyboard.Press("end");
            Assert.Equal(100, list.VisibleRange.End, "Ui.List End reaches last item");
            ui.Keyboard.Press("pageup");
            Assert.True(list.LogicalScrollTop.ItemIndex < 95, "Ui.List PageUp scrolls up");
            ui.Keyboard.Press("home");
            Assert.Equal(new ListOffset(0, 0), list.LogicalScrollTop, "Ui.List Home returns to top");
        });
    });
}
