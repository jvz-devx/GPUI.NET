using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Text;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

/// <summary>Bidi (UAX #9 subset, agent L2): algorithm tests (any OS), shaped-line visual order + caret/hit-test mapping + mirroring
/// on the host's fonts (Linux, both shaping engines when HarfBuzz is loaded), and a cross-check against FriBidi when
/// libfribidi.so.0 or the GPX_FRIBIDI_LIB override is loadable (test oracle only; the backend never loads it).</summary>
static class BidiTests
{
    // Logical: a b c ␠ س ل ا م ␠ 1 2 3 ␠ x y z  (LTR paragraph: Arabic word + a number that W2 turns into AN).
    internal const string Mixed = "abc سلام 123 xyz";
    // Logical: ש ל ו ם ␠ ( a b c ) ␠ 4 2 !     (RTL paragraph: brackets around Latin resolve RTL by N0 and are mirrored).
    internal const string Brackets = "שלום (abc) 42!";

    public static void Register(TestRegistry t)
    {
        t.Group("bidi", Portable);
        if (!OperatingSystem.IsLinux()) { t.Skip("bidi/shaped/*", "Linux only"); t.Skip("bidi/oracle/*", "Linux only"); return; }
        t.Group("bidi", Linux);
    }

    static void Portable(TestRegistry t)
    {
        t.Test("classes", () =>
        {
            Assert.Equal(BidiClass.L, UnicodeBidi.ClassOf('a')); Assert.Equal(BidiClass.R, UnicodeBidi.ClassOf('ש'));
            Assert.Equal(BidiClass.AL, UnicodeBidi.ClassOf('س')); Assert.Equal(BidiClass.EN, UnicodeBidi.ClassOf('7'));
            Assert.Equal(BidiClass.AN, UnicodeBidi.ClassOf(0x0663)); Assert.Equal(BidiClass.EN, UnicodeBidi.ClassOf(0x06F3));
            Assert.Equal(BidiClass.CS, UnicodeBidi.ClassOf(',')); Assert.Equal(BidiClass.ES, UnicodeBidi.ClassOf('+'));
            Assert.Equal(BidiClass.ET, UnicodeBidi.ClassOf('$')); Assert.Equal(BidiClass.ET, UnicodeBidi.ClassOf(0x20AC));
            Assert.Equal(BidiClass.WS, UnicodeBidi.ClassOf(' ')); Assert.Equal(BidiClass.ON, UnicodeBidi.ClassOf('('));
            Assert.Equal(BidiClass.NSM, UnicodeBidi.ClassOf(0x064E)); Assert.Equal(BidiClass.BN, UnicodeBidi.ClassOf(0x200D));
            Assert.Equal(BidiClass.S, UnicodeBidi.ClassOf('\t')); Assert.Equal(BidiClass.L, UnicodeBidi.ClassOf('中'));
        });
        t.Test("paragraph level from first strong (P2/P3)", () =>
        {
            Assert.Equal(0, UnicodeBidi.Resolve("abc שלום").ParagraphLevel);
            Assert.Equal(1, UnicodeBidi.Resolve("123 שלום abc").ParagraphLevel, "digits are not strong");
            Assert.Equal(0, UnicodeBidi.Resolve("123 !").ParagraphLevel, "no strong → 0");
            Assert.Equal(1, UnicodeBidi.Resolve("abc", 1).ParagraphLevel, "caller override");
        });
        t.Test("arabic + latin + digits: levels and visual order", () =>
        {
            var p = UnicodeBidi.Resolve(Mixed);
            Assert.SequenceEqual(new byte[] { 0, 0, 0, 0, 1, 1, 1, 1, 1, 2, 2, 2, 0, 0, 0, 0 }, p.Levels, "levels");
            // Visual: 'abc ' then the RTL block reversed (the number keeps its LTR order inside it), then ' xyz'.
            Assert.SequenceEqual(new[] { 0, 1, 2, 3, 9, 10, 11, 8, 7, 6, 5, 4, 12, 13, 14, 15 }, p.VisualOrder(), "visual order");
            Assert.Equal("abc 123 مالس xyz", p.VisualString());
        });
        t.Test("hebrew paragraph: N0 brackets, W7 digits, mirroring (L4)", () =>
        {
            var p = UnicodeBidi.Resolve(Brackets);
            Assert.SequenceEqual(new byte[] { 1, 1, 1, 1, 1, 1, 2, 2, 2, 1, 1, 2, 2, 1 }, p.Levels, "levels");
            Assert.Equal("!42 (abc) םולש", p.VisualString(), "brackets mirrored at odd level");
        });
        t.Test("numbers: separators W4, terminators W5, arabic-indic AN", () =>
        {
            var p = UnicodeBidi.Resolve("שלום 1,234.50$ ok");
            // 1,234.50$ is one EN number at level 2 inside the RTL paragraph; 'ok' is L at level 2.
            Assert.SequenceEqual(new byte[] { 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 1, 2, 2 }, p.Levels, "levels");
            var a = UnicodeBidi.Resolve("abc ١٢٣");
            Assert.SequenceEqual(new byte[] { 0, 0, 0, 0, 2, 2, 2 }, a.Levels, "AN at level 2 in an LTR paragraph");
        });
        t.Test("L1: trailing whitespace and tabs take the paragraph level", () =>
        {
            var p = UnicodeBidi.Resolve("abc שלום  ");
            Assert.Equal(0, (int)p.Levels[^1]); Assert.Equal(0, (int)p.Levels[^2]);
            var q = UnicodeBidi.Resolve("שלום abc\tdef ");
            Assert.Equal(1, (int)q.Levels[8], "tab → paragraph level"); Assert.Equal(1, (int)q.Levels[^1]);
        });
        t.Test("pure LTR skips bidi", () =>
        {
            Assert.False(UnicodeBidi.MayNeedBidi("Hello, world 123 (ok) 中文 😀"));
            Assert.True(UnicodeBidi.MayNeedBidi("Hello سلام"));
            Assert.True(UnicodeBidi.Resolve("Hello, world").IsPureLtr);
        });
        t.Test("L2 reorder by levels", () =>
        {
            Assert.SequenceEqual(new[] { 0, 3, 2, 1, 4 }, UnicodeBidi.ReorderByLevels(new[] { 0, 1, 1, 1, 0 }));
            Assert.SequenceEqual(new[] { 3, 1, 2, 0 }, UnicodeBidi.ReorderByLevels(new[] { 1, 2, 2, 1 }));
        });
    }

