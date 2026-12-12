namespace Gpx.Input.Tests;

static class ComponentTests
{
    internal static void ExpectTextAfterKeys(this TestAppContext cx, Entity<TextInput> input, string keys, string expected, string? message = null)
    {
        cx.SimulateKeystrokes(keys);
        Assert.Equal(expected, cx.Read(input).Text, message ?? $"after {keys}");
    }

    public static void Register(TestRegistry t)
    {
        t.Group("textinput", t =>
        {
            t.Test("typing/keystrokes and SimulateInput insert at the caret; events fire", () =>
            {
                using var cx = Harness.OpenInput(out var input);
                var changes = new List<string>();
                cx.Update(app => app.Subscribe<TextInput, TextInputChanged>(input, (_, e, _) => changes.Add(e.Text)));
                cx.SimulateKeystrokes("h shift-i space");
                cx.SimulateInput("there");
                Assert.Equal("hI there", cx.Read(input).Text);
                Assert.Equal("hI there", changes[^1]);
                Assert.Equal(8, changes.Count);
            });
            t.Test("editing/backspace removes whole emoji and combining clusters; alt-backspace deletes a word", () =>
            {
                using var cx = Harness.OpenInput(out var input, "go \U0001F468\u200D\U0001F469\u200D\U0001F467 cafe\u0301");
                cx.ExpectTextAfterKeys(input, "backspace", "go \U0001F468\u200D\U0001F469\u200D\U0001F467 caf");
                cx.ExpectTextAfterKeys(input, Harness.Word + "-backspace", "go \U0001F468\u200D\U0001F469\u200D\U0001F467 ");
                cx.ExpectTextAfterKeys(input, "backspace backspace", "go ");
            });
            t.Test("selection/shift-arrows, cmd-a and typing over the selection; undo/redo", () =>
            {
                using var cx = Harness.OpenInput(out var input, "hello world");
                cx.SimulateKeystrokes(Harness.Word + "-shift-left");
                Assert.Equal("world", cx.Read(input).Model.SelectedText);
                cx.SimulateInput("there");
                Assert.Equal("hello there", cx.Read(input).Text);
                cx.ExpectTextAfterKeys(input, "secondary-a x", "x");
                cx.ExpectTextAfterKeys(input, "secondary-z", "hello there");
                cx.ExpectTextAfterKeys(input, "secondary-shift-z", "x");
            });
            t.Test("clipboard/cut, copy and paste use the (headless) clipboard", () =>
            {
                using var cx = Harness.OpenInput(out var input, "abc def");
                cx.SimulateKeystrokes(Harness.Word + "-shift-left secondary-x");
                Assert.Equal("def", cx.ClipboardText);
                Assert.Equal("abc ", cx.Read(input).Text);
                cx.ExpectTextAfterKeys(input, Harness.LineStart + " secondary-v", "defabc ");
                cx.SimulateKeystrokes("secondary-a secondary-c");
                Assert.Equal("defabc ", cx.ClipboardText);
            });
            t.Test("ime/marked text is underlined, replaced while composing and committed once", () =>
            {
                using var cx = Harness.OpenInput(out var input, "x");
                cx.SimulateImeCompose("に");
                cx.SimulateImeCompose("にほ");
                var m = cx.Read(input).Model;
                Assert.Equal("xにほ", m.Text);
                Assert.Equal(new Utf16Range(1, 3), m.MarkedRange);
                var scene = cx.Scene()!;
                Assert.True(scene.Underlines.Count > 0, "marked range painted with an underline");
                var h = cx.PlatformWindow().InputHandler!;
                Assert.Equal(new Utf16Range(1, 3), h.MarkedTextRange());
                var b = h.BoundsForRange(new Utf16Range(1, 3));
                Assert.True(b is { Width: > 0 } bb && bb.Top >= 0, "candidate window anchor rect");
                cx.SimulateImeCommit("日本");
                Assert.Equal("x日本", cx.Read(input).Text);
                Assert.Null(cx.Read(input).Model.MarkedRange);
                cx.ExpectTextAfterKeys(input, "secondary-z", "x", "the whole composition is one undo step");
            });
            t.Test("mouse/click places caret, double click selects a word, drag selects", () =>
            {
                using var cx = Harness.OpenInput(out var input, "alpha beta");
                // Headless glyph advance is 0.5em = 8 px at 16 px font: "alpha " ends at 48 px.
                var origin = cx.Read(input).LastBounds!.Value.Origin;
                cx.SimulateClick(new Point(origin.X + 8 * 2 + 1, origin.Y + 5));
                Assert.Equal(2, cx.Read(input).Model.Caret);
                cx.SimulateClick(new Point(origin.X + 8 * 7 + 1, origin.Y + 5));
                cx.SimulateClick(new Point(origin.X + 8 * 7 + 1, origin.Y + 5));
                Assert.Equal("beta", cx.Read(input).Model.SelectedText);
                cx.AdvanceClock(TimeSpan.FromSeconds(1));
                cx.SimulateDrag(new Point(origin.X + 1, origin.Y + 5), new Point(origin.X + 8 * 5 + 1, origin.Y + 5));
                Assert.Equal("alpha", cx.Read(input).Model.SelectedText);
            });
            t.Test("submit/enter emits TextInputSubmitted and OnSubmit; placeholder shows when empty", () =>
            {
                using var cx = Harness.OpenInput(out var input, "", "Search…");
                string? submitted = null; string? cb = null;
                cx.Update(app => app.Subscribe<TextInput, TextInputSubmitted>(input, (_, e, _) => submitted = e.Text));
                cx.Update(app => input.Update(app, (t, _) => t.SetOnSubmit((s, _, _) => cb = s)));
                var glyphsEmpty = cx.Scene()!.MonochromeSprites.Count;
                Assert.True(glyphsEmpty > 0, "placeholder glyphs painted");
                cx.SimulateInput("q");
                cx.SimulateKeystrokes("enter");
                Assert.Equal("q", submitted); Assert.Equal("q", cb);
            });
            t.Test("scroll/long text scrolls horizontally to keep the caret visible", () =>
            {
                using var cx = Harness.OpenInput(out var input, new string('w', 100));
                cx.SimulateKeystrokes("end");
                var t1 = cx.Read(input);
                Assert.True(t1.ScrollX < 0, "scrolled left to show the caret at the end");
                cx.SimulateKeystrokes("home");
                Assert.Near(0, cx.Read(input).ScrollX);
            });
        });
    }
}
