#pragma warning disable GPXRENDER
using System.Text;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Differential tests of the text system's optimized paths: line and glyph culling against painting every line, and the shaped
// line and wrapped text caches against a cold TextSystem.
static class DifferentialTextTests
{
    public static void Register(TestRegistry tests) => tests.Group("differential", tests =>
    {
        // WrappedLine.PaintVisible skips visual lines above or below the content mask and ShapedLine.PaintSegment skips glyphs left
        // or right of it, both from the ink extent of an earlier paint. The reference paints every line and glyph
        // (TextSystem.CullOffscreenLines = false); the scene must be the same primitive for primitive.
        tests.Test("text culling: random clips, offsets, scales, sizes and decorations paint what painting every line and glyph paints", () =>
            Prop.ForAll(g =>
                {
                    var lines = g.List(1, 14, g => g.String(0, 30));
                    float size = g.Pick(8f, 11f, 13f, 24f), lineHeight = g.Pick(5f, 9.5f, 14f, 17.25f, 30f);
                    float clipW = g.Float(0, 90), clipH = g.Float(0, 70);
                    // The text overlaps the clip vertically and mostly horizontally, so lines and glyphs straddle every mask edge.
                    return new CullCase(g.Pick(1f, 1.25f, 1.5f, 2f), lines, size, lineHeight, g.Float(-3, 40), g.Float(-3, 60), clipW, clipH,
                        g.Float(-lines.Max(l => l.Length) * size * 0.5f, clipW), g.Float(-lines.Count * lineHeight, clipH), g.Bool(), g.Int(0, 3));
                },
                c =>
                {
                    using var cx = TestAppContext.New(new Size(160, 120), c.Scale);
                    var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(160).Child(
                        Ui.Div().Absolute().Left(c.ClipLeft).Top(c.ClipTop).W(c.ClipW).H(c.ClipH).OverflowHidden().Child(
                            Decorate(Ui.Div().Absolute().Left(c.TextLeft).Top(c.TextTop).TextSize(c.Size).LineHeight(c.LineHeight), c)
                                .Child(string.Join("\n", c.Lines))))));
                    var window = handle.Window;
                    // The first paint records each line's ink; the paint-only frame after it culls with it.
                    window.RefreshPaint();
                    cx.RunUntilParked();
                    var culled = SceneRows(cx.Scene(window)!);
                    var text = cx.App.TextSystem;
                    text.CullOffscreenLines = false;
                    try { window.RefreshPaint(); cx.RunUntilParked(); }
                    finally { text.CullOffscreenLines = true; }
                    var every = SceneRows(cx.Scene(window)!);
                    Assert.Equal(string.Join("\n", every), string.Join("\n", culled), "culled scene against the scene of every line");
                }, cases: 400));

        // TextSystem.ShapeLine and ShapeText return cached results keyed by text, size, runs, wrap width and line limit, kept across
        // frames and line frames. Every call must give what a new TextSystem over the same platform gives for the same arguments,
        // also after the caller edits the run list it passed earlier.
        tests.Test("text shaping cache: random shape, wrap, frame and run-list edit sequences equal a cold TextSystem", () =>
        {
            var platform = new HeadlessTextSystem();
            Prop.ForAll(g => g.List(1, 50, NextShapeOp), ops =>
            {
                var text = new TextSystem(platform);
                var frames = new[] { new TextSystem.LineFrame(), new TextSystem.LineFrame(), new TextSystem.LineFrame(4) };
                var scratch = new List<TextRun>();
                for (int step = 0; step < ops.Count; step++)
                {
                    string at = $"step {step} ({ops[step]})";
                    switch (ops[step])
                    {
                        case Shape s:
                        {
                            IReadOnlyList<TextRun> runs = s.Scratch ? Fill(scratch, s.Runs) : s.Runs.ToArray();
                            var got = Describe(text.ShapeLine(s.Text, s.FontSize, runs));
                            Assert.Equal(Describe(new TextSystem(platform).ShapeLine(s.Text, s.FontSize, runs.ToArray())), got, at);
                            break;
                        }
                        case Wrap w:
                        {
                            IReadOnlyList<TextRun> runs = w.Scratch ? Fill(scratch, w.Runs) : w.Runs.ToArray();
                            var got = Describe(text.ShapeText(w.Text, w.FontSize, runs, w.Width, w.MaxLines));
                            Assert.Equal(Describe(new TextSystem(platform).ShapeText(w.Text, w.FontSize, runs.ToArray(), w.Width, w.MaxLines)), got, at);
                            break;
                        }
                        case EditScratch e when scratch.Count > 0:
                            scratch[e.Index % scratch.Count] = scratch[e.Index % scratch.Count] with { Color = e.Color, Font = e.Font };
                            break;
                        case Finish f: text.FinishFrame(f.PaintOnly); break;
                        case UseFrame u: text.SetLineFrame(u.Frame < 0 ? null : frames[u.Frame]); break;
                    }
                }
            }, cases: 200);
        });

