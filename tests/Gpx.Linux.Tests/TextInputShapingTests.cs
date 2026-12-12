using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>
/// Long single-line TextInput with the real fontconfig/FreeType/HarfBuzz text system. The field shapes long printable-ASCII text in
/// chunks (kept only when they reproduce the whole line's float positions exactly) and paints only glyphs near its viewport. Every frame
/// is compared with an oracle that shapes the whole display line and paints it the way the field did before: scroll, scene, caret x of
/// every index and hit testing. Sizes cover chunked shaping (16 px), a line too wide for exact chunk offsets (14 px) and positions that
/// are not dyadic (13 px), with HarfBuzz and the simple engine. A glyph wider than the paint skip's em margin (U+FDFD) needs an Arabic
/// host font and skips without one.
/// </summary>
static class TextInputShapingTests
{
    public static void Register(TestRegistry t)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip("text input/*", "Linux only"); return; }
        t.Group("text input", Linux);
    }

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        foreach (var (engine, simple) in new[] { ("harfbuzz", false), ("simple engine", true) })
        {
            t.Test($"long line edits match whole-line shaping at 16, 14 and 13 px ({engine})", () => WithEngine(simple, () =>
            {
                foreach (var (size, chars) in new[] { (16f, 6_000), (14f, 1_800), (14f, 4_000), (13f, 2_000) })
                {
                    using var rig = new RealLineRig(RealLineRig.Words(size == 13f ? 3 : 1, chars), size);
                    string at = $"{size}px {chars}";
                    rig.Check($"{at} initial", full: true);
                    rig.Do($"{at} to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (i, c) => { i.Model.MoveTo(chars / 2, false); c.Notify(); })));
                    for (int i = 0; i < 6; i++) rig.Do($"{at} type {i}", () => rig.Key(i % 3 == 2 ? "space" : "shift-v"));
                    for (int i = 0; i < 4; i++) rig.Do($"{at} backspace {i}", () => rig.Key("backspace"));
                    for (int i = 0; i < 50; i++) rig.Do($"{at} select left {i}", () => rig.Key("shift-left"));
                    rig.Do($"{at} select word right", () => rig.Key("ctrl-shift-right"));
                    rig.Do($"{at} compose", () => rig.Cx.SimulateImeCompose("ni", null, rig.Field));
                    rig.Do($"{at} commit", () => rig.Cx.SimulateImeCommit("nih", rig.Field));
                    rig.Do($"{at} undo", () => rig.Key("ctrl-z"));
                    rig.Do($"{at} end", () => rig.Key("end"));
                    for (int i = 0; i < 4; i++) rig.Do($"{at} type at end {i}", () => rig.Key("k"));
                    rig.Do($"{at} home", () => rig.Key("home"));
                    for (int i = 0; i < 4; i++) rig.Do($"{at} type at start {i}", () => rig.Key("shift-t"));
                    rig.Do($"{at} click", () => rig.Click(new Point(rig.Bounds.Left + 123.4f, rig.Bounds.Top + 5)));
                    rig.Check($"{at} end", full: true);
                }
            }));
        }
        t.Test("long line with kerning pairs, punctuation and non-ASCII matches whole-line shaping", () =>
        {
            var sb = new StringBuilder();
            while (sb.Length < 5_000) sb.Append("AVATAR To Wa \"quoted\" Ty. fi ffl LT, P. Yo. ");
            string text = sb.ToString();
            using var rig = new RealLineRig(text, 16);
            rig.Check("initial", full: true);
            rig.Do("to middle", () => rig.Cx.Update(app => rig.Input.Update(app, (i, c) => { i.Model.MoveTo(2_500, false); c.Notify(); })));
            foreach (var key in new[] { "shift-a", "shift-v", "space", "shift-t", "o", "space", "shift-w", "a" }) rig.Do($"type {key}", () => rig.Key(key));
            rig.Do("insert é", () => rig.Cx.SimulateInput("é", rig.Field));
            rig.Check("non-ASCII", full: true);
            rig.Do("insert emoji", () => rig.Cx.SimulateInput("👍🏽", rig.Field));
            rig.Do("insert Hebrew", () => rig.Cx.SimulateInput("שלום", rig.Field));
            rig.Check("mixed", full: true);
            for (int i = 0; i < 7; i++) rig.Do($"backspace {i}", () => rig.Key("backspace"));
            rig.Check("ASCII again", full: true);
        });
        t.Test("a glyph wider than 6 em (U+FDFD) paints while part of it shows in a 384 px field", () =>
        {
            // Painting skips glyphs whose origin lies far outside the field. U+FDFD is 9.75 em wide in Noto Sans Arabic and 12.2 em in Noto
            // Naskh Arabic, so its origin passes 6 em + 8 px left of the field while part of it still shows. Typing at the end scrolls it
            // out one 'x' at a time, and every frame must equal the whole-line oracle.
            // Whether it can run depends on the host's fonts, and pr-check fails an unlisted pass, so it runs only when asked for. The
            // synthetic 12 em glyph in Gpx.Core.Tests ("text input long line") guards the same cull on every host.
            if (Environment.GetEnvironmentVariable("GPX_TEST_HOST_FONTS") != "1")
                throw new TestSkippedException("depends on host fonts; set GPX_TEST_HOST_FONTS=1 with a font that draws U+FDFD wider than 6 em");
            const float Size = 16, EmMargin = 6 * Size + 8;
            const int Wide = 13;
            using var rig = new RealLineRig("In the name: \uFDFD " + new string('x', 18), Size);
            Assert.Equal(384f, rig.Bounds.Width, "field width");
            var line = rig.OracleLine;
            var wide = GlyphAt(line, Wide);
            float step = GlyphAt(line, line.Length - 1).Advance;
            // The glyph is past the em margin and still shows while its origin is in a range (advance - margin) wide; one typed 'x' must
            // not step over that range.
            if (!(wide.Advance > EmMargin + step))
                throw new TestSkippedException($"no host font draws U+FDFD wider than 6 em + 8 px + one 'x' ({EmMargin + step} px): " +
                    $"{RealLineRig.FamilyOf(wide.Font)} draws it {wide.Advance} px wide");
            for (int i = 1; i < line.Glyphs.Length; i++)
                Assert.True(line.Glyphs[i].X >= line.Glyphs[i - 1].X, $"glyph {i}: x never decreases, so the field paints through its skip");
            rig.Do("end", () => rig.Key("end"));
            int pastMargin = 0;
            for (int i = 0; i < 40; i++)
            {
                rig.Do($"type {i}", () => rig.Key("x"));
                float origin = rig.Cx.Read(rig.Input).ScrollX + wide.X;
                if (origin < -EmMargin && origin + wide.Advance > 0) pastMargin++;
            }
            Assert.True(pastMargin > 0, $"no frame put U+FDFD's origin more than {EmMargin} px left of the field while part of it showed");
        });
    }

    // The glyph of a UTF-16 index: its x, its advance (x to the next glyph, or to the line's width for the last glyph) and its font.
    static (float X, float Advance, FontId Font) GlyphAt(ShapedLine line, int index)
    {
        var glyphs = line.Glyphs;
        int k = 0;
        while (k < glyphs.Length && glyphs[k].Index != index) k++;
        if (k == glyphs.Length) throw new AssertionException($"no glyph for index {index}");
        return (glyphs[k].X, (k + 1 < glyphs.Length ? glyphs[k + 1].X : line.Width) - glyphs[k].X, glyphs[k].FontId);
    }

    [SupportedOSPlatform("linux")]
    static void WithEngine(bool simple, Action body)
    {
        var old = Environment.GetEnvironmentVariable("GPX_SHAPING");
        try
        {
            Environment.SetEnvironmentVariable("GPX_SHAPING", simple ? "simple" : null);
            body();
        }
        finally { Environment.SetEnvironmentVariable("GPX_SHAPING", old); }
    }
}

