using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>
/// Long single-line TextInput. The field shapes long printable-ASCII text in chunks and paints only glyphs near its viewport; every check
/// compares it with an oracle that shapes the whole display line with TextSystem.ShapeLine and paints it the way the field always did
/// (ShapedLine.Paint of the whole line inside the field's content mask, then selection and caret): the horizontal scroll, every scene
/// primitive, the caret x of every index (BoundsForRange) and hit testing across the field (CharacterIndexForPoint).
/// </summary>
static class TextInputLongLineTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Group("text input long line", group =>
        {
            group.Test("typing at the end, middle and start paints and hit-tests like the whole line", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(1, 10_000), 16);
                rig.Check("initial", full: true);
                for (int i = 0; i < 8; i++) rig.Do($"type at end {i}", () => rig.Key(i % 4 == 3 ? "space" : "x"));
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(5_000, false); c.Notify(); })));
                for (int i = 0; i < 8; i++) rig.Do($"type in middle {i}", () => rig.Key(i % 4 == 3 ? "space" : "shift-q"));
                rig.Do("home", () => rig.Key("home"));
                for (int i = 0; i < 8; i++) rig.Do($"type at start {i}", () => rig.Key(i % 4 == 3 ? "space" : "w"));
                rig.Check("after typing", full: true);
            });

            group.Test("backspace, delete, undo and redo keep whole-line parity", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(2, 3_000), 16);
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(1_500, false); c.Notify(); })));
                for (int i = 0; i < 6; i++) rig.Do($"type {i}", () => rig.Key("z"));
                for (int i = 0; i < 9; i++) rig.Do($"backspace {i}", () => rig.Key("backspace"));
                for (int i = 0; i < 5; i++) rig.Do($"delete {i}", () => rig.Key("delete"));
                rig.Do("delete word left", () => rig.Key("ctrl-backspace"));
                rig.Do("delete word right", () => rig.Key("ctrl-delete"));
                for (int i = 0; i < 5; i++) rig.Do($"undo {i}", () => rig.Key("ctrl-z"));
                for (int i = 0; i < 3; i++) rig.Do($"redo {i}", () => rig.Key("ctrl-y"));
                rig.Do("end", () => rig.Key("end"));
                for (int i = 0; i < 40; i++) rig.Do($"backspace at end {i}", () => rig.Key("backspace"));
                int shortened = rig.Text.Length;
                rig.Do("undo the backspaces at the end", () => rig.Key("ctrl-z"));
                Assert.Equal(shortened + 40, rig.Text.Length, "one undo step restores the coalesced backspaces");
                rig.Check("after undo", full: true);
            });

            group.Test("caret and selection scroll across the viewport edges", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(3, 4_000), 16);
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(2_000, false); c.Notify(); })));
                for (int i = 0; i < 60; i++) rig.Do($"select left {i}", () => rig.Key("shift-left"));
                for (int i = 0; i < 8; i++) rig.Do($"select word left {i}", () => rig.Key("ctrl-shift-left"));
                for (int i = 0; i < 120; i++) rig.Do($"right {i}", () => rig.Key(i == 0 ? "right" : "shift-right"));
                for (int i = 0; i < 12; i++) rig.Do($"select word right {i}", () => rig.Key("ctrl-shift-right"));
                for (int i = 0; i < 70; i++) rig.Do($"left {i}", () => rig.Key("left"));
                for (int i = 0; i < 6; i++) rig.Do($"word left {i}", () => rig.Key("ctrl-left"));
                rig.Do("select to end", () => rig.Key("shift-end"));
                rig.Check("selection to end", full: true);
                rig.Do("select to start", () => rig.Key("shift-home"));
                rig.Check("selection to start", full: true);
                rig.Do("select all", () => rig.Key("ctrl-a"));
                rig.Do("collapse right", () => rig.Key("right"));
                rig.Check("end", full: true);
            });

            group.Test("mouse click and drag selection hit-test like the whole line", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(4, 3_000), 16);
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(1_500, false); c.Notify(); })));
                var b = rig.Bounds;
                for (int i = 0; i < 12; i++)
                {
                    float x = b.Left + 1.37f + i * 31.9f % (b.Width - 2);
                    rig.Do($"click {i}", () => rig.Click(new Point(x, b.Top + b.Height / 2), 1));
                }
                rig.Do("double click", () => rig.Click(new Point(b.Left + 101.3f, b.Top + b.Height / 2), 2));
                rig.Do("drag past the left edge", () => rig.Drag(new Point(b.Left + 200, b.Top + 5), new Point(b.Left - 30, b.Top + 5)));
                rig.Do("drag past the right edge", () => rig.Drag(new Point(b.Left + 50, b.Top + 5), new Point(b.Right + 30, b.Top + 5)));
                rig.Do("triple click", () => rig.Click(new Point(b.Left + 60, b.Top + b.Height / 2), 3));
                rig.Check("end", full: true);
            });

            group.Test("IME composition in Latin and CJK keeps whole-line parity", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(5, 3_000), 16);
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(1_500, false); c.Notify(); })));
                rig.Do("compose n", () => rig.Cx.SimulateImeCompose("n", null, rig.Field));
                rig.Do("compose ni", () => rig.Cx.SimulateImeCompose("ni", null, rig.Field));
                rig.Do("compose nih (caret inside)", () => rig.Cx.SimulateImeCompose("nih", new Utf16Range(1, 1), rig.Field));
                rig.Check("latin preedit", full: true);
                rig.Do("commit nih", () => rig.Cx.SimulateImeCommit("nih", rig.Field));
                rig.Do("compose にほ", () => rig.Cx.SimulateImeCompose("にほ", null, rig.Field));
                rig.Check("cjk preedit", full: true);
                rig.Do("commit 日本", () => rig.Cx.SimulateImeCommit("日本", rig.Field));
                rig.Check("cjk committed", full: true);
                rig.Do("backspace", () => rig.Key("backspace"));
                rig.Do("backspace", () => rig.Key("backspace"));
                rig.Check("back to ascii", full: true);
                rig.Do("undo", () => rig.Key("ctrl-z"));
                rig.Check("undo", full: true);
            });

            group.Test("emoji, RTL and combining marks shape the whole line", () =>
            {
                string words = LongLineRig.Words(6, 2_000);
                string text = words[..600] + "👍🏽 family 👨‍👩‍👧 ok " + words[600..1200] + " שלום עולם " + words[1200..1700] + " é ñ " + words[1700..];
                using var rig = new LongLineRig(text, 16);
                rig.Check("initial", full: true);
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(1_000, false); c.Notify(); })));
                for (int i = 0; i < 4; i++) rig.Do($"type {i}", () => rig.Key("k"));
                rig.Do("insert emoji", () => rig.Cx.SimulateInput("🎉", rig.Field));
                for (int i = 0; i < 30; i++) rig.Do($"left {i}", () => rig.Key("left"));
                rig.Do("end", () => rig.Key("end"));
                rig.Check("end", full: true);
            });

            group.Test("secure field masks a long password like the whole line", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(7, 2_000) + " á 👍🏽", 16, configure: t => t.Secure = true);
                rig.Check("initial", full: true);
                for (int i = 0; i < 5; i++) rig.Do($"type {i}", () => rig.Key("p"));
                for (int i = 0; i < 40; i++) rig.Do($"left {i}", () => rig.Key("left"));
                for (int i = 0; i < 3; i++) rig.Do($"backspace {i}", () => rig.Key("backspace"));
                rig.Do("home", () => rig.Key("home"));
                rig.Check("home", full: true);
            });

            group.Test("long placeholder paints like the whole line", () =>
            {
                using var rig = new LongLineRig("", 16, configure: t => t.Placeholder = LongLineRig.Words(8, 2_500));
                rig.Check("placeholder", full: true);
                rig.Do("type", () => rig.Key("a"));
                rig.Do("backspace", () => rig.Key("backspace"));
                rig.Check("placeholder again", full: true);
            });

            group.Test("40-character field keeps whole-line parity", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(9, 40), 16);
                rig.Check("initial", full: true);
                for (int i = 0; i < 6; i++) rig.Do($"type {i}", () => rig.Key("m"));
                for (int i = 0; i < 10; i++) rig.Do($"select left {i}", () => rig.Key("shift-left"));
                rig.Do("backspace", () => rig.Key("backspace"));
                rig.Do("compose", () => rig.Cx.SimulateImeCompose("ka", null, rig.Field));
                rig.Do("commit", () => rig.Cx.SimulateImeCommit("か", rig.Field));
                rig.Check("end", full: true);
            });

            group.Test("font sizes with non-dyadic positions keep whole-line parity", () =>
            {
                // 16 + 2^-10 px: advances need 11 binary digits; 1500 of them stay exact inside seam windows but round in the whole line
                // past 8192 px, below the 16384 px a 10-digit line may span.
                foreach (var (size, chars) in new[] { (13.3f, 3_000), (13f, 3_000), (14f, 3_000), (16f + 1f / 1024, 1_500), (16f + 1f / 1024, 3_000) })
                {
                    using var rig = new LongLineRig(LongLineRig.Words(10, chars), size);
                    rig.Check($"{size} initial", full: true);
                    rig.Do($"{size} to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(chars / 2, false); c.Notify(); })));
                    for (int i = 0; i < 6; i++) rig.Do($"{size} type {i}", () => rig.Key(i % 3 == 2 ? "space" : "v"));
                    for (int i = 0; i < 20; i++) rig.Do($"{size} select left {i}", () => rig.Key("shift-left"));
                    rig.Check($"{size} end", full: true);
                }
            });

            group.Test("a keystroke in a long line reshapes only the text near the edit", () =>
            {
                using var rig = new LongLineRig(LongLineRig.Words(11, 10_000), 16);
                rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (t, c) => { t.Model.MoveTo(5_000, false); c.Notify(); })));
                for (int i = 0; i < 10; i++) rig.Do($"warm up {i}", () => rig.Key("x"));
                const int Keys = 20;
                long bytes = 0;
                for (int i = 0; i < Keys; i++)
                    rig.Do($"measured key {i}", () =>
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        rig.Key(i % 2 == 0 ? "x" : "y");
                        bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    });
                long perKey = bytes / Keys;
                // Shaping the whole 10k line allocates several megabytes per keystroke; a few chunks around the edit stay far below.
                Assert.True(perKey < 1_500_000, $"{perKey:N0} bytes allocated per keystroke");
                rig.Check("after timing", full: true);
            });

            group.Test("a glyph wider than 6 em paints while part of it shows (synthetic 12 em glyph, no host fonts)", () =>
            {
                // Painting skips glyphs whose origin lies far outside the field, so the margin must include the widest advance. Real
                // fonts draw U+FDFD up to 12.2 em wide; here the headless text system draws it 12 em wide, with ink over the whole advance.
                // Typing at the end scrolls it out one 'x' (0.5 em) at a time, and every frame must equal the whole-line oracle.
                const float Size = 16, Em = 12, EmMargin = 6 * Size + 8;
                const int Wide = 13;
                using var rig = new LongLineRig("In the name: \uFDFD " + new string('x', 18), Size,
                    wrapText: inner => new WideGlyphTextSystem(inner, 0xFDFD, Em));
                Assert.Equal(384f, rig.Bounds.Width, "field width");
                var glyphs = rig.OracleLine.Glyphs;
                int k = Array.FindIndex(glyphs, g => g.Index == Wide);
                Assert.True(k >= 0 && k + 1 < glyphs.Length, "U+FDFD has a glyph followed by another");
                float wideX = glyphs[k].X, wideAdvance = glyphs[k + 1].X - wideX;
                Assert.Equal(Em * Size, wideAdvance, "the synthetic glyph's advance");
                rig.Do("end", () => rig.Key("end"));
                int pastMargin = 0;
                for (int i = 0; i < 40; i++)
                {
                    rig.Do($"type {i}", () => rig.Key("x"));
                    float origin = rig.Cx.Read(rig.Input).ScrollX + wideX;
                    if (!(origin < -EmMargin && origin + wideAdvance > 0)) continue;
                    pastMargin++;
                    // The field painted the glyph's visible part (the oracle check above compared every sprite with the whole line).
                    bool painted = false;
                    foreach (var sprite in rig.Cx.Scene(rig.Field)!.MonochromeSprites.AsSpan())
                        if (sprite.Bounds.Size.Width > EmMargin) painted = true;
                    Assert.True(painted, $"type {i}: the field painted no sprite wider than 6 em + 8 px while the wide glyph showed");
                }
                Assert.True(pastMargin > 0, $"no frame put the wide glyph's origin more than {EmMargin} px left of the field while part of it showed");
            });
        });

        tests.Group("text edit model", group =>
        {
            group.Test("grapheme boundaries match a walk from the start of the text", () =>
            {
                string[] pieces = ["ab", "cd ", "é", "👍🏽", "👨‍👩‍👧", "🇳🇱🇩🇪", "\r\n", "x", "שלום", "한국", "각", "#️⃣", "a‍b", "\uD800", "\uDC00", "~ ", "!", "क्ष"];
                uint seed = 12345;
                for (int round = 0; round < 32; round++)
                {
                    var sb = new StringBuilder();
                    int count = 5 + round * 2;
                    for (int i = 0; i < count; i++)
                    {
                        seed = seed * 1664525 + 1013904223;
                        sb.Append(pieces[(seed >> 16) % (uint)pieces.Length]);
                        // Some rounds put runs of ASCII longer than the 256-unit look-back between the other clusters.
                        if (round % 4 == 0) sb.Append(LongLineRig.Words((int)seed, (int)(seed >> 24) % 400));
                        else if (round % 4 == 1) sb.Append(LongLineRig.Words((int)seed, (int)(seed >> 24) % 12));
                    }
                    var model = new TextEditModel { SingleLine = false };
                    model.SetText(sb.ToString());
                    string text = model.Text;
                    for (int offset = -1; offset <= text.Length + 1; offset++)
                    {
                        Assert.Equal(NaiveSnap(text, offset), model.SnapToBoundary(offset), $"snap {offset} in round {round}");
                        Assert.Equal(NaivePrev(text, offset), model.PrevBoundary(offset), $"prev {offset} in round {round}");
                        Assert.Equal(NaiveNext(text, offset), model.NextBoundary(offset), $"next {offset} in round {round}");
                    }
                }
            });
        });
    }

    // The walks from offset 0 that TextEditModel used before it started at a nearby ASCII boundary.
    static int NaivePrev(string text, int offset)
    {
        if (offset <= 0) return 0;
        int prev = 0, i = 0;
        while (i < offset)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0) break;
            prev = i; i += len;
        }
        return prev;
    }

    static int NaiveSnap(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int i = 0;
        while (i < offset)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0 || i + len > offset) break;
            i += len;
        }
        return i;
    }

    static int NaiveNext(string text, int offset)
    {
        if (offset >= text.Length) return text.Length;
        int start = NaiveSnap(text, offset);
        int len = StringInfo.GetNextTextElementLength(text, start);
        int next = start + Math.Max(1, len);
        return next <= offset ? NaiveNext(text, next) : Math.Min(next, text.Length);
    }
}

