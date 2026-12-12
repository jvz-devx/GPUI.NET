// Platform text services: font lookup, shaping and rasterization (GPUI: PlatformTextSystem).
// All text indices are UTF-16 code-unit offsets into the shaped string.
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gpx;

/// <summary>A resolved platform font.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct FontId(int Value);

/// <summary>A glyph in a font.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct GlyphId(uint Value);

/// <summary>CSS-style numeric weight (100..900).</summary>
public readonly record struct FontWeight(float Value)
{
    /// <summary>Weight 100.</summary>
    public static readonly FontWeight Thin = new(100);
    /// <summary>Weight 200.</summary>
    public static readonly FontWeight ExtraLight = new(200);
    /// <summary>Weight 300.</summary>
    public static readonly FontWeight Light = new(300);
    /// <summary>Weight 400.</summary>
    public static readonly FontWeight Normal = new(400);
    /// <summary>Weight 500.</summary>
    public static readonly FontWeight Medium = new(500);
    /// <summary>Weight 600.</summary>
    public static readonly FontWeight Semibold = new(600);
    /// <summary>Weight 700.</summary>
    public static readonly FontWeight Bold = new(700);
    /// <summary>Weight 800.</summary>
    public static readonly FontWeight ExtraBold = new(800);
    /// <summary>Weight 900.</summary>
    public static readonly FontWeight Black = new(900);
}

/// <summary>Upright or slanted.</summary>
public enum FontStyle { /** <summary>Upright.</summary> */ Normal, /** <summary>Italic.</summary> */ Italic, /** <summary>Slanted upright design.</summary> */ Oblique }

/// <summary>
/// OpenType feature settings of a font (GPUI: FontFeatures), e.g. calt=0 (no contextual alternates), ss01=1, tnum=1. Immutable,
/// canonical (sorted by tag; a repeated tag keeps the last value) and compared by value, so it can be part of a font cache key.
/// Platforms map it to CoreText feature settings, HarfBuzz features or
/// DirectWrite typography; a platform that cannot apply a feature ignores that feature, never the font.
/// </summary>
public sealed class FontFeatures : IEquatable<FontFeatures>
{
    readonly ImmutableArray<(string Tag, uint Value)> _settings;
    /// <summary>No feature overrides (font defaults).</summary>
    public static readonly FontFeatures Empty = new();

    /// <summary>Features from tag/value pairs. Tags are 4 printable ASCII characters; 0 disables, 1 enables, larger values pick an alternate.</summary>
    public FontFeatures(params (string Tag, uint Value)[] settings)
    {
        var map = new SortedDictionary<string, uint>(StringComparer.Ordinal);
        foreach (var (tag, value) in settings)
        {
            if (tag is null || tag.Length != 4 || tag.Any(c => c < 0x20 || c > 0x7E))
                throw new ArgumentException($"OpenType feature tag '{tag}' must be 4 printable ASCII characters (e.g. \"calt\", \"ss01\").", nameof(settings));
            map[tag] = value;
        }
        _settings = map.Select(kv => (kv.Key, kv.Value)).ToImmutableArray();
        Settings = _settings;
    }

    /// <summary>The settings sorted by tag.</summary>
    public IReadOnlyList<(string Tag, uint Value)> Settings { get; }
    /// <summary>True when there are no settings.</summary>
    public bool IsEmpty => _settings.Length == 0;
    /// <summary>The value set for tag, or null when the font default applies.</summary>
    public uint? ValueOf(string tag) { foreach (var (t, v) in _settings) if (t == tag) return v; return null; }
    /// <summary>True/false when tag is set (non-zero = enabled), null when not set (GPUI: is_calt_enabled for "calt").</summary>
    public bool? IsEnabled(string tag) => ValueOf(tag) is { } v ? v != 0 : null;
    /// <summary>A copy with tag set to value.</summary>
    public FontFeatures With(string tag, uint value) => new([.. _settings, (tag, value)]);

    /// <inheritdoc/>
    public bool Equals(FontFeatures? other) => other is not null && _settings.AsSpan().SequenceEqual(other._settings.AsSpan());
    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as FontFeatures);
    /// <inheritdoc/>
    public override int GetHashCode() { var h = new HashCode(); foreach (var s in _settings) h.Add(s); return h.ToHashCode(); }
    /// <summary>"calt=0,ss01=1" (empty string when empty).</summary>
    public override string ToString() => string.Join(",", _settings.Select(s => $"{s.Tag}={s.Value}"));
}