        // TextSystem.Raster keeps glyph rasters in a CLOCK cache of RasterCacheLimit slots that ages by line-frame rounds and
        // reuses a slot by overwriting it. Each call must return the bounds and pixels the platform gives for that glyph.
        tests.Test("glyph raster cache: random glyph, frame-finish and line-frame sequences return what the platform rasterizes", () =>
        {
            var platform = new HeadlessTextSystem();
            Prop.ForAll(g => new RasterCase(g.Int(1, 6), g.List(1, 120, NextRasterOp)), x =>
            {
                var text = new TextSystem(platform) { RasterCacheLimit = x.Limit };
                var font = text.ResolveFont(new Font(Font.SystemUi));
                var frames = new[] { new TextSystem.LineFrame(), new TextSystem.LineFrame(), new TextSystem.LineFrame(4) };
                for (int step = 0; step < x.Ops.Count; step++)
                {
                    switch (x.Ops[step])
                    {
                        case RasterGlyph r:
                        {
                            var glyph = new RenderGlyphParams(font, new GlyphId(r.Glyph), r.Size, 0, 0, r.Scale, false);
                            var bounds = platform.GlyphRasterBounds(glyph);
                            var want = $"{bounds} {Pixels(platform.RasterizeGlyph(glyph, bounds))}";
                            var raster = text.Raster(glyph);
                            var built = raster.Build();
                            Assert.Equal(want, $"{raster.Bounds} {Pixels(built?.Pixels)}", $"step {step} ({x.Ops[step]}) with limit {x.Limit}");
                            break;
                        }
                        case Finish f: text.FinishFrame(f.PaintOnly); break;
                        case UseFrame u: text.SetLineFrame(u.Frame < 0 ? null : frames[u.Frame]); break;
                    }
                }
            }, cases: 300);
        });
    });

    sealed record RasterCase(int Limit, List<ShapeOp> Ops)
    {
        public override string ToString() => $"limit {Limit} ops [{string.Join(", ", Ops)}]";
    }

    sealed record RasterGlyph(uint Glyph, float Size, float Scale) : ShapeOp;

    static ShapeOp NextRasterOp(Gen g) => g.Int(0, 9) switch
    {
        < 7 => new RasterGlyph((uint)g.Int(0x41, 0x48), g.Pick(9f, 12f, 17f, 23f, 31f), g.Pick(1f, 1.5f, 2f)),
        < 9 => new Finish(g.Bool()),
        _ => new UseFrame(g.Int(-1, 2)),
    };

    static string Pixels(byte[]? pixels) => pixels is null ? "none" : $"{pixels.Length}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels))}";

    // ---------------------------------------------------------------- culling

    sealed record CullCase(float Scale, List<string> Lines, float Size, float LineHeight, float ClipLeft, float ClipTop, float ClipW, float ClipH,
        float TextLeft, float TextTop, bool Nowrap, int Decoration);

    static Div Decorate(Div div, CullCase c)
    {
        div = c.Nowrap ? div.WhitespaceNowrap() : div.W(70);
        return c.Decoration switch
        {
            1 => div.TextBg(Rgba.White),
            2 => div.Underline(new UnderlineStyle(3, null, true)),
            3 => div.LineThrough().TextBg(new Rgba(0, 0, 1, 0.5f)),
            _ => div,
        };
    }

    // Every primitive text paints, without atlas tile placement (which depends on what earlier frames rasterized).
    static List<string> SceneRows(Scene scene)
    {
        var rows = new List<string>();
        foreach (var q in scene.Quads.AsSpan()) rows.Add($"quad {q.Order} {q.Bounds} {q.ContentMask} {q.Background.Color0}");
        foreach (var u in scene.Underlines.AsSpan()) rows.Add($"underline {u.Order} {u.Bounds} {u.ContentMask} {u.Color} {u.Thickness} {u.Wavy}");
        foreach (var m in scene.MonochromeSprites.AsSpan()) rows.Add($"glyph {m.Order} {m.Bounds} {m.ContentMask} {m.Color}");
        foreach (var p in scene.PolychromeSprites.AsSpan()) rows.Add($"emoji {p.Order} {p.Bounds} {p.ContentMask} {p.Opacity}");
        return rows;
    }

    // ---------------------------------------------------------------- shaping cache

    abstract record ShapeOp;
    sealed record Shape(string Text, float FontSize, List<TextRun> Runs, bool Scratch) : ShapeOp
    {
        public override string ToString() => $"Shape(\"{Text}\", {FontSize}, [{string.Join(", ", Runs.Select(Show))}]{(Scratch ? ", scratch list" : "")})";
    }
    sealed record Wrap(string Text, float FontSize, List<TextRun> Runs, bool Scratch, float? Width, int? MaxLines) : ShapeOp
    {
        public override string ToString() =>
            $"Wrap(\"{Text.Replace("\n", "\\n")}\", {FontSize}, [{string.Join(", ", Runs.Select(Show))}], width {Width}, max {MaxLines}{(Scratch ? ", scratch list" : "")})";
    }
    sealed record EditScratch(int Index, Rgba Color, Font Font) : ShapeOp;
    sealed record Finish(bool PaintOnly) : ShapeOp;
    sealed record UseFrame(int Frame) : ShapeOp;

    static readonly string[] Texts = ["", "a", "ab cd", "hello world", "漢字 😀 x", "one two three four five", "a\nb c\n\nlong last line"];
    static readonly Font[] Fonts = [new("A"), new("B"), new("A", FontWeight.Bold)];
    static readonly Rgba[] Colors = [Rgba.Black, Rgba.White, Rgba.FromRgb(0x336699)];

    static ShapeOp NextShapeOp(Gen g)
    {
        string text = g.Chance(0.8) ? g.Pick(Texts) : g.String(0, 16);
        float size = g.Pick(10f, 12f);
        bool scratch = g.Chance(0.3);
        switch (g.Int(0, 11))
        {
            case < 4: return new Shape(text.Replace('\n', ' '), size, Runs(g, text.Length), scratch);
            case < 8: return new Wrap(text, size, Runs(g, text.Length), scratch, g.Chance(0.25) ? null : g.Pick(5f, 30f),
                g.Chance(0.4) ? null : g.Int(1, 2));
            case 8: return new EditScratch(g.Int(0, 9), g.Pick(Colors), g.Pick(Fonts));
            case 9: return new UseFrame(g.Int(-1, 2));
            default: return new Finish(g.Bool());
        }
    }

    // Runs that cover the text: mostly one of four shapes, so calls repeat their arguments and differ in one place (a later run's
    // font, only the color), sometimes random runs with an underline or a background.
    static List<TextRun> Runs(Gen g, int length)
    {
        int half = length / 2;
        switch (g.Int(0, 5))
        {
            case 0: return [new TextRun(length, Fonts[0], Colors[0])];
            case 1: return [new TextRun(half, Fonts[0], Colors[0]), new TextRun(length - half, Fonts[1], Colors[0])];
            case 2: return [new TextRun(half, Fonts[0], Colors[0]), new TextRun(length - half, Fonts[2], Colors[0])];
            case 3: return [new TextRun(length, Fonts[0], Colors[1])];
        }
        int count = Math.Max(1, Math.Min(g.Int(1, 3), length));
        var runs = new List<TextRun>();
        int left = length;
        for (int i = 0; i < count; i++)
        {
            int take = i == count - 1 ? left : g.Int(0, left);
            left -= take;
            runs.Add(new TextRun(take, g.Pick(Fonts), g.Pick(Colors), g.Chance(0.2) ? Rgba.White : null,
                g.Chance(0.2) ? new UnderlineStyle(1, null, g.Bool()) : null));
        }
        return runs;
    }

    static List<TextRun> Fill(List<TextRun> scratch, List<TextRun> runs)
    {
        scratch.Clear();
        scratch.AddRange(runs);
        return scratch;
    }

    static string Show(TextRun r) => $"{r.Length}:{r.Font.Family}/{r.Font.Weight.Value}/{r.Color}{(r.BackgroundColor is null ? "" : "/bg")}{(r.Underline is null ? "" : "/u")}";

    static string Describe(ShapedLine line)
    {
        var sb = new StringBuilder();
        var l = line.Layout;
        sb.Append($"\"{line.Text}\" size {l.FontSize} width {l.Width} ascent {l.Ascent} descent {l.Descent} length {l.Length}");
        foreach (var run in l.Runs)
        {
            sb.Append($" | font {run.FontId}:");
            foreach (var glyph in run.Glyphs) sb.Append($" {glyph.Id}@{glyph.Position}#{glyph.Index}{(glyph.IsEmoji ? "e" : "")}");
        }
        foreach (var d in line.Decorations) sb.Append($" | {d}");
        return sb.ToString();
    }

    static string Describe(IReadOnlyList<WrappedLine> lines) =>
        string.Join("\n", lines.Select(w => $"[{string.Join(",", w.WrapBoundaries)}] {Describe(w.Unwrapped)}"));
}