/// <summary>
/// A focused TextInput in one window and, in a second window of the same size, a canvas that paints the oracle: the whole display line
/// shaped by TextSystem.ShapeLine and painted with the field's previous algorithm, at the field's bounds and the scroll that algorithm
/// computes from the previous frame's scroll.
/// </summary>
sealed class LongLineRig : IDisposable
{
    static readonly string[] Vocabulary = ["the", "quick", "brown", "fox", "jumps", "over", "lazy", "dog", "Render", "glyph", "atlas,", "layout", "(virtual)", "window", "paint;", "frame", "42", "x=y+1", "AVATAR", "To", "Wa"];

    /// <summary>Deterministic words separated by spaces, about chars UTF-16 units long.</summary>
    public static string Words(int seed, int chars)
    {
        var sb = new StringBuilder();
        uint x = (uint)seed * 2654435761u + 1;
        while (sb.Length < chars)
        {
            x = x * 1664525 + 1013904223;
            sb.Append(Vocabulary[(x >> 16) % (uint)Vocabulary.Length]);
            if (sb.Length < chars) sb.Append(((x >> 8) & 15) == 0 ? "  " : " ");
        }
        return sb.ToString(0, Math.Max(0, chars));
    }

    readonly TimeSpan? _blink = TextInput.DefaultBlinkInterval;
    public readonly TestAppContext Cx;
    public readonly Entity<TextInput> Input;
    public readonly Window Field, Oracle;
    Bounds _bounds;
    TextInput? _input;   // read in Check, so painting the oracle never reads (and subscribes to) the field's entity
    float _previousScroll, _oracleScroll;
    ShapedLine? _oracleLine;
    bool _oracleReady;

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_platform")]
    static extern ref IPlatformTextSystem PlatformField(TextSystem ts);

