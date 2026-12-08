using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// A cached view that prepaints again on a hit (scroll, RefreshPaint) refills its previous state, captures and paint record
// instead of allocating them. These tests pin what that reuse must not change.
static class CachedViewReuseTests
{
    sealed class Counter { public int Value; }

    static readonly Rgba[] Colors = [Rgba.FromRgb(0x336699), Rgba.FromRgb(0x993366), Rgba.FromRgb(0x669933), Rgba.FromRgb(0x996633)];

    public static void Register(TestRegistry tests) => tests.Group("cached view reuse", tests =>
    {
        tests.Test("a top-level paint record that owns its buffer is refilled in place, one with children is not", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            PaintRecord? owned = null, parent = null;
            var color = Rgba.White;
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => true, (bounds, _, window, _) =>
            {
                var mark = window.MarkPaint(owned);
                window.PaintQuad(Ui.Fill(bounds, color));
                owned = window.CapturePaint(mark, null);
                window.EndPaintCapture(mark);

                var outer = window.MarkPaint(parent);
                var nested = window.MarkPaint();
                window.PaintQuad(Ui.Fill(bounds, color));
                window.CapturePaint(nested, null);
                window.EndPaintCapture(nested);
                parent = window.CapturePaint(outer, null);
                window.EndPaintCapture(outer);
            }).Size(20)));

            var firstOwned = owned!;
            var firstBuffer = firstOwned.Buffer;
            var firstScene = firstBuffer.Scene;
            var firstParent = parent!;
            color = Rgba.Black;
            cx.Draw();

