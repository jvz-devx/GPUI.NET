using System.Runtime.Versioning;
using Gpx.Platform.Linux.Text;
using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// Text frames on the stock headless text system (one glyph per grapheme, fixed advances, so every host shapes the same
/// thing): a 10,000-line scroll view, multi-run lines, more distinct glyphs than the atlas keeps warm, and a 10,000-row
/// UniformList. The real-* rows shape and rasterize with FreeType and HarfBuzz directly; their checksums depend on the
/// installed fonts, so compare them only between runs on the same machine.
/// </summary>
static class TextSuite
{
    static readonly Size WindowSize = new(1280, 720);
    static string[]? s_lines;
    static string[] Lines => s_lines ??= MakeLines(10_000);

    static string[] MakeLines(int count)
    {
        var lines = new string[count];
        for (int i = 0; i < count; i++) lines[i] = Sample.Latin(i, 60);
        return lines;
    }

    public static IEnumerable<Scenario> Scenarios()
    {
        yield return new Scenario("text", "scroll-10k-lines-wheel", () =>
        {
            var stage = Stage.Open(WindowSize, static (_, _, _) => LogView(null));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 1000, "glyphs of the visible lines");
            var cx = stage.Cx;
            var centre = new Point(640, 360);
            // 18 px lines, 54 px per wheel step, turning round well before either end so every step moves the content.
            float position = 0; int direction = 1;
            return stage.Run(() =>
            {
                if (position + direction * 54 is < 0 or > 150_000) direction = -direction;
                position += direction * 54;
                cx.SimulateScroll(centre, new Point(0, -direction * 54));
            });
        }, divisor: 5);

