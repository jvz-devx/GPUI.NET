namespace Gpx.Core.Tests;

/// <summary>Text elements skip lines outside the content mask; the scene must equal the one painting every line gives.</summary>
static class TextLineCullingTests
{
    static readonly string Lines = string.Join("\n", Enumerable.Range(0, 60).Select(row => $"Line {row:D2} gjpqy ÁÉÍ"));

    static void CheckScroll(TestAppContext cx, float width, float height, float[] offsets, Func<Div> content)
    {
        var scroll = new ScrollHandle();
        var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("scroll").W(width).H(height).FlexCol().OverflowYScroll()
            .TrackScroll(scroll).Child(content())));
        foreach (float offset in offsets)
        {
            scroll.Offset = new Point(0, offset);
            cx.RefreshAndDrain(handle.Window);
            TextPaint.AssertParity(cx, handle.Window, $"offset {offset}");
        }
    }

    public static void Register(TestRegistry tests) => tests.Group("text line culling", group =>
    {
        group.Test("lines partly inside a fractional clip paint like every line", () =>
        {
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                using var cx = TestAppContext.New(new Size(240, 200), scale);
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(240).Child(
                    Ui.Div().Absolute().Top(13.3f).W(200).H(41.7f).OverflowHidden().Child(
                        Ui.Div().Mt(-7.6f).TextSize(13).LineHeight(9.5f).Child(Lines)))));
                TextPaint.AssertParity(cx, handle.Window, $"scale {scale}");
            }
        });

        group.AppTest("scrolled lines paint like every line at every offset", new Size(240, 200), cx =>
        {
            CheckScroll(cx, 200, 97.5f, [0f, -0.5f, -137.25f, -400f, -401.3f, -9.9f, -700f],
                () => Ui.Div().FlexNone().TextSize(14).LineHeight(17).Child(Lines));
        });

        group.Test("an empty or zero-height clip paints like every line", () =>
        {
            foreach (float height in new[] { 0f, 0.25f })
            {
                using var cx = TestAppContext.New(new Size(240, 200));
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(240).Child(
                    Ui.Div().Absolute().Top(31.7f).W(200).H(height).OverflowHidden().Child(
                        Ui.Div().TextSize(12).LineHeight(14).Child(Lines)))));
                TextPaint.AssertParity(cx, handle.Window, $"height {height}", allowEmpty: true);
            }
        });

        group.Test("wrapped paragraphs paint like every line", () =>
        {
            string text = string.Join("\n", Enumerable.Range(0, 30).Select(row =>
                $"Paragraph {row} wraps over several visual lines of words, {new string('x', row % 7 * 9)} and more words"));
            using var cx = TestAppContext.New(new Size(240, 200));
            CheckScroll(cx, 130, 90, [-3.5f, -250f, -611.75f],
                () => Ui.Div().FlexNone().W(120).TextSize(11).Child(text));
        });

        group.AppTest("decorations and glyphs taller than the line height paint like every line", new Size(240, 200), 2, cx =>
        {
            CheckScroll(cx, 200, 61.3f, [0f, -33.3f, -120.5f, -300f],
                () => Ui.Div().FlexNone().TextSize(24).LineHeight(7).TextBg(Rgba.White).LineThrough()
                    .Underline(new UnderlineStyle(5, null, true)).Child(Lines));
        });

        group.Test("glyphs offset far from the baseline paint like every line", () =>
        {
            // Glyph 1 sits 40 px above the baseline, glyph 2 30 px below it: the extent comes from the painted sprites, not the line box.
            var glyphs = new[] { new ShapedGlyph(new GlyphId('a'), new Point(0, 0), 0, false), new ShapedGlyph(new GlyphId('b'), new Point(6, -40), 1, false),
                new ShapedGlyph(new GlyphId('c'), new Point(12, 30), 2, false) };
            var line = new ShapedLine("abc", new LineLayout(12, 18, 9.6f, 2.4f, [new ShapedRun(new FontId(0), glyphs)], 3),
                [new DecorationRun(3, Rgba.Black, null, null, null)]);
            var lines = Enumerable.Range(0, 40).Select(_ => new WrappedLine(line, [])).ToArray();
            using var cx = TestAppContext.New(new Size(100, 100));
            float top = 0;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100).Child(Ui.Div().Absolute().Top(20).Size(50).OverflowHidden().Child(
                Ui.Canvas(static (_, _, _) => 0, (bounds, _, window, _) =>
                {
                    var mask = window.TextDeviceMask();
                    for (int row = 0; row < lines.Length; row++)
                        lines[row].PaintVisible(new Point(bounds.Left, top + row * 8), 8, TextAlign.Left, null, window, mask);
                }).SizeFull()))));
            foreach (float offset in new[] { 0f, -45.5f, -100f, -173.3f, 17f })
            {
                top = offset;
                cx.RepaintAndDrain(handle.Window);
                TextPaint.AssertParity(cx, handle.Window, $"top {offset}");
            }
        });

        group.Test("a lone high surrogate does not break run direction", () =>
        {
            ShapedLine One(string text, uint glyph) => new(text, new LineLayout(12, 6, 9.6f, 2.4f,
                [new ShapedRun(new FontId(0), [new ShapedGlyph(new GlyphId(glyph), Point.Zero, 0, false)])], text.Length),
                [new DecorationRun(text.Length, Rgba.Black, null, null, null)]);
            Assert.Equal(0f, One("\uD83Dx", 0xD83D).XForIndex(0), "a lone high surrogate before a letter is left to right");
            Assert.Equal(0f, One("\uD83D", 0xD83D).XForIndex(0), "a lone high surrogate at the end is left to right");
            Assert.Equal(6f, One("𐤀", 0x10900).XForIndex(0), "a right-to-left surrogate pair stays right to left");
        });
    });
}

