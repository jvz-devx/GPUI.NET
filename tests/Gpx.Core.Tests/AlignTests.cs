using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// S-B-style-model #9: writing-mode Start/End vs flex-relative FlexStart/FlexEnd (Taffy / CSS semantics; GPUI maps
// justify_start → Start, items_start/content_start → FlexStart, self_start → Start, self_flex_start → FlexStart).
static class AlignTests
{
    static List<Bounds> Lay(Func<Div> build)
    {
        var (cx, h) = H.Window((v, w, c) => build(), 600, 400);
        using var _ = cx;
        var insp = new RecordingInspector(true);
        h.Window.Inspector = insp;
        h.Window.Refresh();
        cx.RunUntilParked();
        var nodes = insp.Frames[^1].Nodes;
        var box = nodes.First(n => n.ElementType == "Div");
        return nodes.Where(n => n.Parent == box.Index).Select(n => n.Bounds).ToList();
    }
    static Div Box(float w = 50, float h = 20) => Ui.Div().W(Units.Px(w)).H(Units.Px(h));

    public static void Register(TestRegistry t) => t.Group("align", t =>
    {
        t.Test("row-reverse: default packs at the right; JustifyStart packs at the left (writing-mode start)", () =>
        {
            var d = Lay(() => Ui.Div().Flex().FlexRowReverse().W(Units.Px(300)).H(Units.Px(20)).Children(Box(), Box()));
            Assert.Equal(250f, d[0].Left); Assert.Equal(200f, d[1].Left);
            var s = Lay(() => Ui.Div().Flex().FlexRowReverse().JustifyStart().W(Units.Px(300)).H(Units.Px(20)).Children(Box(), Box()));
            Assert.Equal(50f, s[0].Left, "first item is rightmost of the packed group"); Assert.Equal(0f, s[1].Left);
            var e = Lay(() => Ui.Div().Flex().FlexRowReverse().JustifyEnd().W(Units.Px(300)).H(Units.Px(20)).Children(Box(), Box()));
            Assert.Equal(250f, e[0].Left); Assert.Equal(200f, e[1].Left);
        });

        t.Test("wrap-reverse: ItemsStart (flex-start) aligns to the bottom of the line, SelfStart to the top", () =>
        {
            var b = Lay(() => Ui.Div().Flex().FlexWrapReverse().ItemsStart().W(Units.Px(300)).H(Units.Px(100)).Children(Box(), Box().SelfStart()));
            Assert.Equal(80f, b[0].Top);
            Assert.Equal(0f, b[1].Top);
            var n = Lay(() => Ui.Div().Flex().ItemsEnd().W(Units.Px(300)).H(Units.Px(100)).Children(Box(), Box().SelfFlexStart()));
            Assert.Equal(80f, n[0].Top); Assert.Equal(0f, n[1].Top);
        });

        t.Test("items_baseline in a row aligns item bottoms (no text baselines, Taffy semantics); column acts as start", () =>
        {
            var b = Lay(() => Ui.Div().Flex().ItemsBaseline().W(Units.Px(300)).Children(Box(50, 10), Box(50, 30), Box(50, 20).Mt(Units.Px(4))));
            Assert.Equal(20f, b[0].Top); Assert.Equal(0f, b[1].Top); Assert.Equal(10f, b[2].Top);
            var c = Lay(() => Ui.Div().Flex().FlexCol().ItemsBaseline().W(Units.Px(300)).Children(Box(50, 10), Box(80, 10)));
            Assert.Equal(0f, c[0].Left); Assert.Equal(0f, c[1].Left);
        });

        t.Test("flex-wrap: stretched items fill their line, not the container (S #15)", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Flex().FlexCol().W(Units.Px(100)).Children(
                Ui.Div().Flex().FlexWrap().GapX(Units.Px(8)).GapY(Units.Px(4)).Children(
                    Ui.Div().W(Units.Px(40)).Child(Ui.Div().H(Units.Px(20))),
                    Ui.Div().W(Units.Px(40)).Child(Ui.Div().H(Units.Px(20))),
                    Ui.Div().W(Units.Px(40)).Child(Ui.Div().H(Units.Px(20)))),
                Ui.Div().H(Units.Px(10))), 600, 400);
            using var _ = cx;
            var insp = new RecordingInspector(true);
            h.Window.Inspector = insp; h.Window.Refresh(); cx.RunUntilParked();
            var nodes = insp.Frames[^1].Nodes;
            var root = nodes.First(n => n.ElementType == "Div");
            var kids = nodes.Where(n => n.Parent == root.Index).ToList();
            var chips = nodes.Where(n => n.Parent == kids[0].Index).Select(n => n.Bounds).ToList();
            Assert.Equal(20f, chips[0].Height, "chip is as tall as its line");
            Assert.Equal(48f, chips[1].Left);
            Assert.Equal(24f, chips[2].Top, "second line right after the first + gap");
            Assert.Equal(44f, kids[0].Bounds.Height, "container = lines + gap");
            Assert.Equal(44f, kids[1].Bounds.Top, "next sibling below the wrap container");
        });

        t.Test("scrollbar width reserves space only on scrolling axes (S #11)", () =>
        {
            var v = Lay(() => Ui.Div().Id("sv").Flex().FlexCol().OverflowYScroll().ScrollbarWidth(Units.Px(10)).W(Units.Px(100)).H(Units.Px(50)).Children(Ui.Div().H(Units.Px(10))));
            Assert.Equal(90f, v[0].Width, "vertical scroll: gutter on the right");
            var none = Lay(() => Ui.Div().Flex().FlexCol().OverflowHidden().ScrollbarWidth(Units.Px(10)).W(Units.Px(100)).H(Units.Px(50)).Children(Ui.Div().H(Units.Px(10))));
            Assert.Equal(100f, none[0].Width, "hidden overflow reserves nothing");
        });
    });
}
