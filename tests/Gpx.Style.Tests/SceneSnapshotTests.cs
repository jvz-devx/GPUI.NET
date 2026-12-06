using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// Paint output as stable text snapshots (format: see <see cref="Snapshot"/>). Paint order mirrors gpui Style::paint:
/// drop shadows, background, children, border on top. Clip masks mirror Style::overflow_mask.
/// </summary>
static class SceneSnapshotTests
{
    static string X(int i) => Snapshot.Hex(C(i));

    public static void Register(TestRegistry t) => t.Group("scene", t =>
    {
        t.Test("shadow, background, children, border in paint order; radii; per-side borders", () =>
        {
            var red = Rgba.FromRgb(0xFF0000); var blue = Rgba.FromRgb(0x0000FF);
            var s = Scene(() => Ui.Div().Flex().P(10).Child(
                Ui.Div().W(100).H(50).Bg(red).Border2().BorderColor(blue).RoundedMd()
                    .Shadow(new BoxShadow(new Rgba(0, 0, 0, 0.5f), new Point(0, 4), 6, 1))
                    .Child(Box(1, 10, 10))));
            Snapshot.Assert(s, $"""
                shadow [9,13 102x52] blur=6 r=6/6/6/6 #00000080
                quad [10,10 100x50] r=6/6/6/6 bg=#FF0000FF
                quad [12,12 10x10] bg={X(1)}
                quad [10,10 100x50] r=6/6/6/6 b=2/2/2/2 #0000FFFF
                """);
        });
        t.Test("border: per side widths, dashed style, no border without a color", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Ui.Div().W(40).H(20).BorderT2().BorderL4().BorderColor(Rgba.Black).BorderDashed())
                .Child(Ui.Div().W(40).H(20).Border8()));
            Snapshot.Assert(s, "quad [0,0 40x20] b=2/0/0/4 #000000FF dashed");
        });
        t.Test("corner radii: per corner and clamped to half the shorter side", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Box(1, 100, 50).RoundedTlLg().RoundedBr(Length.Px(3))).Child(Box(2, 100, 50).RoundedFull()));
            Snapshot.Assert(s, $"""
                quad [0,0 100x50] r=8/0/3/0 bg={X(1)}
                quad [100,0 100x50] r=25/25/25/25 bg={X(2)}
                """);
        });
        t.Test("linear gradient background", () =>
        {
            var s = Scene(() => Ui.Div().W(100).H(20).Bg(Backgrounds.LinearGradient(90, Backgrounds.LinearColorStop(Rgba.Black, 0.1f), Backgrounds.LinearColorStop(Rgba.White, 0.9f))));
            Snapshot.Assert(s, "quad [0,0 100x20] bg=grad(90,#000000FF@0.1,#FFFFFFFF@0.9)");
        });
        t.Test("shadow presets emit one primitive per upstream layer (shadow_md)", () =>
        {
            var s = Scene(() => Ui.Div().Flex().P(20).Child(Box(1, 100, 40).ShadowMd()));
            Snapshot.Assert(s, $"""
                shadow [21,25 98x38] blur=6 #0000001A
                shadow [22,24 96x36] blur=4 #0000001A
                quad [20,20 100x40] bg={X(1)}
                """);
        });
        t.Test("opacity multiplies into the element and its children (nested)", () =>
        {
            var s = Scene(() => Ui.Div().W(100).H(100).Bg(Rgba.White).Opacity(0.5f)
                .Child(Ui.Div().W(50).H(50).Bg(Rgba.FromRgb(0xFF0000)).Opacity(0.5f)));
            Snapshot.Assert(s, """
                quad [0,0 100x100] bg=#FFFFFF80
                quad [0,0 50x50] bg=#FF000040
                """);
        });
        t.Test("visibility hidden paints neither the element nor its children", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Box(1, 50, 50).Invisible().Child(Box(2, 10, 10))).Child(Box(3, 10, 10)));
            Snapshot.Assert(s, $"quad [50,0 10x10] bg={X(3)}");
        });
        t.Test("overflow hidden clips children to the element bounds; per-axis clipping", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Ui.Div().W(100).H(50).OverflowHidden().Child(Box(1, 200, 100)))
                .Child(Ui.Div().W(100).H(50).OverflowXHidden().Child(Box(2, 200, 100))));
            Snapshot.Assert(s, $"""
                quad [0,0 200x100] bg={X(1)} clip=[0,0 100x50]
                quad [100,0 200x100] bg={X(2)} clip=[100,0 100x300]
                """);
        });
        t.Gap("overflow mask is inset by visible border widths (Style::overflow_mask)", "coord/issues/S-B-style-model.md#overflow-mask-border", () =>
        {
            var s = Scene(() => Ui.Div().W(100).H(50).Border4().BorderColor(Rgba.Black).OverflowHidden().Child(Box(1, 200, 100)));
            Snapshot.Assert(s, $"""
                quad [4,4 200x100] bg={X(1)} clip=[4,4 92x42]
                quad [0,0 100x50] b=4/4/4/4 #000000FF
                """);
        });
        t.Test("nested clipping: overflow hidden inside a scrolled container inside a rounded clipped container", () =>
        {
            var handle = new ScrollHandle();
            handle.Offset = new Point(0, -30);
            var s = Scene(() => Ui.Div().Flex().FlexCol().W(200).H(200).RoundedLg().OverflowHidden().Bg(C(9)).P(10)
                .Child(Ui.Div().W(150).H(100).OverflowYScroll().ScrollbarHidden().TrackScroll(handle).Bg(C(8))
                    .Child(Ui.Div().W(120).H(300).OverflowHidden().Bg(C(7))
                        .Child(Box(1, 300, 50)))));
            // GPUI content masks are rectangles: the rounded corners of the outer container do not clip children.
            // overflow_y_scroll clips only the y axis, so the inner element's mask keeps the outer x range.
            // ScrollbarHidden: Gpx paints an overlay scrollbar thumb for scroll containers (upstream gpui's div does not).
            Snapshot.Assert(s, $"""
                quad [0,0 200x200] r=8/8/8/8 bg={X(9)}
                quad [10,10 150x100] bg={X(8)} clip=[0,0 200x200]
                quad [10,-20 120x300] bg={X(7)} clip=[0,10 200x100]
                quad [10,-20 300x50] bg={X(1)} clip=[10,10 120x100]
                """);
        });
        t.Test("fully clipped children emit no primitives", () =>
        {
            var s = Scene(() => Ui.Div().W(100).H(50).OverflowHidden().Child(Box(2, 10, 10).Absolute().Top(60)));
            Snapshot.Assert(s, "");
        });
        t.Test("debug / debug_below: red 1px outlines in debug builds only (gpui cfg(debug_assertions))", () =>
        {
            var s = Scene(() => Ui.Div().Flex().Child(Box(1, 40, 20).Debug()).Child(Box(2, 40, 20).DebugBelow().Child(Box(3, 10, 10))));
            var text = Snapshot.Text(s);
            string[] outlines = ["quad [0,0 40x20] b=1/1/1/1 #FF0000FF", "quad [40,0 40x20] b=1/1/1/1 #FF0000FF", "quad [40,0 10x10] b=1/1/1/1 #FF0000FF"];
#if DEBUG
            foreach (var o in outlines) Assert.True(text.Contains(o), $"missing '{o}' in:\n{text}");
#else
            foreach (var o in outlines) Assert.False(text.Contains(o), $"release build painted '{o}'");
#endif
        });
        t.Test("HiDPI: scene is in device pixels (scale 2)", () =>
        {
            var s = Scene(() => Ui.Div().Flex().P(5).Child(Box(1, 10, 10).Rounded(Length.Px(2)).Border1().BorderColor(Rgba.Black)), scale: 2);
            Snapshot.Assert(s, $"""
                quad [10,10 20x20] r=4/4/4/4 bg={X(1)}
                quad [10,10 20x20] r=4/4/4/4 b=2/2/2/2 #000000FF
                """);
        });
    });
}
