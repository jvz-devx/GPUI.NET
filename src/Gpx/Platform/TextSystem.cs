// PHASE-1 CONTRACT (lead). Platform text seam (GPUI: PlatformTextSystem). Implementations: CoreText (agent A),
// deterministic headless fake (agent B). The core TextSystem/LineWrapper/ShapedLine (agent B) builds on this.
// All text indices are UTF-16 code-unit offsets into the shaped string.
using System.Runtime.InteropServices;

namespace Gpx;

[StructLayout(LayoutKind.Sequential)]
public readonly record struct FontId(int Value);

[StructLayout(LayoutKind.Sequential)]
public readonly record struct GlyphId(uint Value);

/// <summary>CSS-style numeric weight (100..900).</summary>
public readonly record struct FontWeight(float Value)
{
    public static readonly FontWeight Thin = new(100), ExtraLight = new(200), Light = new(300), Normal = new(400),
        Medium = new(500), Semibold = new(600), Bold = new(700), ExtraBold = new(800), Black = new(900);
}

public enum FontStyle { Normal, Italic, Oblique }

/// <summary>A font request. Family ".SystemUIFont" (or "system-ui") selects the platform UI font.</summary>
public sealed record Font(string Family, FontWeight Weight = default, FontStyle Style = FontStyle.Normal)
{
    public FontWeight EffectiveWeight => Weight.Value == 0 ? FontWeight.Normal : Weight;
    public const string SystemUi = ".SystemUIFont";
}

/// <summary>Font metrics in font design units.</summary>
public readonly record struct FontMetrics(float UnitsPerEm, float Ascent, float Descent, float LineGap,
    float UnderlinePosition, float UnderlineThickness, float CapHeight, float XHeight)
{
    public float AscentPx(float fontSize) => Ascent / UnitsPerEm * fontSize;
    /// <summary>Descent as a positive distance below the baseline.</summary>
    public float DescentPx(float fontSize) => MathF.Abs(Descent) / UnitsPerEm * fontSize;
}

/// <summary>A run of Length UTF-16 units that should use FontId (requested font; the platform may substitute fallbacks).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct FontRun(int Length, FontId FontId);

/// <summary>One positioned glyph. Position.X is the pen offset from the line origin, Position.Y is the offset from the
/// baseline (usually 0). Index is the UTF-16 index of the first code unit of the cluster this glyph belongs to.</summary>
public readonly record struct ShapedGlyph(GlyphId Id, Point Position, int Index, bool IsEmoji);

/// <summary>Glyphs that share one (actual, post-fallback) font.</summary>
public sealed record ShapedRun(FontId FontId, ShapedGlyph[] Glyphs);

/// <summary>A shaped single line (no wrapping). Width/Ascent/Descent in logical pixels at FontSize.</summary>
public sealed record LineLayout(float FontSize, float Width, float Ascent, float Descent, ShapedRun[] Runs, int Length)
{
    public static LineLayout Empty(float fontSize, float ascent, float descent) => new(fontSize, 0, ascent, descent, [], 0);
}

/// <summary>Glyph raster request (GPUI: RenderGlyphParams). SubpixelVariant is a horizontal sub-pixel bucket (0..3).</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RenderGlyphParams(FontId FontId, GlyphId GlyphId, float FontSize, byte SubpixelVariantX, byte SubpixelVariantY, float ScaleFactor, bool IsEmoji);

public interface IPlatformTextSystem
{
    /// <summary>Register extra font files (TTF/OTF bytes).</summary>
    void AddFonts(IEnumerable<byte[]> fonts);
    IReadOnlyList<string> AllFontNames();
    /// <summary>Resolve a font request to a concrete font (closest match). Never throws for unknown families: falls back.</summary>
    FontId ResolveFont(Font font);
    FontMetrics GetFontMetrics(FontId font);
    /// <summary>Horizontal advance of a glyph at fontSize, logical px.</summary>
    float Advance(FontId font, GlyphId glyph, float fontSize);
    GlyphId? GlyphForChar(FontId font, int codePoint);
    /// <summary>Pixel bounds of the rasterized glyph relative to the glyph origin (baseline), device px.</summary>
    IntBounds GlyphRasterBounds(in RenderGlyphParams p);
    /// <summary>Rasterize into a tightly packed buffer of rasterBounds size: A8 coverage for monochrome,
    /// premultiplied BGRA8 for emoji (IsEmoji). Returns null for empty glyphs (spaces).</summary>
    byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds);
    /// <summary>Shape one line with font runs (sum of run lengths == text.Length). Handles fallback fonts, ligatures,
    /// combining marks, emoji sequences and bidi reordering for display.</summary>
    LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs);
}

public enum AtlasTextureKind : uint { Monochrome = 0, Polychrome = 1 }

[StructLayout(LayoutKind.Sequential)]
public readonly record struct AtlasTextureId(uint Index, AtlasTextureKind Kind);

/// <summary>A rectangle inside an atlas texture (device px). Renderers sample Bounds from texture TextureId.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct AtlasTile(AtlasTextureId TextureId, uint TileId, int Padding, IntBounds Bounds);

/// <summary>Key for cached atlas content (glyphs in v0.1; images can be added additively).</summary>
public readonly record struct AtlasKey(AtlasTextureKind Kind, RenderGlyphParams Glyph);

/// <summary>Texture atlas owned by a window's renderer (GPUI: PlatformAtlas).</summary>
public interface IPlatformAtlas
{
    /// <summary>Returns the cached tile for key, or calls build (pixels: A8 for Monochrome, premultiplied BGRA8 for
    /// Polychrome) and uploads it. Returns null if build returns null (nothing to draw).</summary>
    AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build);
}