/// <summary>
/// Ordered font families tried for characters the requested family lacks, before the platform's own cascade (GPUI: FontFallbacks).
/// Compared by value.
/// </summary>
public sealed class FontFallbacks : IEquatable<FontFallbacks>
{
    readonly ImmutableArray<string> _families;
    /// <summary>Fallbacks from family names, in priority order.</summary>
    public FontFallbacks(params string[] families)
    {
        _families = families.Where(f => !string.IsNullOrEmpty(f)).ToImmutableArray();
        Families = _families;
    }
    /// <summary>Fallbacks from family names (GPUI: FontFallbacks::from_fonts).</summary>
    public static FontFallbacks FromFonts(params string[] families) => new(families);
    /// <summary>The family names in priority order.</summary>
    public IReadOnlyList<string> Families { get; }
    /// <inheritdoc/>
    public bool Equals(FontFallbacks? other) => other is not null && _families.AsSpan().SequenceEqual(other._families.AsSpan());
    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as FontFallbacks);
    /// <inheritdoc/>
    public override int GetHashCode() { var h = new HashCode(); foreach (var f in _families) h.Add(f); return h.ToHashCode(); }
    /// <summary>"A,B" in priority order.</summary>
    public override string ToString() => string.Join(",", _families);
}

/// <summary>A font request. Family ".SystemUIFont" (or "system-ui") selects the platform UI font.</summary>
public sealed record Font(string Family, FontWeight Weight = default, FontStyle Style = FontStyle.Normal)
{
    /// <summary>OpenType feature settings (GPUI: Font.features). Part of the font's identity: platforms resolve a different FontId per
    /// feature set.</summary>
    public FontFeatures Features { get; init; } = FontFeatures.Empty;
    /// <summary>Families tried when Family lacks a character, before the system cascade (GPUI: Font.fallbacks); null = none. Part of
    /// the font's identity.</summary>
    public FontFallbacks? Fallbacks { get; init; }
    /// <summary>Weight, with the default (0) read as Normal.</summary>
    public FontWeight EffectiveWeight => Weight.Value == 0 ? FontWeight.Normal : Weight;
    /// <summary>Family name that selects the platform UI font.</summary>
    public const string SystemUi = ".SystemUIFont";
}

/// <summary>Font metrics in font design units.</summary>
public readonly record struct FontMetrics(float UnitsPerEm, float Ascent, float Descent, float LineGap,
    float UnderlinePosition, float UnderlineThickness, float CapHeight, float XHeight)
{
    /// <summary>Ascent in pixels at the font size.</summary>
    public float AscentPx(float fontSize) => Ascent / UnitsPerEm * fontSize;
    /// <summary>Descent as a positive distance below the baseline.</summary>
    public float DescentPx(float fontSize) => MathF.Abs(Descent) / UnitsPerEm * fontSize;
}

/// <summary>A run of Length UTF-16 units that should use FontId (requested font; the platform may substitute fallbacks).</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public readonly record struct FontRun(int Length, FontId FontId);

/// <summary>One positioned glyph. Position.X is the pen offset from the line origin, Position.Y is the offset from the
/// baseline (usually 0). Index is the UTF-16 index of the first code unit of the cluster this glyph belongs to.</summary>
[Experimental("GPXRENDER")]
public readonly record struct ShapedGlyph(GlyphId Id, Point Position, int Index, bool IsEmoji);

/// <summary>Glyphs that share one (actual, post-fallback) font.</summary>
[Experimental("GPXRENDER")]
public sealed record ShapedRun(FontId FontId, ImmutableArray<ShapedGlyph> Glyphs)
{
    /// <summary>Snapshots the supplied glyphs so the caller can reuse its array.</summary>
    [OverloadResolutionPriority(-1)]
    public ShapedRun(FontId FontId, ShapedGlyph[] Glyphs) : this(FontId, Glyphs.ToImmutableArray()) { }
}

/// <summary>A shaped single line (no wrapping). Width/Ascent/Descent in logical pixels at FontSize.</summary>
[Experimental("GPXRENDER")]
public sealed record LineLayout(float FontSize, float Width, float Ascent, float Descent, ImmutableArray<ShapedRun> Runs, int Length)
{
    /// <summary>Snapshots the supplied runs so the caller can reuse its array.</summary>
    [OverloadResolutionPriority(-1)]
    public LineLayout(float FontSize, float Width, float Ascent, float Descent, ShapedRun[] Runs, int Length)
        : this(FontSize, Width, Ascent, Descent, Runs.ToImmutableArray(), Length) { }

