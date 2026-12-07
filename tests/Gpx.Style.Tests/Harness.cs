using System.Globalization;
using System.Text;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.StyleTests;

/// <summary>A view whose render function tests can swap; counts renders.</summary>
sealed class FnView(Func<FnView, Window, Context<FnView>, IIntoElement> render) : IRender<FnView>
{
    public Func<FnView, Window, Context<FnView>, IIntoElement> RenderFn = render;
    public int Renders;
    public int State;
    public IIntoElement Render(Window window, Context<FnView> cx) { Renders++; return RenderFn(this, window, cx); }
}

/// <summary>Test harness over the headless platform.</summary>
static class H
{
    /// <summary>Distinct opaque colors used to find quads by color.</summary>
    public static Rgba C(int i) => new(((i * 37) % 251) / 255f, ((i * 91 + 40) % 251) / 255f, ((i * 53 + 90) % 251) / 255f, 1);

    public static (TestAppContext Cx, WindowHandle<FnView> Handle) Open(Func<FnView, Window, Context<FnView>, IIntoElement> render, float w = 400, float h = 300, float scale = 1)
    {
        var cx = TestAppContext.New(new Size(w, h), scale);
        var handle = cx.OpenWindow((win, app) => app.New<FnView>(_ => new FnView(render)));
        return (cx, handle);
    }

    /// <summary>Renders root once and returns the presented scene (device px).</summary>
    public static Scene Scene(Func<IIntoElement> root, float w = 400, float h = 300, float scale = 1)
    {
        var (cx, _) = Open((_, _, _) => root(), w, h, scale);
        try { return cx.Scene() ?? throw new AssertionException("no frame presented"); }
        finally { cx.Dispose(); }
    }

    /// <summary>Logical bounds of the first quad whose background is C(i).</summary>
    public static Bounds QuadBounds(Scene s, int i)
    {
        foreach (var q in s.Quads.AsSpan())
            if (q.Background.Kind == BackgroundKind.Solid && q.Background.Color0 == C(i))
                return q.Bounds.Scale(1 / s.ScaleFactor);
        throw new AssertionException($"no quad with color #{i}");
    }

    public static Quad QuadOf(Scene s, int i)
    {
        foreach (var q in s.Quads.AsSpan()) if (q.Background.Kind == BackgroundKind.Solid && q.Background.Color0 == C(i)) return q;
        throw new AssertionException($"no quad with color #{i}");
    }

    public static bool HasQuad(Scene s, int i)
    {
        foreach (var q in s.Quads.AsSpan()) if (q.Background.Color0 == C(i)) return true;
        return false;
    }

    /// <summary>Layout check: renders root and returns a lookup of logical bounds by color index.</summary>
    public static Func<int, Bounds> Layout(Func<IIntoElement> root, float w = 400, float h = 300, float scale = 1)
    {
        var s = Scene(root, w, h, scale);
        return i => QuadBounds(s, i);
    }

    public static Div Box(int i, float w, float h) => Ui.Div().W(w).H(h).Bg(C(i));

    public static void Eq(Bounds expected, Bounds actual, string? msg = null)
    {
        if (MathF.Abs(expected.Left - actual.Left) > 0.01f || MathF.Abs(expected.Top - actual.Top) > 0.01f ||
            MathF.Abs(expected.Width - actual.Width) > 0.01f || MathF.Abs(expected.Height - actual.Height) > 0.01f)
            throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected {expected} but got {actual}");
    }

    public static void ColorNear(Rgba expected, Rgba actual, float eps = 0.02f, string? msg = null)
    {
        if (MathF.Abs(expected.R - actual.R) > eps || MathF.Abs(expected.G - actual.G) > eps || MathF.Abs(expected.B - actual.B) > eps || MathF.Abs(expected.A - actual.A) > eps)
            throw new AssertionException($"{msg}{(msg is null ? "" : ": ")}expected {Snapshot.Hex(expected)} but got {Snapshot.Hex(actual)}");
    }
}

/// <summary>
/// Stable textual scene snapshot (Gpx's own format, device px, 2 decimals, paint order). One primitive per line:
/// <c>quad [x,y wxh] r=tl/tr/br/bl bg=#RRGGBBAA|grad(angle,#from@p,#to@p) b=t/r/b/l #color solid|dashed clip=[x,y wxh]</c>,
/// <c>shadow [x,y wxh] blur=n r=.. #color clip=[..]</c>, <c>inset [..] r=.. hole=[..] hole r=.. blur=n #color clip=[..]</c>
/// (backgrounds may also print as grad-oklab(..), slash(#color,width,gap), checker(#color,size)), <c>underline [..] t=n wavy? #color clip=[..]</c>,
/// <c>glyph [..] #color clip=[..]</c>, <c>image [..] clip=[..]</c>. "clip=" is omitted when the mask is the viewport.
/// </summary>
static class Snapshot
{
    static string N(float v) => MathF.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
    public static string B(Bounds b) => $"[{N(b.Left)},{N(b.Top)} {N(b.Width)}x{N(b.Height)}]";
    public static string Hex(Rgba c)
    {
        static int K(float v) => Math.Clamp((int)MathF.Round(v * 255), 0, 255);
        return $"#{K(c.R):X2}{K(c.G):X2}{K(c.B):X2}{K(c.A):X2}";
    }
    static string Clip(Bounds mask, Scene s) =>
        mask.Left <= 0 && mask.Top <= 0 && mask.Right >= s.ViewportSize.Width && mask.Bottom >= s.ViewportSize.Height ? "" : " clip=" + B(mask);
    static string Radii(Corners r) => r == Corners.Zero ? "" : $" r={N(r.TopLeft)}/{N(r.TopRight)}/{N(r.BottomRight)}/{N(r.BottomLeft)}";
    static string Bg(Background b) => b.Kind switch
    {
        BackgroundKind.Solid => Hex(b.Color0),
        BackgroundKind.PatternSlash => $"slash({Hex(b.Color0)},{N(b.Stop0)},{N(b.Stop1)})",
        BackgroundKind.Checkerboard => $"checker({Hex(b.Color0)},{N(b.Stop0)})",
        _ => $"{(b.Kind == BackgroundKind.LinearGradientOklab ? "grad-oklab" : "grad")}({N(b.Angle)},{Hex(b.Color0)}@{N(b.Stop0)},{Hex(b.Color1)}@{N(b.Stop1)})",
    };

