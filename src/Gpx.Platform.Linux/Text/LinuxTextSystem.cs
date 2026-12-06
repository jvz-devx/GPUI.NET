// Linux text system (agent L): fontconfig for font matching/fallback, FreeType for metrics, glyph lookup, advances, kerning and
// rasterization (grayscale A8, and premultiplied BGRA for color emoji fonts such as Noto Color Emoji's CBDT strikes).
// Upstream GPUI on Linux uses cosmic-text (rustybuzz shaping + swash raster) inside gpui_wgpu. Here shaping has two engines:
// - HarfBuzz (when libharfbuzz loads, see HarfBuzz.cs): OpenType GSUB/GPOS per font segment — ligatures, kerning, mark
//   positioning, Arabic joining / Indic shaping, emoji ZWJ sequences and flags; direction per segment from its bidi
//   level. Mixed-direction lines are reordered by a clean-room UAX #9 subset (Bidi.cs, agent L2): segments are cut by font AND
//   bidi level, shaped in their own direction, and placed in visual order (rule L2); BidiLine maps caret index <-> x.
// - SIMPLE (fallback): one glyph per code point from the cmap, legacy 'kern' pairs, combining marks at the pen after their base;
//   no GSUB/GPOS, no complex scripts (no Arabic joining), first emoji of a ZWJ cluster only; bidi levels and mirroring do apply.
// Font fallback (fontconfig) and grapheme clusters (.NET StringInfo, UAX #29) are shared by both, so indices stay correct.
// See docs/LINUX-BACKEND.md "Text".
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux.Text;

/// <summary>fontconfig + FreeType implementation of <see cref="IPlatformTextSystem"/>. Thread-safe (one lock around FreeType).</summary>
[SupportedOSPlatform("linux")]
public sealed unsafe class LinuxTextSystem : IPlatformTextSystem, IDisposable
{
    sealed class Face
    {
        public nint Ptr;
        public string Path = "";
        public int Index;
        public string Family = "", Style = "";
        public bool Color, Scalable;
        public int[] StrikePpem = [];
        public FontMetrics Metrics;
        public nint SortedSet;          // FcFontSet* from FcFontSort, for fallback (lazy)
        public nint HbBlob, HbFace, HbFont; // HarfBuzz objects for this file (lazy; HarfBuzz path only)
    }

    readonly object _lock = new();
    readonly Func<int, int, bool> _covers;
    readonly nint _ft, _fc;
    readonly List<Face> _faces = [];
    readonly Dictionary<(string, int), int> _byFile = new();
    readonly Dictionary<Font, FontId> _resolved = new();
    // A FontId with an app fallback list shares the native face, but owns its cascade.
    readonly Dictionary<(int Base, Font Request), int> _variants = new();
    readonly Dictionary<int, Font> _cascadeRequests = new();
    readonly Dictionary<int, int[]> _appCascades = new();
    readonly Dictionary<(int, int), int> _fallback = new();
    readonly List<string> _tempFiles = [];
    string? _tempDir;
    bool _disposed;

