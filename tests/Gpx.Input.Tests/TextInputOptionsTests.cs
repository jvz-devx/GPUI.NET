// TextInput options: ReadOnly and MaxLength (TextEditModel), the theme-aware selection color, and MultiLine (line breaks, up/down
// with a kept x, line start/end, hit testing, per-line selection and IME geometry). Single-line fields keep their keys and layout.

namespace Gpx.Input.Tests;

static class TextInputOptionsTests
{
    static readonly string DocumentStart = OperatingSystem.IsMacOS() ? "cmd-up" : "ctrl-home";

    // Background colors of the quads the field painted in the last frame.
    static List<Rgba> QuadColors(TestAppContext cx)
    {
        var s = cx.Scene()!;
        var colors = new List<Rgba>();
        for (int i = 0; i < s.Quads.Count; i++) colors.Add(s.Quads[i].Background.Color0);
        return colors;
    }

    static void Refresh(TestAppContext cx) { cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked(); }

    public static void Register(TestRegistry t) => t.Group("textinput-options", t =>
    {
        t.Test("model/ReadOnly refuses typing, paste, cut, deletion, undo/redo and IME; movement, selection and SetText still work", () =>
        {
            var m = new TextEditModel();
            m.SetText("hello");
            Assert.True(m.Insert("!"));
            m.ReadOnly = true;
            Assert.False(m.Insert("x"), "typing");
            Assert.False(m.Paste("y"), "paste");
            Assert.False(m.Backspace(), "backspace");
            Assert.False(m.BackspaceWord(), "word backspace");
            Assert.False(m.BackspaceToStart(), "backspace to start");
            m.MoveHome(false);
            Assert.False(m.DeleteForward(), "delete");
            Assert.False(m.DeleteWordForward(), "word delete");
            Assert.False(m.Undo(), "undo");
            Assert.True(m.CanUndo, "the history is kept for later");
            Assert.False(m.Redo(), "redo");
            m.ReplaceAndMarkTextInRange(null, "に", null);
            Assert.Null(m.MarkedRange, "no composition");
            Assert.False(m.CommitComposition(null, "日"), "IME commit");
            Assert.False(m.ReplaceTextInRange(new Utf16Range(0, 1), "J"), "IME replace");
            m.SelectAll();
            Assert.Null(m.Cut(), "cut");
            Assert.Equal("hello!", m.Text);
            Assert.Equal("hello!", m.SelectedText, "the selection (copy) still works");
            m.MoveLeft(false);
            Assert.Equal(0, m.Caret, "movement still works");
            m.MoveWordRight(true);
            Assert.Equal("hello", m.SelectedText);
            m.SetText("set");
            Assert.Equal("set", m.Text, "SetText is the app's own call");
            m.ReadOnly = false;
            Assert.True(m.Insert("!"));
            Assert.Equal("set!", m.Text);
        });

        t.Test("model/MaxLength clamps typing, paste and IME commits to whole graphemes; SetText is not clamped; deletion still works", () =>
        {
            var m = new TextEditModel { MaxLength = 5 };
            m.SetText("abc");
            Assert.True(m.Insert("de"));
            Assert.Equal("abcde", m.Text);
            Assert.False(m.Insert("f"), "a full field ignores typing");
            Assert.True(m.Undo());
            Assert.Equal("abc", m.Text);
            Assert.False(m.CanUndo, "the refused keystroke left no undo step");

            m.SetText("ab");
            Assert.True(m.Paste("c\U0001F44D\U0001F3FDd"));
            Assert.Equal("abc", m.Text, "the emoji with its modifier (4 units) does not fit in the 2 left and is not split");
            m.SetText("abc");
            Assert.True(m.Paste("déf"));
            Assert.Equal("abcd", m.Text, "e + combining acute is one grapheme of 2 units");

            m.SetText("abcde");
            m.SetSelection(1, 4);
            Assert.True(m.Paste("XYZW"));
            Assert.Equal("aXYZe", m.Text, "the replaced selection frees its length");
            m.SetSelection(0, 1);
            Assert.False(m.Insert("\U0001F44D"), "nothing fits: no change");
            Assert.Equal("aXYZe", m.Text);
            Assert.Equal(new Utf16Range(0, 1), m.Selection, "the selection is kept rather than deleted");

            m.SetText("abc");
            m.ReplaceAndMarkTextInRange(null, "にほんご", null);
            Assert.Equal("abcにほんご", m.Text, "preedit may run past the limit while composing");
            Assert.True(m.CommitComposition(null, "日本語"));
            Assert.Equal("abc日本", m.Text, "the commit is clamped");
            Assert.Null(m.MarkedRange);

            m.SetText("abc");
            m.ReplaceAndMarkTextInRange(null, "にほんご", null);
            m.UnmarkText();
            Assert.Equal("abcにほ", m.Text, "unmarking keeps only the marked text that fits");
            Assert.Equal(5, m.Caret);
            Assert.Null(m.MarkedRange);

            m.SetText("abcdefgh");
            Assert.Equal("abcdefgh", m.Text, "SetText is not clamped");
            Assert.False(m.Insert("x"));
            Assert.True(m.Backspace());
            Assert.Equal("abcdefg", m.Text, "deletion works above the limit");
            m.MaxLength = null;
            Assert.True(m.Insert("xyz"));
            Assert.Equal("abcdefgxyz", m.Text, "null: no limit");
            Assert.Throws<ArgumentOutOfRangeException>(() => m.MaxLength = -1);
        });

        t.Test("model/multi-line keeps line breaks (CRLF and CR become LF); line start/end and cmd-backspace stay on the line", () =>
        {
            var m = new TextEditModel { SingleLine = false };
            m.SetText("one\r\ntwo\rthree");
            Assert.Equal("one\ntwo\nthree", m.Text);
            Assert.Equal(4, m.LineStart(5));
            Assert.Equal(7, m.LineEnd(5));
            Assert.Equal(0, m.LineStart(3));
            Assert.Equal(13, m.LineEnd(9));
            m.MoveTo(5, false);
            m.MoveLineEnd(false);
            Assert.Equal(7, m.Caret);
            m.MoveLineStart(true);
            Assert.Equal("two", m.SelectedText);
            m.MoveTo(6, false);
            Assert.True(m.BackspaceToStart());
            Assert.Equal("one\no\nthree", m.Text, "deletes to the line start only");
            Assert.Equal(4, m.Caret);
            Assert.True(m.BackspaceToStart());
            Assert.Equal("oneo\nthree", m.Text, "at a line start it joins the line with the previous one");
            Assert.Equal(3, m.Caret);
            Assert.True(m.Paste("x\r\ny"));
            Assert.Equal("onex\nyo\nthree", m.Text);

            var single = new TextEditModel();
            single.SetText("a\r\nb\nc");
            Assert.Equal("a b c", single.Text, "single-line fields still turn line breaks into spaces");
            single.MoveTo(2, false);
            Assert.True(single.BackspaceToStart());
            Assert.Equal("b c", single.Text, "single-line: to the start of the text");
        });

        t.Test("readonly/typing, paste, cut, deletion, undo and IME change nothing and fire no event; caret, selection and copy work", () =>
        {
            using var cx = Harness.OpenEditor(out var input, "hello world", t => t.ReadOnly = true);
            int changes = 0;
            cx.Update(app => app.Subscribe<TextInput, TextInputChanged>(input, (_, _, _) => changes++));
            cx.SimulateKeystrokes("x backspace");
            cx.SimulateInput("typed");
            cx.ClipboardText = "clip";
            cx.SimulateKeystrokes("secondary-v secondary-z");
            cx.SimulateImeCompose("に");
            cx.SimulateImeCommit("日");
            Assert.Equal("hello world", cx.Read(input).Text);
            Assert.Equal(0, changes, "no TextInputChanged");
            Assert.True(cx.Read(input).FocusHandle.IsFocused(cx.Window!), "still focused");

            cx.SimulateKeystrokes(Harness.Word + "-shift-left");
            Assert.Equal("world", cx.Read(input).Model.SelectedText, "selection works");
            cx.SimulateKeystrokes("secondary-c");
            Assert.Equal("world", cx.ClipboardText, "copy works");
            cx.ClipboardText = "keep";
            cx.SimulateKeystrokes("secondary-x delete");
            Assert.Equal("keep", cx.ClipboardText, "cut does not reach the clipboard");
            Assert.Equal("hello world", cx.Read(input).Text);

            cx.Update(app => input.Update(app, (t, _) => t.ReadOnly = false));
            cx.ExpectTextAfterKeys(input, "backspace", "hello ", "editable again");
            Assert.Equal(1, changes);
        });

        t.Test("maxlength/typing, paste and IME commits stop at the limit", () =>
        {
            using var cx = Harness.OpenEditor(out var input, "", t => t.MaxLength = 4);
            cx.SimulateInput("abcdef");
            Assert.Equal("abcd", cx.Read(input).Text);
            cx.ExpectTextAfterKeys(input, "x", "abcd");
            cx.ExpectTextAfterKeys(input, "backspace", "abc");
            cx.ClipboardText = "\U0001F44Dz";
            cx.ExpectTextAfterKeys(input, "secondary-v", "abc", "the emoji does not fit in the one unit left");
            cx.ClipboardText = "zz";
            cx.ExpectTextAfterKeys(input, "secondary-v", "abcz");
            cx.SimulateKeystrokes("backspace backspace");
            cx.SimulateImeCompose("にほん");
            Assert.Equal("abにほん", cx.Read(input).Text, "composing may run past the limit");
            cx.SimulateImeCommit("日本語");
            Assert.Equal("ab日本", cx.Read(input).Text);
        });

        t.Test("selection color/the classic blue by default and with the light theme, SelectionColor overrides, a dark theme uses its accent", () =>
        {
            var classic = new Rgba(0.2f, 0.5f, 1f, 0.35f);
            using var cx = Harness.OpenEditor(out var input, "hello");
            cx.SimulateKeystrokes("secondary-a");
            Assert.True(QuadColors(cx).Contains(classic), "no theme: the classic blue");

            var red = new Rgba(1, 0, 0, 0.5f);
            cx.Update(app => input.Update(app, (t, _) => t.SelectionColor = red));
            Refresh(cx);
            Assert.True(QuadColors(cx).Contains(red), "SelectionColor");
            Assert.False(QuadColors(cx).Contains(classic));

            cx.Update(app => input.Update(app, (t, _) => t.SelectionColor = null));
            cx.Update(app => Gpx.Styling.ThemeExtensions.SetTheme(app, Gpx.Styling.Theme.Dark));
            cx.RunUntilParked();
            var accent = Gpx.Styling.Theme.Dark.Colors.Accent;
            Assert.True(QuadColors(cx).Contains(accent with { A = accent.A * 0.35f }), "dark theme: its accent at 35 % alpha");

            cx.Update(app => Gpx.Styling.ThemeExtensions.SetTheme(app, Gpx.Styling.Theme.Light));
            cx.RunUntilParked();
            Assert.True(QuadColors(cx).Contains(classic), "the built-in light theme keeps the classic blue");

            cx.Update(_ => cx.Window!.Blur());
            Refresh(cx);
            Assert.True(QuadColors(cx).Contains(new Rgba(0.5f, 0.5f, 0.5f, 0.25f)), "unfocused: neutral gray");
        });

        t.Test("multiline/enter inserts a line break and secondary-enter submits; up/down keep the x; home/end stay on the line", () =>
        {
            using var cx = Harness.OpenEditor(out var input, "", t => t.MultiLine = true, height: 200);
            string? submitted = null;
            cx.Update(app => app.Subscribe<TextInput, TextInputSubmitted>(input, (_, e, _) => submitted = e.Text));
            cx.SimulateInput("first line");
            cx.SimulateKeystrokes("enter");
            cx.SimulateInput("ab");
            cx.SimulateKeystrokes("shift-enter");
            cx.SimulateInput("third row");
            const string text = "first line\nab\nthird row";
            Assert.Equal(text, cx.Read(input).Text);
            Assert.Null(submitted, "enter does not submit");
            cx.SimulateKeystrokes("secondary-enter");
            Assert.Equal(text, submitted);

            // Headless glyphs advance 8 px, so the caret at the end of "third row" (column 9) is at x 72.
            var expectCaret = TestView.AfterKeys(cx, () => cx.Read(input).Model.Caret);
            Assert.Equal(23, cx.Read(input).Model.Caret);
            expectCaret("up", 13, "the short line: its end");
            expectCaret("up", 9, "back at x 72 on the first line");
            expectCaret("down down", 23);
            expectCaret("home", 14, "home: start of the line");
            expectCaret("end", 23, "end: end of the line");
            expectCaret("down", 23, "down on the last line: the end");
            expectCaret(DocumentStart, 0, "document start");
            expectCaret("up", 0);
            cx.SimulateKeystrokes("shift-down");
            Assert.Equal("first line\n", cx.Read(input).Model.SelectedText);
            cx.SimulateKeystrokes("down");
            Assert.Equal(new Utf16Range(14, 14), cx.Read(input).Model.Selection, "down from a selection starts at its end");
        });

        t.Test("multiline/the field grows a line height per line; clicks, drags, selection quads and IME bounds follow the lines", () =>
        {
            const string text = "first line\nab\nthird row";
            using var cx = Harness.OpenEditor(out var input, text, t => t.MultiLine = true, height: 200);
            var t0 = cx.Read(input);
            float lh = t0.LastLineHeight;
            var b = t0.LastBounds!.Value;
            Assert.Near(3 * lh, b.Height, 0.01f, "three lines tall");
            var origin = b.Origin;

            cx.SimulateClick(new Point(origin.X + 8 * 1 + 1, origin.Y + lh * 1.5f));
            Assert.Equal(12, cx.Read(input).Model.Caret, "line 2, column 1");
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            cx.SimulateClick(new Point(origin.X + 190, origin.Y + lh * 2.5f));
            Assert.Equal(text.Length, cx.Read(input).Model.Caret, "right of the last line: its end");

            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            cx.SimulateDrag(new Point(origin.X + 8 * 2 + 1, origin.Y + lh * 0.5f), new Point(origin.X + 8 * 3 + 1, origin.Y + lh * 2.5f));
            Assert.Equal("rst line\nab\nthi", cx.Read(input).Model.SelectedText);
            var classic = new Rgba(0.2f, 0.5f, 1f, 0.35f);
            Assert.Equal(3, QuadColors(cx).Count(c => c == classic), "one selection rectangle per line");

            var h = cx.PlatformWindow().InputHandler!;
            var r = h.BoundsForRange(new Utf16Range(11, 13))!.Value;
            Assert.Near(origin.X, r.Left);
            Assert.Near(origin.Y + lh, r.Top);
            Assert.Near(16, r.Width);
            Assert.Near(lh, r.Height);
            Assert.Equal<int?>(12, h.CharacterIndexForPoint(new Point(origin.X + 8 + 1, origin.Y + lh * 1.5f)));

            cx.ClipboardText = "p\r\nq";
            cx.ExpectTextAfterKeys(input, "secondary-v", "fip\nqrd row", "the paste replaces the selection; CRLF becomes LF");
            Assert.Near(2 * lh, cx.Read(input).LastBounds!.Value.Height, 0.01f, "two lines now");
        });

        // R15-NOTES dogfood: the Notes editor lost its line breaks when created with New and switched to MultiLine afterwards.
        t.Test("multiline/NewMultiLine keeps the initial text's line breaks and is multi-line; New still makes a single-line field", () =>
        {
            using var cx = Harness.Open((_, _) => Div());
            Entity<TextInput> multi = null!, single = null!;
            cx.Update(app => { multi = TextInput.NewMultiLine(app, "one\r\ntwo\nthree", "Notes"); single = TextInput.New(app, "one\ntwo"); });
            var m = cx.Read(multi);
            Assert.True(m.MultiLine, "NewMultiLine makes a multi-line field");
            Assert.Equal("one\ntwo\nthree", m.Text, "line breaks kept, CRLF becomes LF");
            Assert.Equal("Notes", m.Placeholder);
            Assert.Equal(m.Text.Length, m.Model.Caret, "the caret starts at the end, as with New");
            Assert.False(cx.Read(single).MultiLine);
            Assert.Equal("one two", cx.Read(single).Text, "New stays single-line");
        });

        t.Test("multiline/single-line fields keep their keys: enter submits, up and down go to the ends, line breaks become spaces", () =>
        {
            using var cx = Harness.OpenEditor(out var input, "alpha beta");
            string? submitted = null;
            cx.Update(app => app.Subscribe<TextInput, TextInputSubmitted>(input, (_, e, _) => submitted = e.Text));
            cx.SimulateKeystrokes("up");
            Assert.Equal(0, cx.Read(input).Model.Caret);
            cx.SimulateKeystrokes("down");
            Assert.Equal(10, cx.Read(input).Model.Caret);
            cx.ClipboardText = "x\ny";
            cx.SimulateKeystrokes("secondary-v enter");
            Assert.Equal("alpha betax y", submitted);
            Assert.Null(cx.Read(input).LastLines, "no multi-line layout");
        });
    });
}