static class TextPaint
{
    public static void AssertParity(TestAppContext cx, Window window, string label, bool allowEmpty = false)
    {
        var (culled, every) = Compare(cx, window);
        Assert.Equal(every.Length, culled.Length, $"{label}: primitive count");
        for (int index = 0; index < every.Length; index++) Assert.Equal(every[index], culled[index], $"{label}: primitive {index}");
        Assert.True(every.Length > 0 || allowEmpty, $"{label}: the case paints something");
    }

    // Same layout, paint-only frames. The first paint records each line's ink.
    public static (string[] Culled, string[] Every) Compare(TestAppContext cx, Window window)
    {
        var text = cx.App.TextSystem;
        cx.RepaintAndDrain(window);
        var culled = Snapshot(cx.Scene(window)!);
        text.CullOffscreenLines = false;
        try
        {
            cx.RepaintAndDrain(window);
        }
        finally { text.CullOffscreenLines = true; }
        return (culled, Snapshot(cx.Scene(window)!));
    }

    // Every primitive text paints, without atlas tile placement (which depends on what earlier frames rasterized).
    static string[] Snapshot(Scene scene)
    {
        var rows = new List<string>();
        foreach (var q in scene.Quads.AsSpan()) rows.Add($"quad {q.Order} {q.Bounds} {q.ContentMask} {q.Background.Color0}");
        foreach (var u in scene.Underlines.AsSpan()) rows.Add($"underline {u.Order} {u.Bounds} {u.ContentMask} {u.Color} {u.Thickness} {u.Wavy}");
        foreach (var m in scene.MonochromeSprites.AsSpan()) rows.Add($"glyph {m.Order} {m.Bounds} {m.ContentMask} {m.Color}");
        foreach (var p in scene.PolychromeSprites.AsSpan()) rows.Add($"emoji {p.Order} {p.Bounds} {p.ContentMask} {p.Opacity}");
        return rows.ToArray();
    }
}
