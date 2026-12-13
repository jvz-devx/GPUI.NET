// Window.RequestAutoscroll: a multi-line TextInput inside a scrolling container keeps its caret in view while the caret moves
// or the text changes, and leaves the scroll position alone otherwise. Headless lines are 20 px apart here (TestView default).

namespace Gpx.Input.Tests;

static class AutoscrollTests
{
    const float ViewHeight = 60;

    sealed class Rig : IDisposable
    {
        public TestAppContext Cx = null!;
        public Entity<TextInput> Input = null!;
        public readonly ScrollHandle Scroll = new();
        public TextInput T => Cx.Read(Input);
        public void Dispose() => Cx.Dispose();

        // The painted caret quad, in logical px.
        public Bounds Caret()
        {
            float k = Cx.Window!.ScaleFactor;
            var quads = Cx.Scene()!.Quads;
            for (int i = 0; i < quads.Count; i++)
                if (MathF.Abs(quads[i].Bounds.Width / k - TextInput.CaretWidth) < 0.01f)
                {
                    var b = quads[i].Bounds;
                    return new Bounds(b.Left / k, b.Top / k, b.Width / k, b.Height / k);
                }
            throw new AssertionException("no caret painted");
        }

        public void Keys(string keys) { Cx.SimulateKeystrokes(keys); Cx.RunUntilParked(); Cx.Draw(); }
    }

    static Rig Open(int lines)
    {
        var r = new Rig();
        TextInput.DefaultBlinkInterval = null;
        r.Cx = Harness.OpenInput(out r.Input, container: () => Div().Id("scroller").W(200).H(ViewHeight).OverflowYScroll().TrackScroll(r.Scroll),
            configure: field =>
            {
                field.MultiLine = true;
                field.Model.SetText(string.Join("\n", Enumerable.Range(1, lines).Select(i => "line " + i)));
                field.Model.MoveTo(0, false);
            });
        r.Cx.Draw();
        return r;
    }

    static void AssertCaretVisible(Rig r, string when)
    {
        var caret = r.Caret();
        var view = r.Scroll.Bounds;
        Assert.True(caret.Top >= view.Top - 0.01f && caret.Bottom <= view.Bottom + 0.01f,
            $"{when}: caret {caret} outside the scroll view {view} (offset {r.Scroll.Offset})");
    }

    public static void Register(TestRegistry t) => t.Group("autoscroll", t =>
    {
        // R15-NOTES dogfood: typing past the bottom of the Notes editor left the caret below the visible area.
        t.Test("a multi-line TextInput in a scrolling div keeps the caret visible as it moves down, types and moves back up", () =>
        {
            using var r = Open(20);
            Assert.True(r.Scroll.MaxOffset.Height > 0, "the text is taller than the scroll view");
            AssertCaretVisible(r, "start");
            for (int i = 1; i < 20; i++) { r.Keys("down"); AssertCaretVisible(r, $"down #{i}"); }
            Assert.Near(-r.Scroll.MaxOffset.Height, r.Scroll.Offset.Y, 0.5f, "the last line shows at the bottom");
            r.Keys("enter n e w");
            AssertCaretVisible(r, "typing a new last line");
            for (int i = 1; i <= 21; i++) { r.Keys("up"); AssertCaretVisible(r, $"up #{i}"); }
            Assert.Near(0, r.Scroll.Offset.Y, 0.5f, "back at the top");
        });

        t.Test("without a caret move the scroll position stays where the app or the wheel put it", () =>
        {
            using var r = Open(20);
            r.Keys("down");
            r.Cx.Update(_ => r.Scroll.ScrollToBottom());
            r.Cx.RunUntilParked();
            r.Cx.Draw();
            r.Cx.Draw();
            Assert.Near(-r.Scroll.MaxOffset.Height, r.Scroll.Offset.Y, 0.5f, "frames without input do not scroll back to the caret");
            r.Cx.Update(app => r.Input.Update(app, (f, c) => f.SetText("one\ntwo\nthree\nfour\nfive\nsix\nseven", c)));
            r.Cx.RunUntilParked();
            r.Cx.Draw();
            r.Cx.Update(_ => r.Scroll.ScrollToTop());
            r.Cx.RunUntilParked();
            r.Cx.Draw();
            r.Cx.Update(app => r.Input.Update(app, (f, c) => f.SetText(string.Join("\n", Enumerable.Range(1, 30).Select(i => "row " + i)), c)));
            r.Cx.RunUntilParked();
            r.Cx.Draw();
            Assert.Equal(r.T.Text.Length, r.T.Model.Caret, "SetText puts the caret at the end");
            Assert.Near(0, r.Scroll.Offset.Y, 0.5f, "SetText moves the caret without scrolling to it");
        });
    });
}
