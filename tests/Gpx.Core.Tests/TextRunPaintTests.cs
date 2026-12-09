using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

/// <summary>
/// Text paint per run of glyphs: glyphs left or right of the content mask are skipped, glyph colors come from a walk over the
/// decoration runs, and the window resolves its text style stack once per change. Each must paint and resolve what it did before.
/// </summary>
static class TextRunPaintTests
{
    static readonly Rgba Red = new(1, 0, 0, 1), Green = new(0, 1, 0, 1), Blue = new(0, 0, 1, 1), Yellow = new(1, 1, 0, 1);

    public static void Register(TestRegistry tests) => tests.Group("text run paint", group =>
    {
        group.Test("a long line scrolled sideways paints like every glyph", () =>
        {
            var (text, runs) = DecoratedLine();
            foreach (float scale in new[] { 1f, 1.5f, 2f })
            {
                using var cx = TestAppContext.New(new Size(240, 120), scale);
                var scroll = new ScrollHandle();
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("scroll").W(90.5f).H(40).OverflowXScroll().TrackScroll(scroll)
                    .Child(Ui.Div().FlexNone().W(4000).WhitespaceNowrap().TextSize(14).Child(new StyledText(text).WithRuns(runs)))));
                foreach (float offset in new[] { 0f, -0.5f, -137.25f, -400f, -803.3f, -1500f, -1777.7f })
                {
                    scroll.Offset = new Point(offset, 0);
                    handle.Window.Refresh();
                    cx.RunUntilParked();
                    AssertParity(cx, handle.Window, $"scale {scale} offset {offset}");
                }
            }
        });

