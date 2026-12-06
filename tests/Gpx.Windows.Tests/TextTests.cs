using Gpx.Platform.Windows.Text;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>DirectWrite text system against the real Windows font stack (Windows only; SKIP elsewhere).</summary>
static class TextTests
{
    static DirectWriteTextSystem? s_ts;
#pragma warning disable CA1416 // guarded: every body runs only when OperatingSystem.IsWindows()
    static DirectWriteTextSystem Ts => s_ts ??= new DirectWriteTextSystem();

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (DirectWrite)");
    }

    static FontId Ui(FontWeight w = default, FontStyle s = FontStyle.Normal) => Ts.ResolveFont(new Font(Font.SystemUi, w, s));

    static LineLayout Layout(string text, float size = 16, FontId? font = null)
    {
        var f = font ?? Ui();
        return Ts.LayoutLine(text, size, [new FontRun(text.Length, f)]);
    }

    public static void Register(TestRegistry t) => t.Group("text", t =>
    {
        W(t, "resolve/system ui is Segoe UI with sane metrics", () =>
        {
            var id = Ui();
            var d = Ts.Describe(id);
            Assert.True(d.Family.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase), "family " + d.Family);
            var m = Ts.GetFontMetrics(id);
            Assert.True(m.UnitsPerEm > 0 && m.Ascent > 0 && m.Descent < 0, $"metrics {m}");
            Assert.True(m.AscentPx(16) is > 10 and < 20, $"ascent@16 {m.AscentPx(16)}");
        });
        W(t, "resolve/weights and italic map to distinct faces", () =>
        {
            var regular = Ui(); var bold = Ui(FontWeight.Bold); var italic = Ui(default, FontStyle.Italic);
            Assert.NotEqual(regular, bold); Assert.NotEqual(regular, italic);
            Assert.True(Ts.Describe(bold).Weight.Value >= 600, "bold weight " + Ts.Describe(bold).Weight.Value);
            Assert.Equal(FontStyle.Italic, Ts.Describe(italic).Style);
            Assert.Equal(regular, Ui()); // cached
        });
        W(t, "resolve/unknown family falls back without throwing", () =>
        {
            var id = Ts.ResolveFont(new Font("No Such Family Gpx 123"));
            Assert.True(Ts.Describe(id).Family.StartsWith("Segoe UI", StringComparison.OrdinalIgnoreCase));
        });
        W(t, "fonts/all font names contains Segoe UI", () =>
        {
            var names = Ts.AllFontNames();
            Assert.True(names.Count > 10, "count " + names.Count);
            Assert.True(names.Any(n => n.Equals("Segoe UI", StringComparison.OrdinalIgnoreCase)));
        });
        W(t, "glyphs/char to glyph and advance", () =>
        {
            var id = Ui();
            var g = Ts.GlyphForChar(id, 'W');
            Assert.True(g is not null, "glyph for W");
            float adv = Ts.Advance(id, g!.Value, 16);
            Assert.True(adv is > 5 and < 25, "advance " + adv);
            Assert.Null(Ts.GlyphForChar(id, 0x10FFFD)); // private-use plane 16: not in Segoe UI
        });
        W(t, "layout/ascii widths add up, positions increase, indices map", () =>
        {
            var a = Layout("Hello");
            var b = Layout("Hello, world");
            Assert.True(a.Width > 20 && b.Width > a.Width, $"widths {a.Width} {b.Width}");
            var glyphs = b.Runs.SelectMany(r => r.Glyphs).ToArray();
            Assert.Equal(12, glyphs.Length);
            for (int i = 1; i < glyphs.Length; i++) Assert.True(glyphs[i].Position.X > glyphs[i - 1].Position.X, "x order at " + i);
            Assert.SequenceEqual(Enumerable.Range(0, 12), glyphs.Select(g => g.Index));
            Assert.Equal(12, b.Length);
            Assert.True(b.Ascent > 0 && b.Descent > 0, $"ascent {b.Ascent} descent {b.Descent}");
        });
        W(t, "layout/size scales width linearly", () =>
        {
            var s16 = Layout("Scaling", 16); var s32 = Layout("Scaling", 32);
            Assert.Near(s16.Width * 2, s32.Width, 1.0f);
        });
        W(t, "layout/empty string", () =>
        {
            var e = Layout("");
            Assert.Equal(0f, e.Width); Assert.Equal(0, e.Runs.Length);
        });
        W(t, "layout/CJK uses a fallback font with its own FontId", () =>
        {
            var l = Layout("A漢字");
            Assert.True(l.Runs.Length >= 2, "runs " + l.Runs.Length);
            var cjk = l.Runs.First(r => r.Glyphs.Any(g => g.Index == 1));
            Assert.NotEqual(Ui(), cjk.FontId);
            Assert.True(cjk.Glyphs.All(g => g.Id.Value != 0), "no .notdef");
        });
        W(t, "layout/emoji is a color glyph flagged IsEmoji", () =>
        {
            var l = Layout("hi 😀");
            var emoji = l.Runs.SelectMany(r => r.Glyphs).Where(g => g.Index == 3).ToArray();
            Assert.True(emoji.Length >= 1, "emoji glyph");
            Assert.True(emoji.All(g => g.IsEmoji), "IsEmoji");
            Assert.True(Ts.Describe(l.Runs.First(r => r.Glyphs.Any(g => g.Index == 3)).FontId).IsColor, "color font");
        });
        W(t, "layout/RTL Hebrew runs right-to-left with logical indices", () =>
        {
            var l = Layout("שלום");
            var g = l.Runs.SelectMany(r => r.Glyphs).ToArray();
            Assert.Equal(4, g.Length);
            for (int i = 1; i < g.Length; i++) Assert.True(g[i].Position.X < g[i - 1].Position.X, "rtl x order at " + i);
            Assert.SequenceEqual([0, 1, 2, 3], g.Select(x => x.Index).OrderBy(x => x));
            Assert.True(g.All(x => x.Position.X >= -0.01f && x.Position.X < l.Width + 0.01f), "inside line");
        });
        W(t, "layout/combining mark shares the base cluster index", () =>
        {
            var l = Layout("e\u0301x"); // e + combining acute
            var g = l.Runs.SelectMany(r => r.Glyphs).ToArray();
            Assert.True(g.All(x => x.Index is 0 or 2), "indices " + string.Join(",", g.Select(x => x.Index)));
            Assert.True(g.Any(x => x.Index == 2));
        });
        W(t, "layout/mixed font runs apply per range", () =>
        {
            var regular = Ui(); var bold = Ui(FontWeight.Bold);
            var l = Ts.LayoutLine("abcdef", 16, [new FontRun(3, regular), new FontRun(3, bold)]);
            var fonts = l.Runs.Select(r => r.FontId).Distinct().ToArray();
            Assert.True(fonts.Contains(regular) && fonts.Contains(bold), "fonts " + string.Join(",", fonts));
        });
        W(t, "fonts/AddFonts registers an in-memory font: custom family resolves first, lays out and rasterizes; bad bytes rejected", () =>
        {
            // A separate text system so the shared one keeps resolving system fonts. The font bytes come from the OS font folder
            // (read only); registering them in memory exercises the same path as an app-bundled font.
            using var ts = new DirectWriteTextSystem();
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "consola.ttf");
            Assert.True(File.Exists(path), "font file " + path);
            ts.AddFonts([File.ReadAllBytes(path)]);
            Assert.Equal(1, ts.CustomFontFileCount);
            Assert.True(ts.CustomFamilies.Contains("Consolas"), "custom families: " + string.Join(", ", ts.CustomFamilies));
            var id = ts.ResolveFont(new Font("Consolas"));
            Assert.True(ts.IsCustomFont(id), "Consolas resolved from the custom collection");
            Assert.False(ts.IsCustomFont(ts.ResolveFont(new Font(Font.SystemUi))), "Segoe UI still from the system collection");
            var l = ts.LayoutLine("mmii", 16, [new FontRun(4, id)]);
            Assert.True(l.Width > 0, "width " + l.Width);
            var glyphs = l.Runs.SelectMany(r => r.Glyphs).ToArray();
            Assert.Equal(4, glyphs.Length);
            Assert.Near(glyphs[1].Position.X - glyphs[0].Position.X, glyphs[3].Position.X - glyphs[2].Position.X, 0.01f); // monospace
            Assert.True(l.Runs.All(r => ts.IsCustomFont(r.FontId)), "layout used the custom face");
            var g = ts.GlyphForChar(id, 'm') ?? throw new AssertionException("no glyph for 'm' in the custom font");
            var p = new RenderGlyphParams(id, g, 16, 0, 0, 1, false);
            var px = ts.RasterizeGlyph(p, ts.GlyphRasterBounds(p));
            Assert.True(px is { Length: > 0 } && px.Any(b => b > 128), "rasterized coverage");
            Assert.Throws<InvalidDataException>(() => ts.AddFonts([new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }]));
            Assert.Equal(1, ts.CustomFontFileCount);
            Assert.True(ts.IsCustomFont(ts.ResolveFont(new Font("Consolas"))), "still custom after the rejected file");
        });
        W(t, "fonts/features: liga=0 is a separate FontId and turns the ffi ligature off (IDWriteTypography)", () =>
        {
            var names = Ts.AllFontNames();
            var family = new[] { "Calibri", "Cambria", "Gabriola" }.FirstOrDefault(f => names.Contains(f))
                ?? throw new AssertionException("none of Calibri/Cambria/Gabriola installed: " + names.Count + " families");
            var plain = Ts.ResolveFont(new Font(family));
            var noLiga = Ts.ResolveFont(new Font(family) { Features = new FontFeatures(("liga", 0)) });
            Assert.True(plain != noLiga, "features give a separate FontId");
            Assert.Equal(noLiga, Ts.ResolveFont(new Font(family) { Features = new FontFeatures(("liga", 0)) }));
            Assert.Equal("liga=0", Ts.FeaturesOf(noLiga).ToString());
            int Glyphs(FontId f) => Layout("office", 32, f).Runs.Sum(r => r.Glyphs.Length);
            int with = Glyphs(plain), without = Glyphs(noLiga);
            Console.WriteLine($"   {family} 'office': default {with} glyphs, liga=0 {without} glyphs");
            Assert.True(without > with, $"liga=0 adds glyphs ({with} → {without})");
            Assert.True(Layout("office", 32, noLiga).Runs.All(r => r.FontId == noLiga), "runs report the requested variant id");
        });
        W(t, "fonts/fallbacks: a FontFallbacks family is used for characters the font lacks, before the system fallback", () =>
        {
            var names = Ts.AllFontNames();
            var plain = Ts.ResolveFont(new Font("Segoe UI"));
            string FamilyOf(FontId f, string text) => Ts.Describe(Layout(text, 20, f).Runs.Last().FontId).Family;
            var system = FamilyOf(plain, "a漢");
            var pick = new[] { "MS Gothic", "SimSun", "Microsoft JhengHei", "Malgun Gothic", "Yu Gothic", "Microsoft YaHei" }
                .FirstOrDefault(f => names.Contains(f) && !system.StartsWith(f, StringComparison.OrdinalIgnoreCase))
                ?? throw new AssertionException("no second CJK family installed besides the system fallback " + system);
            var withFallback = Ts.ResolveFont(new Font("Segoe UI") { Fallbacks = new FontFallbacks(pick) });
            Assert.True(withFallback != plain, "fallbacks give a separate FontId");
            var used = FamilyOf(withFallback, "a漢");
            Console.WriteLine($"   '漢' with Segoe UI: system fallback {system}; with FontFallbacks({pick}) → {used}");
            Assert.True(used.StartsWith(pick, StringComparison.OrdinalIgnoreCase), $"fallback family used: {used}");
            Assert.Equal(withFallback, Layout("a漢", 20, withFallback).Runs[0].FontId);
        });
        W(t, "raster/glyph coverage A8 with bounds and subpixel variants", () =>
        {
            var id = Ui();
            var g = Ts.GlyphForChar(id, 'A')!.Value;
            var p0 = new RenderGlyphParams(id, g, 16, 0, 0, 2, false);
            var b = Ts.GlyphRasterBounds(p0);
            Assert.True(b.Width is > 8 and < 40 && b.Height is > 8 and < 40, $"bounds {b}");
            Assert.True(b.Y < 0, "glyph above baseline: top " + b.Y);
            var px = Ts.RasterizeGlyph(p0, b)!;
            Assert.Equal(b.Width * b.Height, px.Length);
            Assert.True(px.Count(v => v == 255) > 5, "solid pixels");
            Assert.True(px.Count(v => v is > 0 and < 255) > 5, "anti-aliased edge pixels (grayscale AA)");
            var p2 = p0 with { SubpixelVariantX = 2 };
            var px2 = Ts.RasterizeGlyph(p2, Ts.GlyphRasterBounds(p2))!;
            Assert.False(px.SequenceEqual(px2), "subpixel variant changes coverage");
        });
        W(t, "raster/space is empty", () =>
        {
            var id = Ui();
            var g = Ts.GlyphForChar(id, ' ')!.Value;
            var b = Ts.GlyphRasterBounds(new RenderGlyphParams(id, g, 16, 0, 0, 1, false));
            Assert.True(b.Width == 0 || b.Height == 0, $"bounds {b}");
            Assert.Null(Ts.RasterizeGlyph(new RenderGlyphParams(id, g, 16, 0, 0, 1, false), b));
        });
        W(t, "raster/emoji is premultiplied BGRA with color", () =>
        {
            var l = Layout("😀", 32);
            var run = l.Runs.First();
            var glyph = run.Glyphs[0];
            var p = new RenderGlyphParams(run.FontId, glyph.Id, 32, 0, 0, 1, true);
            var b = Ts.GlyphRasterBounds(p);
            Assert.True(b.Width > 10 && b.Height > 10, $"bounds {b}");
            var px = Ts.RasterizeGlyph(p, b)!;
            Assert.Equal(b.Width * b.Height * 4, px.Length);
            int colored = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                Assert.True(px[i] <= px[i + 3] && px[i + 1] <= px[i + 3] && px[i + 2] <= px[i + 3], "premultiplied at " + i / 4);
                if (px[i + 3] > 200 && Math.Abs(px[i + 2] - px[i]) > 60) colored++;
            }
            Assert.True(colored > 20, "saturated colored pixels: " + colored);
        });
    });
#pragma warning restore CA1416
}
