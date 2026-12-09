using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// A div checks its base style against its refinement once per frame and reuses it in the later phases of that frame.
// These tests change state styles and refinements between frames (paint-only and full) and check the painted quads.
static class DivFrameStyleTests
{
    static readonly Rgba Black = Rgba.FromRgb(0x000000), White = Rgba.FromRgb(0xffffff), Blue = Rgba.FromRgb(0x0000ff),
        Green = Rgba.FromRgb(0x00ff00);

    public static void Register(TestRegistry tests) => tests.Group("div frame style", tests =>
    {
        tests.Test("hover and unhover on paint-only frames show a base color changed while hovered", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var target = Ui.Div().Id("t").Size(20).Bg(Black).Hover(s => s.Bg(White));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(target).Child(Ui.Div().Size(20).Bg(Black)))).Window;
            cx.SimulateMouseMove(new Point(90, 30));
            AssertColors(cx, window, Black, Black);
            long paintFrames = window.Diagnostics.PaintOnlyFrames;
            cx.SimulateMouseMove(new Point(10, 10));
            Assert.Equal(paintFrames + 1, window.Diagnostics.PaintOnlyFrames);
            AssertColors(cx, window, White, Black);
            target.Style.Background = Background.Solid(Blue);
            RefreshPaint(cx, window);
            AssertColors(cx, window, White, Black);
            cx.SimulateMouseMove(new Point(90, 30));
            Assert.Equal(paintFrames + 3, window.Diagnostics.PaintOnlyFrames);
            AssertColors(cx, window, Blue, Black);
            cx.Draw(window);
            AssertColors(cx, window, Blue, Black);
        });

        tests.Test("press and release show a base color changed while active", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var target = Ui.Div().Id("a").Size(20).Bg(Black).Active(s => s.Bg(Green)).OnClick((_, _, _) => { });
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(target).Child(Ui.Div().Size(20).Bg(Black)))).Window;
            cx.SimulateMouseMove(new Point(10, 10));
            AssertColors(cx, window, Black, Black);
            cx.SimulateMouseDown(new Point(10, 10));
            AssertColors(cx, window, Green, Black);
            target.Style.Background = Background.Solid(Blue);
            RefreshPaint(cx, window);
            AssertColors(cx, window, Green, Black);
            cx.SimulateMouseUp(new Point(10, 10));
            AssertColors(cx, window, Blue, Black);
            cx.SimulateMouseDown(new Point(10, 10));
            AssertColors(cx, window, Green, Black);
            cx.SimulateMouseUp(new Point(10, 10));
            AssertColors(cx, window, Blue, Black);
        });

        tests.Test("group hover restyles a member and a base color changed meanwhile shows when the group is left", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var member = Ui.Div().Size(20).Bg(Black).GroupHover("g", s => s.Bg(White));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(Ui.Div().Id("group").Group("g").W(60).H(40).Child(member))
                .Child(Ui.Div().Size(20).Bg(Black)))).Window;
            cx.SimulateMouseMove(new Point(90, 30));
            AssertMember(Black);
            cx.SimulateMouseMove(new Point(50, 30));
            AssertMember(White);
            member.Style.Background = Background.Solid(Blue);
            RefreshPaint(cx, window);
            AssertMember(White);
            cx.SimulateMouseMove(new Point(90, 30));
            AssertMember(Blue);
            cx.SimulateMouseMove(new Point(50, 30));
            AssertMember(White);

            void AssertMember(Rgba color)
            {
                var quads = cx.Scene(window)!.Quads.AsSpan();
                Assert.Equal(2, quads.Length);
                Assert.Equal(color, quads[0].Background.Color0);
                Assert.Equal(Black, quads[1].Background.Color0);
            }
        });

        tests.Test("an opacity changed between paint-only frames applies to plain and hovered divs", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var plain = Ui.Div().Size(20).Bg(Black).Opacity(1f);
            var hovered = Ui.Div().Id("h").Size(20).Bg(Black).Opacity(1f).Hover(s => s.Opacity(0.25f));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull().Child(plain).Child(hovered))).Window;
            cx.SimulateMouseMove(new Point(90, 30));
            AssertAlpha(1f, 1f);
            plain.Style.Opacity = 0.5f;
            hovered.Style.Opacity = 0.5f;
            RefreshPaint(cx, window);
            AssertAlpha(0.5f, 0.5f);
            cx.SimulateMouseMove(new Point(30, 10));
            AssertAlpha(0.5f, 0.25f);
            hovered.Style.Opacity = 0.75f;
            cx.SimulateMouseMove(new Point(90, 30));
            AssertAlpha(0.5f, 0.75f);

            void AssertAlpha(float first, float second)
            {
                var quads = cx.Scene(window)!.Quads.AsSpan();
                Assert.Equal(2, quads.Length);
                Assert.Near(first, quads[0].Background.Color0.A);
                Assert.Near(second, quads[1].Background.Color0.A);
            }
        });

        tests.Test("rem-sized divs follow rem size and refinement changes across full and paint-only frames", () =>
        {
            using var cx = TestAppContext.New(new Size(200, 40));
            var plain = Ui.Div().W(Length.Rems(2)).H(10).Bg(Black);
            var interactive = Ui.Div().Id("i").W(Length.Rems(1)).H(10).Bg(Blue).Hover(s => s.Bg(White));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull().Child(plain).Child(interactive))).Window;
            AssertWidths(32, 16);
            cx.Update(_ => window.RemSize = 20);
            cx.Draw(window);
            AssertWidths(40, 20);
            RefreshPaint(cx, window);
            AssertWidths(40, 20);
            plain.Style.Width = Length.Rems(3);
            interactive.Style.Width = Length.Rems(2);
            cx.Draw(window);
            AssertWidths(60, 40);
            RefreshPaint(cx, window);
            AssertWidths(60, 40);
            // A paint-only request after a rem change lays out again.
            long paintFrames = window.Diagnostics.PaintOnlyFrames;
            cx.Update(_ => { window.RemSize = 10; window.RefreshPaint(); });
            cx.RunUntilParked();
            Assert.Equal(paintFrames, window.Diagnostics.PaintOnlyFrames);
            AssertWidths(30, 20);

            void AssertWidths(float first, float second)
            {
                var quads = cx.Scene(window)!.Quads.AsSpan();
                Assert.Equal(2, quads.Length);
                Assert.Near(first, quads[0].Bounds.Size.Width);
                Assert.Near(second, quads[1].Bounds.Size.Width);
            }
        });

        tests.Test("a refinement changed between frames reaches plain and interactive divs on paint-only and full frames", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var plain = Ui.Div().Size(20).Bg(Black);
            var twin = Ui.Div().Size(20).Bg(Black);
            var interactive = Ui.Div().Id("i").Size(20).Bg(Black).Hover(s => s.Bg(White));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull().Child(plain).Child(twin).Child(interactive))).Window;
            cx.SimulateMouseMove(new Point(90, 30));
            AssertThree(Black, Black, Black);
            plain.Style.Background = Background.Solid(Blue);
            interactive.Style.Background = Background.Solid(Green);
            RefreshPaint(cx, window);
            AssertThree(Blue, Black, Green);
            plain.Style.Background = Background.Solid(Green);
            interactive.Style.Background = Background.Solid(Blue);
            cx.Draw(window);
            AssertThree(Green, Black, Blue);
            plain.Style.Background = Background.Solid(Black);
            RefreshPaint(cx, window);
            AssertThree(Black, Black, Blue);

            void AssertThree(Rgba a, Rgba b, Rgba c)
            {
                var quads = cx.Scene(window)!.Quads.AsSpan();
                Assert.Equal(3, quads.Length);
                Assert.Equal(a, quads[0].Background.Color0);
                Assert.Equal(b, quads[1].Background.Color0);
                Assert.Equal(c, quads[2].Background.Color0);
            }
        });

        // The rule Div.Style documents: a div resolves its base style once per frame. A parent that restyles it before forwarding
        // its layout shows the change in that frame; one that restyles it after its layout (here in prepaint) shows it from the
        // next frame, full or paint-only, which resolves the style again.
        tests.Test("a div restyled before its layout shows the change in that frame and one restyled after it from the next frame", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 40));
            var target = Ui.Div().Size(20).Bg(Black);
            Rgba? beforeLayout = null, afterLayout = null;
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(new Restyle(target, () => beforeLayout, () => afterLayout)).Child(Ui.Div().Size(20).Bg(Black)))).Window;
            AssertColors(cx, window, Black, Black);
            afterLayout = Blue;
            cx.Draw(window);
            AssertColors(cx, window, Black, Black);
            afterLayout = null;
            cx.Draw(window);
            AssertColors(cx, window, Blue, Black);
            beforeLayout = Green;
            cx.Draw(window);
            AssertColors(cx, window, Green, Black);
            beforeLayout = null;
            afterLayout = White;
            cx.Draw(window);
            AssertColors(cx, window, Green, Black);
            RefreshPaint(cx, window);
            AssertColors(cx, window, White, Black);
        });

        tests.Test("outside a frame every base style lookup checks the refinement again", () =>
        {
            using var cx = TestAppContext.New(new Size(40, 40));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull())).Window;
            var refinement = new StyleRefinement { Background = Background.Solid(Black) };
            var frame = new DivFrameState();
            var first = window.ResolveFrameDivBaseStyle(refinement, frame);
            Assert.Equal<Background?>(Background.Solid(Black), first.Background);
            Assert.True(ReferenceEquals(first, window.ResolveFrameDivBaseStyle(refinement, frame)));
            refinement.Background = Background.Solid(Blue);
            Assert.Equal<Background?>(Background.Solid(Blue), window.ResolveFrameDivBaseStyle(refinement, frame).Background);
        });
    });

    // Forwards every phase to the div, setting its background before it lays out and when it prepaints.
    sealed class Restyle(Div target, Func<Rgba?> beforeLayout, Func<Rgba?> afterLayout) : Element<AnyElement, bool>
    {
        public override (LayoutId LayoutId, AnyElement State) RequestLayout(GlobalElementId? id, Window window, App cx)
        {
            if (beforeLayout() is { } color) target.Style.Background = Background.Solid(color);
            var child = target.IntoElement();
            return (child.RequestLayout(window, cx), child);
        }

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx)
        {
            if (afterLayout() is { } color) target.Style.Background = Background.Solid(color);
            child.Prepaint(window, cx);
            return true;
        }

        public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool prepaint, Window window, App cx) =>
            child.Paint(window, cx);
    }

    static void RefreshPaint(TestAppContext cx, Window window)
    {
        long paintFrames = window.Diagnostics.PaintOnlyFrames;
        cx.Update(_ => window.RefreshPaint());
        cx.RunUntilParked();
        Assert.Equal(paintFrames + 1, window.Diagnostics.PaintOnlyFrames);
    }

    static void AssertColors(TestAppContext cx, Window window, Rgba first, Rgba second)
    {
        var quads = cx.Scene(window)!.Quads.AsSpan();
        Assert.Equal(2, quads.Length);
        Assert.Equal(first, quads[0].Background.Color0);
        Assert.Equal(second, quads[1].Background.Color0);
    }
}
