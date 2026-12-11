using System.Globalization;
using System.Text;
using System.Text.Json;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Layout conformance against Chromium, in the manner of Taffy's fixtures. LayoutConformance/generate.mjs writes flexbox and grid
// trees with the boxes headless Chromium gives them (regenerating needs Chromium; this test does not). Each test lays one set out
// with LayoutEngine and compares every box. Cases that fail today are listed in LayoutConformance/known-failures.txt with the
// finding they belong to; the list only shrinks: an unlisted failure fails the test, and so does a listed case that now passes.
static class LayoutConformanceTests
{
    const string Folder = "tests/Gpx.Core.Tests/LayoutConformance";

    // Chromium snaps lengths to 1/64 px (LayoutUnit) at every step while LayoutEngine works in floats; Chromium's boxes are written
    // to 0.001 px and Gpx's edges are rounded to 1/64 px (scale 64). On the matching cases the largest difference is 1/64 px; the
    // tolerance allows a few such steps and still catches every pixel-sized divergence.
    const float Tolerance = 0.1f;
    const float Scale = 64;

    public static void Register(TestRegistry t) => t.Group("layout conformance", t =>
    {
        t.Test("hand-written flexbox, absolute and grid cases match Chromium, except the listed known failures", () => Check("hand"));
        t.Test("random flexbox trees match Chromium, except the listed known failures", () => Check("flex"));
        t.Test("random grids match Chromium, except the listed known failures", () => Check("grid"));
    });

    static void Check(string set)
    {
        // GPX_LAYOUT_CONFORMANCE_REPORT=1 prints every case's largest difference, to review a regenerated corpus.
        bool report = Environment.GetEnvironmentVariable("GPX_LAYOUT_CONFORMANCE_REPORT") == "1";
        var known = KnownFailures().Where(k => k.Key.StartsWith(set + "/", StringComparison.Ordinal)).ToDictionary();
        using var doc = JsonDocument.Parse(File.ReadAllText(TestFiles.Find($"{Folder}/{set}.json")));
        var unexpected = new List<string>();
        var fixedNow = new List<string>();
        int cases = 0, passing = 0;
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases++;
            string id = set + "/" + c.GetProperty("name").GetString();
            var (largest, diff) = Compare(c.GetProperty("tree"), c.GetProperty("boxes"));
            if (report) Console.WriteLine($"conformance-report\t{id}\t{largest.ToString("0.###", CultureInfo.InvariantCulture)}\t{diff}");
            if (diff is null) passing++;
            if (diff is not null && !known.ContainsKey(id)) unexpected.Add($"{id}: {diff}");
            if (diff is null && known.TryGetValue(id, out var finding)) fixedNow.Add($"{id} ({finding})");
        }
        Console.WriteLine($"layout conformance {set}: {passing}/{cases} cases match Chromium ({known.Count} listed as known failures)");
        var message = new StringBuilder();
        if (unexpected.Count > 0)
            message.Append($"{unexpected.Count} case(s) differ from Chromium and are not in known-failures.txt:\n  ").AppendJoin("\n  ", unexpected.Take(40)).Append('\n');
        if (fixedNow.Count > 0)
            message.Append($"{fixedNow.Count} known failure(s) now match Chromium; remove them from known-failures.txt:\n  ").AppendJoin("\n  ", fixedNow).Append('\n');
        Assert.True(message.Length == 0, message.ToString());
    }