    static LinuxTextSystem? s_ts;
    [SupportedOSPlatform("linux")]
    static LinuxTextSystem Ts => s_ts ??= new LinuxTextSystem();

    /// <summary>Runs body once per available shaping engine (simple always; HarfBuzz when loaded), restoring GPX_SHAPING.</summary>
    [SupportedOSPlatform("linux")]
    static void PerEngine(Action<string> body)
    {
        var old = Environment.GetEnvironmentVariable("GPX_SHAPING");
        try
        {
            Environment.SetEnvironmentVariable("GPX_SHAPING", "simple");
            body("simple");
            Environment.SetEnvironmentVariable("GPX_SHAPING", old);
            if (Ts.ShapingEngine.StartsWith("harfbuzz")) body(Ts.ShapingEngine);
        }
        finally { Environment.SetEnvironmentVariable("GPX_SHAPING", old); }
    }

    [SupportedOSPlatform("linux")]
    static (LineLayout Layout, BidiLine Line) Shape(string text, float size = 20)
    {
        var f = Ts.ResolveFont(new Font("DejaVu Sans"));
        var l = Ts.LayoutLine(text, size, [new FontRun(text.Length, f)]);
        return (l, LinuxTextSystem.GetBidiLine(l) ?? throw new AssertionException("no BidiLine recorded"));
    }