    public LongLineRig(string text, float fontSize, float width = 400, Action<TextInput>? configure = null,
        Func<IPlatformTextSystem, IPlatformTextSystem>? wrapText = null)
    {
        TextInput.DefaultBlinkInterval = null;
        Cx = TestAppContext.New(new Size(width, 100));
        if (wrapText is not null)
        {
            // Before any window opens, so no font, metrics or line was cached from the unwrapped text system.
            ref var platform = ref PlatformField(Cx.App.TextSystem);
            platform = wrapText(platform);
        }
        TextInputActions.UseBindings(Cx.App, TextInputActions.WindowsLinuxBindings);
        Entity<TextInput>? input = null;
        var field = Cx.OpenWindow((_, app) =>
        {
            input = TextInput.New(app, text);
            if (configure is not null) input.Update(app, (t, _) => configure(t));
            return app.New(() => new FnView((_, _, _) => Ui.Div().P(Length.Px(8)).TextSize(Length.Px(fontSize)).Child(input!)));
        });
        Input = input!;
        Field = field.Window;
        Cx.Update(app => Input.Read(app).FocusHandle.Focus(Field));
        Cx.RunUntilParked();
        var oracle = Cx.OpenWindow((_, app) => app.New(() => new FnView((_, _, _) => Ui.Div().SizeFull().TextSize(Length.Px(fontSize))
            .Child(Ui.Canvas((_, _, _) => true, (_, _, window, cx) => PaintOracle(window, cx)).SizeFull()))));
        Oracle = oracle.Window;
        Cx.RunUntilParked();
        Check("open");
    }

