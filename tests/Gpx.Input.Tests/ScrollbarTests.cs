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
            cx.SimulateClick(new Point(87, 60));
            Assert.Equal(0, presses);
            Assert.Equal(10f, Thumb(cx)!.Value.Width);
            cx.SimulateClick(new Point(85, 60));
            Assert.Equal(1, presses);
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
    });
}