        yield return new Scenario("text", "clipped-10k-lines-full-frame", () =>
        {
            var handle = new ScrollHandle();
            var stage = Stage.Open(WindowSize, (_, _, _) => LogView(handle));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 1000, "glyphs of the visible lines");
            int step = 0;
            Action<App> move = _ => { handle.Offset = new Point(0, -(++step * 54 % 150_000)); stage.Window.Refresh(); };
            return stage.Run(() => stage.Update(move));
        }, divisor: 5);

        yield return new Scenario("text", "multi-run-120-lines-paint", () =>
        {
            var (lines, runs) = MultiRun(120);
            var stage = Stage.Open(WindowSize, (_, _, _) => MultiRunView(lines, runs));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 5000, "multi-run glyphs");
            return stage.Run(stage.RefreshPaint);
        });

        yield return new Scenario("text", "multi-run-120-lines-full-frame", () =>
        {
            var (lines, runs) = MultiRun(120);
            var stage = Stage.Open(WindowSize, (_, _, _) => MultiRunView(lines, runs));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 5000, "multi-run glyphs");
            return stage.Run(stage.Refresh);
        });

        // 1,600 distinct glyphs on screen: past the 1,024 entries the atlas holds strongly, so the rest live through the scene.
        yield return new Scenario("text", "atlas-1600-glyphs-paint", () =>
        {
            string[] page = GlyphPage(0x4E00, 1600);
            var stage = Stage.Open(WindowSize, (_, _, _) => GlyphView(page, Rgba.Black));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 1600, "distinct glyph sprites");
            return stage.Run(stage.RefreshPaint, detail: () => AtlasCounters(stage));
        });

        // Two pages of 1,600 glyphs shown in turn: every frame asks the atlas for 1,600 glyphs the last frame did not use.
        // The checksum is the second page. The headless text system draws every glyph as the same box, so the pages differ
        // in colour to make the swap visible to the checksum.
        yield return new Scenario("text", "atlas-1600-glyphs-swap", () =>
        {
            string[] even = GlyphPage(0x4E00, 1600), odd = GlyphPage(0x5600, 1600);
            var blue = Rgba.FromRgb(0x2f6feb);
            var stage = Stage.Open(WindowSize, (view, _, _) => (view.Tick & 1) == 0 ? GlyphView(even, Rgba.Black) : GlyphView(odd, blue));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 1600, "distinct glyph sprites");
            return stage.Run(stage.NotifyRoot, canonicalSteps: 1, detail: () => AtlasCounters(stage));
        });

        yield return new Scenario("text", "uniform-list-10k-scroll", () =>
        {
            var handle = new UniformListScrollHandle();
            var stage = Stage.Open(WindowSize, (_, _, _) => ListView(handle));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 300, "glyphs of the visible rows");
            float position = 0; int direction = 1;
            Action<App> move = _ =>
            {
                if (position + direction * 37 is < 0 or > 200_000) direction = -direction;
                position += direction * 37;
                handle.Offset = new Point(0, -position);
            };
            return stage.Run(() => stage.Update(move), detail: () => $"visible={handle.VisibleRange.Start}..{handle.VisibleRange.End}");
        });

        yield return new Scenario("text", "uniform-list-10k-jump", () =>
        {
            var handle = new UniformListScrollHandle();
            var stage = Stage.Open(WindowSize, (_, _, _) => ListView(handle));
            Expect.AtLeast(stage.Scene.MonochromeSprites.Count, 300, "glyphs of the visible rows");
            int step = 0;
            Action<App> jump = _ => handle.ScrollToItem(++step * 7919 % 10_000, ScrollStrategy.Center);
            return stage.Run(() => stage.Update(jump), detail: () => $"visible={handle.VisibleRange.Start}..{handle.VisibleRange.End}");
        });

        yield return new Scenario("text", "real-shape-64-lines-cold", static () => OperatingSystem.IsLinux() ? RealText.ShapeCold() : throw NotLinux());
        yield return new Scenario("text", "real-shape-64-lines-cached", static () => OperatingSystem.IsLinux() ? RealText.ShapeCached() : throw NotLinux());
        yield return new Scenario("text", "real-rasterize-190-glyphs", static () => OperatingSystem.IsLinux() ? RealText.Rasterize() : throw NotLinux());
    }

    static SkipException NotLinux() => new("real text shaping needs the Linux text system");

    static string AtlasCounters(Stage stage)
    {
        var atlas = stage.Cx.PlatformWindow(stage.Window).Atlas;
        return $"tiles={atlas.TileCount} builds={atlas.BuildCount}";
    }

    /// <summary>10,000 one-line children in a vertical scroll container; the window clips all but about 40 of them.</summary>
    static IIntoElement LogView(ScrollHandle? handle)
    {
        string[] lines = Lines;
        var children = new IIntoElement[lines.Length];
        for (int i = 0; i < lines.Length; i++) children[i] = Div().H(18).FlexShrink0().Child(lines[i]);
        var view = Div().Id("log").SizeFull().Flex().FlexCol().OverflowYScroll().TextSize(13);
        if (handle is not null) view.TrackScroll(handle);
        return view.Children(children);
    }

    /// <summary>Lines of 90 characters split into six runs that differ in colour, weight, style, underline and background.</summary>
    static (string[] Lines, TextRun[][] Runs) MultiRun(int count)
    {
        var lines = new string[count];
        var runs = new TextRun[count][];
        var regular = new Font(Font.SystemUi);
        var bold = new Font(Font.SystemUi, FontWeight.Bold);
        var italic = new Font(Font.SystemUi, FontWeight.Normal, FontStyle.Italic);
        for (int i = 0; i < count; i++)
        {
            lines[i] = Sample.Latin(i + 20_000, 90);
            runs[i] =
            [
                new TextRun(15, regular, Sample.Color(i)),
                new TextRun(15, bold, Sample.Color(i + 1)),
                new TextRun(15, italic, Sample.Color(i + 2), Underline: new UnderlineStyle(1)),
                new TextRun(15, regular, Rgba.Black, BackgroundColor: Sample.Color(i + 3, 0.3f)),
                new TextRun(15, bold, Sample.Color(i + 4), Underline: new UnderlineStyle(2, Sample.Color(i + 5), Wavy: true)),
                new TextRun(15, regular, Sample.Color(i + 6)),
            ];
        }
        return (lines, runs);
    }

    static IIntoElement MultiRunView(string[] lines, TextRun[][] runs)
    {
        // Two columns of 60 lines, 12 px tall each, so all 120 lines are inside the window.
        var left = Div().Flex().FlexCol().W(640);
        var right = Div().Flex().FlexCol().W(640);
        for (int i = 0; i < lines.Length; i++)
            (i % 2 == 0 ? left : right).Child(Div().H(12).FlexShrink0().Child(Text(lines[i]).WithRuns(runs[i])));
        return Div().Flex().SizeFull().TextSize(10).Child(left).Child(right);
    }

    /// <summary>count consecutive code points from start, 100 per line. The headless text system maps each to its own glyph.</summary>
    static string[] GlyphPage(int start, int count)
    {
        var page = new string[count / 100];
        for (int line = 0; line < page.Length; line++)
            page[line] = string.Create(100, start + line * 100, static (span, first) => { for (int i = 0; i < span.Length; i++) span[i] = (char)(first + i); });
        return page;
    }

    static IIntoElement GlyphView(string[] page, Rgba color)
    {
        var view = Div().Flex().FlexCol().SizeFull().TextSize(16).TextColor(color);
        foreach (string line in page) view.Child(Div().H(22).FlexShrink0().Child(line));
        return view;
    }

    static readonly string[] Users = Sample.Labels("user", 1000);
    static readonly string[] RowLabels = Sample.Labels("Row ", 10_000);

    static IIntoElement ListView(UniformListScrollHandle handle) =>
        Div().SizeFull().TextSize(13).Child(UniformList("rows", 10_000, static (range, _, _) =>
        {
            var rows = new Div[range.End - range.Start];
            for (int i = range.Start; i < range.End; i++)
                rows[i - range.Start] = Div().Flex().H(22).Px(6).Bg(i % 2 == 0 ? Rgba.FromRgb(0xf2f2f7) : Rgba.White)
                    .Child(Div().W(80).Child(Users[i % Users.Length]))
                    .Child(Div().W(200).Child(RowLabels[i]))
                    .Child(Div().Child(i % 3 == 0 ? "active" : "idle"));
            return rows;
        }).TrackScroll(handle).SizeFull());
}

