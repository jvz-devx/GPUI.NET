// Deterministic fake text system: one glyph per grapheme cluster, fixed advance (0.5 em; emoji 1 em), fixed metrics.
// No bidi reordering, no ligatures: results are predictable for layout tests. Font features are part of the font identity (a
// distinct FontId per feature set) but do not change shaping. Family fallback is simulated when KnownFamilies is set.
using System.Globalization;

namespace Gpx.Headless;

/// <summary>Fake text metrics for tests: advance = AdvanceEm × font size per grapheme cluster (emoji: 2×).</summary>
public sealed class HeadlessTextSystem : IPlatformTextSystem
{
    /// <summary>Advance of one non-emoji grapheme cluster in ems.</summary>
    public const float AdvanceEm = 0.5f;
    readonly List<Font> _fonts = new();
    readonly Dictionary<Font, FontId> _ids = new();
    static readonly FontMetrics Metrics = new(1000, 800, -200, 0, -100, 50, 700, 500);

    /// <inheritdoc/>
    public void AddFonts(IEnumerable<byte[]> fonts) { }
    /// <inheritdoc/>
    public IReadOnlyList<string> AllFontNames() => _fonts.Select(f => f.Family).Distinct().ToList();

    /// <summary>
    /// Families this fake "has installed". Null (default): every family exists. When set, a font whose Family is not in it resolves to its
    /// first known <see cref="Font.Fallbacks"/> family, else to <see cref="Font.SystemUi"/> (always known). Comparison is ordinal, ignoring case.
    /// </summary>
    public ISet<string>? KnownFamilies { get; set; }
    readonly HashSet<FontId> _laidOut = new();
    /// <summary>Every font id that LayoutLine has shaped text with, in the order first used (test observability).</summary>
    public IReadOnlyCollection<FontId> LaidOutFonts => _laidOut;

    /// <inheritdoc/>
    public FontId ResolveFont(Font font)
    {
        if (KnownFamilies is { } known && font.Family != Font.SystemUi && !known.Contains(font.Family))
        {
            string family = Font.SystemUi;
            if (font.Fallbacks is { } fb) foreach (var f in fb.Families) if (f == Font.SystemUi || known.Contains(f)) { family = f; break; }
            font = font with { Family = family };
        }
        var key = font with { Weight = font.EffectiveWeight };
        if (_ids.TryGetValue(key, out var id)) return id;
        id = new FontId(_fonts.Count);
        _fonts.Add(key); _ids[key] = id;
        return id;
    }
    /// <inheritdoc/>
    public Font FontFor(FontId id) => _fonts[id.Value];
    /// <inheritdoc/>
    public FontMetrics GetFontMetrics(FontId font) => Metrics;
    /// <inheritdoc/>
    public float Advance(FontId font, GlyphId glyph, float fontSize) => fontSize * AdvanceEm * (IsEmoji((int)glyph.Value) ? 2 : 1);
    /// <inheritdoc/>
    public GlyphId? GlyphForChar(FontId font, int codePoint) => new GlyphId((uint)codePoint);

    /// <summary>True for code points the headless shaper treats as emoji (two advances wide, full color).</summary>
    public static bool IsEmoji(int cp) => cp is >= 0x1F000 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF or 0x2B50 or 0x2B55 or 0x231A or 0x231B;
    static bool IsBlank(int cp) => cp is ' ' or '\t' or 0xA0 or 0x3000 || (cp < 0x10000 && char.IsWhiteSpace((char)cp));

    /// <inheritdoc/>
    public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
    {
        int cp = (int)p.GlyphId.Value;
        if (IsBlank(cp)) return default;
        float adv = Advance(p.FontId, p.GlyphId, p.FontSize) * p.ScaleFactor;
        float asc = Metrics.AscentPx(p.FontSize) * p.ScaleFactor, desc = Metrics.DescentPx(p.FontSize) * p.ScaleFactor;
        return new IntBounds(0, -(int)MathF.Ceiling(asc), Math.Max(1, (int)MathF.Ceiling(adv)), (int)MathF.Ceiling(asc) + (int)MathF.Ceiling(desc));
    }

    /// <inheritdoc/>
    public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds)
    {
        if (rasterBounds.Width <= 0 || rasterBounds.Height <= 0) return null;
        if (p.IsEmoji)
        {
            var px = new byte[rasterBounds.Width * rasterBounds.Height * 4];
            for (int i = 0; i < px.Length; i += 4) { px[i] = 0x00; px[i + 1] = 0xC0; px[i + 2] = 0xFF; px[i + 3] = 0xFF; } // BGRA
            return px;
        }
        var a = new byte[rasterBounds.Width * rasterBounds.Height];
        Array.Fill(a, (byte)255);
        return a;
    }

    /// <inheritdoc/>
    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        float asc = Metrics.AscentPx(fontSize), desc = Metrics.DescentPx(fontSize);
        var result = new List<ShapedRun>();
        float x = 0;
        int runStart = 0;
        var starts = new List<int>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) starts.Add(e.ElementIndex);
        int si = 0;
        foreach (var run in runs)
        {
            _laidOut.Add(run.FontId);
            int runEnd = Math.Min(text.Length, runStart + run.Length);
            var glyphs = new List<ShapedGlyph>();
            while (si < starts.Count && starts[si] < runEnd)
            {
                int idx = starts[si];
                int end = si + 1 < starts.Count ? starts[si + 1] : text.Length;
                int cp = char.IsHighSurrogate(text[idx]) && idx + 1 < text.Length ? char.ConvertToUtf32(text[idx], text[idx + 1]) : text[idx];
                bool emoji = IsEmoji(cp) || text.AsSpan(idx, end - idx).Contains('\uFE0F');
                var gid = new GlyphId((uint)cp);
                glyphs.Add(new ShapedGlyph(gid, new Point(x, 0), idx, emoji));
                x += fontSize * AdvanceEm * (emoji ? 2 : 1);
                si++;
            }
            if (glyphs.Count > 0) result.Add(new ShapedRun(run.FontId, glyphs.ToArray()));
            runStart = runEnd;
        }
        return new LineLayout(fontSize, x, asc, desc, result.ToArray(), text.Length);
    }
}