    /// <summary>Initializes FreeType and fontconfig (and HarfBuzz when libharfbuzz loads). Linux only; throws when FreeType or fontconfig
    /// cannot start. All members are thread-safe (one internal lock).</summary>
    public LinuxTextSystem()
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("LinuxTextSystem runs only on Linux");
        _covers = Covers;
        nint lib;
        int err = FT.FT_Init_FreeType(&lib);
        if (err != 0) throw new InvalidOperationException("FT_Init_FreeType failed: " + err);
        _ft = lib;
        if (Fc.FcInit() == 0) throw new InvalidOperationException("FcInit failed (fontconfig could not load its configuration)");
        _fc = Fc.FcConfigGetCurrent();
        int ma, mi, pa; FT.FT_Library_Version(_ft, &ma, &mi, &pa);
        int fcv = Fc.FcGetVersion();
        Versions = $"FreeType {ma}.{mi}.{pa}, fontconfig {fcv / 10000}.{fcv / 100 % 100}.{fcv % 100}, shaping: " +
            (UseHarfBuzz ? $"HarfBuzz {HarfBuzz.Version} ({HarfBuzz.LoadedFrom})" : "simple cmap+kern (" + HarfBuzzUnavailableReason + ")");
    }

    /// <summary>Library versions and the shaping mode, for diagnostics and result JSON.</summary>
    public string Versions { get; }
    /// <summary>Shaping engine used by <see cref="LayoutLine"/>: "harfbuzz &lt;version&gt;" when libharfbuzz loaded, else "simple"
    /// (see the file header for what each covers). GPX_SHAPING=simple forces the simple engine.</summary>
    public string ShapingEngine => UseHarfBuzz ? "harfbuzz " + HarfBuzz.Version : "simple";
    /// <summary>Why HarfBuzz is not used (null when it is).</summary>
    public string? HarfBuzzUnavailableReason => UseHarfBuzz ? null : Environment.GetEnvironmentVariable("GPX_SHAPING") == "simple" ? "GPX_SHAPING=simple" : HarfBuzz.LoadError;
    static bool UseHarfBuzz => Environment.GetEnvironmentVariable("GPX_SHAPING") != "simple" && HarfBuzz.Available;
    nint _hbBuffer;

    // ---- fonts -----------------------------------------------------------------------------------------------------------------
    /// <summary>Registers font files given as bytes (TTF/OTF/collections) with fontconfig for this process: each is written to a private temp
    /// directory (deleted on Dispose) and added as an application font. Clears the resolved-font cache so new families can match.</summary>
    public void AddFonts(IEnumerable<byte[]> fonts)
    {
        lock (_lock)
        {
            _tempDir ??= Directory.CreateTempSubdirectory("gpx-fonts-").FullName;
            foreach (var bytes in fonts)
            {
                var path = System.IO.Path.Combine(_tempDir, $"font-{_tempFiles.Count}.ttf");
                File.WriteAllBytes(path, bytes);
                _tempFiles.Add(path);
                var z = new Utf8Z(path);
                fixed (byte* p = z.Bytes) Fc.FcConfigAppFontAddFile(_fc, p);
            }
            _resolved.Clear();
            _fallback.Clear();
            _appCascades.Clear();
            foreach (int id in _byFile.Values)
            {
                var face = _faces[id];
                if (face.SortedSet != 0) Fc.FcFontSetDestroy(face.SortedSet);
                face.SortedSet = 0;
            }
        }
    }

    /// <summary>Family names fontconfig knows (installed plus <see cref="AddFonts"/>), sorted ordinally, without duplicates.</summary>
    public IReadOnlyList<string> AllFontNames()
    {
        lock (_lock)
        {
            var names = new SortedSet<string>(StringComparer.Ordinal);
            var fam = new Utf8Z("family");
            fixed (byte* f = fam.Bytes)
            {
                nint pat = Fc.FcPatternCreate();
                nint os = Fc.FcObjectSetBuild(f, null, null, 0);
                nint set = Fc.FcFontList(_fc, pat, os);
                if (set != 0)
                {
                    var fs = (Fc.FcFontSet*)set;
                    for (int i = 0; i < fs->nfont; i++)
                    {
                        byte* s;
                        if (Fc.FcPatternGetString(fs->fonts[i], f, 0, &s) == Fc.FcResultMatch && s != null) names.Add(Utf8Z.Read(s)!);
                    }
                    Fc.FcFontSetDestroy(set);
                }
                Fc.FcObjectSetDestroy(os);
                Fc.FcPatternDestroy(pat);
            }
            return [.. names];
        }
    }

    static string MapFamily(string family) => family switch
    {
        Font.SystemUi or "system-ui" or "" => "sans-serif",
        _ => family,
    };

    /// <summary>Picks the best installed face for font through fontconfig (family, OpenType weight, slant; "system-ui" and empty map to
    /// "sans-serif") and returns its id; cached per Font. Throws when fontconfig finds no font at all.</summary>
    public FontId ResolveFont(Font font)
    {
        lock (_lock)
        {
            if (_resolved.TryGetValue(font, out var id)) return id;
            nint pat = Fc.FcPatternCreate();
            try
            {
                AddString(pat, "family", MapFamily(font.Family));
                AddInt(pat, "weight", Fc.FcWeightFromOpenType((int)font.EffectiveWeight.Value));
                AddInt(pat, "slant", font.Style switch { FontStyle.Italic => Fc.FC_SLANT_ITALIC, FontStyle.Oblique => Fc.FC_SLANT_OBLIQUE, _ => Fc.FC_SLANT_ROMAN });
                Fc.FcConfigSubstitute(_fc, pat, Fc.FcMatchPattern);
                Fc.FcDefaultSubstitute(pat);
                int res;
                nint match = Fc.FcFontMatch(_fc, pat, &res);
                if (match == 0) throw new InvalidOperationException($"fontconfig found no font at all for '{font.Family}' (is any font installed? fc-list)");
                try { id = new FontId(LoadFace(match)); }
                finally { Fc.FcPatternDestroy(match); }
            }
            finally { Fc.FcPatternDestroy(pat); }
            if (font.Fallbacks is { Families.Count: > 0 })
            {
                var key = (id.Value, font);
                if (!_variants.TryGetValue(key, out int variant))
                {
                    variant = _faces.Count;
                    _faces.Add(Get(id));
                    _variants.Add(key, variant);
                    _cascadeRequests.Add(variant, font);
                }
                id = new FontId(variant);
            }
            _resolved[font] = id;
            return id;
        }
    }

    static void AddString(nint pat, string obj, string value)
    {
        var o = new Utf8Z(obj); var v = new Utf8Z(value);
        fixed (byte* po = o.Bytes) fixed (byte* pv = v.Bytes) Fc.FcPatternAddString(pat, po, pv);
    }
    static void AddInt(nint pat, string obj, int value) { var o = new Utf8Z(obj); fixed (byte* po = o.Bytes) Fc.FcPatternAddInteger(pat, po, value); }
    static string? GetString(nint pat, string obj) { var o = new Utf8Z(obj); byte* s; fixed (byte* po = o.Bytes) return Fc.FcPatternGetString(pat, po, 0, &s) == Fc.FcResultMatch ? Utf8Z.Read(s) : null; }
    static int GetInt(nint pat, string obj, int def) { var o = new Utf8Z(obj); int v; fixed (byte* po = o.Bytes) return Fc.FcPatternGetInteger(pat, po, 0, &v) == Fc.FcResultMatch ? v : def; }

    /// <summary>Loads (or reuses) the FreeType face for a fontconfig pattern with file + index. Caller holds the lock.</summary>
    int LoadFace(nint pattern)
    {
        var path = GetString(pattern, "file") ?? throw new InvalidOperationException("fontconfig match has no file");
        int index = GetInt(pattern, "index", 0);
        if (_byFile.TryGetValue((path, index), out var existing)) return existing;
        nint face;
        var z = new Utf8Z(path);
        int err;
        fixed (byte* p = z.Bytes) err = FT.FT_New_Face(_ft, p, index, &face);
        if (err != 0) throw new InvalidOperationException($"FT_New_Face('{path}', {index}) failed: {err}");
        var f = new Face { Ptr = face, Path = path, Index = index };
        byte* fb = (byte*)face;
        long flags = *(long*)(fb + XOff.Face_face_flags);
        f.Scalable = (flags & FT.FT_FACE_FLAG_SCALABLE) != 0;
        f.Color = (flags & FT.FT_FACE_FLAG_COLOR) != 0;
        f.Family = Utf8Z.Read(*(byte**)(fb + XOff.Face_family_name)) ?? "";
        f.Style = Utf8Z.Read(*(byte**)(fb + XOff.Face_style_name)) ?? "";
        int nfix = *(int*)(fb + XOff.Face_num_fixed_sizes);
        byte* sizes = *(byte**)(fb + XOff.Face_available_sizes);
        f.StrikePpem = new int[nfix];
        for (int i = 0; i < nfix; i++) f.StrikePpem[i] = (int)((*(long*)(sizes + i * XOff.FT_Bitmap_Size_size + XOff.BitmapSize_y_ppem) + 32) >> 6);
        float upem = *(ushort*)(fb + XOff.Face_units_per_EM);
        float asc = *(short*)(fb + XOff.Face_ascender), desc = *(short*)(fb + XOff.Face_descender), height = *(short*)(fb + XOff.Face_height);
        if (upem == 0) { upem = 1000; } // bitmap-only fonts without metrics: treat strike size as em
        float ulPos = *(short*)(fb + XOff.Face_underline_position), ulThick = *(short*)(fb + XOff.Face_underline_thickness);
        float cap = upem * 0.7f, xh = upem * 0.5f;
        byte* os2 = (byte*)FT.FT_Get_Sfnt_Table(face, FT.FT_SFNT_OS2);
        if (os2 != null && *(ushort*)(os2 + XOff.OS2_version) >= 2)
        {
            short c = *(short*)(os2 + XOff.OS2_sCapHeight), x = *(short*)(os2 + XOff.OS2_sxHeight);
            if (c > 0) cap = c;
            if (x > 0) xh = x;
        }
        if (ulThick <= 0) ulThick = upem / 14f;
        f.Metrics = new FontMetrics(upem, asc, desc, MathF.Max(0, height - (asc - desc)), ulPos, ulThick, cap, xh);
        _faces.Add(f);
        int id = _faces.Count - 1;
        _byFile[(path, index)] = id;
        return id;
    }

    Face Get(FontId id)
    {
        if ((uint)id.Value >= (uint)_faces.Count) throw new ArgumentException($"Unknown FontId {id.Value} (resolve fonts with ResolveFont first)");
        return _faces[id.Value];
    }

    /// <summary>Family/style/file/color flags of a resolved font (diagnostics and tests).</summary>
    public (string Family, string Style, string Path, bool Color, bool Scalable) Describe(FontId id)
    {
        lock (_lock) { var f = Get(id); return (f.Family, f.Style, f.Path, f.Color, f.Scalable); }
    }

    /// <summary>Metrics of the resolved face in font units (units per em, ascent, descent, ...).</summary>
    public FontMetrics GetFontMetrics(FontId font) { lock (_lock) return Get(font).Metrics; }

    /// <summary>Glyph of codePoint in font's own cmap (no fallback), or null when the face has none.</summary>
    public GlyphId? GlyphForChar(FontId font, int codePoint)
    {
        lock (_lock)
        {
            uint g = FT.FT_Get_Char_Index(Get(font).Ptr, (nuint)codePoint);
            return g == 0 ? null : new GlyphId(g);
        }
    }

    /// <summary>Horizontal advance of glyph at fontSize, in the same units as fontSize (logical px); one em when FreeType reports none.</summary>
    public float Advance(FontId font, GlyphId glyph, float fontSize) { lock (_lock) return AdvanceUnits(Get(font), glyph.Value) * fontSize / Get(font).Metrics.UnitsPerEm; }

    static float AdvanceUnits(Face f, uint glyph)
    {
        nint adv;
        if (FT.FT_Get_Advance(f.Ptr, glyph, FT.FT_LOAD_NO_SCALE, &adv) == 0) return adv;
        return f.Metrics.UnitsPerEm; // unknown advance: one em
    }

    // ---- fallback --------------------------------------------------------------------------------------------------------------
    int[] AppCascade(int primary)
    {
        if (!_cascadeRequests.TryGetValue(primary, out var request)) return [];
        if (_appCascades.TryGetValue(primary, out var cached)) return cached;
        var ids = new List<int>();
        foreach (string family in request.Fallbacks!.Families)
        {
            var id = ResolveFont(request with { Family = family, Fallbacks = null });
            // FcFontMatch substitutes a default for an unknown name. A miss in the
            // app list must allow the next named family to cover the grapheme.
            var mapped = MapFamily(family);
            if (mapped is "sans-serif" or "serif" or "monospace" or "emoji"
                || StringComparer.OrdinalIgnoreCase.Equals(Get(id).Family, mapped))
                ids.Add(id.Value);
        }
        return _appCascades[primary] = ids.ToArray();
    }

    bool Covers(int id, int cp) => FT.FT_Get_Char_Index(_faces[id].Ptr, (nuint)cp) != 0;

    static bool IsEmojiPresentation(int cp) => cp is >= 0x1F000 and <= 0x1FAFF || cp is >= 0x2600 and <= 0x27BF || cp == 0x2B50 || cp == 0x2B55;

    /// <summary>Font that has a glyph for cp: the primary if it does, else fontconfig's sorted fallback list for the primary's
    /// pattern (emoji presentation prefers a color font). Caller holds the lock.</summary>
    int FontFor(int primary, int cp, bool emojiPresentation)
    {
        var pf = _faces[primary];
        bool wantColor = emojiPresentation && !pf.Color;
        if (!wantColor && FT.FT_Get_Char_Index(pf.Ptr, (nuint)cp) != 0) return primary;
        var key = (primary, emojiPresentation ? -cp : cp);
        if (_fallback.TryGetValue(key, out var hit)) return hit;
        int result = primary;
        if (wantColor && MatchFamilyWithChar("emoji", cp) is int e) result = e;
        else if (MatchSorted(primary, cp) is int s) result = s;
        else if (FT.FT_Get_Char_Index(pf.Ptr, (nuint)cp) != 0) result = primary;
        _fallback[key] = result;
        return result;
    }

    int? MatchFamilyWithChar(string family, int cp)
    {
        nint pat = Fc.FcPatternCreate();
        nint cs = Fc.FcCharSetCreate();
        try
        {
            AddString(pat, "family", family);
            Fc.FcCharSetAddChar(cs, (uint)cp);
            var o = new Utf8Z("charset");
            fixed (byte* po = o.Bytes) Fc.FcPatternAddCharSet(pat, po, cs);
            Fc.FcConfigSubstitute(_fc, pat, Fc.FcMatchPattern);
            Fc.FcDefaultSubstitute(pat);
            int res;
            nint m = Fc.FcFontMatch(_fc, pat, &res);
            if (m == 0) return null;
            try
            {
                int id = LoadFace(m);
                return FT.FT_Get_Char_Index(_faces[id].Ptr, (nuint)cp) != 0 ? id : null;
            }
            finally { Fc.FcPatternDestroy(m); }
        }
        finally { Fc.FcCharSetDestroy(cs); Fc.FcPatternDestroy(pat); }
    }

    int? MatchSorted(int primary, int cp)
    {
        var pf = _faces[primary];
        if (pf.SortedSet == 0)
        {
            nint pat = Fc.FcPatternCreate();
            AddString(pat, "family", pf.Family);
            Fc.FcConfigSubstitute(_fc, pat, Fc.FcMatchPattern);
            Fc.FcDefaultSubstitute(pat);
            int res;
            pf.SortedSet = Fc.FcFontSort(_fc, pat, 1, null, &res);
            Fc.FcPatternDestroy(pat);
            if (pf.SortedSet == 0) return null;
        }
        var fs = (Fc.FcFontSet*)pf.SortedSet;
        var o = new Utf8Z("charset");
        fixed (byte* po = o.Bytes)
        {
            for (int i = 0; i < fs->nfont; i++)
            {
                nint charset;
                if (Fc.FcPatternGetCharSet(fs->fonts[i], po, 0, &charset) != Fc.FcResultMatch || Fc.FcCharSetHasChar(charset, (uint)cp) == 0) continue;
                // FcFontSort's patterns are not "rendered" patterns, but they carry file + index.
                int id = LoadFace(fs->fonts[i]);
                if (FT.FT_Get_Char_Index(_faces[id].Ptr, (nuint)cp) != 0) return id;
            }
        }
        return null;
    }

    // ---- shaping ---------------------------------------------------------------------------------------------------------------
    static bool IsMark(int cp)
    {
        var cat = CharUnicodeInfo.GetUnicodeCategory(cp);
        return cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;
    }

    /// <summary>Shapes one line: splits text by runs, bidi level (UAX #9 subset) and font fallback, shapes each piece with HarfBuzz (or the simple
    /// cmap+kern engine, see <see cref="ShapingEngine"/>) and returns glyphs with pen offsets in the units of fontSize; each glyph's Index is the
    /// UTF-16 index of the first code unit of its cluster.</summary>
    public LineLayout LayoutLine(string text, float fontSize, ReadOnlySpan<FontRun> runs)
    {
        lock (_lock)
        {
            // UAX #9 subset (Bidi.cs): levels per code unit; lines without RTL characters skip it (all level 0).
            var bidi = UnicodeBidi.MayNeedBidi(text) ? UnicodeBidi.Resolve(text) : null;
            var segs = Segment(text, runs, bidi);
            if (segs.Count == 0)
            {
                var empty = runs.Length > 0 || _faces.Count > 0
                    ? LineLayout.Empty(fontSize, (runs.Length > 0 ? Get(runs[0].FontId) : _faces[0]).Metrics.AscentPx(fontSize), (runs.Length > 0 ? Get(runs[0].FontId) : _faces[0]).Metrics.DescentPx(fontSize))
                    : LineLayout.Empty(fontSize, 0, 0);
                s_bidiLines.AddOrUpdate(empty, new BidiLine(text, bidi?.ParagraphLevel ?? 0, bidi?.Levels ?? new byte[text.Length], [], 0));
                return empty;
            }
            bool hb = UseHarfBuzz;
            var pieces = new Piece[segs.Count];
            float ascent = 0, descent = 0;
            for (int i = 0; i < segs.Count; i++)
            {
                var (start, len, fid, level) = segs[i];
                var face = _faces[fid];
                ascent = MathF.Max(ascent, face.Metrics.AscentPx(fontSize));
                descent = MathF.Max(descent, face.Metrics.DescentPx(fontSize));
                pieces[i] = hb ? ShapeHarfBuzz(text, start, len, fid, level, fontSize) : ShapeSimple(text, start, len, fid, level, fontSize);
            }
            // Rule L2 on whole segments: each segment has one level, and its glyphs already come in visual order (HarfBuzz returns
            // RTL buffers right-to-left; ShapeSimple reverses RTL clusters), so only the segment order has to be reordered.
            var pieceLevels = new int[pieces.Length];
            for (int i = 0; i < pieces.Length; i++) pieceLevels[i] = pieces[i].Level;
            var order = UnicodeBidi.ReorderByLevels(pieceLevels);
            var shaped = new List<ShapedRun>(pieces.Length);
            var clusters = new List<BidiCluster>();
            float pen = 0;
            foreach (int pi in order)
            {
                var p = pieces[pi];
                var glyphs = new ShapedGlyph[p.Glyphs.Count];
                for (int g = 0; g < glyphs.Length; g++) { var sg = p.Glyphs[g]; glyphs[g] = sg with { Position = new Point(sg.Position.X + pen, sg.Position.Y) }; }
                if (glyphs.Length > 0) shaped.Add(new ShapedRun(new FontId(p.Font), glyphs));
                foreach (var c in p.Clusters) clusters.Add(c with { X0 = c.X0 + pen, X1 = c.X1 + pen });
                pen += p.Width;
            }
            var layout = new LineLayout(fontSize, pen, ascent, descent, [.. shaped], text.Length);
            s_bidiLines.AddOrUpdate(layout, new BidiLine(text, bidi?.ParagraphLevel ?? 0, bidi?.Levels ?? new byte[text.Length], clusters, pen));
            return layout;
        }
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LineLayout, BidiLine> s_bidiLines = new();

    /// <summary>Bidi-aware caret/hit-test map of a line returned by <see cref="LayoutLine"/> (null for layouts from elsewhere).</summary>
    public static BidiLine? GetBidiLine(LineLayout layout) => s_bidiLines.TryGetValue(layout, out var b) ? b : null;

    /// <summary>A shaped segment (one font, one bidi level): glyphs relative to the segment origin, in visual order.</summary>
    sealed record Piece(int Font, int Level, List<ShapedGlyph> Glyphs, float Width, List<BidiCluster> Clusters);

    /// <summary>Cuts the text into segments of one actual font (fallback per grapheme) and one bidi level. Caller holds the lock.</summary>
    List<(int Start, int Len, int Font, int Level)> Segment(string text, ReadOnlySpan<FontRun> runs, BidiParagraph? bidi)
    {
        var segs = new List<(int Start, int Len, int Font, int Level)>();
        int pos = 0;
        foreach (var run in runs)
        {
            int end = Math.Min(text.Length, pos + run.Length);
            int primary = run.FontId.Value;
            Get(run.FontId);
            var appFonts = AppCascade(primary);
            int currentAppFont = -1;
            while (pos < end)
            {
                int len = StringInfo.GetNextTextElementLength(text.AsSpan(pos, end - pos));
                if (len <= 0) len = 1;
                int cp0 = CodePointAt(text, pos);
                bool emojiPres = IsEmojiPresentation(cp0) || text.AsSpan(pos, len).Contains('️');
                currentAppFont = AppFontCascade.Select(primary, currentAppFont, cp0, appFonts, _covers);
                int fid = currentAppFont >= 0 ? currentAppFont : FontFor(primary, cp0 is '\t' or '\n' or '\r' ? ' ' : cp0, emojiPres);
                int level = bidi?.Levels[pos] ?? 0;
                if (segs.Count > 0 && segs[^1].Font == fid && segs[^1].Level == level && segs[^1].Start + segs[^1].Len == pos)
                    segs[^1] = (segs[^1].Start, segs[^1].Len + len, fid, level);
                else segs.Add((pos, len, fid, level));
                pos += len;
            }
        }
        return segs;
    }

    /// <summary>HarfBuzz: one segment shaped with the direction of its bidi level (the whole line is passed as context).</summary>
    Piece ShapeHarfBuzz(string text, int start, int len, int fid, int level, float fontSize)
    {
        var face = _faces[fid];
        EnsureHb(face);
        if (_hbBuffer == 0) _hbBuffer = HarfBuzz.buffer_create();
        float unit = fontSize / face.Metrics.UnitsPerEm;
        bool rtl = (level & 1) == 1;
        var glyphs = new List<ShapedGlyph>();
        var ext = new Dictionary<int, (float X0, float X1)>();
        float pen = 0;
        fixed (char* chars = text)
        {
            HarfBuzz.buffer_clear_contents(_hbBuffer);
            HarfBuzz.buffer_add_utf16(_hbBuffer, (ushort*)chars, text.Length, (uint)start, len);
            HarfBuzz.buffer_set_direction(_hbBuffer, rtl ? HarfBuzz.HB_DIRECTION_RTL : HarfBuzz.HB_DIRECTION_LTR); // before the guess: it keeps a set direction
            HarfBuzz.buffer_guess_segment_properties(_hbBuffer);
            HarfBuzz.shape(face.HbFont, _hbBuffer, null, 0);
            uint n, n2;
            var infos = HarfBuzz.buffer_get_glyph_infos(_hbBuffer, &n);
            var poss = HarfBuzz.buffer_get_glyph_positions(_hbBuffer, &n2);
            for (int i = 0; i < n; i++)
            {
                var p = poss[i];
                int cluster = (int)infos[i].Cluster;
                var ch = text[cluster];
                glyphs.Add(new ShapedGlyph(new GlyphId(ch is '\t' or '\n' or '\r' ? FT.FT_Get_Char_Index(face.Ptr, ' ') : infos[i].Codepoint),
                    new Point(pen + p.XOffset * unit, -p.YOffset * unit), cluster, face.Color));
                float adv = p.XAdvance * unit;
                ext[cluster] = ext.TryGetValue(cluster, out var e) ? (MathF.Min(e.X0, pen), MathF.Max(e.X1, pen + adv)) : (pen, pen + adv);
                pen += adv;
            }
        }
        // Logical range of each cluster: from its start to the next cluster start of this segment (ligatures span several units).
        var startsSorted = ext.Keys.Order().ToArray();
        var clusters = new List<BidiCluster>(startsSorted.Length);
        for (int i = 0; i < startsSorted.Length; i++)
        {
            int cs = startsSorted[i], ce = i + 1 < startsSorted.Length ? startsSorted[i + 1] : start + len;
            var (x0, x1) = ext[cs];
            clusters.Add(new BidiCluster(cs, ce, x0, x1, rtl));
        }
        if (startsSorted.Length > 0 && startsSorted[0] > start) // units before the first glyph's cluster (should not happen): fold in
            clusters[0] = clusters[0] with { Start = start };
        return new Piece(fid, level, glyphs, pen, clusters);
    }

    /// <summary>Simple engine: one glyph per code point from the cmap (+ combining marks), legacy kern pairs inside LTR segments;
    /// RTL segments place their clusters right-to-left and use the mirrored character when the font has it (rule L4).</summary>
    Piece ShapeSimple(string text, int start, int len, int fid, int level, float fontSize)
    {
        var face = _faces[fid];
        float unit = fontSize / face.Metrics.UnitsPerEm;
        bool rtl = (level & 1) == 1;
        bool kern = !rtl && (*(long*)((byte*)face.Ptr + XOff.Face_face_flags) & FT.FT_FACE_FLAG_KERNING) != 0;
        var groups = new List<(int Start, int End, List<(uint G, float X)> Glyphs, float Advance)>();
        int pos = start, end = start + len;
        uint prevGlyph = 0;
        while (pos < end)
        {
            int glen = StringInfo.GetNextTextElementLength(text.AsSpan(pos, end - pos));
            if (glen <= 0) glen = 1;
            int cp0 = CodePointAt(text, pos);
            if (cp0 is '\t' or '\n' or '\r') cp0 = ' ';
            if (rtl && UnicodeBidi.Mirror(cp0) is var mc && mc != cp0 && FT.FT_Get_Char_Index(face.Ptr, (nuint)mc) != 0) cp0 = mc;
            uint g = FT.FT_Get_Char_Index(face.Ptr, (nuint)cp0);
            if (kern && prevGlyph != 0 && g != 0 && groups.Count > 0)
            {
                FT.FT_Vector k;
                if (FT.FT_Get_Kerning(face.Ptr, prevGlyph, g, FT.FT_KERNING_UNSCALED, &k) == 0 && k.x != 0)
                    groups[^1] = groups[^1] with { Advance = groups[^1].Advance + k.x * unit };
            }
            var gl = new List<(uint, float)> { (g, 0) };
            float adv = AdvanceUnits(face, g) * unit;
            // Combining marks in the cluster: drawn from the same font at the pen after the base (fonts design marks with zero
            // advance and a negative bearing for this). ZWJ / variation selectors are not drawn.
            if (!face.Color)
            {
                int k2 = pos + (cp0 > 0xFFFF ? 2 : 1);
                while (k2 < pos + glen)
                {
                    int cp = CodePointAt(text, k2);
                    if (IsMark(cp) && FT.FT_Get_Char_Index(face.Ptr, (nuint)cp) is var mg and not 0)
                    {
                        gl.Add((mg, adv));
                        adv += AdvanceUnits(face, mg) * unit;
                    }
                    k2 += cp > 0xFFFF ? 2 : 1;
                }
            }
            groups.Add((pos, pos + glen, gl, adv));
            prevGlyph = g;
            pos += glen;
        }
        var glyphs = new List<ShapedGlyph>(groups.Count);
        var clusters = new List<BidiCluster>(groups.Count);
        float pen = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            var grp = groups[rtl ? groups.Count - 1 - i : i];
            foreach (var (g, x) in grp.Glyphs) glyphs.Add(new ShapedGlyph(new GlyphId(g), new Point(pen + x, 0), grp.Start, face.Color));
            clusters.Add(new BidiCluster(grp.Start, grp.End, pen, pen + grp.Advance, rtl));
            pen += grp.Advance;
        }
        return new Piece(fid, level, glyphs, pen, clusters);
    }

    void EnsureHb(Face f)
    {
        if (f.HbFont != 0) return;
        var z = new Utf8Z(f.Path);
        fixed (byte* p = z.Bytes) f.HbBlob = HarfBuzz.blob_create_from_file(p);
        f.HbFace = HarfBuzz.face_create(f.HbBlob, (uint)f.Index);
        f.HbFont = HarfBuzz.font_create(f.HbFace);
        int upem = (int)f.Metrics.UnitsPerEm; // positions come back in font units; scaled by fontSize/upem per line
        HarfBuzz.font_set_scale(f.HbFont, upem, upem);
    }

    // ---- rasterization ---------------------------------------------------------------------------------------------------------
    /// <summary>Renders the glyph into the face's glyph slot; returns (left, top, width, rows, pitch, buffer, pixelMode, scale) where
    /// scale != 1 only for fixed-size color strikes that must be resampled. Caller holds the lock.</summary>
    (int Left, int Top, int W, int H, int Pitch, nint Buf, byte Mode, float Scale)? Render(in RenderGlyphParams p)
    {
        var f = Get(p.FontId);
        float px = p.FontSize * p.ScaleFactor;
        if (px <= 0) return null;
        float scale = 1;
        int flags;
        if (!f.Scalable && f.StrikePpem.Length > 0)
        {
            // Bitmap-only font (e.g. CBDT color emoji): pick the smallest strike >= target, else the largest, and resample.
            int best = 0;
            for (int i = 0; i < f.StrikePpem.Length; i++)
            {
                bool better = f.StrikePpem[i] >= px ? (f.StrikePpem[best] < px || f.StrikePpem[i] < f.StrikePpem[best]) : f.StrikePpem[i] > f.StrikePpem[best] && f.StrikePpem[best] < px;
                if (better) best = i;
            }
            if (FT.FT_Select_Size(f.Ptr, best) != 0) return null;
            scale = px / f.StrikePpem[best];
            flags = FT.FT_LOAD_COLOR | FT.FT_LOAD_RENDER;
            FT.FT_Set_Transform(f.Ptr, null, null);
        }
        else
        {
            if (FT.FT_Set_Char_Size(f.Ptr, 0, (nint)MathF.Round(px * 64), 72, 72) != 0) return null;
            var delta = new FT.FT_Vector { x = p.SubpixelVariantX * 16, y = 0 }; // 4 horizontal variants = quarter pixels (26.6)
            FT.FT_Set_Transform(f.Ptr, null, &delta);
            flags = FT.FT_LOAD_TARGET_LIGHT | (f.Color ? FT.FT_LOAD_COLOR : 0);
        }
        if (FT.FT_Load_Glyph(f.Ptr, p.GlyphId.Value, flags) != 0) return null;
        byte* slot = *(byte**)((byte*)f.Ptr + XOff.Face_glyph);
        if (*(uint*)(slot + XOff.Slot_format) != 0x62697473 /* 'bits' */ && FT.FT_Render_Glyph((nint)slot, FT.FT_RENDER_MODE_NORMAL) != 0) return null;
        byte* bm = slot + XOff.Slot_bitmap;
        int rows = *(int*)(bm + XOff.Bitmap_rows), width = *(int*)(bm + XOff.Bitmap_width), pitch = *(int*)(bm + XOff.Bitmap_pitch);
        nint buf = *(nint*)(bm + XOff.Bitmap_buffer);
        byte mode = *(bm + XOff.Bitmap_pixel_mode);
        int left = *(int*)(slot + XOff.Slot_bitmap_left), top = *(int*)(slot + XOff.Slot_bitmap_top);
        return (left, top, width, rows, pitch, buf, mode, scale);
    }

    /// <summary>Pixel bounds (device px, relative to the pen position, y down) the glyph covers when rasterized with these parameters;
    /// empty for blank glyphs.</summary>
    public IntBounds GlyphRasterBounds(in RenderGlyphParams p)
    {
        lock (_lock)
        {
            if (Render(p) is not { } r || r.W == 0 || r.H == 0) return new IntBounds(0, 0, 0, 0);
            if (r.Scale == 1) return new IntBounds(r.Left, -r.Top, r.W, r.H);
            return new IntBounds((int)MathF.Floor(r.Left * r.Scale), (int)MathF.Floor(-r.Top * r.Scale),
                Math.Max(1, (int)MathF.Round(r.W * r.Scale)), Math.Max(1, (int)MathF.Round(r.H * r.Scale)));
        }
    }

    /// <summary>Rasterizes the glyph into rasterBounds: 8-bit coverage (one byte per pixel), or, when
    /// <c>IsEmoji</c> is set, 4 bytes per pixel in the color format <see cref="IPlatformTextSystem.RasterizeGlyph"/> specifies (color bitmap fonts).
    /// Null for empty bounds or blank glyphs.</summary>
    public byte[]? RasterizeGlyph(in RenderGlyphParams p, IntBounds rasterBounds)
    {
        lock (_lock)
        {
            if (rasterBounds.Width <= 0 || rasterBounds.Height <= 0) return null;
            if (Render(p) is not { } r || r.W == 0 || r.H == 0) return null;
            int bw = rasterBounds.Width, bh = rasterBounds.Height;
            if (p.IsEmoji)
            {
                var outPx = new byte[bw * bh * 4];
                if (r.Mode == FT.FT_PIXEL_MODE_BGRA) ResampleBgra(r, outPx, bw, bh);
                else if (r.Mode == FT.FT_PIXEL_MODE_GRAY) // monochrome glyph requested as emoji: white with coverage alpha
                    for (int y = 0; y < Math.Min(bh, r.H); y++) for (int x = 0; x < Math.Min(bw, r.W); x++)
                    { byte a = ((byte*)r.Buf)[y * r.Pitch + x]; int i = (y * bw + x) * 4; outPx[i] = outPx[i + 1] = outPx[i + 2] = outPx[i + 3] = a; }
                return outPx;
            }
            var a8 = new byte[bw * bh];
            if (r.Mode == FT.FT_PIXEL_MODE_GRAY)
            {
                for (int y = 0; y < Math.Min(bh, r.H); y++)
                    new ReadOnlySpan<byte>((byte*)r.Buf + y * r.Pitch, Math.Min(bw, r.W)).CopyTo(a8.AsSpan(y * bw));
            }
            else if (r.Mode == FT.FT_PIXEL_MODE_MONO)
            {
                for (int y = 0; y < Math.Min(bh, r.H); y++) for (int x = 0; x < Math.Min(bw, r.W); x++)
                    a8[y * bw + x] = (((byte*)r.Buf)[y * r.Pitch + (x >> 3)] & (0x80 >> (x & 7))) != 0 ? (byte)255 : (byte)0;
            }
            else if (r.Mode == FT.FT_PIXEL_MODE_BGRA) // color glyph requested as monochrome: use its alpha
            {
                var tmp = new byte[bw * bh * 4];
                ResampleBgra(r, tmp, bw, bh);
                for (int i = 0; i < bw * bh; i++) a8[i] = tmp[i * 4 + 3];
            }
            return a8;
        }
    }

    /// <summary>Area-average resample of a premultiplied BGRA bitmap into dst (dw × dh).</summary>
    static void ResampleBgra((int Left, int Top, int W, int H, int Pitch, nint Buf, byte Mode, float Scale) r, byte[] dst, int dw, int dh)
    {
        byte* src = (byte*)r.Buf;
        float sx = (float)r.W / dw, sy = (float)r.H / dh;
        for (int y = 0; y < dh; y++)
        {
            int y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, Math.Min(r.H, (int)((y + 1) * sy)));
            for (int x = 0; x < dw; x++)
            {
                int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, Math.Min(r.W, (int)((x + 1) * sx)));
                int b = 0, g = 0, rr = 0, a = 0, n = 0;
                for (int yy = y0; yy < y1 && yy < r.H; yy++)
                    for (int xx = x0; xx < x1 && xx < r.W; xx++)
                    {
                        byte* q = src + yy * r.Pitch + xx * 4;
                        b += q[0]; g += q[1]; rr += q[2]; a += q[3]; n++;
                    }
                if (n == 0) continue;
                int i = (y * dw + x) * 4;
                dst[i] = (byte)(b / n); dst[i + 1] = (byte)(g / n); dst[i + 2] = (byte)(rr / n); dst[i + 3] = (byte)(a / n);
            }
        }
    }

    static int CodePointAt(string s, int i)
    {
        char c = s[i];
        if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) return char.ConvertToUtf32(c, s[i + 1]);
        return char.IsSurrogate(c) ? 0xFFFD : c;
    }

    /// <summary>Releases FreeType faces, fontconfig font sets and HarfBuzz objects, and deletes the temp files written by <see cref="AddFonts"/>.
    /// Resolved FontIds are invalid afterwards.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (int id in _byFile.Values)
            {
                var f = _faces[id];
                if (f.SortedSet != 0) Fc.FcFontSetDestroy(f.SortedSet);
                if (f.HbFont != 0) { HarfBuzz.font_destroy(f.HbFont); HarfBuzz.face_destroy(f.HbFace); HarfBuzz.blob_destroy(f.HbBlob); }
                FT.FT_Done_Face(f.Ptr);
            }
            if (_hbBuffer != 0) { HarfBuzz.buffer_destroy(_hbBuffer); _hbBuffer = 0; }
            _faces.Clear();
            FT.FT_Done_FreeType(_ft);
            foreach (var t in _tempFiles) { try { File.Delete(t); } catch (IOException) { } }
            if (_tempDir is not null) { try { Directory.Delete(_tempDir); } catch (IOException) { } }
        }
    }
}

