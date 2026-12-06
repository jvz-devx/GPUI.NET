using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// S-B-style-model #10: TextOverflow TruncateStart / TruncateMiddle (GPUI text_ellipsis_start / text_ellipsis_middle).
static class TruncateTests
{
    static string Shown(Func<Div, Div> style, string text, float width)
    {
        StyledText? el = null;
        var (cx, h) = H.Window((v, w, c) => Ui.Div().Child(style(Ui.Div().W(Units.Px(width)).WhitespaceNowrap().OverflowHidden()).Child(el = Ui.Text(text))), 400, 100);
        using var _ = cx;
        return el!.Layout.Text;
    }

    public static void Register(TestRegistry t) => t.Group("truncate", t =>
    {
        // Headless glyphs are 8px wide: 80px holds 10 characters including the ellipsis.
        t.Test("end, start and middle truncation keep the expected parts", () =>
        {
            const string s = "src/elements/long_file_name.rs";
            Assert.Equal("src/eleme…", Shown(d => d.TextEllipsis(), s, 80));
            Assert.Equal("…e_name.rs", Shown(d => d.TextEllipsisStart(), s, 80));
            Assert.Equal("src/…me.rs", Shown(d => d.TextEllipsisMiddle(), s, 80));
            Assert.Equal("short", Shown(d => d.TextEllipsisMiddle(), "short", 80), "fits: unchanged");
        });
    });
}