    public void Dispose()
    {
        Cx.Dispose();
        TextInput.DefaultBlinkInterval = _blink;
    }

    public string Text => Cx.Read(Input).Model.Text;
    /// <summary>The whole line the oracle shaped for the last check.</summary>
    public ShapedLine OracleLine => _oracleLine ?? throw new AssertionException("the oracle shaped no line");
    public Bounds Bounds => Cx.Read(Input).LastBounds!.Value;

    public void Key(string keystrokes) => Cx.SimulateKeystrokes(keystrokes, Field);
    public void Click(Point p, int clicks)
    {
        Cx.SimulateMouseDown(p, MouseButton.Left, default, clicks, Field);
        Cx.SimulateMouseUp(p, MouseButton.Left, default, Field);
    }
    public void Drag(Point from, Point to) => Cx.SimulateDrag(from, to, 6, Field);

    /// <summary>Runs one action (one frame of the field) and checks the frame against the oracle.</summary>
    public void Do(string what, Action action, bool full = false)
    {
        action();
        Check(what, full);
    }

    // The field's display offsets (secure mode: whole graphemes before the model offset).
    static int ToDisplay(TextInput t, int modelOffset)
    {
        if (!t.Secure) return modelOffset;
        var text = t.Model.Text;
        int n = 0, i = 0;
        while (i < modelOffset && i < text.Length)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0 || i + len > modelOffset) break;
            i += len; n++;
        }
        return n;
    }

    static int ToModel(TextInput t, int displayOffset)
    {
        if (!t.Secure) return displayOffset;
        var text = t.Model.Text;
        int n = 0, i = 0;
        while (n < displayOffset && i < text.Length)
        {
            int len = StringInfo.GetNextTextElementLength(text, i);
            if (len <= 0) break;
            i += len; n++;
        }
        return i;
    }

    // The field's paint before chunked shaping: whole line, selection quad, line, caret, inside the field's content mask.
    void PaintOracle(Window window, App cx)
    {
        if (_bounds.Size.Width <= 0 || _input is not { } t) return;
        var m = t.Model;
        var ts = window.TextStyle();
        float rem = window.RemSize, fontSize = ts.FontSizePx(rem), lh = ts.LineHeightPx(rem);
        bool placeholder = m.Text.Length == 0;
        string display = placeholder ? t.Placeholder : t.DisplayText;
        var baseRun = ts.ToRun(display.Length);
        var runs = new List<TextRun>();
        if (placeholder) runs.Add(baseRun with { Color = baseRun.Color with { A = baseRun.Color.A * 0.45f } });
        else if (m.MarkedRange is { } mr0 && new Utf16Range(ToDisplay(t, mr0.Start), ToDisplay(t, mr0.End)) is var mr && mr.End <= display.Length && mr.Length > 0)
        {
            if (mr.Start > 0) runs.Add(baseRun with { Length = mr.Start });
            runs.Add(baseRun with { Length = mr.Length, Underline = new UnderlineStyle(1, baseRun.Color) });
            if (mr.End < display.Length) runs.Add(baseRun with { Length = display.Length - mr.End });
        }
        else runs.Add(baseRun);
        var line = window.TextSystem.ShapeLine(display, fontSize, runs);

        var bounds = _bounds;
        float caretX = placeholder ? 0 : line.XForIndex(ToDisplay(t, m.Caret));
        const float CaretWidth = 1.5f;
        float avail = MathF.Max(0, bounds.Width - CaretWidth);
        float scroll = _previousScroll;
        if (caretX + scroll > avail) scroll = avail - caretX;
        if (caretX + scroll < 0) scroll = -caretX;
        float minScroll = MathF.Min(0, avail - (placeholder ? 0 : line.Width));
        scroll = Math.Clamp(scroll, minScroll, 0);
        _oracleScroll = scroll;
        _oracleLine = placeholder ? null : line;
        _oracleReady = true;

        float top = bounds.Top + (bounds.Height - lh) / 2;
        Bounds? selection = null;
        if (!placeholder && !m.Selection.IsEmpty)
        {
            float x0 = line.XForIndex(ToDisplay(t, m.Selection.Start)), x1 = line.XForIndex(ToDisplay(t, m.Selection.End));
            selection = new Bounds(bounds.Left + scroll + x0, top, x1 - x0, lh);
        }
        var caret = new Bounds(bounds.Left + scroll + caretX, top, CaretWidth, lh);
        var color = window.TextStyle().Color;
        window.WithContentMask(bounds, () =>
        {
            if (selection is { } sel)
                window.PaintQuad(new PaintQuad(sel, Corners.Zero, new Rgba(0.2f, 0.5f, 1f, 0.35f), Edges.Zero, Rgba.Transparent));
            float x = bounds.Left + (placeholder ? 0 : scroll);
            line.Paint(new Point(x, bounds.Top + (bounds.Height - lh) / 2), lh, window, cx);
            if (selection is null)
                window.PaintQuad(new PaintQuad(caret, Corners.Zero, color, Edges.Zero, Rgba.Transparent));
        });
    }

    /// <summary>Compares the field's last frame with the oracle: scroll, scene, caret x of every index, hit testing (every 0.25 px when
    /// full, else every 2 px).</summary>
    public void Check(string what, bool full = false)
    {
        Cx.RunUntilParked();
        var t = Cx.Read(Input);
        Assert.True(t.FocusHandle.IsFocused(Field), $"{what}: the field keeps focus");
        _bounds = t.LastBounds ?? throw new AssertionException($"{what}: the field has not painted");
        _input = t;
        _oracleReady = false;
        Cx.Update(_ => Oracle.Refresh());
        Cx.RunUntilParked();
        Assert.True(_oracleReady, $"{what}: the oracle painted");
        Assert.Equal(_oracleScroll, t.ScrollX, $"{what}: horizontal scroll");
        _previousScroll = t.ScrollX;

        var a = Cx.Scene(Field)!;
        var b = Cx.Scene(Oracle)!;
        Same(what, "monochrome sprites", Project(a.MonochromeSprites.AsSpan()), Project(b.MonochromeSprites.AsSpan()));
        Same(what, "polychrome sprites", Project(a.PolychromeSprites.AsSpan()), Project(b.PolychromeSprites.AsSpan()));
        Same(what, "quads", Project(a.Quads.AsSpan()), Project(b.Quads.AsSpan()));
        Same(what, "underlines", Project(a.Underlines.AsSpan()), Project(b.Underlines.AsSpan()));

        var handler = Cx.PlatformWindow(Field).InputHandler ?? throw new AssertionException($"{what}: no input handler");
        string text = t.Model.Text;
        int len = text.Length;
        var bounds = t.LastBounds!.Value;
        for (int i = 0; i <= len; i++)
        {
            // Every index when full; otherwise a spread, the ones near the caret and anchor, and (plain text) the ones in or near the field.
            bool near = full || i % 37 == 0 || i == len || Math.Abs(i - t.Model.Caret) < 64 || Math.Abs(i - t.Model.Anchor) < 64;
            if (!near && t.Secure) continue;
            float x = len == 0 ? 0 : _oracleLine!.XForIndex(ToDisplay(t, i));
            float expected = bounds.Left + t.ScrollX + x;
            if (!near && (expected < bounds.Left - 64 || expected > bounds.Right + 64)) continue;
            var got = handler.BoundsForRange(new Utf16Range(i, i));
            if (got is not { } g || g.Left != expected) Assert.Fail($"{what}: caret x of index {i} is {got?.Left} instead of {expected}");
            // The width of [0, i) is x(i) - x(0) with no scroll or bounds added, so it compares the line's x bit for bit.
            float width = len == 0 ? 0 : x - _oracleLine!.XForIndex(ToDisplay(t, 0));
            var range = handler.BoundsForRange(new Utf16Range(0, i));
            if (range is not { } r || r.Size.Width != width) Assert.Fail($"{what}: x of index {i} relative to index 0 is {range?.Size.Width} instead of {width}");
        }
        float step = full ? 0.25f : 2f;
        for (float x = bounds.Left - 4; x <= bounds.Right + 4; x += step)
        {
            var p = new Point(x, bounds.Top + bounds.Height / 2);
            int? expected = !bounds.Contains(p) ? null : len == 0 ? 0 : Math.Clamp(ToModel(t, _oracleLine!.ClosestIndexForX(p.X - bounds.Left - t.ScrollX)), 0, len);
            var got = handler.CharacterIndexForPoint(p);
            if (got != expected) Assert.Fail($"{what}: hit test at x {x} gives {got} instead of {expected}");
        }
    }

    static void Same(string what, string kind, List<string> field, List<string> oracle)
    {
        for (int i = 0; i < Math.Min(field.Count, oracle.Count); i++)
            if (field[i] != oracle[i]) Assert.Fail($"{what}: {kind}[{i}] is {field[i]} instead of {oracle[i]}");
        Assert.Equal(oracle.Count, field.Count, $"{what}: number of {kind}");
    }

    // Atlas placement differs between the windows (each has its own atlas, filled in a different order); everything else must match.
    static List<string> Project(ReadOnlySpan<MonochromeSprite> sprites)
    {
        var list = new List<string>(sprites.Length);
        foreach (var s in sprites) list.Add($"{s.Order}|{s.Bounds}|{s.ContentMask}|{s.Color}|{s.Tile.Padding}|{s.Tile.Bounds.Width}x{s.Tile.Bounds.Height}");
        return list;
    }

    static List<string> Project(ReadOnlySpan<PolychromeSprite> sprites)
    {
        var list = new List<string>(sprites.Length);
        foreach (var s in sprites) list.Add($"{s.Order}|{s.Bounds}|{s.ContentMask}|{s.Opacity}|{s.Grayscale}|{s.CornerRadii}|{s.Tile.Padding}|{s.Tile.Bounds.Width}x{s.Tile.Bounds.Height}");
        return list;
    }

    static List<string> Project(ReadOnlySpan<Quad> quads)
    {
        var list = new List<string>(quads.Length);
        foreach (var q in quads) list.Add($"{q.Order}|{q.Bounds}|{q.ContentMask}|{q.Background}|{q.BorderColor}|{q.CornerRadii}|{q.BorderWidths}|{q.BorderStyle}");
        return list;
    }

    static List<string> Project(ReadOnlySpan<Underline> underlines)
    {
        var list = new List<string>(underlines.Length);
        foreach (var u in underlines) list.Add($"{u.Order}|{u.Bounds}|{u.ContentMask}|{u.Color}|{u.Thickness}|{u.Wavy}");
        return list;
    }
}

