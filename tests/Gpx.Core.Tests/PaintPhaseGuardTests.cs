using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Runtime paint-phase guards on the paint methods that had none (analyzer catalog GPX6002). Each call is made outside a frame
// (Idle), from a Render body (Layout), from a Canvas prepaint callback (Prepaint) and from a Canvas paint callback (Paint).
static class PaintPhaseGuardTests
{
    public static void Register(TestRegistry tests)
    {
        var shadow = new BoxShadow(Rgba.Black, new Point(1, 1), 2, 1);
        var inset = shadow with { Inset = true };
        Guard(tests, "PaintShadows", w => w.PaintShadows(new Bounds(0, 0, 10, 10), Corners.Zero, [shadow]));
        Guard(tests, "PaintInsetShadows", w => w.PaintInsetShadows(new Bounds(0, 0, 10, 10), Corners.Zero, [inset]));
        Guard(tests, "PaintUnderline", w => w.PaintUnderline(new Point(0, 10), 20, new UnderlineStyle(1), Rgba.Black));
        Guard(tests, "PaintStrikethrough", w => w.PaintStrikethrough(new Point(0, 10), 20, new StrikethroughStyle(1), Rgba.Black));
        Guard(tests, "PaintGlyph", w => w.PaintGlyph(new Point(2, 20), new FontId(0), new GlyphId(65), 16, Rgba.Black));
        Guard(tests, "PaintEmoji", w => w.PaintEmoji(new Point(2, 20), new FontId(0), new GlyphId(65), 16));
        Guard(tests, "PaintLayer", w => w.PaintLayer(new Bounds(0, 0, 10, 10), () => { }));
        // ShapedLine.Paint reaches the glyph sprites through Window.BeginGlyphRun, not the public PaintGlyph.
        Guard(tests, "PaintGlyph", (w, app) =>
        {
            var line = app.TextSystem.ShapeLine("guard", 16, [new TextRun(5, new Font(Font.SystemUi), Rgba.Black)]);
            line.Paint(new Point(0, 0), 20, w, app);
        }, "ShapedLine.Paint");
    }

    static void Guard(TestRegistry tests, string method, Action<Window> paint) => Guard(tests, method, (w, _) => paint(w), "Window." + method);

    static void Guard(TestRegistry tests, string method, Action<Window, App> paint, string label) =>
        tests.Test($"guards/paint-phase: {label} throws outside Paint and runs during Paint", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var view = cx.AddEmptyWindow();

            var idle = Assert.Throws<InvalidOperationException>(() => view.Update((w, app) => paint(w, app)));
            AssertGuidance(idle, method, "Idle");

            var layout = Assert.Throws<InvalidOperationException>(() => view.Draw((w, app) => { paint(w, app); return Ui.Div().Size(10); }));
            AssertGuidance(layout, method, "Layout");

            var prepaint = Assert.Throws<InvalidOperationException>(() => view.Draw((_, _) =>
                Ui.Canvas((_, w, app) => { paint(w, app); return 0; }, (_, _, _, _) => { }).Size(10)));
            AssertGuidance(prepaint, method, "Prepaint");

            int painted = 0;
            view.Draw((_, _) => Ui.Canvas((_, _, _) => 0, (_, _, w, app) => { paint(w, app); painted++; }).Size(10));
            Assert.Equal(1, painted);
        });

    static void AssertGuidance(InvalidOperationException error, string method, string phase)
    {
        Assert.True(error.Message.Contains($"Window.{method} was called during {phase}"), error.Message);
        Assert.True(error.Message.Contains("Canvas paint callback"), error.Message);
    }
}
