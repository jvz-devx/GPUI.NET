using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>CoreText text system: resolution, metrics, shaping, fallback, cluster indices, rasterization.</summary>
static class TextTests
{
    static FontId Sys(FontWeight w = default) => H.Text.ResolveFont(new Font(Font.SystemUi, w));
    static LineLayout Layout(string s, FontId f, float size = 16) => H.Text.LayoutLine(s, size, [new FontRun(s.Length, f)]);
    static IEnumerable<ShapedGlyph> Glyphs(LineLayout l) => l.Runs.SelectMany(r => r.Glyphs);

    public static void Register(TestRegistry t) => t.Group("text", t =>
    {
        t.Test("system font resolves with weights", () =>
        {
            var reg = Sys(); var bold = Sys(FontWeight.Bold);
            Assert.NotEqual(reg, bold, "bold differs from regular");
            Assert.Equal(reg, Sys(FontWeight.Normal), "stable id");
            Assert.True(H.Text.FontName(bold).Length > 0);
        });

        t.Test("named family + italic + unknown fallback", () =>
        {
            var helv = H.Text.ResolveFont(new Font("Helvetica"));
            Assert.True(H.Text.FontName(helv).StartsWith("Helvetica"), H.Text.FontName(helv));
            var it = H.Text.ResolveFont(new Font("Helvetica", FontWeight.Normal, FontStyle.Italic));
            Assert.True(H.Text.FontName(it).Contains("Oblique") || H.Text.FontName(it).Contains("Italic"), H.Text.FontName(it));
            var hb = H.Text.ResolveFont(new Font("Helvetica", FontWeight.Bold));
            Assert.Equal("Helvetica-Bold", H.Text.FontName(hb));
            var unknown = H.Text.ResolveFont(new Font("No Such Family 123"));
            Assert.Equal(Sys(), unknown, "unknown family falls back to the system UI font");
        });

        t.Test("all font names", () =>
        {
            var names = H.Text.AllFontNames();
            Assert.True(names.Count > 20 && names.Contains("Helvetica"), $"{names.Count} families");
        });

        t.Test("metrics in design units", () =>
        {
            var m = H.Text.GetFontMetrics(Sys());
            Assert.True(m.UnitsPerEm >= 1000, $"upem {m.UnitsPerEm}");
            Assert.True(m.Ascent > 0 && m.Descent < 0, $"ascent {m.Ascent} descent {m.Descent}");
            Assert.True(m.CapHeight > 0 && m.XHeight > 0 && m.XHeight < m.CapHeight);
            Assert.True(m.AscentPx(16) is > 10 and < 20, $"{m.AscentPx(16)}");
        });

        t.Test("advances and widths", () =>
        {
            var f = Sys();
            var ii = Layout("iiii", f).Width; var ww = Layout("WWWW", f).Width;
            Assert.True(ii > 0 && ww > ii * 2, $"iiii={ii} WWWW={ww}");
            var hello = Layout("Hello", f, 20);
            float sum = 0;
            foreach (var g in Glyphs(hello)) sum += H.Text.Advance(f, g.Id, 20);
            Assert.Near(hello.Width, sum, 0.5f, "line width == sum of advances (no kerning surprises > 0.5px)");
            Assert.Equal(5, hello.Length);
            Assert.SequenceEqual([0, 1, 2, 3, 4], Glyphs(hello).Select(g => g.Index));
            var x = Glyphs(hello).Select(g => g.Position.X).ToList();
            for (int i = 1; i < x.Count; i++) Assert.True(x[i] > x[i - 1], "positions increase");
            Assert.True(hello.Ascent > 0 && hello.Descent > 0);
        });

        t.Test("glyph for char", () =>
        {
            Assert.True(H.Text.GlyphForChar(Sys(), 'A') is not null, "A is mapped");
            Assert.True(H.Text.GlyphForChar(H.Text.ResolveFont(new Font("Helvetica")), 0x10FFFD) is null, "private-use plane 16 is unmapped");
        });

        t.Test("fallback font for CJK gets its own FontId", () =>
        {
            var helv = H.Text.ResolveFont(new Font("Helvetica"));
            var l = Layout("A漢字B", helv);
            Assert.True(l.Runs.Length >= 3, $"runs: {l.Runs.Length}");
            var cjkRun = l.Runs.First(r => r.Glyphs.Any(g => g.Index == 1));
            Assert.NotEqual(helv, cjkRun.FontId, "CJK run uses a fallback font");
            Assert.SequenceEqual([0, 1, 2, 3], Glyphs(l).Select(g => g.Index).OrderBy(i => i));
            var m = H.Text.GetFontMetrics(cjkRun.FontId);
            Assert.True(m.UnitsPerEm > 0, "fallback font id is usable");
        });

        t.Test("combining marks map to the base cluster", () =>
        {
            // e + COMBINING ACUTE ACCENT + x, and a + 2 combining marks
            var l = Layout("éx ạ̈", Sys());
            var idx = Glyphs(l).Select(g => g.Index).ToList();
            Assert.True(idx.All(i => i is 0 or 2 or 3 or 4), $"indices {string.Join(",", idx)}");
            Assert.True(idx.Contains(0) && idx.Contains(2) && idx.Contains(4));
        });

        t.Test("ZWJ emoji sequence is one emoji cluster", () =>
        {
            var family = "a👨‍👩‍👧b";   // a, man ZWJ woman ZWJ girl (8 UTF-16 units), b
            var l = Layout(family, Sys());
            var emoji = Glyphs(l).Where(g => g.IsEmoji).ToList();
            Assert.True(emoji.Count >= 1, "emoji glyph present");
            Assert.True(emoji.All(g => g.Index == 1), $"all emoji glyphs belong to cluster 1: {string.Join(",", emoji.Select(e => e.Index))}");
            Assert.Equal(family.Length - 1, Glyphs(l).Last(g => !g.IsEmoji).Index, "b is after the sequence");
            var emojiRun = l.Runs.First(r => r.Glyphs.Any(g => g.IsEmoji));
            Assert.True(H.Text.IsColorFont(emojiRun.FontId), "emoji run uses a color font");
        });

        t.Test("flag and skin-tone emoji clusters", () =>
        {
            var s = "🇳🇱👍🏽";
            var l = Layout(s, Sys());
            var idx = Glyphs(l).Select(g => g.Index).Distinct().OrderBy(i => i).ToList();
            Assert.SequenceEqual([0, 4], idx, "two clusters: flag (4 units), thumbs+tone (4 units)");
        });

        t.Test("arabic shapes RTL in visual order", () =>
        {
            var s = "سلام";
            var l = Layout(s, Sys());
            var g = Glyphs(l).ToList();
            Assert.True(g.Count >= 3, $"glyphs {g.Count}");
            // Visual order: leftmost glyph belongs to the logical end of the word.
            var leftmost = g.OrderBy(x => x.Position.X).First();
            var rightmost = g.OrderBy(x => x.Position.X).Last();
            Assert.True(leftmost.Index > rightmost.Index, $"RTL: leftmost index {leftmost.Index} > rightmost {rightmost.Index}");
            // Contextual shaping: the isolated letter forms differ from joined forms.
            var isolatedSeen = Layout("س", Sys()).Runs[0].Glyphs[0].Id;
            Assert.NotEqual(isolatedSeen, rightmost.Id, "initial form of seen differs from isolated form");
        });

        t.Test("hebrew and mixed bidi", () =>
        {
            var l = Layout("abc שלום def", Sys());
            var g = Glyphs(l).OrderBy(x => x.Position.X).Select(x => x.Index).ToList();
            Assert.Equal(0, g[0]); Assert.Equal(11, g[^1]);
            int a = g.IndexOf(4), b = g.IndexOf(7);
            Assert.True(a > b, "hebrew letters reversed in display order");
        });

        t.Test("multiple font runs", () =>
        {
            var f1 = Sys(); var f2 = Sys(FontWeight.Bold);
            var l = H.Text.LayoutLine("abcdef", 16, [new FontRun(3, f1), new FontRun(3, f2)]);
            Assert.Equal(2, l.Runs.Length);
            Assert.Equal(f1, l.Runs[0].FontId); Assert.Equal(f2, l.Runs[1].FontId);
        });

        t.Test("empty line", () =>
        {
            var l = H.Text.LayoutLine("", 16, [new FontRun(0, Sys())]);
            Assert.Equal(0f, l.Width); Assert.True(l.Ascent > 0);
        });

        t.Test("raster bounds + subpixel variants", () =>
        {
            var f = Sys(); var g = H.Text.GlyphForChar(f, 'l')!.Value;
            var p0 = new RenderGlyphParams(f, g, 24, 0, 0, 1, false);
            var b = H.Text.GlyphRasterBounds(p0);
            Assert.True(b.Height >= 17 && b.Y < -15, $"'l' raster bounds {b}");
            var px0 = H.Text.RasterizeGlyph(p0, b)!;
            var p2 = p0 with { SubpixelVariantX = 2 };
            var b2 = H.Text.GlyphRasterBounds(p2);
            var px2 = H.Text.RasterizeGlyph(p2, b2)!;
            Assert.True(px0.Length == b.Width * b.Height && px0.Any(v => v > 200), "A8 coverage");
            Assert.False(b == b2 && px0.SequenceEqual(px2), "half-pixel variant rasterizes differently");
            Assert.Null(H.Text.RasterizeGlyph(p0, new IntBounds(0, 0, 0, 0)));
        });

        t.Test("emoji rasterizes premultiplied BGRA", () =>
        {
            var l = Layout("😀", Sys(), 32);
            var run = l.Runs.Single(); var gl = run.Glyphs.Single();
            var p = new RenderGlyphParams(run.FontId, gl.Id, 32, 0, 0, 1, true);
            var b = H.Text.GlyphRasterBounds(p);
            var px = H.Text.RasterizeGlyph(p, b)!;
            Assert.Equal(b.Width * b.Height * 4, px.Length);
            bool premul = true, colored = false;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i] > px[i + 3] || px[i + 1] > px[i + 3] || px[i + 2] > px[i + 3]) premul = false;
                if (px[i + 2] > 200 && px[i] < 100 && px[i + 3] == 255) colored = true;   // B G R A: strong red/yellow
            }
            Assert.True(premul, "channels <= alpha"); Assert.True(colored, "color pixels present");
        });

        t.Test("add font from bytes", () =>
        {
            var path = "/System/Library/Fonts/Supplemental/Courier New.ttf";
            if (!File.Exists(path)) { Console.WriteLine("  (Courier New not installed; skipped body)"); return; }
            var ts = new MacTextSystem();
            ts.AddFonts([File.ReadAllBytes(path)]);
            var id = ts.ResolveFont(new Font("Courier New"));
            Assert.True(ts.FontName(id).StartsWith("CourierNew"), ts.FontName(id));
            Assert.Throws<ArgumentException>(() => ts.AddFonts([new byte[] { 1, 2, 3 }]));
            ts.Dispose();
        });

        t.Test("thread safety: parallel layout", () =>
        {
            var f = Sys();
            Parallel.For(0, 64, i => { var l = Layout("parallel text " + i + " 漢字 😀", f); Assert.True(l.Width > 0); });
        });
    });
}