/// <summary>FreeType, fontconfig and HarfBuzz through the Linux platform text system, with no window.</summary>
[SupportedOSPlatform("linux")]
sealed class RealText
{
    readonly LinuxTextSystem _platform;
    readonly FontId _font;
    readonly string[] _lines = new string[64];
    /// <summary>Last result of a step, held so the work is not dead code.</summary>
    object? _keep;

    delegate void Hash(ref Fnv64 h);

    RealText()
    {
        try { _platform = new LinuxTextSystem(); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or PlatformNotSupportedException or TypeInitializationException)
        {
            throw new SkipException("LinuxTextSystem did not start: " + e.Message);
        }
        _font = _platform.ResolveFont(new Font("DejaVu Sans"));
        for (int i = 0; i < _lines.Length; i++) _lines[i] = Sample.Latin(i + 40_000, 80);
    }

    /// <summary>HarfBuzz shaping of 64 lines of 80 characters with no cache in front of it.</summary>
    public static ScenarioRun ShapeCold()
    {
        var real = new RealText();
        var runs = new FontRun[1];
        return real.Run(() =>
        {
            foreach (string line in real._lines)
            {
                runs[0] = new FontRun(line.Length, real._font);
                real._keep = real._platform.LayoutLine(line, 14, runs);
            }
        }, (ref Fnv64 h) =>
        {
            foreach (string line in real._lines)
            {
                runs[0] = new FontRun(line.Length, real._font);
                Add(ref h, real._platform.LayoutLine(line, 14, runs));
            }
        });
    }

    /// <summary>The same 64 lines through TextSystem.ShapeLine, whose line cache answers after the first step.</summary>
    public static ScenarioRun ShapeCached()
    {
        var real = new RealText();
        var text = new TextSystem(real._platform);
        var font = new Font("DejaVu Sans");
        var runs = new TextRun[1];
        return real.Run(() =>
        {
            foreach (string line in real._lines)
            {
                runs[0] = new TextRun(line.Length, font, Rgba.Black);
                real._keep = text.ShapeLine(line, 14, runs);
            }
            text.FinishFrame();
        }, (ref Fnv64 h) =>
        {
            foreach (string line in real._lines)
            {
                runs[0] = new TextRun(line.Length, font, Rgba.Black);
                Add(ref h, text.ShapeLine(line, 14, runs).Layout);
            }
        });
    }

    /// <summary>FreeType bitmaps of printable ASCII at 14 and 28 px: 95 x 2 glyphs per step.</summary>
    public static ScenarioRun Rasterize()
    {
        var real = new RealText();
        var glyphs = new List<RenderGlyphParams>();
        foreach (float size in (float[])[14, 28])
            for (int c = 0x21; c < 0x80; c++)
                if (real._platform.GlyphForChar(real._font, c) is { } glyph) glyphs.Add(new RenderGlyphParams(real._font, glyph, size, 0, 0, 1, false));
        if (glyphs.Count < 180) { real._platform.Dispose(); throw new ScenarioShapeException($"the font covers {glyphs.Count} of 190 glyphs"); }
        var all = glyphs.ToArray();
        return real.Run(() =>
        {
            for (int i = 0; i < all.Length; i++)
            {
                var bounds = real._platform.GlyphRasterBounds(in all[i]);
                real._keep = real._platform.RasterizeGlyph(in all[i], bounds);
            }
        }, (ref Fnv64 h) =>
        {
            for (int i = 0; i < all.Length; i++)
            {
                var bounds = real._platform.GlyphRasterBounds(in all[i]);
                h.Add(bounds.X); h.Add(bounds.Y); h.Add(bounds.Width); h.Add(bounds.Height);
                h.Add(real._platform.RasterizeGlyph(in all[i], bounds));
            }
        });
    }

    ScenarioRun Run(Action step, Hash hash) => new()
    {
        Step = step,
        CanonicalSteps = 1,
        Checksum = () => { var h = Fnv64.New(); hash(ref h); return h.Value; },
        Detail = () => { var (family, style, path, _, _) = _platform.Describe(_font); return $"font=\"{family} {style}\" file={System.IO.Path.GetFileName(path)} {_platform.ShapingEngine}"; },
        Cleanup = () => { GC.KeepAlive(_keep); _platform.Dispose(); },
    };

    static void Add(ref Fnv64 h, LineLayout layout)
    {
        h.Add(layout.Width); h.Add(layout.Runs.Length);
        foreach (var run in layout.Runs)
        {
            h.Add(run.Glyphs.Length);
            foreach (var glyph in run.Glyphs) { h.Add(glyph.Id.Value); h.Add(glyph.Position); h.Add(glyph.Index); }
        }
    }
}
