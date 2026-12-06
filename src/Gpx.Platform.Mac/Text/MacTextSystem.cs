using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>
/// CoreText implementation of <see cref="IPlatformTextSystem"/> (agent A). Thread-safe (the shim locks its font table).
/// Font ids are stable for the process; every font CoreText substitutes during shaping (fallback) gets its own id.
/// Glyph indices are UTF-16 offsets of the start of the grapheme cluster each glyph came from.
/// Behavior mirrors gpui_macos/src/text_system.rs at the API level; implementation is original.
/// </summary>
public sealed unsafe class MacTextSystem : IPlatformTextSystem, IDisposable
{
    nint _ts;

    /// <summary>Creates a CoreText text system (own font table; dispose to release it).</summary>
    public MacTextSystem()
    {
        Callbacks.EnsureInstalled();
        _ts = N.gpx_text_create();
        if (_ts == 0) throw new InvalidOperationException("CoreText text system creation failed");
    }

    nint H => _ts != 0 ? _ts : throw new ObjectDisposedException(nameof(MacTextSystem));

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_ts != 0) { N.gpx_text_destroy(_ts); _ts = 0; }
    }

    /// <inheritdoc/>
    public void AddFonts(IEnumerable<byte[]> fonts)
    {
        foreach (var f in fonts)
            fixed (byte* p = f)
                if (N.gpx_text_add_font(H, p, f.Length) == 0) throw new ArgumentException("not a valid font file");
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> AllFontNames()
    {
        ushort* text; int len;
        N.gpx_text_font_family_names(H, &text, &len);
        return N.TakeString(text, len).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Resolves the whole Font (style #12): family/weight/style, plus OpenType Features (kCTFontFeatureSettingsAttribute)
    /// and Fallbacks (kCTFontCascadeListAttribute, tried before the system cascade). Different features/fallbacks → different FontId.
    /// Features CoreText does not know are ignored by CoreText (the font still resolves).</summary>
    public FontId ResolveFont(Font font)
    {
        var features = font.Features is { Settings.Count: > 0 } fs ? string.Join(';', fs.Settings.Select(s => $"{s.Tag}={s.Value}")) : "";
        var fallbacks = font.Fallbacks is { Families.Count: > 0 } fb ? string.Join('\n', fb.Families) : "";
        fixed (char* f = font.Family) fixed (char* fe = features) fixed (char* fl = fallbacks)
            return new FontId(N.gpx_text_resolve_ex(H, f, font.Family.Length, font.EffectiveWeight.Value,
                font.Style == FontStyle.Normal ? 0 : 1, fe, features.Length, fl, fallbacks.Length));
    }

    /// <summary>PostScript name of a resolved font (diagnostics/tests).</summary>
    public string FontName(FontId font)
    {
        char* buf = stackalloc char[256];
        return new string(buf, 0, N.gpx_text_font_name(H, font.Value, buf, 256));
    }

    /// <summary>True when the font has color glyphs (e.g. Apple Color Emoji).</summary>
    public bool IsColorFont(FontId font) => N.gpx_text_font_is_color(H, font.Value) != 0;

    /// <inheritdoc/>
    public FontMetrics GetFontMetrics(FontId font)
    {
        GpxFontMetrics m;
        N.gpx_text_metrics(H, font.Value, &m);
        return new FontMetrics(m.UnitsPerEm, m.Ascent, m.Descent, m.LineGap, m.UnderlinePosition, m.UnderlineThickness, m.CapHeight, m.XHeight);
    }

    /// <inheritdoc/>
    public float Advance(FontId font, GlyphId glyph, float fontSize) => N.gpx_text_advance(H, font.Value, glyph.Value, fontSize);

    /// <inheritdoc/>
    public GlyphId? GlyphForChar(FontId font, int codePoint)
    {
        uint g;
        return N.gpx_text_glyph_for_char(H, font.Value, (uint)codePoint, &g) != 0 ? new GlyphId(g) : null;
    }

    static GpxGlyphParams Params(in RenderGlyphParams p) => new()
    {
        Font = p.FontId.Value, Glyph = p.GlyphId.Value, Size = p.FontSize, Scale = p.ScaleFactor <= 0 ? 1 : p.ScaleFactor,
        SubX = p.SubpixelVariantX, SubY = p.SubpixelVariantY, Emoji = p.IsEmoji ? 1 : 0,
    };

    /// <inheritdoc/>
    public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
    {
        var gp = Params(p);
        GpxIntRect r;
        N.gpx_text_raster_bounds(H, &gp, &r);
        return new IntBounds(r.X, r.Y, r.W, r.H);
    }

    /// <inheritdoc/>
    public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds)
    {
        if (rasterBounds.Width <= 0 || rasterBounds.Height <= 0) return null;
        var gp = Params(p);
        var buf = new byte[rasterBounds.Width * rasterBounds.Height * (p.IsEmoji ? 4 : 1)];
        var r = new GpxIntRect { X = rasterBounds.X, Y = rasterBounds.Y, W = rasterBounds.Width, H = rasterBounds.Height };
        fixed (byte* b = buf)
            return N.gpx_text_rasterize(H, &gp, r, b, buf.Length) != 0 ? buf : null;
    }

    /// <inheritdoc/>
    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        if (text.Length == 0)
        {
            var fid = runs.Length > 0 ? runs[0].FontId : new FontId(0);
            var m = GetFontMetrics(fid);
            return LineLayout.Empty(fontSize, m.AscentPx(fontSize), m.DescentPx(fontSize));
        }
        GpxLine* line;
        fixed (char* t = text)
        fixed (FontRun* r = runs)
            line = N.gpx_text_layout_line(H, t, text.Length, fontSize, r, runs.Length);
        if (line == null) throw new InvalidOperationException("CoreText layout failed");
        try
        {
            var result = new ShapedRun[line->RunCount];
            for (int i = 0; i < line->RunCount; i++)
            {
                var run = line->Runs[i];
                var glyphs = new ShapedGlyph[run.GlyphCount];
                for (int k = 0; k < run.GlyphCount; k++)
                {
                    var g = line->Glyphs[run.GlyphStart + k];
                    glyphs[k] = new ShapedGlyph(new GlyphId(g.Glyph), new Point(g.X, g.Y), g.Index, g.IsEmoji != 0);
                }
                result[i] = new ShapedRun(new FontId(run.Font), glyphs);
            }
            return new LineLayout(fontSize, line->Width, line->Ascent, line->Descent, result, text.Length);
        }
        finally { N.gpx_text_line_free(line); }
    }
}
