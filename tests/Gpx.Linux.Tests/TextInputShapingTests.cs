using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Text;
using Gpx.Components;
using Gpx.TestShared;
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
                    using var rig = RealLineRig.Open(RealLineRig.Words(size == 13f ? 3 : 1, chars), size);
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
            using var rig = RealLineRig.Open(text, 16);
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
            using var rig = RealLineRig.Open("In the name: \uFDFD " + new string('x', 18), Size);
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
static class RealLineRig
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_platform")]
    static extern ref IPlatformTextSystem PlatformField(TextSystem ts);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_fonts")]
    static extern ref Dictionary<Font, FontId> FontsField(TextSystem ts);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_metrics")]
    static extern ref Dictionary<FontId, FontMetrics> MetricsField(TextSystem ts);
    static LinuxTextSystem? s_linux;

    static readonly string[] Vocabulary = ["the", "quick", "brown", "fox", "jumps", "over", "lazy", "dog", "Render", "glyph", "atlas,", "layout", "(virtual)", "window", "paint;", "frame", "42", "x=y+1", "AVATAR", "To", "Wa", "office", "fly"];

    public static string Words(int seed, int chars) => LongLineRig.Words(seed, chars, Vocabulary);
    public static string FamilyOf(FontId font) => s_linux!.Describe(font).Family;

    public static LongLineRig Open(string text, float fontSize) => new(text, fontSize, configureText: ts =>
    {
        PlatformField(ts) = s_linux ??= new LinuxTextSystem();
        FontsField(ts).Clear();
        MetricsField(ts).Clear();
    });
}
