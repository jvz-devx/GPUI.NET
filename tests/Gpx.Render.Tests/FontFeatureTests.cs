using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>Style #12 (B's coord/issues/B-style-7-8-12.md) on CoreText: Font.Features → kCTFontFeatureSettingsAttribute,
/// Font.Fallbacks → kCTFontCascadeListAttribute, both part of the FontId.</summary>
static class FontFeatureTests
{
    static LineLayout Layout(string s, FontId f) => H.Text.LayoutLine(s, 24, [new FontRun(s.Length, f)]);
    static int GlyphCount(LineLayout l) => l.Runs.Sum(r => r.Glyphs.Length);

    public static void Register(TestRegistry t) => t.Group("text-features", t =>
    {
        t.Test("liga=0 turns the ffi ligature off; features are part of the FontId", () =>
        {
            string? family = null; int withLiga = 0;
            foreach (var fam in new[] { "Hoefler Text", "Baskerville", "Didot", "Times New Roman", "Helvetica Neue", "Georgia" })
            {
                var id = H.Text.ResolveFont(new Font(fam));
                if (!H.Text.FontName(id).Replace(" ", "").Contains(fam.Replace(" ", "").Split(' ')[0], StringComparison.OrdinalIgnoreCase)) continue;
                int n = GlyphCount(Layout("ffi", id));
                if (n < 3) { family = fam; withLiga = n; break; }
            }
            Assert.True(family is not null, "no installed font with an ffi ligature among the candidates");
            var plain = H.Text.ResolveFont(new Font(family!));
            var noLiga = H.Text.ResolveFont(new Font(family!) { Features = new FontFeatures(("liga", 0)) });
            var noLiga2 = H.Text.ResolveFont(new Font(family!) { Features = new FontFeatures(("liga", 0)) });
            var onLiga = H.Text.ResolveFont(new Font(family!) { Features = new FontFeatures(("liga", 1)) });
            Assert.True(noLiga != plain && noLiga == noLiga2 && onLiga != noLiga, $"ids plain {plain} noLiga {noLiga}/{noLiga2} onLiga {onLiga}");
            Assert.Equal(3, GlyphCount(Layout("ffi", noLiga)));
            Assert.Equal(withLiga, GlyphCount(Layout("ffi", onLiga)));
            Console.WriteLine($"{family}: ffi → {withLiga} glyph(s) by default, 3 with liga=0");
        });

        t.Test("fallbacks: the listed family is tried before the system cascade", () =>
        {
            const string kana = "あ";
            var baseFont = H.Text.ResolveFont(new Font("Menlo"));
            var sys = Layout(kana, baseFont);
            var sysName = H.Text.FontName(sys.Runs[0].FontId);
            var mincho = H.Text.ResolveFont(new Font("Menlo") { Fallbacks = new FontFallbacks("Hiragino Mincho ProN") });
            Assert.True(mincho != baseFont, "fallbacks are part of the FontId");
            var withFb = Layout(kana, mincho);
            var fbName = H.Text.FontName(withFb.Runs[0].FontId);
            // Hiragino Mincho ProN's PostScript names are HiraMinProN-W3/W6.
            Assert.True(fbName.StartsWith("HiraMin", StringComparison.Ordinal), $"fallback font used: {fbName} (system cascade gave {sysName})");
            Assert.True(!sysName.StartsWith("HiraMin", StringComparison.Ordinal), $"without fallbacks the system cascade picks {sysName}");
            var latin = Layout("abc", mincho);
            Assert.True(H.Text.FontName(latin.Runs[0].FontId).StartsWith("Menlo"), "characters the base font has stay in the base font");
        });
    });
}
