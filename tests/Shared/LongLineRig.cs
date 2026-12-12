using System.Globalization;
using System.Text;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.TestShared;

/// <summary>
/// A focused TextInput in one window and, in a second window of the same size, a canvas that paints the oracle: the whole display line
/// shaped by TextSystem.ShapeLine and painted with the field's previous algorithm, at the field's bounds and the scroll that algorithm
/// computes from the previous frame's scroll.
/// </summary>
sealed class LongLineRig : IDisposable
{
    sealed class View(Func<IIntoElement> render) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => render();
    }

    static readonly string[] Vocabulary = ["the", "quick", "brown", "fox", "jumps", "over", "lazy", "dog", "Render", "glyph", "atlas,", "layout", "(virtual)", "window", "paint;", "frame", "42", "x=y+1", "AVATAR", "To", "Wa"];

    /// <summary>Deterministic words separated by spaces, about chars UTF-16 units long.</summary>
    public static string Words(int seed, int chars, string[]? vocabulary = null)
    {
        vocabulary ??= Vocabulary;
        var sb = new StringBuilder();
        uint x = (uint)seed * 2654435761u + 1;
        while (sb.Length < chars)
        {
            x = x * 1664525 + 1013904223;
            sb.Append(vocabulary[(x >> 16) % (uint)vocabulary.Length]);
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

    public LongLineRig(string text, float fontSize, float width = 400, Action<TextInput>? configure = null,
        Action<TextSystem>? configureText = null)
    {
        TextInput.DefaultBlinkInterval = null;
        Cx = TestAppContext.New(new Size(width, 100));
        // Install the test shaper before opening either window.
        configureText?.Invoke(Cx.App.TextSystem);
        TextInputActions.UseBindings(Cx.App, TextInputActions.WindowsLinuxBindings);
        Entity<TextInput>? input = null;
        var field = Cx.OpenWindow((_, app) =>
        {
            input = TextInput.New(app, text);
            if (configure is not null) input.Update(app, (t, _) => configure(t));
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

    public string Text => Cx.Read(Input).Model.Text;
    /// <summary>The whole line the oracle shaped for the last check.</summary>
    public ShapedLine OracleLine => _oracleLine ?? throw new AssertionException("the oracle shaped no line");
    public Bounds Bounds => Cx.Read(Input).LastBounds!.Value;

    public void Key(string keystrokes) => Cx.SimulateKeystrokes(keystrokes, Field);
    public void Click(Point p, int clicks = 1)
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