    public static List<string> Lines(Scene s, bool glyphs = true)
    {
        var items = new List<(uint Order, string Line)>();
        foreach (var q in s.Quads.AsSpan())
        {
            var sb = new StringBuilder($"quad {B(q.Bounds)}{Radii(q.CornerRadii)}");
            if (!q.Background.IsTransparent) sb.Append(" bg=").Append(Bg(q.Background));
            if (!q.BorderWidths.IsZero && q.BorderColor.A > 0)
                sb.Append($" b={N(q.BorderWidths.Top)}/{N(q.BorderWidths.Right)}/{N(q.BorderWidths.Bottom)}/{N(q.BorderWidths.Left)} {Hex(q.BorderColor)}{(q.BorderStyle == BorderStyle.Dashed ? " dashed" : "")}");
            sb.Append(Clip(q.ContentMask, s));
            items.Add((q.Order, sb.ToString()));
        }
        foreach (var p in s.Shadows.AsSpan()) items.Add((p.Order, $"shadow {B(p.Bounds)} blur={N(p.BlurRadius)}{Radii(p.CornerRadii)} {Hex(p.Color)}{Clip(p.ContentMask, s)}"));
        foreach (var p in s.InsetShadows.AsSpan()) items.Add((p.Order, $"inset {B(p.Bounds)}{Radii(p.CornerRadii)} hole={B(p.HoleBounds)}{(p.HoleCornerRadii == Corners.Zero ? "" : " hole" + Radii(p.HoleCornerRadii))} blur={N(p.BlurRadius)} {Hex(p.Color)}{Clip(p.ContentMask, s)}"));
        foreach (var u in s.Underlines.AsSpan()) items.Add((u.Order, $"underline {B(u.Bounds)} t={N(u.Thickness)}{(u.Wavy != 0 ? " wavy" : "")} {Hex(u.Color)}{Clip(u.ContentMask, s)}"));
        if (glyphs) foreach (var g in s.MonochromeSprites.AsSpan()) items.Add((g.Order, $"glyph {B(g.Bounds)} {Hex(g.Color)}{Clip(g.ContentMask, s)}"));
        foreach (var g in s.PolychromeSprites.AsSpan()) items.Add((g.Order, $"image {B(g.Bounds)}{Clip(g.ContentMask, s)}"));
        return items.OrderBy(i => i.Order).Select(i => i.Line).ToList();
    }

    public static string Text(Scene s, bool glyphs = true) => string.Join("\n", Lines(s, glyphs));

    /// <summary>Asserts the snapshot equals expected (lines, trimmed; blank lines ignored).</summary>
    public static void Assert(Scene s, string expected, bool glyphs = true)
    {
        var exp = expected.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var act = Lines(s, glyphs);
        if (!exp.SequenceEqual(act))
            throw new AssertionException("scene snapshot differs\n--- expected\n" + string.Join("\n", exp) + "\n--- actual\n" + string.Join("\n", act));
    }
}

/// <summary>
/// Known gaps: tests for upstream behavior Gpx does not have yet. Each names the issue file that requests it. They run
/// at registration; a passing gap test is a normal PASS (the gap closed), a failing one is SKIP "KNOWN GAP". With
/// GPX_STYLE_STRICT=1 they are plain tests (fail when the gap is open).
/// </summary>
static class Gaps
{
    static bool _strict, _list;
    static string? _filter;
    public static readonly List<(string Name, string Issue, string Error)> Open = new();

    public static void Configure(string[] args)
    {
        _strict = Environment.GetEnvironmentVariable("GPX_STYLE_STRICT") == "1";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--list") _list = true;
            else if (args[i] == "--filter" && i + 1 < args.Length) _filter = args[i + 1];
        }
    }

    public static void Gap(this TestRegistry t, string name, string issue, Action body)
    {
        if (_strict || _list) { t.Test(name, body); return; }
        // Evaluate now; the registry decides pass/skip from the outcome. Respect --filter by name suffix match.
        if (_filter is not null && !name.Contains(_filter, StringComparison.OrdinalIgnoreCase) && !issue.Contains(_filter, StringComparison.OrdinalIgnoreCase))
        { t.Test(name, body); return; }
        string? error = null;
        try { body(); } catch (Exception e) { error = e is AssertionException ? e.Message : e.GetType().Name + ": " + e.Message; }
        if (error is null) t.Test(name, () => { });
        else { Open.Add((name, issue, error)); t.Skip(name, $"KNOWN GAP ({issue}): {error.Replace('\n', ' ')}"); }
    }

    public static void CheckPixels(string issue, Func<RgbaImage> capture, Action<RgbaImage> check)
    {
        var image = capture();
        try { check(image); }
        catch (AssertionException error) when (!_strict)
        { throw new TestSkippedException($"KNOWN GAP ({issue}): {error.Message.Replace('\n', ' ')}"); }
    }
}