    [SupportedOSPlatform("linux")]
    static void Linux(TestRegistry t)
    {
        t.Test("shaped/visual order of clusters matches the algorithm", () => PerEngine(engine =>
        {
            foreach (var text in new[] { Mixed, Brackets, "abc", "שלום", "مرحبا بالعالم 2026" })
            {
                var (layout, line) = Shape(text);
                var starts = line.Clusters.Select(c => c.Start).ToHashSet();
                var expected = UnicodeBidi.Resolve(text).VisualOrder().Where(starts.Contains).ToArray();
                var actual = line.VisualClusterStarts();
                Report.Add($"bidi.visual_clusters.{engine.Split(' ')[0]}.{text}", string.Join(",", actual));
                Assert.SequenceEqual(expected, actual, $"{engine}: '{text}'");
                Assert.Near(layout.Width, line.Width, 0.01f);
                // Every glyph sits inside (or at the edge of) its cluster's extent: glyph positions and the caret map agree.
                foreach (var g in layout.Runs.SelectMany(r => r.Glyphs))
                {
                    var c = line.Clusters.First(c => g.Index >= c.Start && g.Index < c.End);
                    Assert.True(g.Position.X >= c.X0 - 4 && g.Position.X <= c.X1 + 4, $"{engine} '{text}': glyph of {g.Index} at {g.Position.X} outside [{c.X0},{c.X1}]");
                }
            }
        }));
        t.Test("shaped/caret x for index: RTL decreases, LTR and digits increase", () => PerEngine(engine =>
        {
            var (_, line) = Shape(Mixed);
            var xs = Enumerable.Range(0, Mixed.Length + 1).Select(line.XForIndex).ToArray();
            Report.Add($"bidi.caret_x.{engine.Split(' ')[0]}", string.Join(",", xs.Select(x => x.ToString("F1"))));
            foreach (var x in xs) Assert.True(x >= -0.01f && x <= line.Width + 0.01f, $"caret {x} outside line");
            for (int i = 0; i < 3; i++) Assert.True(xs[i] < xs[i + 1], $"{engine}: LTR 'abc' caret {i}");
            for (int i = 4; i < 8; i++) Assert.True(xs[i] > xs[i + 1], $"{engine}: RTL Arabic caret {i}: {xs[i]} !> {xs[i + 1]}");
            for (int i = 9; i < 11; i++) Assert.True(xs[i] < xs[i + 1], $"{engine}: digits caret {i}");
            Assert.True(xs[4] > xs[9], "the Arabic word's leading edge is to the right of the number");
            Assert.True(xs[13] < xs[14], "xyz LTR");
        }));
        t.Test("shaped/hit test: closest index round-trips and halves pick the nearer edge", () => PerEngine(engine =>
        {
            foreach (var text in new[] { Mixed, Brackets })
            {
                var (_, line) = Shape(text);
                for (int i = 0; i <= text.Length; i++)
                {
                    float x = line.XForIndex(i);
                    int j = line.ClosestIndexForX(x);
                    Assert.Near(x, line.XForIndex(j), 0.01f, $"{engine} '{text}': index {i} (x {x}) → {j} (x {line.XForIndex(j)})");
                }
                foreach (var c in line.Clusters.Where(c => c.End - c.Start == 1 && c.X1 - c.X0 > 2))
                {
                    float w = c.X1 - c.X0;
                    Assert.Equal(c.Start, line.IndexForX(c.X0 + w / 2), $"{engine}: IndexForX inside cluster {c.Start}");
                    Assert.Equal(c.Rtl ? c.End : c.Start, line.ClosestIndexForX(c.X0 + w * 0.25f), $"{engine}: left quarter of {c.Start} ({(c.Rtl ? "rtl" : "ltr")})");
                    Assert.Equal(c.Rtl ? c.Start : c.End, line.ClosestIndexForX(c.X0 + w * 0.75f), $"{engine}: right quarter of {c.Start}");
                }
                Assert.Null(line.IndexForX(-1)); Assert.Null(line.IndexForX(line.Width + 1));
                // Clicks beyond the ends: LTR paragraph 'abc…xyz' → 0 / Length; RTL paragraph: left end is the trailing edge of '!'.
                if (text == Mixed) { Assert.Equal(0, line.ClosestIndexForX(-5)); Assert.Equal(text.Length, line.ClosestIndexForX(line.Width + 5)); }
                else { Assert.Equal(text.Length, line.ClosestIndexForX(-5)); Assert.Equal(0, line.ClosestIndexForX(line.Width + 5)); }
            }
        }));
        t.Test("shaped/mirrored brackets in an RTL run", () => PerEngine(engine =>
        {
            var (layout, _) = Shape(Brackets);
            var f = Ts.ResolveFont(new Font("DejaVu Sans"));
            var glyphs = layout.Runs.SelectMany(r => r.Glyphs).ToArray();
            var open = glyphs.Single(g => g.Index == 5); var close = glyphs.Single(g => g.Index == 9);
            Assert.Equal(Ts.GlyphForChar(f, ')')!.Value, open.Id, $"{engine}: '(' at level 1 draws ')'");
            Assert.Equal(Ts.GlyphForChar(f, '(')!.Value, close.Id, $"{engine}: ')' at level 1 draws '('");
            Assert.True(close.Position.X < open.Position.X, "logical ')' is visually left of logical '('");
            var (ltr, _) = Shape("abc (x) שלום");
            var o2 = ltr.Runs.SelectMany(r => r.Glyphs).Single(g => g.Index == 4);
            Assert.Equal(Ts.GlyphForChar(f, '(')!.Value, o2.Id, "LTR-level bracket is not mirrored");
        }));
        t.Test("oracle/fribidi agrees", () =>
        {
            var lib = Environment.GetEnvironmentVariable("GPX_FRIBIDI_LIB") is { Length: > 0 } path ? path : "libfribidi.so.0";
            if (!FriBidi.TryLoad(lib)) throw new TestSkippedException("FriBidi oracle library not loadable: " + lib);
            // Alphabet limited to characters whose Bidi_Class the subset table models exactly (no explicit marks, no NSM: fribidi's
            // log2vis also reorders NSMs, which this subset leaves to the shaper).
            string[] alphabet = ["a", "b", "Z", "ש", "ל", "ס", "ل", "م", "1", "2", "9", "٣", "٤", "۵", " ", " ", ",", ".", ":", "/", "+", "-", "$", "%", "#", "(", ")", "[", "]", "{", "}", "!", "?", "\"", "<", ">", "\t", "€"];
            var rnd = new Random(20261206);
            var cases = new List<string> { Mixed, Brackets, "שלום 1,234.50$ ok", "abc ١٢٣", "a (b ש) c", "ש (a ל) b", "1+2=3 ש", "(ש)", "a)b(c ש", "100% שלום", "-5 ש", "ש -5" };
            for (int k = 0; k < 400; k++)
            {
                int n = rnd.Next(1, 25);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++) sb.Append(alphabet[rnd.Next(alphabet.Length)]);
                cases.Add(sb.ToString());
            }
            int mismatches = 0; string? first = null;
            foreach (var s in cases)
            {
                var mine = UnicodeBidi.Resolve(s);
                var (lv, v2l, par) = FriBidi.Run(s);
                var myLv = mine.Levels.Select(x => (int)x).ToArray();
                bool ok = myLv.SequenceEqual(lv) && mine.VisualOrder().SequenceEqual(v2l) && mine.ParagraphLevel == par;
                if (!ok) { mismatches++; first ??= $"'{s}' mine [{string.Join(",", myLv)}] fribidi [{string.Join(",", lv)}]; visual mine [{string.Join(",", mine.VisualOrder())}] fribidi [{string.Join(",", v2l)}]"; }
            }
            Report.Add("bidi.oracle", $"fribidi {FriBidi.Version} ({lib}): {cases.Count - mismatches}/{cases.Count} lines identical (levels + visual order + paragraph level)");
            Assert.True(mismatches == 0, $"{mismatches} of {cases.Count} differ; first: {first}");
        });
    }
}