            var refilled = owned!;
            Assert.True(ReferenceEquals(firstOwned, refilled) && ReferenceEquals(firstBuffer, refilled.Buffer), "the owned record and buffer are refilled");
            Assert.True(ReferenceEquals(firstScene, refilled.Buffer.Scene), "the snapshot reuses the buffer's scene storage");
            Assert.Equal(Rgba.Black, refilled.Buffer.Scene.Quads[0].Background.Color0);
            Assert.True(refilled.OwnsBuffer && refilled.Replayable, "the refilled record owns its buffer and can replay");
            Assert.False(ReferenceEquals(firstParent, parent), "a record with children is not refilled");
            Assert.Equal(Rgba.White, firstParent.Buffer.Scene.Quads[0].Background.Color0);
        });

        tests.Test("a paint record that owns its buffer is not refilled while another record captures", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            PaintRecord? loose = null, nested = null;
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => true, (bounds, _, window, _) =>
            {
                if (loose is null)
                {
                    var mark = window.MarkPaint();
                    window.PaintQuad(Ui.Fill(bounds, Rgba.White));
                    loose = window.CapturePaint(mark, null);
                    window.EndPaintCapture(mark);
                    return;
                }
                var outer = window.MarkPaint();
                var inner = window.MarkPaint(loose);
                window.PaintQuad(Ui.Fill(bounds, Rgba.Black));
                nested = window.CapturePaint(inner, null);
                window.EndPaintCapture(inner);
                window.CapturePaint(outer, null);
                window.EndPaintCapture(outer);
            }).Size(20)));

            var first = loose!;
            Assert.True(first.OwnsBuffer, "the top-level record owns its buffer");
            cx.Draw();

            Assert.True(nested is not null && !ReferenceEquals(first, nested), "the nested capture is a new record");
            Assert.Equal(Rgba.White, first.Buffer.Scene.Quads[0].Background.Color0, "the earlier record keeps its paint");
        });

        tests.Test("a refilled paint record keeps no input, focus or accessibility state from its previous paint", () =>
        {
            var focus = new FocusId(7);
            var buffer = new PaintBuffer(default)
            {
                FocusOwners = new() { [focus] = new GlobalElementId(new ElementId("owner")) },
                SecureFocus = [focus],
                A11yActions = new() { [("node", AccessibilityAction.Click)] = static (_, _) => { } },
            };
            var record = new PaintRecord(buffer, default, accessibility: false)
            {
                OwnsBuffer = true, LastPaintedFrame = 9, HoverInput = new PaintInput(), A11yFocus = 2, A11yActiveDescendant = 3, GroupBinding = 4,
            };

            record.Restart(default, accessibility: true, groupFloor: 5);

            Assert.True(buffer.FocusOwners!.Count == 0 && buffer.SecureFocus!.Count == 0 && buffer.A11yActions!.Count == 0,
                "focus owners, secure focus and accessibility actions are cleared");
            Assert.True(record.HoverInput is null && record.InputHandler is null, "hover input and the input handler are cleared");
            Assert.True(!record.OwnsBuffer && record.LastPaintedFrame == 0 && record.Accessibility, "ownership, frame and accessibility start over");
            Assert.Equal(-1, record.A11yFocus);
            Assert.Equal(-1, record.A11yActiveDescendant);
            Assert.Equal(5UL, record.GroupFloor);
            Assert.Equal(ulong.MaxValue, record.GroupBinding);
        });

        tests.Test("after RefreshPaint frames, a clean frame replays what the last one painted", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var color = Rgba.White;
            int paints = 0;
            var pane = cx.New(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => true, (bounds, _, window, _) =>
            {
                paints++;
                window.PaintQuad(Ui.Fill(bounds, color));
            }).Size(40)));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(80).Child(pane.ToAnyView().Cached(s => s.Size(40)))));
            var window = handle.Window;
            Rgba Shown() => cx.Scene()!.Quads.AsSpan()[0].Background.Color0;

            foreach (var next in Colors)
            {
                color = next;
                window.RefreshPaint();
                cx.RunUntilParked();
                Assert.Equal(next, Shown());
            }
            int replays = window.CachedViewReplays, painted = paints;
            color = Rgba.White;   // not tracked: only a repaint would show it
            handle.RootView.Notify(cx.App);
            cx.RunUntilParked();
            Assert.Equal(replays + 1, window.CachedViewReplays, "the clean frame replays");
            Assert.Equal(painted, paints);
            Assert.Equal(Colors[^1], Shown(), "the replay shows the last RefreshPaint");
            Assert.Equal(1, cx.Read(pane).Renders);
        });

        tests.Test("a cached view that scrolled over several frames does not replay paint from before the scroll", () =>
        {
            foreach (int frames in new[] { 2, 3, 4 })
            {
                using var cx = TestAppContext.New(new Size(100, 100));
                var scroll = new ScrollHandle();
                int clicks = 0;
                var pane = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(60).Id("row").Bg(Rgba.White).OnClick((_, _, _) => clicks++)));
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("scroll").Size(60).FlexCol().OverflowYScroll().TrackScroll(scroll)
                    .Child(Ui.Div().W(60).H(40).FlexNone()).Child(pane.ToAnyView().Cached(s => s.Size(60).FlexNone()))));
                var window = handle.Window;
                float Top() => cx.Scene()!.Quads.AsSpan().ToArray().Single(quad => quad.Background.Color0 == Rgba.White).Bounds.Top;
                float start = Top();

                for (int step = 0; step < frames; step++) cx.SimulateScroll(new Point(10, 10), new Point(0, -6), default, window);
                float moved = start - 6 * frames;
                Assert.Equal(moved, Top(), $"{frames} scroll frames");
                int replays = window.CachedViewReplays;
                for (int tick = 0; tick < 3; tick++)
                {
                    handle.RootView.Notify(cx.App);
                    cx.RunUntilParked();
                    Assert.Equal(moved, Top(), $"{frames} scroll frames, clean frame {tick}");
                }
                Assert.True(window.CachedViewReplays > replays, $"{frames} scroll frames: it replays once it stops moving");
                cx.SimulateClick(new Point(10, moved + 4));
                Assert.Equal(1, clicks, $"{frames} scroll frames: the click lands on the moved row");
                Assert.Equal(1, cx.Read(pane).Renders);
            }
        });

        tests.Test("a nested cached view's paint dependency invalidates after its parent scrolls, replays and refreshes paint", () =>
        {
            using var cx = TestAppContext.New(new Size(120, 120));
            var scroll = new ScrollHandle();
            var model = cx.New(() => new Counter());
            var child = cx.New(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => true,
                (bounds, _, window, app) => window.PaintQuad(Ui.Fill(bounds, Colors[model.Read(app).Value % Colors.Length]))).Size(30)));
            var parent = cx.New(() => new FnView((_, _, _) => Ui.Div().Size(60).Bg(Rgba.White).Child(child.ToAnyView().Cached(s => s.Size(30)))));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("scroll").Size(100).FlexCol().OverflowYScroll().TrackScroll(scroll)
                .Child(Ui.Div().W(60).H(40).FlexNone()).Child(parent.ToAnyView().Cached(s => s.Size(60).FlexNone()))
                .Child(Ui.Div().W(60).H(200).FlexNone())));
            var window = handle.Window;
            Rgba Shown() => cx.Scene()!.Quads.AsSpan().ToArray().Single(quad => Array.IndexOf(Colors, quad.Background.Color0) >= 0).Background.Color0;
            int value = 0;
            void Check(string when)
            {
                cx.Update(app => model.Update(app, (m, c) => { m.Value = ++value; c.Notify(); }));
                cx.RunUntilParked();
                Assert.Equal(Colors[value % Colors.Length], Shown(), when);
            }

            Check("at rest");
            cx.SimulateScroll(new Point(10, 10), new Point(0, -5), default, window);
            cx.SimulateScroll(new Point(10, 10), new Point(0, -5), default, window);
            Check("after two scroll frames");
            for (int tick = 0; tick < 2; tick++) { handle.RootView.Notify(cx.App); cx.RunUntilParked(); }
            Assert.True(window.CachedViewReplays > 0, "the parent replays");
            Check("after the parent replays");
            window.RefreshPaint();
            cx.RunUntilParked();
            window.RefreshPaint();
            cx.RunUntilParked();
            Check("after RefreshPaint frames");
            cx.SimulateScroll(new Point(10, 10), new Point(0, -5), default, window);
            Check("after another scroll frame");
        });
    });
}