/// <summary>A focused TextInput using the real Linux text system, and a second window whose canvas paints the whole-line oracle.</summary>
[SupportedOSPlatform("linux")]
sealed class RealLineRig : IDisposable
{
    sealed class View(Func<IIntoElement> render) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => render();
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_platform")]
    static extern ref IPlatformTextSystem PlatformField(TextSystem ts);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_fonts")]
    static extern ref Dictionary<Font, FontId> FontsField(TextSystem ts);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_metrics")]
    static extern ref Dictionary<FontId, FontMetrics> MetricsField(TextSystem ts);
    static LinuxTextSystem? s_linux;

    static readonly string[] Vocabulary = ["the", "quick", "brown", "fox", "jumps", "over", "lazy", "dog", "Render", "glyph", "atlas,", "layout", "(virtual)", "window", "paint;", "frame", "42", "x=y+1", "AVATAR", "To", "Wa", "office", "fly"];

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
        return sb.ToString(0, chars);
    }

    readonly TimeSpan? _blink = TextInput.DefaultBlinkInterval;
    public readonly TestAppContext Cx;
    public readonly Entity<TextInput> Input;
    public readonly Window Field, Oracle;
    Bounds _bounds;
    TextInput? _input;
    float _previousScroll, _oracleScroll;
    ShapedLine? _oracleLine;
    bool _oracleReady;

    public RealLineRig(string text, float fontSize)
    {
        TextInput.DefaultBlinkInterval = null;
        Cx = TestAppContext.New(new Size(400, 100));
        var ts = Cx.App.TextSystem;
        PlatformField(ts) = s_linux ??= new LinuxTextSystem();
        FontsField(ts).Clear();
        MetricsField(ts).Clear();
        TextInputActions.UseBindings(Cx.App, TextInputActions.WindowsLinuxBindings);
        Entity<TextInput>? input = null;
        var field = Cx.OpenWindow((_, app) =>
        {
            input = TextInput.New(app, text);
            return app.New(() => new View(() => Ui.Div().P(Length.Px(8)).TextSize(Length.Px(fontSize)).Child(input!)));
        });
        Input = input!;
        Field = field.Window;
        Cx.Update(app => Input.Read(app).FocusHandle.Focus(Field));
        Cx.RunUntilParked();
        var oracle = Cx.OpenWindow((_, app) => app.New(() => new View(() => Ui.Div().SizeFull().TextSize(Length.Px(fontSize))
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

    public Bounds Bounds => Cx.Read(Input).LastBounds!.Value;
    /// <summary>The whole line the oracle shaped for the last check.</summary>
    public ShapedLine OracleLine => _oracleLine ?? throw new AssertionException("the oracle shaped no line");
    public static string FamilyOf(FontId font) => s_linux!.Describe(font).Family;
    public void Key(string keystrokes) => Cx.SimulateKeystrokes(keystrokes, Field);
    public void Click(Point p)
    {
        Cx.SimulateMouseDown(p, MouseButton.Left, default, 1, Field);
        Cx.SimulateMouseUp(p, MouseButton.Left, default, Field);
    }

    public void Do(string what, Action action, bool full = false)
    {
        action();
        Check(what, full);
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
        else if (m.MarkedRange is { } mr && mr.End <= display.Length && mr.Length > 0)
        {
            if (mr.Start > 0) runs.Add(baseRun with { Length = mr.Start });
            runs.Add(baseRun with { Length = mr.Length, Underline = new UnderlineStyle(1, baseRun.Color) });
            if (mr.End < display.Length) runs.Add(baseRun with { Length = display.Length - mr.End });
        }
        else runs.Add(baseRun);
        var line = window.TextSystem.ShapeLine(display, fontSize, runs);

        var bounds = _bounds;
        float caretX = placeholder ? 0 : line.XForIndex(m.Caret);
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
            float x0 = line.XForIndex(m.Selection.Start), x1 = line.XForIndex(m.Selection.End);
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

    /// <summary>Compares the field's last frame with the oracle: scroll, scene, caret x of indices, hit testing.</summary>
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
        int len = t.Model.Text.Length;
        var bounds = t.LastBounds!.Value;
        for (int i = 0; i <= len; i++)
        {
            float x = len == 0 ? 0 : _oracleLine!.XForIndex(i);
            float expected = bounds.Left + t.ScrollX + x;
            bool near = full || i % 37 == 0 || i == len || Math.Abs(i - t.Model.Caret) < 64 || Math.Abs(i - t.Model.Anchor) < 64;
            if (!near && (expected < bounds.Left - 64 || expected > bounds.Right + 64)) continue;
            var got = handler.BoundsForRange(new Utf16Range(i, i));
            if (got is not { } g || g.Left != expected) Assert.Fail($"{what}: caret x of index {i} is {got?.Left} instead of {expected}");
            // The width of [0, i) is x(i) - x(0) with no scroll or bounds added, so it compares the line's x bit for bit.
            float width = len == 0 ? 0 : x - _oracleLine!.XForIndex(0);
            var range = handler.BoundsForRange(new Utf16Range(0, i));
            if (range is not { } r || r.Size.Width != width) Assert.Fail($"{what}: x of index {i} relative to index 0 is {range?.Size.Width} instead of {width}");
        }
        float step = full ? 0.25f : 2f;
        for (float x = bounds.Left - 4; x <= bounds.Right + 4; x += step)
        {
            var p = new Point(x, bounds.Top + bounds.Height / 2);
            int? expected = !bounds.Contains(p) ? null : len == 0 ? 0 : Math.Clamp(_oracleLine!.ClosestIndexForX(p.X - bounds.Left - t.ScrollX), 0, len);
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