    /// <summary>Case id ("set/name") to the finding it is listed under. Lines: "F&lt;n&gt; set/name", # starts a comment.</summary>
    static Dictionary<string, string> KnownFailures()
    {
        var map = new Dictionary<string, string>();
        foreach (var raw in File.ReadAllLines(TestFiles.Find($"{Folder}/known-failures.txt")))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int space = line.IndexOf(' ');
            Assert.True(space > 0, $"known-failures.txt: '{raw}' is not 'F<n> set/name'");
            Assert.True(map.TryAdd(line[(space + 1)..], line[..space]), $"known-failures.txt lists {line[(space + 1)..]} twice");
        }
        return map;
    }

    /// <summary>Lays the tree out; returns the largest difference from Chromium's boxes and the first one past the tolerance (or null).</summary>
    static (float Largest, string? Diff) Compare(JsonElement tree, JsonElement boxes)
    {
        var engine = new LayoutEngine();
        engine.Clear();
        var order = new List<LayoutId>();
        var root = Build(engine, tree, order);
        engine.ComputeLayout(root, AvailableSize.Definite(new Size(2000, 2000)), Scale);
        var origin = engine.LayoutBounds(root);
        int i = 0;
        float largest = 0;
        string? diff = null;
        foreach (var expected in boxes.EnumerateArray())
        {
            var b = engine.LayoutBounds(order[i]);
            float[] got = [b.Left - origin.Left, b.Top - origin.Top, b.Width, b.Height];
            float[] want = expected.EnumerateArray().Select(v => (float)v.GetDouble()).ToArray();
            for (int k = 0; k < 4; k++)
            {
                float d = MathF.Abs(got[k] - want[k]);
                largest = MathF.Max(largest, d);
                if (d > Tolerance) diff ??= $"node {i} (pre-order): Chromium [{Show(want)}], Gpx [{Show(got)}]";
            }
            i++;
        }
        return (largest, diff);
    }

    static string Show(float[] v) => string.Join(", ", v.Select(x => x.ToString("0.###", CultureInfo.InvariantCulture)));

    // Children are requested before their parent, but boxes are listed in pre-order, so each node reserves its slot first.
    static LayoutId Build(LayoutEngine engine, JsonElement n, List<LayoutId> order)
    {
        int slot = order.Count;
        order.Add(default);
        var kids = new List<LayoutId>();
        foreach (var k in n.GetProperty("children").EnumerateArray()) kids.Add(Build(engine, k, order));
        var style = StyleOf(n);
        order[slot] = n.TryGetProperty("words", out var words)
            ? engine.RequestMeasuredLayout(style, 16, Words(words.EnumerateArray().Select(w => (float)w.GetDouble()).ToArray()))
            : engine.RequestLayout(style, 16, kids.ToArray());
        return order[slot];
    }

    // Inline boxes 10 px tall that wrap greedily, as Chromium lays out the generator's inline-block spans.
    static Func<KnownSize, AvailableSize, Size> Words(float[] words) => (known, avail) =>
    {
        float limit = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : avail.Width.Kind == AvailableSpaceKind.MinContent ? 0 : float.PositiveInfinity);
        float line = 0, widest = 0;
        int lines = 1;
        foreach (var w in words)
        {
            if (line > 0 && line + w > limit + 0.001f) { widest = MathF.Max(widest, line); line = 0; lines++; }
            line += w;
        }
        return new Size(MathF.Max(widest, line), lines * 10);
    };

    static Length L(string css) =>
        css == "auto" ? Length.Auto
        : css.EndsWith('%') ? Length.Fraction(Num(css[..^1]) / 100f)
        : css.EndsWith("px", StringComparison.Ordinal) ? Length.Px(Num(css[..^2]))
        : throw new FormatException("length " + css);

    static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    static AlignItems Align(string v) => v switch
    {
        "flex-start" => AlignItems.FlexStart, "flex-end" => AlignItems.FlexEnd, "center" => AlignItems.Center,
        "stretch" => AlignItems.Stretch, "start" => AlignItems.Start, "end" => AlignItems.End, _ => throw new FormatException(v),
    };

    static JustifyContent Justify(string v) => v switch
    {
        "flex-start" => JustifyContent.FlexStart, "flex-end" => JustifyContent.FlexEnd, "center" => JustifyContent.Center,
        "space-between" => JustifyContent.SpaceBetween, "space-around" => JustifyContent.SpaceAround, "space-evenly" => JustifyContent.SpaceEvenly,
        "start" => JustifyContent.Start, "end" => JustifyContent.End, "stretch" => JustifyContent.Stretch, _ => throw new FormatException(v),
    };

    /// <summary>The CSS track lists the generator writes, as Gpx templates: GPUI's equal-tracks form as that form, any other
    /// track list through GridTemplate.Parse.</summary>
    static GridTemplate Template(string css)
    {
        // repeat(<n>, minmax(<0 | min-content | max-content>, 1fr))
        var m = System.Text.RegularExpressions.Regex.Match(css, @"^repeat\((\d+), minmax\((0|min-content|max-content), 1fr\)\)$");
        if (!m.Success) return GridTemplate.Parse(css);
        var min = m.Groups[2].Value switch { "0" => GridTemplateMinSize.Zero, "min-content" => GridTemplateMinSize.MinContent, _ => GridTemplateMinSize.MaxContent };
        return new GridTemplate(ushort.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), min);
    }

    static GridLine Line(JsonElement p) =>
        p.TryGetProperty("span", out var sp) ? new GridLine(GridPlacement.Span((ushort)sp.GetInt32()), GridPlacement.Span((ushort)sp.GetInt32()))
        : p.TryGetProperty("end", out var e) ? new GridLine(GridPlacement.Line((short)p.GetProperty("start").GetInt32()), GridPlacement.Line((short)e.GetInt32()))
        : new GridLine(GridPlacement.Line((short)p.GetProperty("start").GetInt32()), GridPlacement.Auto);

    static Style StyleOf(JsonElement n)
    {
        var s = new Style { Display = Display.Flex };
        bool Has(string k, out JsonElement v) => n.TryGetProperty(k, out v);
        Length Len(JsonElement v) => L(v.GetString()!);
        if (Has("width", out var v)) s.Width = Len(v);
        if (Has("height", out v)) s.Height = Len(v);
        if (Has("minWidth", out v)) s.MinWidth = Len(v);
        if (Has("minHeight", out v)) s.MinHeight = Len(v);
        if (Has("maxWidth", out v)) s.MaxWidth = Len(v);
        if (Has("maxHeight", out v)) s.MaxHeight = Len(v);
        if (Has("marginTop", out v)) s.MarginTop = Len(v);
        if (Has("marginRight", out v)) s.MarginRight = Len(v);
        if (Has("marginBottom", out v)) s.MarginBottom = Len(v);
        if (Has("marginLeft", out v)) s.MarginLeft = Len(v);
        if (Has("paddingTop", out v)) s.PaddingTop = Len(v);
        if (Has("paddingRight", out v)) s.PaddingRight = Len(v);
        if (Has("paddingBottom", out v)) s.PaddingBottom = Len(v);
        if (Has("paddingLeft", out v)) s.PaddingLeft = Len(v);
        if (Has("top", out v)) s.InsetTop = Len(v);
        if (Has("right", out v)) s.InsetRight = Len(v);
        if (Has("bottom", out v)) s.InsetBottom = Len(v);
        if (Has("left", out v)) s.InsetLeft = Len(v);
        if (Has("borderTop", out v)) s.BorderTop = Length.Px((float)v.GetDouble());
        if (Has("borderRight", out v)) s.BorderRight = Length.Px((float)v.GetDouble());
        if (Has("borderBottom", out v)) s.BorderBottom = Length.Px((float)v.GetDouble());
        if (Has("borderLeft", out v)) s.BorderLeft = Length.Px((float)v.GetDouble());
        if (Has("basis", out v)) s.FlexBasis = Len(v);
        if (Has("grow", out v)) s.FlexGrow = (float)v.GetDouble();
        if (Has("shrink", out v)) s.FlexShrink = (float)v.GetDouble();
        if (Has("alignSelf", out v)) s.AlignSelf = Align(v.GetString()!);
        if (Has("position", out _)) s.Position = Position.Absolute;
        if (Has("aspect", out v)) s.AspectRatio = (float)v.GetDouble();
        if (!Has("words", out _))
        {
            s.FlexDirection = n.GetProperty("direction").GetString() switch
            {
                "row" => FlexDirection.Row, "column" => FlexDirection.Column, "row-reverse" => FlexDirection.RowReverse,
                "column-reverse" => FlexDirection.ColumnReverse, var d => throw new FormatException(d),
            };
            if (Has("wrap", out v)) s.FlexWrap = v.GetString() switch { "wrap" => FlexWrap.Wrap, "wrap-reverse" => FlexWrap.WrapReverse, _ => FlexWrap.NoWrap };
            if (Has("justify", out v)) s.JustifyContent = Justify(v.GetString()!);
            if (Has("alignItems", out v)) s.AlignItems = Align(v.GetString()!);
            if (Has("alignContent", out v)) s.AlignContent = Justify(v.GetString()!);
        }
        if (Has("grid", out var g))
        {
            s.Display = Display.Grid;
            s.GridCols = Template(g.GetProperty("cols").GetString()!);
            if (g.TryGetProperty("rows", out var rows)) s.GridRows = Template(rows.GetString()!);
        }
        bool hc = Has("gc", out var gc), hr = Has("gr", out var gr);
        if (hc || hr) s.GridLocation = new GridLocation(hc ? Line(gc) : GridLine.Auto, hr ? Line(gr) : GridLine.Auto);
        if (Has("gapRow", out v)) s.GapY = Length.Px((float)v.GetDouble());
        if (Has("gapCol", out v)) s.GapX = Length.Px((float)v.GetDouble());
        return s;
    }
}
