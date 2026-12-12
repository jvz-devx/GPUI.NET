// Soft wrap in a multi-line TextInput: rows, Up/Down by row with a kept x, Home/End on the row, hit testing, selection quads
// and IME bounds over wrapped rows. Headless glyphs advance 8 px; a 200 px field wraps at 198.5 px (room for the caret),
// so a row holds 24 glyphs.
using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class SoftWrapTests
{
    // "one two three four five " (24, the space hangs) then "six seven eight nine ten" (24).
    const string Long = "one two three four five six seven eight nine ten";

    sealed class Rig
    {
        public TestAppContext Cx = null!;
        public Entity<TextInput> Input = null!;
        public float Width = 200;
        public TextInput T => Cx.Read(Input);
        public float Lh => T.LastLineHeight;
        public Bounds B => T.LastBounds!.Value;
        public int Caret => T.Model.Caret;
        public IPlatformInputHandler H => Cx.PlatformWindow().InputHandler!;
        public Bounds Ime(int s, int e) => H.BoundsForRange(new Utf16Range(s, e))!.Value;
        public void Refresh() { Cx.Update(_ => Cx.Window!.Refresh()); Cx.RunUntilParked(); }
    }

    static Rig Open(string text, bool wrap = true, float width = 200)
    {
        var r = new Rig { Width = width };
        var (cx, _) = Harness.Open((w, ctx) =>
        {
            if (r.Input is null)
            {
                r.Input = TextInput.New(ctx, "", "");
                var t = r.Input.Read(ctx);
                t.MultiLine = true;
                t.SoftWrap = wrap;
                t.Model.SetText(text);
            }
            return Div().W(r.Width).Child(r.Input);
        });
        r.Cx = cx;
        cx.Update(app => r.Input.Read(app).FocusHandle.Focus(cx.Window!));
        cx.RunUntilParked();
        return r;
    }

    // The selection quads, in logical pixels, top to bottom.
    static List<Bounds> Selection(TestAppContext cx)
    {
        var classic = new Rgba(0.2f, 0.5f, 1f, 0.35f);
        var s = cx.Scene()!;
        float k = cx.Window!.ScaleFactor;
        var rects = new List<Bounds>();
        for (int i = 0; i < s.Quads.Count; i++)
            if (s.Quads[i].Background.Color0 == classic)
            {
                var b = s.Quads[i].Bounds;
                rects.Add(new Bounds(b.Left / k, b.Top / k, b.Width / k, b.Height / k));
            }
        rects.Sort((a, b) => a.Top.CompareTo(b.Top));
        return rects;
    }

    // The painted caret (a quad CaretWidth wide), in logical pixels.
    static Bounds CaretQuad(Rig r)
    {
        var s = r.Cx.Scene()!;
        float k = r.Cx.Window!.ScaleFactor;
        for (int i = 0; i < s.Quads.Count; i++)
        {
            var b = s.Quads[i].Bounds;
            if (MathF.Abs(b.Width / k - TextInput.CaretWidth) < 0.01f) return new Bounds(b.Left / k, b.Top / k, b.Width / k, b.Height / k);
        }
        throw new AssertionException("no caret painted");
    }

    public static void Register(TestRegistry t) => t.Group("softwrap", t =>
    {
        t.Test("End on a row broken inside a word goes past its last character and shows there; Home, Up, Down, Shift+End and the IME caret agree", () =>
        {
            // 32 letters, no space: the first row holds 24 of them and breaks inside the word.
            const string Word = "abcdefghijklmnopqrstuvwxyzABCDEF";
            var r = Open(Word + "\nend");
            var o = r.B.Origin;
            r.Cx.Update(app => r.T.Model.MoveTo(3, false));
            r.Cx.SimulateKeystrokes("end");
            Assert.Equal(24, r.Caret, "end: after the 24th letter, not before it");
            var c = CaretQuad(r);
            Assert.Near(o.Y, c.Top, 0.01f, "the caret shows at the end of the first row");
            Assert.Near(o.X + 8 * 24, c.Left, 0.01f);
            var ime = r.Ime(24, 24);
            Assert.Near(o.Y, ime.Top, 0.01f, "the IME caret rectangle agrees");
            Assert.Near(o.X + 8 * 24, ime.Left, 0.01f);
            r.Cx.SimulateKeystrokes("end");
            Assert.Equal(24, r.Caret, "end again stays");
            Assert.Near(o.Y, CaretQuad(r).Top, 0.01f, "on the first row");
            r.Cx.SimulateKeystrokes("home");
            Assert.Equal(0, r.Caret, "home from there: the first row's start");
            r.Cx.SimulateKeystrokes("shift-end");
            Assert.Equal(Word[..24], r.T.Model.SelectedText, "shift-end selects the whole row");
            r.Cx.SimulateKeystrokes("end down");
            Assert.Near(o.Y + r.Lh, CaretQuad(r).Top, 0.01f, "down from the row's end: one row lower");
            Assert.Equal(32, r.Caret, "at the kept x, the end of the short second row");
            r.Cx.SimulateKeystrokes("up");
            Assert.Equal(24, r.Caret, "up comes back to the first row's end");
            Assert.Near(o.Y, CaretQuad(r).Top, 0.01f);
            r.Cx.SimulateKeystrokes("left");
            Assert.Equal(23, r.Caret);
            r.Cx.SimulateKeystrokes("right");
            Assert.Equal(24, r.Caret);
            Assert.Near(o.Y + r.Lh, CaretQuad(r).Top, 0.01f, "arrived by Right, the index at the break shows on the next row");
            r.Cx.AdvanceClock(TimeSpan.FromSeconds(1));
            r.Cx.SimulateClick(new Point(o.X + 197, o.Y + r.Lh * 0.5f));
            Assert.Equal(24, r.Caret, "a click right of a row broken inside a word: past its last character");
            Assert.Near(o.Y, CaretQuad(r).Top, 0.01f, "shown on that row");
            Assert.Equal<int?>(24, r.H.CharacterIndexForPoint(new Point(ime.Left, ime.Top + r.Lh / 2)), "IME hit test at the painted caret");
            r.Cx.AdvanceClock(TimeSpan.FromSeconds(1));
            r.Cx.SimulateDrag(new Point(o.X + 8, o.Y + r.Lh / 2), new Point(o.X + 197, o.Y + r.Lh / 2));
            Assert.Equal(Word[1..24], r.T.Model.SelectedText, "dragging to the edge includes the row's last letter");
            Assert.Near(o.Y, r.Ime(24, 24).Top, 0.01f);
            r.Cx.Update(_ => r.T.Model.MoveTo(24, false));
            Assert.Near(o.Y + r.Lh, r.Ime(24, 24).Top, 0.01f, "an explicit model move to the same offset clears the row-end preference");
            r.Cx.SimulateKeystrokes("up end");
            r.Cx.SimulateInput("Z");
            Assert.Equal(Word[..24] + "Z" + Word[24..] + "\nend", r.T.Text, "typing at the row's end inserts at the break");
        });

        t.Test("regress/softwrap: End lands on its row, at or before the row's end, Home then goes to the row's start, and the caret paints on that row", () =>
        {
            Prop.ForAll(g =>
            {
                var words = g.List(1, 16, g2 => g2.Pick("a", "bb", "ccc", "verylongwordwithoutanyspaces", "\n", "x y", "é́"));
                return (string.Join(" ", words), g.Pick(40f, 77f, 120f, 200f));
            }, input =>
            {
                var (text, width) = input;
                var r = Open(text, width: width);
                var rows = r.T.LastWrap!.Rows;
                var o = r.B.Origin;
                for (int i = 0; i < rows.Length; i++)
                {
                    r.Cx.Update(app => r.T.Model.MoveTo(rows[i].Start, false));
                    r.Cx.SimulateKeystrokes("end");
                    Assert.True(r.Caret >= rows[i].Start && r.Caret <= rows[i].End, $"end on row {i} [{rows[i].Start}, {rows[i].End}) of '{text}' at {width}: {r.Caret}");
                    int expected = rows[i].End;
                    if (!rows[i].LastOfParagraph && expected > rows[i].Start && char.IsWhiteSpace(text[expected - 1])) expected--;
                    Assert.Equal(expected, r.Caret, $"end on row {i} of '{text}' at {width}");
                    var ime = r.Ime(r.Caret, r.Caret);
                    Assert.Near(o.Y + i * r.Lh, ime.Top, 0.01f, $"end on row {i} of '{text}' at {width}: the caret is on the row");
                    // Painted, unless clipped: below the window, or past the field after a paragraph's hanging spaces.
                    if (o.Y + (i + 1) * r.Lh <= r.Cx.Window!.ViewportSize.Height && ime.Left + TextInput.CaretWidth <= r.B.Right)
                        Assert.Near(ime.Top, CaretQuad(r).Top, 0.01f, $"end on row {i} of '{text}' at {width}: the caret paints on the row");
                    r.Cx.SimulateKeystrokes("home");
                    Assert.Equal(rows[i].Start, r.Caret, $"home after end on row {i} of '{text}' at {width}");
                }
            }, cases: 40);
        });

        t.Test("a long line wraps at the field width; up/down move by row with a kept x; home/end stay on the row", () =>
        {
            var r = Open(Long + "\nend");
            Assert.Near(3 * r.Lh, r.B.Height, 0.01f, "two rows for the long line, one for \"end\"");
            r.Cx.Update(app => r.T.Model.MoveTo(0, false));
            r.Cx.SimulateKeystrokes("down");
            Assert.Equal(24, r.Caret, "down: the start of the second row");
            Assert.Near(r.B.Top + r.Lh, r.Ime(24, 24).Top, 0.01f, "the index at the soft break shows on the second row");
            Assert.Near(r.B.Left, r.Ime(24, 24).Left, 0.01f);
            r.Cx.SimulateKeystrokes("down");
            Assert.Equal(49, r.Caret, "down: the next paragraph");
            r.Cx.SimulateKeystrokes("down");
            Assert.Equal(52, r.Caret, "down on the last row: the end");
            r.Cx.SimulateKeystrokes("up up up");
            Assert.Equal(0, r.Caret);

            r.Cx.SimulateKeystrokes("down right right right right right right");
            Assert.Equal(30, r.Caret);
            r.Cx.SimulateKeystrokes("up");
            Assert.Equal(6, r.Caret, "up keeps x 48");
            r.Cx.SimulateKeystrokes("down");
            Assert.Equal(30, r.Caret, "and back");
            r.Cx.SimulateKeystrokes("up end");
            Assert.Equal(23, r.Caret, "end on a soft-wrapped row: before the hanging space");
            Assert.Near(r.B.Top, r.Ime(23, 23).Top, 0.01f, "still on the first row");
            r.Cx.SimulateKeystrokes("down home");
            Assert.Equal(24, r.Caret, "home: the row's start, not the paragraph's");
            r.Cx.SimulateKeystrokes("end");
            Assert.Equal(48, r.Caret, "end on the paragraph's last row: the paragraph's end");
            r.Cx.SimulateKeystrokes("shift-home");
            Assert.Equal("six seven eight nine ten", r.T.Model.SelectedText);
        });

        t.Test("clicks, drags, selection quads and IME bounds follow the rows; a soft break adds no line-break mark", () =>
        {
            var r = Open(Long + "\nend");
            var o = r.B.Origin;
            r.Cx.SimulateClick(new Point(o.X + 8 * 2 + 1, o.Y + r.Lh * 1.5f));
            Assert.Equal(26, r.Caret, "row 2, column 2");
            r.Cx.AdvanceClock(TimeSpan.FromSeconds(1));
            r.Cx.SimulateClick(new Point(o.X + 197, o.Y + r.Lh * 0.5f));
            Assert.Equal(23, r.Caret, "right of a soft-wrapped row: its end, before the hanging space");
            r.Cx.AdvanceClock(TimeSpan.FromSeconds(1));
            r.Cx.SimulateDrag(new Point(o.X + 8 * 19 + 1, o.Y + r.Lh * 0.5f), new Point(o.X + 8 * 5 + 1, o.Y + r.Lh * 1.5f));
            Assert.Equal("five six s", r.T.Model.SelectedText);
            var sel = Selection(r.Cx);
            Assert.Equal(2, sel.Count, "one selection rectangle per row");
            Assert.Near(o.X + 8 * 19, sel[0].Left, 0.01f, "row 1 from \"five\"");
            Assert.True(sel[0].Right <= o.X + 8 * 24 + 0.01f, $"row 1 ends at the soft break with no line-break mark, not at {sel[0].Right - o.X}");
            Assert.Near(o.Y, sel[0].Top, 0.01f);
            Assert.Near(o.X, sel[1].Left, 0.01f, "row 2 from its start");
            Assert.Near(8 * 5, sel[1].Width, 0.01f, "\"six s\"");
            Assert.Near(o.Y + r.Lh, sel[1].Top, 0.01f);

            var b = r.Ime(25, 27);
            Assert.Near(o.X + 8, b.Left, 0.01f);
            Assert.Near(o.Y + r.Lh, b.Top, 0.01f);
            Assert.Near(16, b.Width, 0.01f);
            var straddle = r.Ime(22, 26);
            Assert.Near(o.Y, straddle.Top, 0.01f, "a range across the break stays on the row where it starts");
            Assert.Near(o.X + 8 * 22, straddle.Left, 0.01f);
            Assert.Equal<int?>(26, r.H.CharacterIndexForPoint(new Point(o.X + 8 * 2 + 1, o.Y + r.Lh * 1.5f)));

            // Composing at the end of "five" makes the word too long for the first row, so it moves to the second: IME bounds
            // use the current text before the next frame (the last frame still shows "five" on the first row).
            r.Cx.Update(app => r.T.Model.MoveTo(23, false));
            r.H.ReplaceAndMarkTextInRange(null, "XXXX", null);
            var marked = r.Ime(23, 27);
            Assert.Near(r.Lh, marked.Top - o.Y, 0.01f, "the composition moved to the second row with its word");
            Assert.Near(8 * 4, marked.Left - o.X, 0.01f, "after \"five\"");
            Assert.Near(8 * 4, marked.Width, 0.01f);
            r.H.UnmarkText();
            r.Cx.RunUntilParked();
            Assert.Equal("one two three four fiveXXXX six seven eight nine ten\nend", r.T.Text);
        });

        t.Test("a field wide enough for every line matches the field without wrap: caret, IME bounds, hit tests and height", () =>
        {
            Prop.ForAll(g => g.List(1, 4, g2 => g2.String(0, 20, "ab cé́")), lines =>
            {
                string text = string.Join("\n", lines);
                var wrapped = Open(text, wrap: true, width: 400);
                var plain = Open(text, wrap: false, width: 400);
                Assert.Near(plain.B.Height, wrapped.B.Height, 0.01f, "same height");
                var (ow, op) = (wrapped.B.Origin, plain.B.Origin);
                for (int i = 0; i <= text.Length; i++)
                {
                    if (i > 0 && i < text.Length && char.IsLowSurrogate(text[i])) continue;
                    var a = wrapped.Ime(i, i); var p = plain.Ime(i, i);
                    Assert.Near(p.Left - op.X, a.Left - ow.X, 0.01f, $"caret x of {i} in {text}");
                    Assert.Near(p.Top - op.Y, a.Top - ow.Y, 0.01f, $"caret row of {i} in {text}");
                }
                for (float y = 0.5f; y < plain.B.Height; y += plain.Lh / 2)
                    for (float x = 0.5f; x < 200; x += 7)
                        Assert.Equal(plain.H.CharacterIndexForPoint(new Point(op.X + x, op.Y + y)), wrapped.H.CharacterIndexForPoint(new Point(ow.X + x, ow.Y + y)),
                            $"hit test at {x},{y} in {text}");
            }, cases: 25);
        });

        t.Test("regress/softwrap: after edits, IME composition and width changes the rows equal a fresh wrap of the text", () =>
        {
            Prop.ForAll(g => g.List(1, 12, g2 => (g2.Pick("type", "newline", "delete", "mark", "width"), g2.Int(0, 1000), g2.Pick("ab ", "verylongword ", "x\ny ", "é́"))),
            ops =>
            {
                var r = Open("one two three\nfour five six seven eight nine\nten", width: 120);
                foreach (var (op, at, text) in ops)
                {
                    int len = r.T.Text.Length;
                    r.Cx.Update(app => r.T.Model.MoveTo(r.T.Model.SnapToBoundary(at % (len + 1)), false));
                    switch (op)
                    {
                        case "type": r.Cx.SimulateInput(text); break;
                        case "newline": r.Cx.SimulateKeystrokes("enter"); break;
                        case "delete": r.Cx.SimulateKeystrokes("backspace backspace"); break;
                        case "mark": r.H.ReplaceAndMarkTextInRange(null, text, null); break;
                        case "width": r.Width = 40 + at % 300; r.Refresh(); break;
                    }
                    r.Cx.RunUntilParked();
                    var t0 = r.T;
                    var last = t0.LastWrap!;
                    Assert.Equal(t0.Text, last.Text, $"after {op}: the last frame wrapped the current text");
                    Assert.Near(r.B.Width - TextInput.CaretWidth, last.WrapWidth, 0.01f, $"after {op}: wrapped at the field's width");
                    var fresh = TextWrapLayout.Build(r.Cx.Window!.TextSystem, last.Text, last.FontSize, last.BaseRun, t0.Model.MarkedRange, last.WrapWidth, last.LineHeight);
                    Assert.SequenceEqual(fresh.Rows, last.Rows, $"after {op} {at} '{text}': rows of '{last.Text}'");
                    if (op == "mark") { r.H.UnmarkText(); r.Cx.RunUntilParked(); }
                }
            }, cases: 50);
        });

        t.Test("regress/softwrap: each caret position hit-tests back to its index, Down from the start visits every row once, the height is rows times the line height", () =>
        {
            Prop.ForAll(g =>
            {
                var words = g.List(1, 30, g2 => g2.Pick("a", "bb", "ccc", "dddd", "verylongwordwithoutanyspaces", "\n", "x y", "é́"));
                float width = g.Pick(40f, 77f, 120f, 200f, 333f);
                return (string.Join(" ", words), width);
            }, input =>
            {
                var (text, width) = input;
                var r = Open(text, width: width);
                var layout = r.T.LastWrap!;
                int rows = layout.Rows.Length;
                Assert.Near(rows * r.Lh, r.B.Height, 0.01f, $"height for {rows} rows of '{text}' at {width}");
                var o = r.B.Origin;
                for (int i = 0; i <= text.Length; i++)
                {
                    if (r.T.Model.SnapToBoundary(i) != i) continue;
                    var c = r.Ime(i, i);
                    bool hanging = i > 0 && char.IsWhiteSpace(text[i - 1]) && text[i - 1] != '\n';
                    if (!hanging) Assert.True(c.Left - o.X <= width - 1.5f + 0.01f, $"caret {i} of '{text}' at x {c.Left - o.X} is past the wrap width {width}");
                    if (c.Left + 0.5f >= r.B.Right) continue;
                    var hit = r.H.CharacterIndexForPoint(new Point(c.Left + 0.5f, c.Top + r.Lh / 2));
                    Assert.Equal<int?>(i, hit, $"caret {i} of '{text}' at {c.Left - o.X},{c.Top - o.Y} hit-tests to {hit}");
                }
                r.Cx.Update(app => r.T.Model.MoveTo(0, false));
                float top = r.Ime(0, 0).Top;
                for (int k = 1; k < rows; k++)
                {
                    r.Cx.SimulateKeystrokes("down");
                    float next = r.Ime(r.Caret, r.Caret).Top;
                    Assert.Near(top + r.Lh, next, 0.01f, $"down {k} of {rows - 1} in '{text}' at {width} goes one row down");
                    top = next;
                }
                r.Cx.SimulateKeystrokes("down");
                Assert.Equal(text.Length, r.Caret, "down on the last row: the end");
            }, cases: 60);
        });
    });
}