/// <summary>Test oracle: FriBidi's fribidi_log2vis. Never used by the backend.</summary>
static unsafe class FriBidi
{
    static nint s_lib;
    static delegate* unmanaged<uint*, int, uint*, uint*, int*, int*, sbyte*, sbyte> s_log2vis;
    public static string Version = "?";
    public static bool TryLoad(string path)
    {
        if (s_lib != 0) return true;
        if (!NativeLibrary.TryLoad(path, out var library)) return false;
        if (!NativeLibrary.TryGetExport(library, "fribidi_log2vis", out var f))
        {
            NativeLibrary.Free(library);
            throw new AssertionException($"FriBidi oracle library {path} is missing fribidi_log2vis");
        }
        s_log2vis = (delegate* unmanaged<uint*, int, uint*, uint*, int*, int*, sbyte*, sbyte>)f;
        if (NativeLibrary.TryGetExport(library, "fribidi_version_info", out var vi)) Version = (Marshal.PtrToStringUTF8(*(nint*)vi) ?? "?").Split('\n')[0];
        s_lib = library;
        return true;
    }
    /// <summary>Levels per UTF-16 unit, visual order as UTF-16 start indices, resolved paragraph level.</summary>
    public static (int[] Levels, int[] VisualToLogical, int Paragraph) Run(string s)
    {
        var cps = new List<uint>(); var starts = new List<int>();
        for (int i = 0; i < s.Length; i++) { starts.Add(i); int cp = UnicodeBidi.CodePointAt(s, i); cps.Add((uint)cp); if (cp > 0xFFFF) i++; }
        int n = cps.Count;
        var str = cps.ToArray(); var vis = new uint[n + 1]; var l2v = new int[n]; var v2l = new int[n]; var lv = new sbyte[n];
        uint par = 0x40; // FRIBIDI_PAR_ON: first strong decides
        fixed (uint* ps = str) fixed (uint* pv = vis) fixed (int* pl = l2v) fixed (int* pr = v2l) fixed (sbyte* pe = lv)
            if (s_log2vis(ps, n, &par, pv, pl, pr, pe) == 0) throw new InvalidOperationException("fribidi_log2vis failed");
        var levels = new int[s.Length];
        for (int k = 0; k < n; k++) { levels[starts[k]] = lv[k]; if (cps[k] > 0xFFFF) levels[starts[k] + 1] = lv[k]; }
        return (levels, v2l.Select(k => starts[k]).ToArray(), (par & 1) == 1 ? 1 : 0);
    }
}
