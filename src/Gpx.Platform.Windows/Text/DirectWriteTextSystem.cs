// DirectWrite text system (GPUI: PlatformTextSystem; behavior mirrors gpui_windows/src/direct_write.rs: system font collection,
// "Segoe UI" for the system UI font, fallback fonts per run, grayscale glyph rasterization with sub-pixel variants, color glyph
// layers for emoji). Shaping, font fallback and bidi come from IDWriteTextLayout; we read its glyph runs through a hand-built
// IDWriteTextRenderer (TextRendererShim). Glyph raster uses IDWriteGlyphRunAnalysis (CPU, DirectWrite's rasterizer); the GPU
// only samples the resulting atlas tiles in the renderer.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.DWConst;

namespace Gpx.Platform.Windows.Text;

/// <summary>DirectWrite text system: font lookup in the system collection (plus fonts added at run time), shaping, bidi and font fallback
/// through IDWriteTextLayout, and grayscale glyph rasterization on the CPU. Thread-safe (one internal lock); the platform creates
/// one lazily as <see cref="WindowsPlatform.TextSystem"/>.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class DirectWriteTextSystem : IPlatformTextSystem, IDisposable
{
    /// <summary>Family used for Font.SystemUi / "system-ui" (gpui_windows also defaults to Segoe UI).</summary>
    public const string SystemUiFamily = "Segoe UI";
    const int SubpixelVariants = 4;

    sealed class FontEntry
    {
        public Unk* Face;
        public required string Family;
        public required FontWeight Weight;
        public required FontStyle Style;
        public DWRITE_FONT_METRICS Metrics;
        public bool IsColor;
        /// <summary>Collection the font was resolved from (borrowed: system or a custom collection kept alive until Dispose);
        /// null for faces DirectWrite picked as fallback from the system collection.</summary>
        public Unk* Collection;
        public bool IsCustom;
        /// <summary>OpenType features applied when shaping with this id (IDWriteTypography); Empty for plain faces.</summary>
        public FontFeatures Features = FontFeatures.Empty;
        /// <summary>Families tried before the system fallback for characters this face lacks (IDWriteFontFallback).</summary>
        public FontFallbacks? Fallbacks;
    }

    readonly object _lock = new();
    Unk* _factory;   // IDWriteFactory
    Unk* _factory2;  // IDWriteFactory2 (grayscale analysis, color glyphs)
    Unk* _collection;
    readonly List<FontEntry> _fonts = [];
    readonly Dictionary<nint, FontId> _byFace = new();
    // Keyed by the whole Font (B's #12): the same face with other Features/Fallbacks is a separate FontId (a "variant" entry that
    // shares the face) so shaping can apply them.
    readonly Dictionary<(string Family, float Weight, FontStyle Style, FontFeatures Features, FontFallbacks? Fallbacks), FontId> _resolved = new();
    readonly Dictionary<FontFeatures, nint> _typographies = new();   // IDWriteTypography per feature set
    readonly Dictionary<string, nint> _fallbackObjects = new();      // IDWriteFontFallback per (family → fallbacks) combination
    bool _warnedNoLayout2;
    // Custom fonts (AddFonts): an in-memory file loader registered once, every file added so far, and the collection built
    // from all of them. Rebuilding on each AddFonts retires (but keeps alive) the previous collection, since resolved fonts and
    // cached layouts may still reference it.
    Unk* _loader;
    readonly List<nint> _customFiles = [];
    Unk* _custom;
    readonly List<nint> _retiredCollections = [];
    readonly List<string> _customFamilies = [];

    /// <summary>Creates a shared DirectWrite factory and loads the system font collection. Throws <see cref="Interop.WindowsApiException"/>
    /// when DirectWrite is unavailable.</summary>
    public DirectWriteTextSystem()
    {
        Unk* f = null;
        var iid = Iid.IID_IDWriteFactory;
        Com.Hr(DWNative.DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, &iid, &f), "DWriteCreateFactory");
        _factory = f;
        Unk* f2 = null;
        Com.Hr(Com.QueryInterface(f, Iid.IID_IDWriteFactory2, (void**)&f2), "QueryInterface(IDWriteFactory2)");
        _factory2 = f2;
        Unk* coll = null;
        Com.Hr(DW.GetSystemFontCollection(f, &coll, 0), "GetSystemFontCollection");
        _collection = coll;
    }

    /// <summary>Number of font files registered through AddFonts.</summary>
    public int CustomFontFileCount { get { lock (_lock) return _customFiles.Count; } }
    /// <summary>Family names provided by fonts registered through AddFonts.</summary>
    public IReadOnlyList<string> CustomFamilies { get { lock (_lock) return _customFamilies.ToArray(); } }
    /// <summary>Whether the font was resolved from a font registered through AddFonts (custom fonts shadow system families).</summary>
    public bool IsCustomFont(FontId id) { lock (_lock) return Entry(id).IsCustom; }

    /// <summary>Registers TrueType/OpenType font files (bytes are copied). DirectWrite path (behavior mirrors gpui_windows
    /// direct_write.rs add_fonts: an in-memory font file loader feeding a font set → custom font collection): IDWriteFactory5
    /// in-memory loader → IDWriteFontSetBuilder1.AddFontFile → IDWriteFactory3.CreateFontCollectionFromFontSet. Custom families
    /// are searched before system ones. Files DirectWrite cannot read are skipped and reported in the exception thrown after the
    /// valid ones are registered. Needs Windows 10 1703+ (IDWriteFactory5).</summary>
    public void AddFonts(IEnumerable<byte[]> fonts)
    {
        lock (_lock)
        {
            Unk* f5 = null, f3 = null, builder = null, set = null, coll = null;
            var failures = new List<string>();
            try
            {
                if (Com.QueryInterface(_factory, Iid.IID_IDWriteFactory5, (void**)&f5) < 0 || f5 == null)
                    throw new PlatformNotSupportedException("AddFonts needs IDWriteFactory5 (Windows 10 1703 or later)");
                if (_loader == null)
                {
                    Unk* loader = null;
                    Com.Hr(DW.CreateInMemoryFontFileLoader(f5, &loader), "CreateInMemoryFontFileLoader");
                    int hr = DW.RegisterFontFileLoader(_factory, loader);
                    if (hr < 0) { Com.Release(loader); Com.Hr(hr, "RegisterFontFileLoader"); }
                    _loader = loader;
                }
                var fresh = new List<nint>();
                int index = 0;
                foreach (var bytes in fonts)
                {
                    index++;
                    if (bytes is null || bytes.Length == 0) { failures.Add($"font #{index}: empty"); continue; }
                    Unk* file = null;
                    int hr;
                    fixed (byte* p = bytes) hr = DW.CreateInMemoryFontFileReference(_loader, _factory, p, (uint)bytes.Length, null, &file); // owner null: DirectWrite copies the bytes
                    if (hr < 0) { failures.Add($"font #{index}: CreateInMemoryFontFileReference 0x{hr:X8}"); continue; }
                    fresh.Add((nint)file);
                }
                if (fresh.Count == 0) { ThrowIfFailures(failures); return; }

                Com.Hr(Com.QueryInterface(_factory, Iid.IID_IDWriteFactory3, (void**)&f3), "QueryInterface(IDWriteFactory3)");
                Com.Hr(DW.CreateFontSetBuilder(f5, &builder), "CreateFontSetBuilder");
                foreach (var file in _customFiles) Com.Hr(DW.AddFontFile(builder, (Unk*)file), "AddFontFile (existing)");
                int n = 0;
                foreach (var file in fresh)
                {
                    n++;
                    int hr = DW.AddFontFile(builder, (Unk*)file);
                    if (hr < 0) { failures.Add($"new font {n}: not a font DirectWrite can read (AddFontFile 0x{hr:X8})"); Com.Release((Unk*)file); continue; }
                    _customFiles.Add(file);
                }
                Com.Hr(DW.CreateFontSet(builder, &set), "CreateFontSet");
                Com.Hr(DW.CreateFontCollectionFromFontSet(f3, set, &coll), "CreateFontCollectionFromFontSet");
                if (_custom != null) _retiredCollections.Add((nint)_custom);
                _custom = coll; coll = null;
                _customFamilies.Clear();
                _customFamilies.AddRange(FamilyNames(_custom));
                _resolved.Clear(); // a new custom family may shadow a cached system match
            }
            finally { Com.Release(coll); Com.Release(set); Com.Release(builder); Com.Release(f3); Com.Release(f5); }
            ThrowIfFailures(failures);
        }
    }

    static void ThrowIfFailures(List<string> failures)
    {
        if (failures.Count > 0) throw new InvalidDataException("AddFonts: " + string.Join("; ", failures));
    }

    static List<string> FamilyNames(Unk* collection)
    {
        var names = new List<string>();
        uint n = DW.GetFontFamilyCount(collection);
        for (uint i = 0; i < n; i++)
        {
            Unk* fam = null;
            if (DW.GetFontFamily(collection, i, &fam) < 0) continue;
            var name = FamilyName(fam);
            Com.Release(fam);
            if (name is not null) names.Add(name);
        }
        return names;
    }

    /// <summary>Sorted family names of the system font collection (en-us names, else the first localized name) plus fonts added at run time.</summary>
    public IReadOnlyList<string> AllFontNames()
    {
        lock (_lock)
        {
            var names = FamilyNames(_collection);
            foreach (var c in _customFamilies) if (!names.Contains(c, StringComparer.OrdinalIgnoreCase)) names.Add(c);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }

    static string? FamilyName(Unk* family)
    {
        Unk* strings = null;
        if (DW.GetFamilyNames(family, &strings) < 0) return null;
        try
        {
            uint index = 0; int exists = 0;
            fixed (char* loc = "en-us") DW.FindLocaleName(strings, loc, &index, &exists);
            if (exists == 0) index = 0;
            uint len = 0;
            if (DW.GetStringLength(strings, index, &len) < 0) return null;
            var buf = new char[len + 1];
            fixed (char* b = buf) if (DW.GetString(strings, index, b, len + 1) < 0) return null;
            return new string(buf, 0, (int)len);
        }
        finally { Com.Release(strings); }
    }

    static uint DwStyle(FontStyle s) => s switch { FontStyle.Italic => DWRITE_FONT_STYLE_ITALIC, FontStyle.Oblique => DWRITE_FONT_STYLE_OBLIQUE, _ => DWRITE_FONT_STYLE_NORMAL };
    static FontStyle GpxStyle(uint s) => s switch { DWRITE_FONT_STYLE_ITALIC => FontStyle.Italic, DWRITE_FONT_STYLE_OBLIQUE => FontStyle.Oblique, _ => FontStyle.Normal };

    /// <summary>Maps <see cref="Font.SystemUi"/>, "system-ui" and "" to the Windows UI family (Segoe UI); other names pass through.</summary>
    public static string MapFamily(string family) =>
        family is Font.SystemUi or "system-ui" or "" ? SystemUiFamily : family;

    /// <summary>Resolves family, weight, style, OpenType features and fallbacks to a font id. The nearest installed weight/style is used;
    /// an unknown family falls back to Segoe UI. Ids are cached, so equal fonts get equal ids.</summary>
    public FontId ResolveFont(Font font)
    {
        var family = MapFamily(font.Family);
        var weight = font.EffectiveWeight;
        lock (_lock)
        {
            var features = font.Features ?? FontFeatures.Empty;
            var key = (family.ToLowerInvariant(), weight.Value, font.Style, features, font.Fallbacks);
            if (_resolved.TryGetValue(key, out var id)) return id;
            var baseKey = (family.ToLowerInvariant(), weight.Value, font.Style, FontFeatures.Empty, (FontFallbacks?)null);
            if (!_resolved.TryGetValue(baseKey, out var baseId))
            {
                baseId = ResolveUncached(family, weight, font.Style) ?? ResolveUncached(SystemUiFamily, weight, font.Style)
                    ?? throw new InvalidOperationException("DirectWrite: neither the requested family nor Segoe UI resolved");
                _resolved[baseKey] = baseId;
            }
            id = features.IsEmpty && font.Fallbacks is null ? baseId : Variant(baseId, features, font.Fallbacks);
            _resolved[key] = id;
            return id;
        }
    }

    FontId? ResolveUncached(string family, FontWeight weight, FontStyle style)
        => (_custom != null ? ResolveIn(_custom, true, family, weight, style) : null) ?? ResolveIn(_collection, false, family, weight, style);

    FontId? ResolveIn(Unk* collection, bool custom, string family, FontWeight weight, FontStyle style)
    {
        uint index = 0; int exists = 0;
        fixed (char* name = family) Com.Hr(DW.FindFamilyName(collection, name, &index, &exists), "FindFamilyName");
        if (exists == 0) return null;
        Unk* fam = null, f = null, face = null;
        Com.Hr(DW.GetFontFamily(collection, index, &fam), "GetFontFamily");
        try
        {
            Com.Hr(DW.GetFirstMatchingFont(fam, (uint)Math.Clamp((int)weight.Value, 1, 999), DWRITE_FONT_STRETCH_NORMAL, DwStyle(style), &f), "GetFirstMatchingFont");
            Com.Hr(DW.CreateFontFace(f, &face), "CreateFontFace");
            var familyName = FamilyName(fam) ?? family;
            var id = Register(face, familyName, new FontWeight(DW.GetWeight(f)), GpxStyle(DW.GetStyle(f)));
            Com.Release(face); // Register holds its own reference
            var entry = _fonts[id.Value];
            if (entry.Collection == null) { entry.Collection = collection; entry.IsCustom = custom; }
            return id;
        }
        finally { Com.Release(f); Com.Release(fam); }
    }

    /// <summary>Registers a face (AddRef) or returns the id it already has. Caller keeps its own reference.</summary>
    FontId Register(Unk* face, string family, FontWeight weight, FontStyle style)
    {
        if (_byFace.TryGetValue((nint)face, out var existing)) return existing;
        Com.AddRef(face);
        var e = new FontEntry { Face = face, Family = family, Weight = weight, Style = style };
        DWRITE_FONT_METRICS m;
        DW.GetMetrics(face, &m);
        e.Metrics = m;
        Unk* face2 = null;
        if (Com.QueryInterface(face, Iid.IID_IDWriteFontFace2, (void**)&face2) >= 0) { e.IsColor = DW.IsColorFont(face2) != 0; Com.Release(face2); }
        var id = new FontId(_fonts.Count);
        _fonts.Add(e);
        _byFace[(nint)face] = id;
        return id;
    }

    /// <summary>A second id for an already registered face, carrying features/fallbacks (holds its own face reference).</summary>
    FontId Variant(FontId baseId, FontFeatures features, FontFallbacks? fallbacks)
    {
        var b = _fonts[baseId.Value];
        Com.AddRef(b.Face);
        var e = new FontEntry
        {
            Face = b.Face, Family = b.Family, Weight = b.Weight, Style = b.Style, Metrics = b.Metrics, IsColor = b.IsColor,
            Collection = b.Collection, IsCustom = b.IsCustom, Features = features, Fallbacks = fallbacks,
        };
        var id = new FontId(_fonts.Count);
        _fonts.Add(e);
        return id;
    }

    /// <summary>Features of a resolved font (Empty for plain faces).</summary>
    public FontFeatures FeaturesOf(FontId id) { lock (_lock) return Entry(id).Features; }

    /// <summary>Id for a face that DirectWrite picked as a fallback during layout.</summary>
    FontId RegisterFallbackFace(Unk* face)
    {
        if (_byFace.TryGetValue((nint)face, out var existing)) return existing;
        string family = "?"; var weight = FontWeight.Normal; var style = FontStyle.Normal;
        Unk* font = null;
        Unk* from = _collection;
        if ((DW.GetFontFromFontFace(_collection, face, &font) < 0 || font == null) && _custom != null)
        {
            font = null;
            if (DW.GetFontFromFontFace(_custom, face, &font) >= 0 && font != null) from = _custom;
        }
        if (font != null)
        {
            Unk* fam = null;
            if (DW.GetFontFamily(font, &fam) >= 0) { family = FamilyName(fam) ?? family; Com.Release(fam); }
            weight = new FontWeight(DW.GetWeight(font));
            style = GpxStyle(DW.GetStyle(font));
            Com.Release(font);
        }
        var id = Register(face, family, weight, style);
        var e = _fonts[id.Value];
        if (font != null && e.Collection == null) { e.Collection = from; e.IsCustom = from == _custom && from != _collection; }
        return id;
    }

    FontEntry Entry(FontId id) => (uint)id.Value < (uint)_fonts.Count ? _fonts[id.Value] : throw new ArgumentException($"unknown FontId {id.Value}");

    /// <summary>Family/weight/style DirectWrite actually resolved for an id (diagnostics and tests).</summary>
    public (string Family, FontWeight Weight, FontStyle Style, bool IsColor) Describe(FontId id)
    {
        lock (_lock) { var e = Entry(id); return (e.Family, e.Weight, e.Style, e.IsColor); }
    }

    /// <summary>Face metrics in font design units (units per em, ascent, descent as a negative value below the baseline, line gap,
    /// underline, cap and x height).</summary>
    public FontMetrics GetFontMetrics(FontId font)
    {
        lock (_lock)
        {
            var m = Entry(font).Metrics;
            // DirectWrite reports descent as a positive distance; GPUI's convention is negative (below the baseline).
            return new FontMetrics(m.designUnitsPerEm, m.ascent, -m.descent, m.lineGap, m.underlinePosition, m.underlineThickness, m.capHeight, m.xHeight);
        }
    }

    /// <summary>Horizontal advance of <paramref name="glyph"/> in pixels at <paramref name="fontSize"/> (pixels per em).</summary>
    public float Advance(FontId font, GlyphId glyph, float fontSize)
    {
        lock (_lock)
        {
            var e = Entry(font);
            ushort g = (ushort)glyph.Value;
            DWRITE_GLYPH_METRICS gm;
            Com.Hr(DW.GetDesignGlyphMetrics(e.Face, &g, 1, &gm, 0), "GetDesignGlyphMetrics");
            return gm.advanceWidth / (float)e.Metrics.designUnitsPerEm * fontSize;
        }
    }

    /// <summary>The face's glyph for a Unicode code point, or null when the face has none (no fallback here; use LayoutLine for that).</summary>
    public GlyphId? GlyphForChar(FontId font, int codePoint)
    {
        lock (_lock)
        {
            var e = Entry(font);
            uint cp = (uint)codePoint; ushort g = 0;
            Com.Hr(DW.GetGlyphIndices(e.Face, &cp, 1, &g), "GetGlyphIndices");
            return g == 0 ? null : new GlyphId(g);
        }
    }

    // ---- layout ----------------------------------------------------------------------------------------------------------

    sealed class Collector(DirectWriteTextSystem ts, (int Start, int End, FontId Id)[] requested) : IGlyphRunSink
    {
        public readonly List<ShapedRun> Runs = [];
        public readonly HashSet<FontId> Fonts = [];
        public Exception? Error;
        public float? Baseline;

        public void OnGlyphRun(float baselineX, float baselineY, DWRITE_GLYPH_RUN* run, DWRITE_GLYPH_RUN_DESCRIPTION* desc)
        {
            try
            {
                Baseline ??= baselineY;
                // The id the caller asked for when DirectWrite used its face (keeps feature/fallback variants), else the face's own id.
                FontId fontId = default; bool asked = false;
                if (desc != null)
                    foreach (var r in requested)
                        if (desc->textPosition >= r.Start && desc->textPosition < r.End && ts._fonts[r.Id.Value].Face == run->fontFace) { fontId = r.Id; asked = true; break; }
                if (!asked) fontId = ts.RegisterFallbackFace(run->fontFace);
                Fonts.Add(fontId);
                bool emoji = ts._fonts[fontId.Value].IsColor;
                int n = (int)run->glyphCount;
                var glyphIndex = ClusterStarts(desc, n);
                var glyphs = new ShapedGlyph[n];
                bool rtl = (run->bidiLevel & 1) != 0;
                float pen = baselineX;
                for (int i = 0; i < n; i++)
                {
                    float adv = run->glyphAdvances != null ? run->glyphAdvances[i] : 0;
                    float dx = 0, dy = 0;
                    if (run->glyphOffsets != null) { dx = run->glyphOffsets[i].advanceOffset; dy = run->glyphOffsets[i].ascenderOffset; }
                    float x;
                    if (rtl) { pen -= adv; x = pen - dx; }
                    else { x = pen + dx; pen += adv; }
                    glyphs[i] = new ShapedGlyph(new GlyphId(run->glyphIndices[i]), new Point(x, baselineY - Baseline.Value - dy), glyphIndex[i], emoji);
                }
                Runs.Add(new ShapedRun(fontId, glyphs));
            }
            catch (Exception e) { Error ??= e; throw; }
        }

        /// <summary>UTF-16 index (in the whole line) of the cluster each glyph belongs to, from DWRITE's char→glyph cluster map.</summary>
        static int[] ClusterStarts(DWRITE_GLYPH_RUN_DESCRIPTION* desc, int glyphCount)
        {
            var result = new int[glyphCount];
            if (desc == null || desc->clusterMap == null || desc->stringLength == 0) return result;
            int len = (int)desc->stringLength, basePos = (int)desc->textPosition;
            int charStart = 0;
            while (charStart < len)
            {
                int g0 = desc->clusterMap[charStart];
                int next = charStart + 1;
                while (next < len && desc->clusterMap[next] == g0) next++;
                int g1 = next < len ? desc->clusterMap[next] : glyphCount;
                for (int g = g0; g < g1 && g < glyphCount; g++) result[g] = basePos + charStart;
                charStart = next;
            }
            return result;
        }
    }

    /// <summary>Shapes one line with IDWriteTextLayout (no wrapping): bidi, ligatures and OpenType features, and per-run font fallback
    /// for characters the requested font lacks. Positions are in pixels; <paramref name="fontSize"/> is pixels per em.</summary>
    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        lock (_lock)
        {
            var first = runs.Length > 0 ? runs[0].FontId : ResolveFontUnlocked(new Font(Font.SystemUi));
            var firstEntry = Entry(first);
            float ascent = firstEntry.Metrics.ascent / (float)firstEntry.Metrics.designUnitsPerEm * fontSize;
            float descent = firstEntry.Metrics.descent / (float)firstEntry.Metrics.designUnitsPerEm * fontSize;
            if (text.Length == 0) return LineLayout.Empty(fontSize, ascent, descent);

            Unk* format = null, layout = null;
            fixed (char* fam = firstEntry.Family)
            fixed (char* loc = "en-us")
                Com.Hr(DW.CreateTextFormat(_factory, fam, firstEntry.IsCustom ? firstEntry.Collection : _collection, (uint)firstEntry.Weight.Value, DwStyle(firstEntry.Style), DWRITE_FONT_STRETCH_NORMAL, fontSize, loc, &format), "CreateTextFormat");
            try
            {
                DW.SetWordWrapping(format, DWRITE_WORD_WRAPPING_NO_WRAP);
                fixed (char* t = text) Com.Hr(DW.CreateTextLayout(_factory, t, (uint)text.Length, format, 1.0e7f, 1.0e7f, &layout), "CreateTextLayout");
                int pos = 0;
                var requested = new List<(int, int, FontId)>(runs.Length);
                List<(string Family, FontFallbacks Fallbacks)>? fallbacks = null;
                foreach (var r in runs)
                {
                    if (r.Length <= 0) continue;
                    var e = Entry(r.FontId);
                    var range = new DWRITE_TEXT_RANGE { startPosition = (uint)pos, length = (uint)Math.Min(r.Length, text.Length - pos) };
                    requested.Add((pos, pos + (int)range.length, r.FontId));
                    if (!e.Features.IsEmpty) DW.SetTypography(layout, Typography(e.Features), range);
                    if (e.Fallbacks is { } fb && !(fallbacks ??= []).Contains((e.Family, fb))) fallbacks.Add((e.Family, fb));
                    if (e.IsCustom || firstEntry.IsCustom) DW.SetFontCollection(layout, e.IsCustom ? e.Collection : _collection, range);
                    fixed (char* fam = e.Family) DW.SetFontFamilyName(layout, fam, range);
                    DW.SetFontWeight(layout, (uint)e.Weight.Value, range);
                    DW.SetFontStyle(layout, DwStyle(e.Style), range);
                    pos += r.Length;
                    if (pos >= text.Length) break;
                }
                if (fallbacks is not null) ApplyFallbacks(layout, fallbacks);
                var collector = new Collector(this, [.. requested]);
                var handle = GCHandle.Alloc(collector);
                int hr;
                try { hr = DW.Draw(layout, (void*)GCHandle.ToIntPtr(handle), TextRendererShim.Instance, 0, 0); }
                finally { handle.Free(); }
                if (collector.Error is not null) throw new InvalidOperationException("DirectWrite layout callback failed", collector.Error);
                Com.Hr(hr, "IDWriteTextLayout.Draw");
                DWRITE_TEXT_METRICS tm;
                Com.Hr(DW.GetMetrics(layout, &tm), "IDWriteTextLayout.GetMetrics");
                foreach (var f in collector.Fonts)
                {
                    var m = _fonts[f.Value].Metrics;
                    ascent = MathF.Max(ascent, m.ascent / (float)m.designUnitsPerEm * fontSize);
                    descent = MathF.Max(descent, m.descent / (float)m.designUnitsPerEm * fontSize);
                }
                return new LineLayout(fontSize, tm.widthIncludingTrailingWhitespace, ascent, descent, collector.Runs.ToArray(), text.Length);
            }
            finally { Com.Release(layout); Com.Release(format); }
        }
    }

    FontId ResolveFontUnlocked(Font f) => ResolveFont(f); // _lock is re-entrant (Monitor)

    // ---- features + fallbacks (B's #12; upstream gpui_windows direct_write.rs also uses IDWriteTypography for features and IDWriteFontFallbackBuilder for fallbacks) -----
    static uint Tag(string t) => t[0] | (uint)t[1] << 8 | (uint)t[2] << 16 | (uint)t[3] << 24; // DWRITE_MAKE_OPENTYPE_TAG

    /// <summary>Cached IDWriteTypography for a feature set (released in Dispose). Every setting is added; DirectWrite ignores
    /// features the font does not have, which matches "a feature the platform cannot apply is ignored".</summary>
    Unk* Typography(FontFeatures features)
    {
        if (_typographies.TryGetValue(features, out var cached)) return (Unk*)cached;
        Unk* t = null;
        Com.Hr(DW.CreateTypography(_factory, &t), "CreateTypography");
        foreach (var (tag, value) in features.Settings)
            Com.Hr(DW.AddFontFeature(t, new DWRITE_FONT_FEATURE { nameTag = Tag(tag), parameter = value }), "AddFontFeature(" + tag + ")");
        _typographies[features] = (nint)t;
        return t;
    }

    /// <summary>Puts the runs' fallback families in front of the system fallback for this layout: one mapping per base family
    /// (AddMapping's baseFamilyName), custom-collection families first, then system ones, then the whole system fallback.</summary>
    void ApplyFallbacks(Unk* layout, List<(string Family, FontFallbacks Fallbacks)> pairs)
    {
        var key = string.Join("\u0001", pairs.Select(p => p.Family + "\u0002" + p.Fallbacks));
        if (!_fallbackObjects.TryGetValue(key, out var fb)) _fallbackObjects[key] = fb = (nint)BuildFallback(pairs);
        Unk* l2 = null;
        if (Com.QueryInterface(layout, Iid.IID_IDWriteTextLayout2, (void**)&l2) < 0 || l2 == null)
        {
            if (!_warnedNoLayout2) { _warnedNoLayout2 = true; Console.Error.WriteLine("[gpx] DirectWrite: IDWriteTextLayout2 unavailable (Windows 8.1+), font fallbacks ignored"); }
            return;
        }
        try { Com.Hr(DW.SetFontFallback(l2, (Unk*)fb), "SetFontFallback"); }
        finally { Com.Release(l2); }
    }

    Unk* BuildFallback(List<(string Family, FontFallbacks Fallbacks)> pairs)
    {
        Unk* b = null;
        Com.Hr(DW.CreateFontFallbackBuilder(_factory2, &b), "CreateFontFallbackBuilder");
        try
        {
            var all = new DWRITE_UNICODE_RANGE { first = 0, last = 0x10FFFF };
            foreach (var (family, fallbacks) in pairs)
            {
                var custom = new List<string>(); var system = new List<string>();
                foreach (var f in fallbacks.Families) (_custom != null && HasFamily(_custom, f) ? custom : system).Add(f);
                if (custom.Count > 0) AddMapping(b, &all, custom, _custom, family);
                if (system.Count > 0) AddMapping(b, &all, system, _collection, family);
            }
            Unk* sys = null;
            if (DW.GetSystemFontFallback(_factory2, &sys) >= 0 && sys != null) { DW.AddMappings(b, sys); Com.Release(sys); }
            Unk* fb = null;
            Com.Hr(DW.CreateFontFallback(b, &fb), "CreateFontFallback");
            return fb;
        }
        finally { Com.Release(b); }
    }

    static void AddMapping(Unk* builder, DWRITE_UNICODE_RANGE* range, List<string> families, Unk* collection, string baseFamily)
    {
        var names = new nint[families.Count];
        try
        {
            for (int i = 0; i < names.Length; i++) names[i] = Marshal.StringToHGlobalUni(families[i]);
            fixed (nint* p = names)
            fixed (char* bf = baseFamily)
                Com.Hr(DW.AddMapping(builder, range, 1, (char**)p, (uint)names.Length, collection, null, bf, 1f), "AddMapping");
        }
        finally { foreach (var n in names) if (n != 0) Marshal.FreeHGlobal(n); }
    }

    static bool HasFamily(Unk* collection, string family)
    {
        uint index = 0; int exists = 0;
        fixed (char* name = family) return DW.FindFamilyName(collection, name, &index, &exists) >= 0 && exists != 0;
    }

    // ---- rasterization -----------------------------------------------------------------------------------------------------

    DWRITE_GLYPH_RUN SingleGlyphRun(FontEntry e, in RenderGlyphParams p, ushort* glyph, float* advance, DWRITE_GLYPH_OFFSET* offset)
    {
        *glyph = (ushort)p.GlyphId.Value; *advance = 0; *offset = default;
        return new DWRITE_GLYPH_RUN { fontFace = e.Face, fontEmSize = p.FontSize * p.ScaleFactor, glyphCount = 1, glyphIndices = glyph, glyphAdvances = advance, glyphOffsets = offset };
    }

    static (float X, float Y) SubpixelOrigin(in RenderGlyphParams p) => (p.SubpixelVariantX / (float)SubpixelVariants, p.SubpixelVariantY / (float)SubpixelVariants);

    Unk* Analysis(DWRITE_GLYPH_RUN* run, float x, float y)
    {
        Unk* a = null;
        Com.Hr(DW.CreateGlyphRunAnalysis(_factory2, run, null, DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC, DWRITE_MEASURING_MODE_NATURAL,
            DWRITE_GRID_FIT_MODE_DEFAULT, DWRITE_TEXT_ANTIALIAS_MODE_GRAYSCALE, x, y, &a), "CreateGlyphRunAnalysis");
        return a;
    }

    /// <summary>Pixel bounds of the rasterized glyph (scale factor and sub-pixel offset applied), empty for blank glyphs.</summary>
    public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
    {
        lock (_lock)
        {
            var e = Entry(p.FontId);
            ushort g; float adv; DWRITE_GLYPH_OFFSET off;
            var run = SingleGlyphRun(e, p, &g, &adv, &off);
            var (ox, oy) = SubpixelOrigin(p);
            RECT r = Bounds(&run, ox, oy);
            if (p.IsEmoji) r = Union(r, ColorLayerBounds(&run, ox, oy));
            return r.right <= r.left || r.bottom <= r.top ? default : new IntBounds(r.left, r.top, r.right - r.left, r.bottom - r.top);
        }
    }

    RECT Bounds(DWRITE_GLYPH_RUN* run, float x, float y)
    {
        Unk* a = Analysis(run, x, y);
        try { RECT r; Com.Hr(DW.GetAlphaTextureBounds(a, DWRITE_TEXTURE_ALIASED_1x1, &r), "GetAlphaTextureBounds"); return r; }
        finally { Com.Release(a); }
    }

    static RECT Union(RECT a, RECT b)
    {
        if (b.right <= b.left || b.bottom <= b.top) return a;
        if (a.right <= a.left || a.bottom <= a.top) return b;
        return new RECT { left = Math.Min(a.left, b.left), top = Math.Min(a.top, b.top), right = Math.Max(a.right, b.right), bottom = Math.Max(a.bottom, b.bottom) };
    }

    RECT ColorLayerBounds(DWRITE_GLYPH_RUN* run, float x, float y)
    {
        RECT acc = default;
        Unk* en = null;
        if (DW.TranslateColorGlyphRun(_factory2, x, y, run, null, DWRITE_MEASURING_MODE_NATURAL, null, 0, &en) < 0 || en == null) return acc;
        try
        {
            int has = 0;
            while (DW.MoveNext(en, &has) >= 0 && has != 0)
            {
                DWRITE_COLOR_GLYPH_RUN* layer = null;
                if (DW.GetCurrentRun(en, &layer) < 0 || layer == null) break;
                acc = Union(acc, Bounds(&layer->glyphRun, layer->baselineOriginX, layer->baselineOriginY));
            }
        }
        finally { Com.Release(en); }
        return acc;
    }

    /// <summary>Rasterizes the glyph with DirectWrite's CPU rasterizer into <paramref name="rasterBounds"/>: one byte of grayscale coverage per
    /// pixel, or 4 bytes of premultiplied BGRA per pixel for color (emoji) glyphs. Null when the bounds are empty.</summary>
    public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds)
    {
        if (rasterBounds.Width <= 0 || rasterBounds.Height <= 0) return null;
        lock (_lock)
        {
            var e = Entry(p.FontId);
            ushort g; float adv; DWRITE_GLYPH_OFFSET off;
            var run = SingleGlyphRun(e, p, &g, &adv, &off);
            var (ox, oy) = SubpixelOrigin(p);
            var rect = new RECT { left = rasterBounds.X, top = rasterBounds.Y, right = rasterBounds.X + rasterBounds.Width, bottom = rasterBounds.Y + rasterBounds.Height };
            int w = rasterBounds.Width, h = rasterBounds.Height;
            if (!p.IsEmoji) return Coverage(&run, ox, oy, rect, w * h);

            // Polychrome: composite each color layer's coverage (premultiplied BGRA). Palette index 0xFFFF = text color (black).
            var bgra = new byte[w * h * 4];
            Unk* en = null;
            int hr = DW.TranslateColorGlyphRun(_factory2, ox, oy, &run, null, DWRITE_MEASURING_MODE_NATURAL, null, 0, &en);
            if (hr == DWRITE_E_NOCOLOR || en == null)
            {
                var cov = Coverage(&run, ox, oy, rect, w * h);
                for (int i = 0; i < w * h; i++) bgra[i * 4 + 3] = cov[i];
                return bgra;
            }
            Com.Hr(hr, "TranslateColorGlyphRun");
            try
            {
                int has = 0;
                while (DW.MoveNext(en, &has) >= 0 && has != 0)
                {
                    DWRITE_COLOR_GLYPH_RUN* layer = null;
                    if (DW.GetCurrentRun(en, &layer) < 0 || layer == null) break;
                    var c = layer->paletteIndex == 0xFFFF ? new DWRITE_COLOR_F { a = 1 } : layer->runColor;
                    var cov = Coverage(&layer->glyphRun, layer->baselineOriginX, layer->baselineOriginY, rect, w * h);
                    for (int i = 0; i < w * h; i++)
                    {
                        float a = cov[i] / 255f * c.a;
                        if (a <= 0) continue;
                        int o = i * 4;
                        float inv = 1 - a;
                        bgra[o] = (byte)Math.Clamp((int)MathF.Round(c.b * a * 255 + bgra[o] * inv), 0, 255);
                        bgra[o + 1] = (byte)Math.Clamp((int)MathF.Round(c.g * a * 255 + bgra[o + 1] * inv), 0, 255);
                        bgra[o + 2] = (byte)Math.Clamp((int)MathF.Round(c.r * a * 255 + bgra[o + 2] * inv), 0, 255);
                        bgra[o + 3] = (byte)Math.Clamp((int)MathF.Round(a * 255 + bgra[o + 3] * inv), 0, 255);
                    }
                }
            }
            finally { Com.Release(en); }
            return bgra;
        }
    }

    byte[] Coverage(DWRITE_GLYPH_RUN* run, float x, float y, RECT rect, int size)
    {
        var buf = new byte[size];
        Unk* a = Analysis(run, x, y);
        try { fixed (byte* b = buf) Com.Hr(DW.CreateAlphaTexture(a, DWRITE_TEXTURE_ALIASED_1x1, &rect, b, (uint)size), "CreateAlphaTexture"); }
        finally { Com.Release(a); }
        return buf;
    }

    /// <summary>Releases the DirectWrite factory, fonts, typography and fallback objects. The text system must not be used afterwards.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var e in _fonts) Com.Clear(ref e.Face);
            _fonts.Clear(); _byFace.Clear(); _resolved.Clear();
            foreach (var t in _typographies.Values) Com.Release((Unk*)t);
            foreach (var f in _fallbackObjects.Values) Com.Release((Unk*)f);
            _typographies.Clear(); _fallbackObjects.Clear();
            Com.Clear(ref _custom);
            foreach (var c in _retiredCollections) Com.Release((Unk*)c);
            _retiredCollections.Clear();
            foreach (var f in _customFiles) Com.Release((Unk*)f);
            _customFiles.Clear(); _customFamilies.Clear();
            if (_loader != null && _factory != null) DW.UnregisterFontFileLoader(_factory, _loader);
            Com.Clear(ref _loader);
            Com.Clear(ref _collection); Com.Clear(ref _factory2); Com.Clear(ref _factory);
        }
    }
}
