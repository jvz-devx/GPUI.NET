using Gpx;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

sealed class TestView(Func<Window, Context<TestView>, IIntoElement> render) : IRender<TestView>
{
    public Func<Window, Context<TestView>, IIntoElement> RenderFn = render;
    public IIntoElement Render(Window window, Context<TestView> cx) => RenderFn(window, cx);
}

sealed record Increment : IAction;
sealed record Save : IAction;
sealed record Quit2 : IAction;

static class Harness
{
    public static (TestAppContext cx, WindowHandle<TestView> h) Open(Func<Window, Context<TestView>, IIntoElement> render, Size? size = null)
    {
        TextInput.DefaultBlinkInterval = null; // deterministic frames
        var cx = TestAppContext.New(size ?? new Size(400, 300));
        var h = cx.OpenWindow(() => new TestView(render));
        cx.SimulateWindowActivation(true);
        return (cx, h);
    }
}

static class InteractionTests
{
    public static void Register(TestRegistry t) => t.Group("mouse", t =>
    {
        t.Test("click/overlapping hitboxes all get the click (GPUI), Occlude makes the top one win; ClickCount", () =>
        {
            var log = new List<string>();
            bool occlude = false;
            var (cx, h) = Harness.Open((w, c) => Div().Size(Length.Full).Relative()
                .Child(Div().Id("under").Absolute().Left(0).Top(0).W(100).H(100).OnClick((e, _, _) => log.Add("under" + e.ClickCount)))
                .Child(Div().Id("over").Absolute().Left(50).Top(50).W(100).H(100).When(occlude, d => d.Occlude()).OnClick((e, _, _) => log.Add("over" + e.ClickCount))));
            cx.SimulateClick(new Point(75, 75));
            Assert.SequenceEqual(new[] { "over1", "under1" }, log, "topmost first, both hovered");
            log.Clear(); occlude = true; cx.Window!.Refresh(); cx.RunUntilParked();
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            cx.SimulateClick(new Point(75, 75));
            cx.SimulateClick(new Point(75, 75));
            cx.SimulateClick(new Point(10, 10));
            Assert.SequenceEqual(new[] { "over1", "over2", "under1" }, log);
        });
        t.Test("click/down and up on different hitboxes is not a click", () =>
        {
            int clicks = 0;
            var (cx, _) = Harness.Open((w, c) => Div().Flex().FlexRow()
                .Child(Div().Id("a").W(50).H(50).OnClick((_, _, _) => clicks++))
                .Child(Div().Id("b").W(50).H(50).OnClick((_, _, _) => clicks++)));
            cx.SimulateMouseDown(new Point(10, 10));
            cx.SimulateMouseUp(new Point(60, 10));
            Assert.Equal(0, clicks);
            cx.SimulateClick(new Point(60, 10));
            Assert.Equal(1, clicks);
        });
        t.Test("listeners/capture root-first then bubble leaf-first; stop propagation", () =>
        {
            var log = new List<string>();
            bool stopInner = false;
            var (cx, _) = Harness.Open((w, c) => Div().Id("outer").W(200).H(200)
                .CaptureAnyMouseDown((e, _, _) => log.Add("outer-capture"))
                .OnAnyMouseDown((e, _, _) => log.Add("outer-bubble"))
                .Child(Div().Id("inner").W(100).H(100)
                    .CaptureAnyMouseDown((e, _, _) => log.Add("inner-capture"))
                    .OnAnyMouseDown((e, _, app) => { log.Add("inner-bubble"); if (stopInner) app.StopPropagation(); })));
            cx.SimulateMouseDown(new Point(10, 10)); cx.SimulateMouseUp(new Point(10, 10));
            Assert.SequenceEqual(new[] { "outer-capture", "inner-capture", "inner-bubble", "outer-bubble" }, log);
            log.Clear(); stopInner = true;
            cx.AdvanceClock(TimeSpan.FromSeconds(1));
            cx.SimulateMouseDown(new Point(10, 10)); cx.SimulateMouseUp(new Point(10, 10));
            Assert.SequenceEqual(new[] { "outer-capture", "inner-capture", "inner-bubble" }, log);
        });
        t.Test("hover/style applies while hovered and Occlude blocks what is below", () =>
        {
            var red = Rgba.FromRgb(0xff0000); var blue = Rgba.FromRgb(0x0000ff);
            bool? hovered = null;
            var (cx, h) = Harness.Open((w, c) => Div().Size(Length.Full).Relative()
                .Child(Div().Id("target").Absolute().Left(0).Top(0).W(100).H(100).Bg(blue).Hover(s => s.Bg(red)).OnHover((v, _, _) => hovered = v))
                .Child(Div().Id("cover").Absolute().Left(60).Top(0).W(100).H(100).Occlude()));
            cx.SimulateMouseMove(new Point(20, 20));
            Assert.Equal<bool?>(true, hovered);
            Assert.True(HasQuad(cx, red), "hover color painted");
            cx.SimulateMouseMove(new Point(80, 20)); // over the occluding sibling
            Assert.Equal<bool?>(false, hovered);
            Assert.False(HasQuad(cx, red), "occluded: no hover color");
        });
        t.Test("hover/style paints without an Id", () =>
        {
            var color = Rgba.FromRgb(0x00ff00);
            var (context, _) = Harness.Open((_, _) => Div().W(40).H(40).Hover(style => style.Bg(color)));
            using (context)
            {
                context.SimulateMouseMove(new Point(80, 80));
                context.SimulateMouseMove(new Point(10, 10));
                context.Draw();
                Assert.True(HasQuad(context, color));
            }
        });
        t.Test("active/pressed style while mouse is down", () =>
        {
            var green = Rgba.FromRgb(0x00ff00);
            var (cx, _) = Harness.Open((w, c) => Div().Id("btn").W(80).H(40).Bg(Rgba.White).Active(s => s.Bg(green)));
            cx.SimulateMouseDown(new Point(10, 10));
            Assert.True(HasQuad(cx, green), "active color while pressed");
            cx.SimulateMouseUp(new Point(10, 10));
            Assert.False(HasQuad(cx, green), "active cleared on release");
        });
        t.Test("cursor/per-hitbox cursor style reaches the platform", () =>
        {
            var (cx, _) = Harness.Open((w, c) => Div().Flex().FlexRow()
                .Child(Div().W(50).H(50).CursorPointer())
                .Child(Div().W(50).H(50).CursorText()));
            cx.SimulateMouseMove(new Point(10, 10));
            Assert.Equal(CursorStyle.PointingHand, cx.Platform.CursorStyle);
            cx.SimulateMouseMove(new Point(60, 10));
            Assert.Equal(CursorStyle.IBeam, cx.Platform.CursorStyle);
            cx.SimulateMouseMove(new Point(300, 200));
            Assert.Equal(CursorStyle.Arrow, cx.Platform.CursorStyle);
        });
        t.Test("errors/OnClick and Active without Id name the feature and the fix", () =>
        {
            // These elements lack an id on purpose: the test pins the runtime guard that GPX6006 reports at compile time.
#pragma warning disable GPX6006
            var ex = Assert.Throws<InvalidOperationException>(() =>
                Harness.Open((w, c) => Div().W(10).H(10).OnClick((_, _, _) => { })));
            Assert.True(ex.Message.Contains(".OnClick") && ex.Message.Contains(".Id(\""), ex.Message);
            var error = Assert.Throws<InvalidOperationException>(() =>
                Harness.Open((_, _) => Div().Active(style => style.Bg(Rgba.White))));
#pragma warning restore GPX6006
            Assert.True(error.Message.Contains(".Active") && error.Message.Contains(".Id(\""), error.Message);
        });
        // R13-SUSPECTS item 5: OnHover keeps its hovered flag in element state, so without an id it was never called and said
        // nothing. Upstream GPUI puts on_hover on StatefulInteractiveElement, which only an element with an id implements.
        t.Test("errors/OnHover without Id names the feature and the fix; with an Id it reports enter and leave", () =>
        {
#pragma warning disable GPX6006
            var ex = Assert.Throws<InvalidOperationException>(() =>
                Harness.Open((_, _) => Div().Child(Div().W(10).H(10).OnHover((_, _, _) => { }))));
#pragma warning restore GPX6006
            Assert.True(ex.Message.Contains(".OnHover") && ex.Message.Contains(".Id(\""), ex.Message);
            var seen = new List<bool>();
            var (cx, _) = Harness.Open((_, _) => Div().Size(100).Child(Div().Id("hover").W(10).H(10).OnHover((on, _, _) => seen.Add(on))));
            using (cx)
            {
                cx.SimulateMouseMove(new Point(5, 5));
                cx.SimulateMouseMove(new Point(50, 50));
                Assert.SequenceEqual(new[] { true, false }, seen, "enter then leave");
            }
        });
    });

    internal static bool HasQuad(TestAppContext cx, Rgba color)
    {
        var scene = cx.Scene() ?? throw new AssertionException("no scene");
        foreach (var q in scene.Quads.AsSpan())
            if (q.Background.Kind == BackgroundKind.Solid && Near(q.Background.Color0, color)) return true;
        return false;
    }

    static bool Near(Rgba a, Rgba b) => MathF.Abs(a.R - b.R) < 0.01f && MathF.Abs(a.G - b.G) < 0.01f && MathF.Abs(a.B - b.B) < 0.01f && MathF.Abs(a.A - b.A) < 0.01f;
}
