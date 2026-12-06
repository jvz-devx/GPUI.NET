using System.Runtime.Versioning;
using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>fontconfig + FreeType text system against the host's real fonts (a Linux headless host: DejaVu, Noto CJK, Noto Color Emoji).</summary>
static class TextTests
{
    public static void Register(TestRegistry t)
    {
        if (!OperatingSystem.IsLinux()) { t.Skip("text/*", "Linux only"); return; }
        t.Group("text", Linux);
    }

    static LinuxTextSystem? s_ts;
    [SupportedOSPlatform("linux")]
    static LinuxTextSystem Ts => s_ts ??= new LinuxTextSystem();

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        t.Test("versions", () =>
        {
            Report.Add("text.versions", Ts.Versions);
            Assert.True(Ts.Versions.Contains("FreeType 2.") && Ts.Versions.Contains("fontconfig 2."), Ts.Versions);
        });
        t.Test("resolve/system ui font + metrics", () =>
        {
            var id = Ts.ResolveFont(new Font(Font.SystemUi));
            var d = Ts.Describe(id);
            var m = Ts.GetFontMetrics(id);
            Report.Add("text.system_ui", $"{d.Family} {d.Style} ({Path.GetFileName(d.Path)})");
            Assert.True(d.Family.Length > 0 && d.Scalable, d.ToString());
            Assert.True(m.UnitsPerEm > 0 && m.Ascent > 0 && m.Descent < 0, m.ToString());
            Assert.True(m.CapHeight > 0 && m.CapHeight < m.UnitsPerEm && m.XHeight > 0 && m.XHeight < m.CapHeight, m.ToString());
            Assert.True(m.UnderlineThickness > 0, m.ToString());
        });
        t.Test("resolve/bold and italic pick other faces", () =>
        {
            var regular = Ts.ResolveFont(new Font("DejaVu Sans"));
            var bold = Ts.ResolveFont(new Font("DejaVu Sans", FontWeight.Bold));
            var italic = Ts.ResolveFont(new Font("DejaVu Sans", FontWeight.Normal, FontStyle.Italic));
            Assert.NotEqual(regular, bold); Assert.NotEqual(regular, italic);
            Assert.True(Ts.Describe(bold).Style.Contains("Bold"), Ts.Describe(bold).Style);
            Assert.True(Ts.Describe(italic).Style.Contains("Oblique") || Ts.Describe(italic).Style.Contains("Italic"), Ts.Describe(italic).Style);
            Assert.Equal(regular, Ts.ResolveFont(new Font("DejaVu Sans")), "cached");
        });
        t.Test("resolve/unknown family falls back without throwing", () =>
        {
            var id = Ts.ResolveFont(new Font("No Such Font Family 123"));
            Assert.True(Ts.GlyphForChar(id, 'A') is not null);
        });
        t.Test("fonts/all font names", () =>
        {
            var names = Ts.AllFontNames();
            Report.Add("text.font_families", names.Count);
            Assert.True(names.Contains("DejaVu Sans") && names.Count > 3, string.Join(", ", names.Take(10)));
        });
        t.Test("glyphs/advances monospace and proportional", () =>
        {
            var mono = Ts.ResolveFont(new Font("DejaVu Sans Mono"));
            float ai = Ts.Advance(mono, Ts.GlyphForChar(mono, 'i')!.Value, 16), aw = Ts.Advance(mono, Ts.GlyphForChar(mono, 'W')!.Value, 16);
            Assert.Near(ai, aw, 0.001f, "monospace");
            var sans = Ts.ResolveFont(new Font("DejaVu Sans"));
            float si = Ts.Advance(sans, Ts.GlyphForChar(sans, 'i')!.Value, 16), sw = Ts.Advance(sans, Ts.GlyphForChar(sans, 'W')!.Value, 16);
            Assert.True(sw > si * 2, $"W {sw} vs i {si}");
            Assert.Null(Ts.GlyphForChar(sans, 0x4E2D), "DejaVu has no CJK");
        });
        t.Test("layout/latin line width and indices", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var l = Ts.LayoutLine("Hello", 20, [new FontRun(5, f)]);
            Assert.Equal(1, l.Runs.Length);
            Assert.SequenceEqual(new[] { 0, 1, 2, 3, 4 }, l.Runs[0].Glyphs.Select(g => g.Index));
            float sum = "Hello".Sum(c => Ts.Advance(f, Ts.GlyphForChar(f, c)!.Value, 20));
            Assert.Near(sum, l.Width, 1.5f, "width ≈ sum of advances (± kerning)");
            Assert.True(l.Ascent > 10 && l.Descent > 2, $"{l.Ascent} {l.Descent}");
            for (int i = 1; i < 5; i++) Assert.True(l.Runs[0].Glyphs[i].Position.X > l.Runs[0].Glyphs[i - 1].Position.X);
        });
        t.Test("layout/kerning pairs (legacy kern table)", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            float av = Ts.LayoutLine("AV", 40, [new FontRun(2, f)]).Width;
            float a = Ts.LayoutLine("A", 40, [new FontRun(1, f)]).Width, v = Ts.LayoutLine("V", 40, [new FontRun(1, f)]).Width;
            Report.Add("text.kern_AV_px_at_40", (a + v - av).ToString("F2"));
            Assert.True(av <= a + v + 0.01f, $"AV {av} vs A+V {a + v}");
        });
        t.Test("layout/CJK falls back to a CJK font", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var l = Ts.LayoutLine("ab中文", 16, [new FontRun(4, f)]);
            Assert.Equal(2, l.Runs.Length, "latin run + CJK run");
            var cjk = Ts.Describe(l.Runs[1].FontId);
            Report.Add("text.cjk_fallback", cjk.Family);
            Assert.True(cjk.Family.Contains("CJK") || cjk.Family.Contains("Han") || cjk.Family.Contains("Droid"), cjk.Family);
            Assert.SequenceEqual(new[] { 2, 3 }, l.Runs[1].Glyphs.Select(g => g.Index));
            Assert.True(l.Runs[1].Glyphs.All(g => g.Id.Value != 0), "real glyphs, not .notdef");
        });
        t.Test("layout/emoji uses the color font and UTF-16 indices", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var text = "a😀b";
            var l = Ts.LayoutLine(text, 16, [new FontRun(text.Length, f)]);
            var all = l.Runs.SelectMany(r => r.Glyphs).ToArray();
            Assert.SequenceEqual(new[] { 0, 1, 3 }, all.Select(g => g.Index));
            var emoji = all[1];
            Assert.True(emoji.IsEmoji, "IsEmoji");
            var emojiRun = l.Runs.First(r => r.Glyphs.Contains(emoji));
            var d = Ts.Describe(emojiRun.FontId);
            Report.Add("text.emoji_font", d.Family);
            Assert.True(d.Color, d.Family + " should be a color font");
        });
        t.Test("layout/combining mark stays in its cluster", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var l = Ts.LayoutLine("éx", 16, [new FontRun(3, f)]);
            var g = l.Runs.SelectMany(r => r.Glyphs).ToArray();
            if (Ts.ShapingEngine.StartsWith("harfbuzz"))
            {   // HarfBuzz composes e + U+0301 to the font's precomposed é when the font has it (DejaVu does): one glyph, cluster 0.
                Assert.True(g.Length is 2 or 3, $"{g.Length} glyphs");
                Assert.Equal(0, g[0].Index); Assert.Equal(2, g[^1].Index);
                Assert.True(g.Take(g.Length - 1).All(x => x.Index == 0), "é glyph(s) stay in cluster 0");
                return;
            }
            Assert.Equal(3, g.Length, "base + mark + x");
            Assert.SequenceEqual(new[] { 0, 0, 2 }, g.Select(x => x.Index));
            Assert.Equal(3, l.Length);
        });
        t.Test("raster/monochrome glyph bounds and coverage", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var p = new RenderGlyphParams(f, Ts.GlyphForChar(f, 'A')!.Value, 16, 0, 0, 2, false);
            var b = Ts.GlyphRasterBounds(p);
            Assert.True(b.Width is > 10 and < 40 && b.Height is > 15 and < 40 && b.Y < 0, b.ToString());
            var px = Ts.RasterizeGlyph(p, b)!;
            Assert.Equal(b.Width * b.Height, px.Length);
            Assert.True(px.Count(v => v > 200) > 20 && px.Count(v => v == 0) > 20, "solid stems and empty counter");
            var p2 = p with { SubpixelVariantX = 2 };
            var px2 = Ts.RasterizeGlyph(p2, Ts.GlyphRasterBounds(p2))!;
            Assert.False(px.AsSpan().SequenceEqual(px2), "subpixel variant 2 shifts coverage");
            Assert.Null(Ts.RasterizeGlyph(p with { GlyphId = Ts.GlyphForChar(f, ' ')!.Value }, Ts.GlyphRasterBounds(p with { GlyphId = Ts.GlyphForChar(f, ' ')!.Value })), "space is empty");
        });
        t.Test("raster/color emoji BGRA resampled to size", () =>
        {
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var l = Ts.LayoutLine("😀", 16, [new FontRun(2, f)]);
            var run = l.Runs[0]; var g = run.Glyphs[0];
            var p = new RenderGlyphParams(run.FontId, g.Id, 16, 0, 0, 2, true);
            var b = Ts.GlyphRasterBounds(p);
            Report.Add("text.emoji_raster_32px_bounds", b.ToString());
            Assert.True(b.Width is >= 26 and <= 44 && b.Height is >= 26 and <= 44, b.ToString());
            var px = Ts.RasterizeGlyph(p, b)!;
            Assert.Equal(b.Width * b.Height * 4, px.Length);
            int opaque = 0, colored = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 3] > 200) opaque++;
                if (px[i + 3] > 200 && Math.Abs(px[i] - px[i + 2]) > 60) colored++; // B vs R differ: not gray
            }
            Assert.True(opaque > b.Width * b.Height / 3 && colored > 20, $"opaque {opaque}, colored {colored}");
        });
        t.Test("shaping/engine", () =>
        {
            Report.Add("text.shaping_engine", Ts.ShapingEngine);
            if (Ts.HarfBuzzUnavailableReason is { } why) Report.Add("text.harfbuzz_unavailable", why);
            Assert.True(Ts.ShapingEngine == "simple" || Ts.ShapingEngine.StartsWith("harfbuzz "), Ts.ShapingEngine);
        });
        if (!Ts.ShapingEngine.StartsWith("harfbuzz")) t.Skip("shaping/harfbuzz/*", "HarfBuzz not loaded: " + Ts.HarfBuzzUnavailableReason);
        else
        {
            t.Test("shaping/harfbuzz/ligature (fi or ffi in a host font)", () =>
            {
                string? hit = null;
                foreach (var fam in new[] { "DejaVu Serif", "DejaVu Sans", "Noto Serif", "Noto Sans", "Liberation Serif", "Liberation Sans" })
                {
                    var f = Ts.ResolveFont(new Font(fam));
                    if (!Ts.Describe(f).Family.Equals(fam, StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (var word in new[] { "ffi", "fi", "fl" })
                    {
                        var l = Ts.LayoutLine(word, 20, [new FontRun(word.Length, f)]);
                        var g = l.Runs.SelectMany(r => r.Glyphs).ToArray();
                        if (g.Length < word.Length) { hit = $"{fam}: '{word}' → {g.Length} glyph(s), clusters [{string.Join(",", g.Select(x => x.Index))}]"; break; }
                    }
                    if (hit != null) break;
                }
                Report.Add("text.harfbuzz_ligature", hit ?? "none");
                Assert.True(hit != null, "no host font formed an f-ligature");
            });
            t.Test("shaping/harfbuzz/arabic joining + RTL order", () =>
            {
                var f = Ts.ResolveFont(new Font("DejaVu Sans"));
                const string text = "سلام";
                var l = Ts.LayoutLine(text, 20, [new FontRun(text.Length, f)]);
                var run = l.Runs.Single();
                var g = run.Glyphs;
                Report.Add("text.harfbuzz_arabic", $"{Ts.Describe(run.FontId).Family}: clusters [{string.Join(",", g.Select(x => x.Index))}]");
                // س ل ا م: lam + alef form the mandatory lam-alef ligature, so 3 glyphs with clusters [3, 1, 0] (visual order).
                Assert.SequenceEqual(new[] { 3, 1, 0 }, g.Select(x => x.Index), "RTL visual order with the lam-alef ligature in cluster 1");
                int contextual = g.Count(x => Ts.GlyphForChar(run.FontId, text[x.Index]) is { } iso && iso.Value != x.Id.Value);
                Assert.True(contextual >= 2, $"{contextual} glyphs differ from the isolated cmap form (joining applied)");
                for (int i = 1; i < g.Length; i++) Assert.True(g[i].Position.X > g[i - 1].Position.X, "glyphs advance left to right in visual order");
            });
            t.Test("shaping/harfbuzz/emoji ZWJ sequence and flag are one glyph", () =>
            {
                var f = Ts.ResolveFont(new Font("DejaVu Sans"));
                foreach (var (text, name) in new[] { ("👨\u200D👩\u200D👧", "family ZWJ"), ("🇳🇱", "flag NL") })
                {
                    var l = Ts.LayoutLine(text, 16, [new FontRun(text.Length, f)]);
                    var g = l.Runs.SelectMany(r => r.Glyphs).ToArray();
                    Report.Add("text.harfbuzz_" + name.Replace(' ', '_'), $"{g.Length} glyph(s) in {Ts.Describe(l.Runs[0].FontId).Family}");
                    Assert.Equal(1, g.Length, name);
                    Assert.True(g[0].IsEmoji && g[0].Index == 0 && g[0].Id.Value != 0, name);
                }
            });
        }
        t.Test("fonts/AddFonts registers a font file's family", () =>
        {
            var mono = Ts.Describe(Ts.ResolveFont(new Font("DejaVu Sans Mono")));
            Ts.AddFonts([File.ReadAllBytes(mono.Path)]);
            Assert.True(Ts.GlyphForChar(Ts.ResolveFont(new Font("DejaVu Sans Mono")), 'x') is not null);
        });
    }
}
