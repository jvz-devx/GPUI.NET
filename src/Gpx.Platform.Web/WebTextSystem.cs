using System.Globalization;
using System.Runtime.InteropServices.JavaScript;

namespace Gpx.Platform.Web;

// A glyph id denotes an entire grapheme, not the first scalar of an emoji or combining sequence.
internal sealed partial class WebTextSystem : IPlatformTextSystem
{
    readonly Dictionary<Font, FontId> _fonts = [];
    readonly List<(string Style, string Family, FontMetrics Metrics)> _faces = [];
    readonly Dictionary<string, GlyphId> _ids = new(StringComparer.Ordinal);
    readonly List<string> _clusters = [];
    readonly Dictionary<(FontId, GlyphId, float), float> _advances = [];

    public void AddFonts(IEnumerable<byte[]> fonts) => throw new NotSupportedException("Load web fonts in the host page before starting Gpx.");
    public IReadOnlyList<string> AllFontNames() => ["system-ui", "serif", "sans-serif", "monospace"];

    public FontId ResolveFont(Font font)
    {
        if (_fonts.TryGetValue(font, out var id)) return id;
        string style = FormattableString.Invariant($"{font.Style.ToString().ToLowerInvariant()} {font.EffectiveWeight.Value}");
        string family = font.Family is Font.SystemUi or "system-ui" ? "system-ui" : font.Family + ", system-ui";
        var m = Measure($"{style} 100px {family}", "Hx");
        id = new(_faces.Count);
        _faces.Add((style, family, new FontMetrics(100, (float)m[5], -(float)m[6], 0, -10, 5, (float)m[3], 50)));
        return _fonts[font] = id;
    }

    string Css(FontId id, float size)
    {
        var face = _faces[id.Value];
        return FormattableString.Invariant($"{face.Style} {size}px {face.Family}");
    }

    public FontMetrics GetFontMetrics(FontId font) => _faces[font.Value].Metrics;

    GlyphId Glyph(string cluster)
    {
        if (_ids.TryGetValue(cluster, out var id)) return id;
        id = new((uint)_clusters.Count);
        _clusters.Add(cluster);
        return _ids[cluster] = id;
    }

    public GlyphId? GlyphForChar(FontId font, int codePoint) => Glyph(char.ConvertFromUtf32(codePoint));
    public float Advance(FontId font, GlyphId glyph, float size)
    {
        var key = (font, glyph, size);
        if (_advances.TryGetValue(key, out float value)) return value;
        if (_advances.Count >= 8192) _advances.Clear();
        return _advances[key] = (float)Measure(Css(font, size), _clusters[(int)glyph.Value])[0];
    }

    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        float x = 0, ascent = 0, descent = 0;
        int offset = 0, end = 0;
        List<ShapedRun> shaped = [];
        foreach (var run in runs)
        {
            var metrics = GetFontMetrics(run.FontId);
            ascent = Math.Max(ascent, metrics.AscentPx(fontSize));
            descent = Math.Max(descent, metrics.DescentPx(fontSize));
            end += run.Length;
            List<ShapedGlyph> glyphs = [];
            while (offset < end && offset < text.Length)
            {
                string cluster = StringInfo.GetNextTextElement(text, offset);
                var id = Glyph(cluster);
                bool emoji = cluster.Contains('\uFE0F') || char.IsSurrogatePair(cluster, 0) && char.ConvertToUtf32(cluster, 0) is >= 0x1F000 and <= 0x1FAFF;
                glyphs.Add(new(id, new Point(x, 0), offset, emoji));
                x += Advance(run.FontId, id, fontSize);
                offset += cluster.Length;
            }
            if (glyphs.Count > 0) shaped.Add(new(run.FontId, [.. glyphs]));
        }
        return new(fontSize, x, ascent, descent, [.. shaped], text.Length);
    }

    public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
    {
        var m = Measure(Css(p.FontId, p.FontSize * p.ScaleFactor), _clusters[(int)p.GlyphId.Value]);
        if (m[1] + m[2] <= 0 || m[3] + m[4] <= 0) return default;
        int left = (int)Math.Ceiling(m[1]) + 1, top = (int)Math.Ceiling(m[3]) + 1;
        return new(-left, -top, left + (int)Math.Ceiling(m[2]) + 2, top + (int)Math.Ceiling(m[4]) + 2);
    }

    public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds bounds) =>
        Raster(Css(p.FontId, p.FontSize * p.ScaleFactor), _clusters[(int)p.GlyphId.Value], bounds.Width, bounds.Height,
            -bounds.X + p.SubpixelVariantX * 0.25, -bounds.Y, p.IsEmoji);

    [JSImport("measure", "gpx")] private static partial double[] Measure(string css, string text);
    [JSImport("raster", "gpx")] private static partial byte[] Raster(string css, string text, int width, int height, double x, int y, bool emoji);
}