    /// <summary>A line with no glyphs.</summary>
    public static LineLayout Empty(float fontSize, float ascent, float descent) => new(fontSize, 0, ascent, descent, [], 0);
}

/// <summary>Glyph raster request (GPUI: RenderGlyphParams). SubpixelVariant is a horizontal sub-pixel bucket (0..3).</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RenderGlyphParams(FontId FontId, GlyphId GlyphId, float FontSize, byte SubpixelVariantX, byte SubpixelVariantY, float ScaleFactor, bool IsEmoji);

/// <summary>Platform font loading, shaping and glyph rasterization (GPUI: PlatformTextSystem).</summary>
[Experimental("GPXRENDER")]
public interface IPlatformTextSystem
{
    /// <summary>Register extra font files (TTF/OTF bytes).</summary>
    void AddFonts(IEnumerable<byte[]> fonts);
    /// <summary>Names of all available font families.</summary>
    IReadOnlyList<string> AllFontNames();
    /// <summary>Resolve a font request to a concrete font (closest match). Never throws for unknown families: falls back.</summary>
    FontId ResolveFont(Font font);
    /// <summary>Metrics of a font in design units.</summary>
    FontMetrics GetFontMetrics(FontId font);
    /// <summary>Horizontal advance of a glyph at fontSize, logical px.</summary>
    float Advance(FontId font, GlyphId glyph, float fontSize);
    /// <summary>The glyph for a code point, or null when the font has none.</summary>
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

/// <summary>Kind of atlas texture.</summary>
[Experimental("GPXRENDER")]
public enum AtlasTextureKind : uint { /** <summary>A8 coverage (glyphs).</summary> */ Monochrome = 0, /** <summary>Full color (emoji, images).</summary> */ Polychrome = 1 }

/// <summary>An atlas texture.</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public readonly record struct AtlasTextureId(uint Index, AtlasTextureKind Kind);

/// <summary>A rectangle inside an atlas texture (device px). A copy retains the tile; marshal its fields individually for native use.</summary>
[Experimental("GPXRENDER")]
[StructLayout(LayoutKind.Sequential)]
public readonly record struct AtlasTile(AtlasTextureId TextureId, uint TileId, int Padding, IntBounds Bounds)
{
    internal AtlasTileLease? Lease { get; init; }
    /// <inheritdoc/>
    public bool Equals(AtlasTile other) => TextureId == other.TextureId && TileId == other.TileId && Padding == other.Padding && Bounds == other.Bounds;
    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(TextureId, TileId, Padding, Bounds);
}

/// <summary>Key for cached atlas content: a glyph, or an image/SVG tile (<see cref="ImageId"/> non-zero).</summary>
[Experimental("GPXRENDER")]
public readonly record struct AtlasKey(AtlasTextureKind Kind, RenderGlyphParams Glyph)
{
    /// <summary>A caller-chosen nonzero ID for an image or SVG tile, for example a hash of the source and raster size.
    /// <see cref="Glyph"/> is default for these tiles.</summary>
    public ulong ImageId { get; init; }
    /// <summary>Key of a full-color image tile (premultiplied BGRA8 pixels, see <see cref="RgbaImage.ToPremultipliedBgra"/>).</summary>
    public static AtlasKey ForImage(ulong imageId) => new(AtlasTextureKind.Polychrome, default) { ImageId = imageId };

    internal static AtlasKey ForImageResolution(ulong imageId, int edge) =>
        ForImage(imageId) with { Glyph = default(RenderGlyphParams) with { GlyphId = new((uint)edge) } };
}

/// <summary>Texture atlas owned by a window's renderer (GPUI: PlatformAtlas).</summary>
[Experimental("GPXRENDER")]
public interface IPlatformAtlas
{
    /// <summary>Largest supported tile edge in pixels, excluding any packing gap.</summary>
    int MaxTileSize => int.MaxValue;

    internal bool UsesSoftwareImageBudget => false;

    /// <summary>Returns the cached tile for key, or calls build (pixels: A8 for Monochrome, premultiplied BGRA8 for
    /// Polychrome) and uploads it. Returns null if build returns null (nothing to draw).</summary>
    AtlasTile? GetOrInsertWith(in AtlasKey key, Func<(IntSize Size, byte[] Pixels)?> build);
}
