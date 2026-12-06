// DirectWrite declarations used by the text system (x64 layouts; sizes verified by scripts/windows/abi-check).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_FONT_METRICS
{
    public ushort designUnitsPerEm, ascent, descent;
    public short lineGap;
    public ushort capHeight, xHeight;
    public short underlinePosition;
    public ushort underlineThickness;
    public short strikethroughPosition;
    public ushort strikethroughThickness;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_GLYPH_METRICS
{
    public int leftSideBearing;
    public uint advanceWidth;
    public int rightSideBearing, topSideBearing;
    public uint advanceHeight;
    public int bottomSideBearing, verticalOriginY;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_GLYPH_OFFSET { public float advanceOffset, ascenderOffset; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DWRITE_GLYPH_RUN
{
    public Unk* fontFace;
    public float fontEmSize;
    public uint glyphCount;
    public ushort* glyphIndices;
    public float* glyphAdvances;
    public DWRITE_GLYPH_OFFSET* glyphOffsets;
    public int isSideways;
    public uint bidiLevel;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DWRITE_GLYPH_RUN_DESCRIPTION
{
    public char* localeName;
    public char* @string;
    public uint stringLength;
    public ushort* clusterMap;
    public uint textPosition;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_COLOR_F { public float r, g, b, a; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DWRITE_COLOR_GLYPH_RUN
{
    public DWRITE_GLYPH_RUN glyphRun;
    public DWRITE_GLYPH_RUN_DESCRIPTION* glyphRunDescription;
    public float baselineOriginX, baselineOriginY;
    public DWRITE_COLOR_F runColor;
    public ushort paletteIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_MATRIX { public float m11, m12, m21, m22, dx, dy; }

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_TEXT_RANGE { public uint startPosition, length; }

/// <summary>OpenType feature tag (DWRITE_MAKE_OPENTYPE_TAG: first character in the low byte) + parameter.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_FONT_FEATURE { public uint nameTag, parameter; }

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_UNICODE_RANGE { public uint first, last; }

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_TEXT_METRICS
{
    public float left, top, width, widthIncludingTrailingWhitespace, height, layoutWidth, layoutHeight;
    public uint maxBidiReorderingDepth, lineCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RECT { public int left, top, right, bottom; }

internal static class DWConst
{
    public const uint DWRITE_FACTORY_TYPE_SHARED = 0;
    public const uint DWRITE_FONT_STYLE_NORMAL = 0, DWRITE_FONT_STYLE_OBLIQUE = 1, DWRITE_FONT_STYLE_ITALIC = 2;
    public const uint DWRITE_FONT_STRETCH_NORMAL = 5;
    public const uint DWRITE_WORD_WRAPPING_NO_WRAP = 1;
    public const uint DWRITE_MEASURING_MODE_NATURAL = 0;
    public const uint DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC = 5;
    public const uint DWRITE_GRID_FIT_MODE_DEFAULT = 0;
    public const uint DWRITE_TEXT_ANTIALIAS_MODE_GRAYSCALE = 1;
    public const uint DWRITE_TEXTURE_ALIASED_1x1 = 0;
    public const int DWRITE_E_NOCOLOR = unchecked((int)0x8898500C);
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class DWNative
{
    [LibraryImport("dwrite.dll")]
    public static partial int DWriteCreateFactory(uint factoryType, Guid* iid, Unk** factory);
}

/// <summary>Typed vtable calls for the DirectWrite methods the text system uses.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class DW
{
    static void** V(Unk* p) => *(void***)p;

    // IDWriteFactory
    public static int GetSystemFontCollection(Unk* f, Unk** coll, int checkForUpdates)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int, int>)V(f)[Vt.IDWriteFactory.GetSystemFontCollection])(f, coll, checkForUpdates);
    public static int CreateTextFormat(Unk* f, char* family, Unk* coll, uint weight, uint style, uint stretch, float size, char* locale, Unk** fmt)
        => ((delegate* unmanaged[Stdcall]<Unk*, char*, Unk*, uint, uint, uint, float, char*, Unk**, int>)V(f)[Vt.IDWriteFactory.CreateTextFormat])(f, family, coll, weight, style, stretch, size, locale, fmt);
    public static int CreateTextLayout(Unk* f, char* text, uint len, Unk* fmt, float maxW, float maxH, Unk** layout)
        => ((delegate* unmanaged[Stdcall]<Unk*, char*, uint, Unk*, float, float, Unk**, int>)V(f)[Vt.IDWriteFactory.CreateTextLayout])(f, text, len, fmt, maxW, maxH, layout);
    // IDWriteFactory2
    public static int TranslateColorGlyphRun(Unk* f2, float x, float y, DWRITE_GLYPH_RUN* run, DWRITE_GLYPH_RUN_DESCRIPTION* desc, uint measuring, DWRITE_MATRIX* transform, uint palette, Unk** e)
        => ((delegate* unmanaged[Stdcall]<Unk*, float, float, DWRITE_GLYPH_RUN*, DWRITE_GLYPH_RUN_DESCRIPTION*, uint, DWRITE_MATRIX*, uint, Unk**, int>)V(f2)[Vt.IDWriteFactory2.TranslateColorGlyphRun])(f2, x, y, run, desc, measuring, transform, palette, e);
    public static int CreateGlyphRunAnalysis(Unk* f2, DWRITE_GLYPH_RUN* run, DWRITE_MATRIX* transform, uint renderingMode, uint measuring, uint gridFit, uint antialias, float x, float y, Unk** analysis)
        => ((delegate* unmanaged[Stdcall]<Unk*, DWRITE_GLYPH_RUN*, DWRITE_MATRIX*, uint, uint, uint, uint, float, float, Unk**, int>)V(f2)[Vt.IDWriteFactory2.CreateGlyphRunAnalysis])(f2, run, transform, renderingMode, measuring, gridFit, antialias, x, y, analysis);
    // IDWriteFontCollection
    public static uint GetFontFamilyCount(Unk* c) => ((delegate* unmanaged[Stdcall]<Unk*, uint>)V(c)[Vt.IDWriteFontCollection.GetFontFamilyCount])(c);
    public static int GetFontFamily(Unk* c, uint i, Unk** fam)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, Unk**, int>)V(c)[Vt.IDWriteFontCollection.GetFontFamily])(c, i, fam);
    public static int FindFamilyName(Unk* c, char* name, uint* index, int* exists)
        => ((delegate* unmanaged[Stdcall]<Unk*, char*, uint*, int*, int>)V(c)[Vt.IDWriteFontCollection.FindFamilyName])(c, name, index, exists);
    public static int GetFontFromFontFace(Unk* c, Unk* face, Unk** font)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, Unk**, int>)V(c)[Vt.IDWriteFontCollection.GetFontFromFontFace])(c, face, font);
    // IDWriteFontFamily
    public static int GetFamilyNames(Unk* fam, Unk** names)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(fam)[Vt.IDWriteFontFamily.GetFamilyNames])(fam, names);
    public static int GetFirstMatchingFont(Unk* fam, uint weight, uint stretch, uint style, Unk** font)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, uint, uint, Unk**, int>)V(fam)[Vt.IDWriteFontFamily.GetFirstMatchingFont])(fam, weight, stretch, style, font);
    // IDWriteFont
    public static int GetFontFamily(Unk* font, Unk** fam)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(font)[Vt.IDWriteFont.GetFontFamily])(font, fam);
    public static uint GetWeight(Unk* font) => ((delegate* unmanaged[Stdcall]<Unk*, uint>)V(font)[Vt.IDWriteFont.GetWeight])(font);
    public static uint GetStyle(Unk* font) => ((delegate* unmanaged[Stdcall]<Unk*, uint>)V(font)[Vt.IDWriteFont.GetStyle])(font);
    public static int CreateFontFace(Unk* font, Unk** face)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(font)[Vt.IDWriteFont.CreateFontFace])(font, face);
    // IDWriteLocalizedStrings
    public static int FindLocaleName(Unk* s, char* locale, uint* index, int* exists)
        => ((delegate* unmanaged[Stdcall]<Unk*, char*, uint*, int*, int>)V(s)[Vt.IDWriteLocalizedStrings.FindLocaleName])(s, locale, index, exists);
    public static int GetStringLength(Unk* s, uint i, uint* len)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, uint*, int>)V(s)[Vt.IDWriteLocalizedStrings.GetStringLength])(s, i, len);
    public static int GetString(Unk* s, uint i, char* buf, uint size)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, char*, uint, int>)V(s)[Vt.IDWriteLocalizedStrings.GetString])(s, i, buf, size);
    // IDWriteFontFace
    public static void GetMetrics(Unk* face, DWRITE_FONT_METRICS* m)
        => ((delegate* unmanaged[Stdcall]<Unk*, DWRITE_FONT_METRICS*, void>)V(face)[Vt.IDWriteFontFace.GetMetrics])(face, m);
    public static int GetDesignGlyphMetrics(Unk* face, ushort* glyphs, uint count, DWRITE_GLYPH_METRICS* m, int sideways)
        => ((delegate* unmanaged[Stdcall]<Unk*, ushort*, uint, DWRITE_GLYPH_METRICS*, int, int>)V(face)[Vt.IDWriteFontFace.GetDesignGlyphMetrics])(face, glyphs, count, m, sideways);
    public static int GetGlyphIndices(Unk* face, uint* cps, uint count, ushort* glyphs)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint*, uint, ushort*, int>)V(face)[Vt.IDWriteFontFace.GetGlyphIndices])(face, cps, count, glyphs);
    // IDWriteFontFace2
    public static int IsColorFont(Unk* face2) => ((delegate* unmanaged[Stdcall]<Unk*, int>)V(face2)[Vt.IDWriteFontFace2.IsColorFont])(face2);
    // IDWriteTextFormat / IDWriteTextLayout
    public static int SetWordWrapping(Unk* fmt, uint mode)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, int>)V(fmt)[Vt.IDWriteTextFormat.SetWordWrapping])(fmt, mode);
    public static int SetFontCollection(Unk* l, Unk* collection, DWRITE_TEXT_RANGE r)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, DWRITE_TEXT_RANGE, int>)V(l)[Vt.IDWriteTextLayout.SetFontCollection])(l, collection, r);

    // ---- font features (IDWriteTypography) and custom fallbacks (IDWriteFontFallbackBuilder → IDWriteTextLayout2) ------------
    public static int CreateTypography(Unk* f, Unk** typography)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(f)[Vt.IDWriteFactory.CreateTypography])(f, typography);
    public static int AddFontFeature(Unk* typography, DWRITE_FONT_FEATURE feature)
        => ((delegate* unmanaged[Stdcall]<Unk*, DWRITE_FONT_FEATURE, int>)V(typography)[Vt.IDWriteTypography.AddFontFeature])(typography, feature);
    public static int SetTypography(Unk* l, Unk* typography, DWRITE_TEXT_RANGE r)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, DWRITE_TEXT_RANGE, int>)V(l)[Vt.IDWriteTextLayout.SetTypography])(l, typography, r);
    public static int GetSystemFontFallback(Unk* f2, Unk** fallback)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(f2)[Vt.IDWriteFactory2.GetSystemFontFallback])(f2, fallback);
    public static int CreateFontFallbackBuilder(Unk* f2, Unk** builder)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(f2)[Vt.IDWriteFactory2.CreateFontFallbackBuilder])(f2, builder);
    public static int AddMapping(Unk* b, DWRITE_UNICODE_RANGE* ranges, uint rangeCount, char** families, uint familyCount, Unk* collection, char* locale, char* baseFamily, float scale)
        => ((delegate* unmanaged[Stdcall]<Unk*, DWRITE_UNICODE_RANGE*, uint, char**, uint, Unk*, char*, char*, float, int>)V(b)[Vt.IDWriteFontFallbackBuilder.AddMapping])(b, ranges, rangeCount, families, familyCount, collection, locale, baseFamily, scale);
    public static int AddMappings(Unk* b, Unk* fallback)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, int>)V(b)[Vt.IDWriteFontFallbackBuilder.AddMappings])(b, fallback);
    public static int CreateFontFallback(Unk* b, Unk** fallback)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(b)[Vt.IDWriteFontFallbackBuilder.CreateFontFallback])(b, fallback);
    public static int SetFontFallback(Unk* l2, Unk* fallback)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, int>)V(l2)[Vt.IDWriteTextLayout2.SetFontFallback])(l2, fallback);

    // ---- custom fonts (IDWriteFactory5 in-memory loader → IDWriteFontSetBuilder1 → IDWriteFactory3 collection) ------------------
    public static int RegisterFontFileLoader(Unk* f, Unk* loader)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, int>)V(f)[Vt.IDWriteFactory.RegisterFontFileLoader])(f, loader);
    public static int UnregisterFontFileLoader(Unk* f, Unk* loader)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, int>)V(f)[Vt.IDWriteFactory.UnregisterFontFileLoader])(f, loader);
    public static int CreateInMemoryFontFileLoader(Unk* f5, Unk** loader)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(f5)[Vt.IDWriteFactory5.CreateInMemoryFontFileLoader])(f5, loader);
    public static int CreateFontSetBuilder(Unk* f5, Unk** builder)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(f5)[Vt.IDWriteFactory5.CreateFontSetBuilder])(f5, builder);
    public static int CreateInMemoryFontFileReference(Unk* loader, Unk* factory, void* data, uint size, Unk* owner, Unk** file)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, void*, uint, Unk*, Unk**, int>)V(loader)[Vt.IDWriteInMemoryFontFileLoader.CreateInMemoryFontFileReference])(loader, factory, data, size, owner, file);
    public static int AddFontFile(Unk* builder1, Unk* file)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, int>)V(builder1)[Vt.IDWriteFontSetBuilder1.AddFontFile])(builder1, file);
    public static int CreateFontSet(Unk* builder, Unk** set)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(builder)[Vt.IDWriteFontSetBuilder.CreateFontSet])(builder, set);
    public static int CreateFontCollectionFromFontSet(Unk* f3, Unk* set, Unk** collection)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, Unk**, int>)V(f3)[Vt.IDWriteFactory3.CreateFontCollectionFromFontSet])(f3, set, collection);

    public static int SetFontFamilyName(Unk* l, char* name, DWRITE_TEXT_RANGE r)
        => ((delegate* unmanaged[Stdcall]<Unk*, char*, DWRITE_TEXT_RANGE, int>)V(l)[Vt.IDWriteTextLayout.SetFontFamilyName])(l, name, r);
    public static int SetFontWeight(Unk* l, uint w, DWRITE_TEXT_RANGE r)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, DWRITE_TEXT_RANGE, int>)V(l)[Vt.IDWriteTextLayout.SetFontWeight])(l, w, r);
    public static int SetFontStyle(Unk* l, uint s, DWRITE_TEXT_RANGE r)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, DWRITE_TEXT_RANGE, int>)V(l)[Vt.IDWriteTextLayout.SetFontStyle])(l, s, r);
    public static int Draw(Unk* l, void* ctx, Unk* renderer, float x, float y)
        => ((delegate* unmanaged[Stdcall]<Unk*, void*, Unk*, float, float, int>)V(l)[Vt.IDWriteTextLayout.Draw])(l, ctx, renderer, x, y);
    public static int GetMetrics(Unk* l, DWRITE_TEXT_METRICS* m)
        => ((delegate* unmanaged[Stdcall]<Unk*, DWRITE_TEXT_METRICS*, int>)V(l)[Vt.IDWriteTextLayout.GetMetrics])(l, m);
    // IDWriteGlyphRunAnalysis
    public static int GetAlphaTextureBounds(Unk* a, uint type, RECT* r)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, RECT*, int>)V(a)[Vt.IDWriteGlyphRunAnalysis.GetAlphaTextureBounds])(a, type, r);
    public static int CreateAlphaTexture(Unk* a, uint type, RECT* r, byte* buf, uint size)
        => ((delegate* unmanaged[Stdcall]<Unk*, uint, RECT*, byte*, uint, int>)V(a)[Vt.IDWriteGlyphRunAnalysis.CreateAlphaTexture])(a, type, r, buf, size);
    // IDWriteColorGlyphRunEnumerator
    public static int MoveNext(Unk* e, int* has) => ((delegate* unmanaged[Stdcall]<Unk*, int*, int>)V(e)[Vt.IDWriteColorGlyphRunEnumerator.MoveNext])(e, has);
    public static int GetCurrentRun(Unk* e, DWRITE_COLOR_GLYPH_RUN** run)
        => ((delegate* unmanaged[Stdcall]<Unk*, DWRITE_COLOR_GLYPH_RUN**, int>)V(e)[Vt.IDWriteColorGlyphRunEnumerator.GetCurrentRun])(e, run);
}
