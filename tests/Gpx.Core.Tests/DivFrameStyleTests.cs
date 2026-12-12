namespace Gpx.Core.Tests;

// A div checks its base style against its refinement once per frame and reuses it in the later phases of that frame.
// These tests change state styles and refinements between frames (paint-only and full) and check the painted quads.
static class DivFrameStyleTests
{
    static readonly Rgba Black = Rgba.FromRgb(0x000000), White = Rgba.FromRgb(0xffffff), Blue = Rgba.FromRgb(0x0000ff),
        Green = Rgba.FromRgb(0x00ff00);

    public static void Register(TestRegistry tests) => tests.Group("div frame style", tests =>
    {
        Interaction("hover and unhover on paint-only frames show a base color changed while hovered", State.Hover);
        Interaction("press and release show a base color changed while active", State.Pressed);
        Interaction("group hover restyles a member and a base color changed meanwhile shows when the group is left", State.GroupHover);

        void Interaction(string name, State state) => tests.AppTest(name, new Size(100, 40), cx =>
        {
            bool pressed = state == State.Pressed;
            var active = pressed ? Green : White;
            var target = state switch
            {
                State.Pressed => Ui.Div().Id("a").Size(20).Bg(Black).Active(s => s.Bg(Green)).OnClick((_, _, _) => { }),
                State.GroupHover => Ui.Div().Size(20).Bg(Black).GroupHover("g", s => s.Bg(White)),
                _ => Ui.Div().Id("t").Size(20).Bg(Black).Hover(s => s.Bg(White)),
            };
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull()
                .Child(state == State.GroupHover ? Ui.Div().Id("group").Group("g").W(60).H(40).Child(target) : target)
                .Child(Ui.Div().Size(20).Bg(Black)))).Window;
            var inside = state == State.GroupHover ? new Point(50, 30) : new Point(10, 10);
            var outside = new Point(90, 30);
            void Enter() { if (pressed) cx.SimulateMouseDown(inside); else cx.SimulateMouseMove(inside); }
            void Leave() { if (pressed) cx.SimulateMouseUp(inside); else cx.SimulateMouseMove(outside); }
            void Check(Rgba color) => AssertColors(cx, window, color, Black);

            cx.SimulateMouseMove(pressed ? inside : outside);
            Check(Black);
            long paintFrames = window.Diagnostics.PaintOnlyFrames;
            Enter();
            if (state == State.Hover) Assert.Equal(paintFrames + 1, window.Diagnostics.PaintOnlyFrames);
            Check(active);
            target.Style.Background = Background.Solid(Blue);
            RefreshPaint(cx, window);
            Check(active);
            Leave();
            if (state == State.Hover) Assert.Equal(paintFrames + 3, window.Diagnostics.PaintOnlyFrames);
            Check(Blue);
            if (state == State.Hover)
            {
                cx.Draw(window);
                Check(Blue);
                return;
            }
            Enter();
            Check(active);
            if (!pressed) return;
            Leave();
            Check(Blue);
        });

        tests.AppTest("an opacity changed between paint-only frames applies to plain and hovered divs", new Size(100, 40), cx =>
        {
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

            void AssertAlpha(float first, float second) => AssertPair(cx, window, q => q.Background.Color0.A, first, second);
        });

        tests.AppTest("rem-sized divs follow rem size and refinement changes across full and paint-only frames", new Size(200, 40), cx =>
        {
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
            cx.UpdateAndDrain(_ => { window.RemSize = 10; window.RefreshPaint(); });
            Assert.Equal(paintFrames, window.Diagnostics.PaintOnlyFrames);
            AssertWidths(30, 20);

            void AssertWidths(float first, float second) => AssertPair(cx, window, q => q.Bounds.Size.Width, first, second);
        });

        tests.AppTest("a refinement changed between frames reaches plain and interactive divs on paint-only and full frames", new Size(100, 40), cx =>
        {
            var plain = Ui.Div().Size(20).Bg(Black);
            var twin = Ui.Div().Size(20).Bg(Black);
            var interactive = Ui.Div().Id("i").Size(20).Bg(Black).Hover(s => s.Bg(White));
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().FlexRow().SizeFull().Child(plain).Child(twin).Child(interactive))).Window;
            cx.SimulateMouseMove(new Point(90, 30));
            AssertColors(cx, window, Black, Black, Black);
            plain.Style.Background = Background.Solid(Blue);
            interactive.Style.Background = Background.Solid(Green);
            RefreshPaint(cx, window);
            AssertColors(cx, window, Blue, Black, Green);
            plain.Style.Background = Background.Solid(Green);
            interactive.Style.Background = Background.Solid(Blue);
            cx.Draw(window);
            AssertColors(cx, window, Green, Black, Blue);
            plain.Style.Background = Background.Solid(Black);
            RefreshPaint(cx, window);
            AssertColors(cx, window, Black, Black, Blue);
        });

        // The rule Div.Style documents: a div resolves its base style once per frame. A parent that restyles it before forwarding
        // its layout shows the change in that frame; one that restyles it after its layout (here in prepaint) shows it from the
        // next frame, full or paint-only, which resolves the style again.
        tests.AppTest("a div restyled before its layout shows the change in that frame and one restyled after it from the next frame", new Size(100, 40), cx =>
        {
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

        tests.AppTest("outside a frame every base style lookup checks the refinement again", new Size(40, 40), cx =>
        {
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
        cx.UpdateAndDrain(_ => window.RefreshPaint());
        Assert.Equal(paintFrames + 1, window.Diagnostics.PaintOnlyFrames);
    }

    enum State { Hover, Pressed, GroupHover }

    static void AssertColors(TestAppContext cx, Window window, params ReadOnlySpan<Rgba> colors)
    {
        var quads = cx.Scene(window)!.Quads.AsSpan();
        Assert.Equal(colors.Length, quads.Length);
        for (int i = 0; i < colors.Length; i++) Assert.Equal(colors[i], quads[i].Background.Color0);
    }

    static void AssertPair(TestAppContext cx, Window window, Func<Quad, float> value, float first, float second)
    {
        var quads = cx.Scene(window)!.Quads.AsSpan();
        Assert.Equal(2, quads.Length);
        Assert.Near(first, value(quads[0]));
        Assert.Near(second, value(quads[1]));
    }
}