        group.Test("a shaped line painted across a narrow clip paints like every glyph", () =>
        {
            var (text, runs) = DecoratedLine();
            using var cx = TestAppContext.New(new Size(240, 120), 1.5f);
            var line = cx.App.TextSystem.ShapeLine(text, 13, runs);
            float x = 0;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(240).Child(Ui.Div().Absolute().Left(37.3f).Top(10).W(51.7f).H(60)
                .OverflowHidden().Child(Ui.Canvas(static (_, _, _) => 0, (bounds, _, window, app) =>
                {
                    line.Paint(new Point(bounds.Left + x, bounds.Top), 20, window, app);
                    new WrappedLine(line, []).Paint(new Point(bounds.Left + x / 2, bounds.Top + 25), 20, TextAlign.Left, null, window, app);
                }).SizeFull()))));
            foreach (float offset in new[] { 0f, -12.5f, -300.3f, -1000f, 40f, 60f, -2000f })
            {
                x = offset;
                handle.Window.RefreshPaint();
                cx.RunUntilParked();
                AssertParity(cx, handle.Window, $"x {offset}");
            }
        });

        group.Test("glyph colors follow the decoration runs across empty runs and past the last run", () =>
        {
            DecorationRun Run(int length, Rgba color) => new(length, color, null, null, null);
            var cases = new (string Label, DecorationRun[] Runs)[]
            {
                ("runs with empty ones that end before the text", [Run(0, Red), Run(2, Green), Run(0, Blue), Run(1, Rgba.White), Run(0, Yellow)]),
                ("one run per glyph", [Run(1, Red), Run(1, Green), Run(1, Blue), Run(1, Rgba.White), Run(1, Yellow), Run(1, Red)]),
                ("runs longer than the text", [Run(4, Blue), Run(9, Green)]),
                ("no runs", []),
            };
            foreach (var (label, decorations) in cases)
            {
                var glyphs = Enumerable.Range(0, 6).Select(index => new ShapedGlyph(new GlyphId((uint)('a' + index)), new Point(index * 7, 0), index, false)).ToArray();
                var line = new ShapedLine("abcdef", new LineLayout(12, 42, 9.6f, 2.4f, [new ShapedRun(new FontId(0), glyphs)], 6), decorations);
                var expected = Enumerable.Range(0, 6).Select(index => ColorAt(decorations, index)).ToArray();
                using var cx = TestAppContext.New(new Size(200, 200));
                var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(200).Child(Ui.Canvas(static (_, _, _) => 0, (bounds, _, window, app) =>
                {
                    line.Paint(bounds.Origin, 18, window, app);
                    new WrappedLine(line, [2, 3, 5]).Paint(new Point(bounds.Left, bounds.Top + 20), 18, TextAlign.Left, null, window, app);
                }).SizeFull())));
                var sprites = cx.Scene(handle.Window)!.MonochromeSprites.AsSpan().ToArray().OrderBy(sprite => sprite.Bounds.Top).ThenBy(sprite => sprite.Bounds.Left).ToArray();
                Assert.Equal(12, sprites.Length, $"{label}: glyph count");
                for (int index = 0; index < 12; index++) Assert.Equal(expected[index % 6], sprites[index].Color, $"{label}: glyph {index}");
            }
        });

        group.Test("nested text styles resolve like refining every level", () =>
        {
            var seen = new Dictionary<string, TextStyle>();
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().TextColor(Red)
                .Child(Ui.Div().TextSize(20).Child(Probe(seen, "a")).Child(Ui.Div().FontBold().Child(Probe(seen, "a bold"))))
                .Child(Probe(seen, "b"))
                .Child(Ui.Div().FontWeight(FontWeight.Bold).Child(Probe(seen, "c")))
                .Child(Ui.Div().TextColor(Blue).TextSize(30).Child(Ui.Div().TextSize(10).Child(Probe(seen, "d"))))
                .Child(Probe(seen, "e"))));
            var root = new TextStyle().Refine(Ui.Div().TextColor(Red).Style.Text);
            var expected = new Dictionary<string, TextStyle>
            {
                ["a"] = root.Refine(Ui.Div().TextSize(20).Style.Text),
                ["a bold"] = root.Refine(Ui.Div().TextSize(20).Style.Text).Refine(Ui.Div().FontBold().Style.Text),
                ["b"] = root,
                ["c"] = root.Refine(Ui.Div().FontWeight(FontWeight.Bold).Style.Text),
                ["d"] = root.Refine(Ui.Div().TextColor(Blue).TextSize(30).Style.Text).Refine(Ui.Div().TextSize(10).Style.Text),
                ["e"] = root,
            };
            foreach (var (name, style) in expected)
                foreach (var phase in new[] { "prepaint", "paint" })
                    Assert.Equal(style, seen[$"{name} {phase}"], $"{name} {phase}");
        });

        group.Test("a refinement changed between pushes resolves to its new fields", () =>
        {
            TextStyle? parent = null, after = null, a = null, b = null, c = null, d = null, e = null;
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().TextColor(Green).Child(Ui.Canvas(static (_, _, _) => 0, (_, _, window, _) =>
            {
                parent = window.TextStyle();
                var style = new TextStyleRefinement { Color = Red };
                var size = new TextStyleRefinement { FontSize = Length.Rems(2) };
                window.WithTextStyle(style, () => a = window.TextStyle());
                style.Color = Blue;
                window.WithTextStyle(style, () => b = window.TextStyle());
                window.WithTextStyle(size, () => window.WithTextStyle(style, () => c = window.TextStyle()));
                style.FontWeight = FontWeight.Bold;
                window.WithTextStyle(size, () => window.WithTextStyle(style, () => d = window.TextStyle()));
                size.FontSize = Length.Rems(0.5f);
                window.WithTextStyle(size, () => window.WithTextStyle(style, () => e = window.TextStyle()));
                after = window.TextStyle();
            }).Size(10))));
            Assert.Equal(Green, parent!.Color, "the parent style");
            Assert.Equal(parent with { Color = Red }, a);
            Assert.Equal(parent with { Color = Blue }, b);
            Assert.Equal(parent with { Color = Blue, FontSize = Length.Rems(2) }, c);
            Assert.Equal(parent with { Color = Blue, FontSize = Length.Rems(2), FontWeight = FontWeight.Bold }, d);
            Assert.Equal(parent with { Color = Blue, FontSize = Length.Rems(0.5f), FontWeight = FontWeight.Bold }, e);
            Assert.True(ReferenceEquals(parent, after), "popping back resolves to the parent style without refining it again");
        });

        group.Test("a deferred child resolves the text style around it", () =>
        {
            var seen = new Dictionary<string, TextStyle>();
            using var cx = TestAppContext.New(new Size(200, 200));
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().TextColor(Red)
                .Child(Ui.Div().TextSize(18).Child(Ui.Deferred(Ui.Div().Size(20).Child(Probe(seen, "deferred")))))
                .Child(Ui.Div().TextColor(Blue).Child(Probe(seen, "sibling")))));
            var root = new TextStyle().Refine(Ui.Div().TextColor(Red).Style.Text);
            Assert.Equal(root.Refine(Ui.Div().TextSize(18).Style.Text), seen["deferred paint"]);
            Assert.Equal(root.Refine(Ui.Div().TextColor(Blue).Style.Text), seen["sibling paint"]);
        });

        group.Test("text follows a color change across full and paint-only frames", () =>
        {
            var color = Red;
            using var cx = TestAppContext.New(new Size(200, 100));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().TextColor(color).Child(Ui.Div().TextSize(14).Child("colored words"))));
            AssertGlyphColors(cx, handle.Window, Red, "first frame");
            color = Blue;
            handle.Window.Refresh();
            cx.RunUntilParked();
            AssertGlyphColors(cx, handle.Window, Blue, "after the change");
            handle.Window.RefreshPaint();
            cx.RunUntilParked();
            AssertGlyphColors(cx, handle.Window, Blue, "paint-only frame");
        });

        group.Test("the min content width of a line is computed once and matches the wrapper", () =>
        {
            var text = new TextSystem(new HeadlessTextSystem());
            foreach (var sample in new[] { "", "word", "alpha beta gamma-delta epsilon", "a b c\td" })
            {
                var line = text.ShapeLine(sample, 16, [new TextRun(sample.Length, new Font(Font.SystemUi), Rgba.Black)]);
                float expected = LineWrapper.MinContentWidth(line.Text, line);
                Assert.Equal(expected, line.MinContentWidth(), $"'{sample}' first");
                Assert.Equal(expected, line.MinContentWidth(), $"'{sample}' cached");
            }
        });
    });

    // A line of about 600 characters with color, background, underline and strikethrough runs and emoji.
    static (string Text, TextRun[] Runs) DecoratedLine()
    {
        var font = new Font(Font.SystemUi);
        var parts = new List<(string Text, TextRun Run)>();
        for (int repeat = 0; repeat < 8; repeat++)
        {
            parts.Add(("Plain words go here ", new TextRun(0, font, Rgba.Black)));
            parts.Add(("with a background ", new TextRun(0, font, Red, Rgba.White)));
            parts.Add(("underlined 😀 emoji ", new TextRun(0, font, Blue, null, new UnderlineStyle(1, Green, repeat % 2 == 0))));
            parts.Add(("struck ✨ through ", new TextRun(0, font, Green, Yellow, null, new StrikethroughStyle(2))));
        }
        return (string.Concat(parts.Select(part => part.Text)), parts.Select(part => part.Run with { Length = part.Text.Length }).ToArray());
    }

    // The color the decoration run containing index gives, or the last run's color past them, or black without runs.
    static Rgba ColorAt(DecorationRun[] runs, int index)
    {
        int start = 0;
        foreach (var run in runs)
        {
            if (index < start + run.Length) return run.Color;
            start += run.Length;
        }
        return runs.Length > 0 ? runs[^1].Color : Rgba.Black;
    }

    static Canvas<int> Probe(Dictionary<string, TextStyle> seen, string name) => Ui.Canvas((_, window, _) =>
    {
        seen[$"{name} prepaint"] = window.TextStyle();
        return 0;
    }, (_, _, window, _) =>
    {
        var style = window.TextStyle();
        Assert.True(ReferenceEquals(style, window.TextStyle()), $"{name}: an unchanged stack resolves to the same style");
        seen[$"{name} paint"] = style;
    }).Size(10);

    static void AssertGlyphColors(TestAppContext cx, Window window, Rgba color, string label)
    {
        var sprites = cx.Scene(window)!.MonochromeSprites.AsSpan().ToArray();
        Assert.True(sprites.Length > 0, $"{label}: glyphs painted");
        foreach (var sprite in sprites) Assert.Equal(color, sprite.Color, label);
    }

    // Compares the scene after a culled paint with the scene after a paint of every glyph (same layout, paint-only frames).
    static void AssertParity(TestAppContext cx, Window window, string label)
    {
        var text = cx.App.TextSystem;
        window.RefreshPaint();
        cx.RunUntilParked();
        var culled = Snapshot(cx.Scene(window)!);
        text.CullOffscreenLines = false;
        try
        {
            window.RefreshPaint();
            cx.RunUntilParked();
        }
        finally { text.CullOffscreenLines = true; }
        var every = Snapshot(cx.Scene(window)!);
        Assert.Equal(every.Length, culled.Length, $"{label}: primitive count");
        for (int index = 0; index < every.Length; index++) Assert.Equal(every[index], culled[index], $"{label}: primitive {index}");
        Assert.True(every.Length > 0, $"{label}: the case paints something");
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