/// <summary>
/// The headless text system with one code point drawn <c>em</c> ems wide and inked over its whole advance, like U+FDFD in an Arabic
/// font, so a test of wide glyphs does not depend on the fonts the host has installed.
/// </summary>
sealed class WideGlyphTextSystem(IPlatformTextSystem inner, int codePoint, float em) : IPlatformTextSystem
{
    bool IsWide(GlyphId glyph) => glyph.Value == (uint)codePoint;
    public void AddFonts(IEnumerable<byte[]> fonts) => inner.AddFonts(fonts);
    public IReadOnlyList<string> AllFontNames() => inner.AllFontNames();
    public FontId ResolveFont(Font font) => inner.ResolveFont(font);
    public FontMetrics GetFontMetrics(FontId font) => inner.GetFontMetrics(font);
    public float Advance(FontId font, GlyphId glyph, float fontSize) => IsWide(glyph) ? em * fontSize : inner.Advance(font, glyph, fontSize);
    public GlyphId? GlyphForChar(FontId font, int cp) => inner.GlyphForChar(font, cp);
    public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
    {
        var b = inner.GlyphRasterBounds(p);
        return IsWide(p.GlyphId) ? b with { Width = (int)MathF.Ceiling(em * p.FontSize * p.ScaleFactor) } : b;
    }
    public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds) => inner.RasterizeGlyph(p, rasterBounds);

    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        var line = inner.LayoutLine(text, fontSize, runs);
        float extra = 0;
        var shifted = new ShapedRun[line.Runs.Length];
        for (int r = 0; r < shifted.Length; r++)
        {
            var run = line.Runs[r];
            var glyphs = new ShapedGlyph[run.Glyphs.Length];
            for (int i = 0; i < glyphs.Length; i++)
            {
                var g = run.Glyphs[i];
                glyphs[i] = g with { Position = g.Position with { X = g.Position.X + extra } };
                if (IsWide(g.Id)) extra += em * fontSize - inner.Advance(run.FontId, g.Id, fontSize);
            }
            shifted[r] = run with { Glyphs = glyphs };
        }
        return line with { Width = line.Width + extra, Runs = shifted };
    }
}
