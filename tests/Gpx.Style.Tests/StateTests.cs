using Gpx.Headless;
using Gpx.Styling;
using Gpx.Testing;
using static Gpx.StyleTests.H;

namespace Gpx.StyleTests;

/// <summary>
/// State refinements on top of the base style, driven by real synthetic input (TestAppContext.Simulate*).
/// Upstream order (gpui div.rs Interactivity::compute_style): base &lt; in_focus &lt; focus &lt; focus_visible &lt; group_hover &lt; hover
/// &lt; group_drag_over &lt; drag_over &lt; group_active &lt; active. Later refinements win field by field; unset fields fall through.
/// Upstream gpui has no "disabled" refinement.
/// </summary>
static class StateTests
{
    /// <summary>Index of the C(i) color the quad at (x,y) currently paints, or -1.</summary>
    static int ColorAt(TestAppContext cx, float x, float y)
    {
        var s = cx.Scene()!;
        int found = -1;
        foreach (var q in s.Quads.AsSpan())
        {
            if (q.Background.Kind != BackgroundKind.Solid || !q.Bounds.Contains(new Point(x * s.ScaleFactor, y * s.ScaleFactor))) continue;
            for (int i = 0; i < 40; i++) if (q.Background.Color0 == C(i)) found = i; // last painted wins
        }
        return found;
    }

    static void Settle(TestAppContext cx) => cx.RunUntilParked();

    /// <summary>Opens the view and parks the pointer at (390,290), outside the test elements (the headless pointer starts at 0,0).</summary>
    static TestAppContext OpenAway(Func<FnView, Window, Context<FnView>, IIntoElement> render)
    {
        var (cx, _) = Open(render);
        cx.SimulateMouseMove(new Point(390, 290)); Settle(cx);
        return cx;
    }

    public static void Register(TestRegistry t) => t.Group("state", t =>
    {
        t.Test("hover applies while the pointer is over the element and reverts when it leaves", () =>
        {
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Box(1, 100, 50).Id("b").Hover(s => s.Bg(C(2)))));
            Assert.Equal(1, ColorAt(cx, 10, 10), "base");
            cx.SimulateMouseMove(new Point(10, 10)); Settle(cx);
            Assert.Equal(2, ColorAt(cx, 10, 10), "hovered");
            cx.SimulateMouseMove(new Point(300, 200)); Settle(cx);
            Assert.Equal(1, ColorAt(cx, 10, 10), "left");
            cx.Dispose();
        });
        t.Test("active (mouse down) wins over hover; mouse up returns to hover", () =>
        {
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Box(1, 100, 50).Id("b").Hover(s => s.Bg(C(2))).Active(s => s.Bg(C(3)))));
            cx.SimulateMouseMove(new Point(10, 10)); Settle(cx);
            cx.SimulateMouseDown(new Point(10, 10)); Settle(cx);
            Assert.Equal(3, ColorAt(cx, 10, 10), "pressed");
            cx.SimulateMouseUp(new Point(10, 10)); Settle(cx);
            Assert.Equal(2, ColorAt(cx, 10, 10), "released, still hovered");
            cx.Dispose();
        });
        t.Test("refinements merge per field: hover sets only the border, base background stays", () =>
        {
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Box(1, 100, 50).Id("b").BorderColor(Rgba.Black)
                .Hover(s => s.Border2())));
            cx.SimulateMouseMove(new Point(10, 10)); Settle(cx);
            Assert.Equal(1, ColorAt(cx, 10, 10), "background unchanged");
            Snapshot.Assert(cx.Scene()!, $"""
                quad [0,0 100x50] bg={Snapshot.Hex(C(1))}
                quad [0,0 100x50] b=2/2/2/2 #000000FF
                """);
            cx.Dispose();
        });
        t.Test("precedence: in_focus < focus < focus_visible < hover < active", () =>
        {
            FocusHandle? fh = null;
            var cx = OpenAway((v, w, c) =>
            {
                fh ??= c.FocusHandle();
                return Ui.Div().Flex().Child(Box(1, 100, 50).Id("b").TrackFocus(fh)
                    .InFocus(s => s.Bg(C(2))).Focus(s => s.Bg(C(3))).FocusVisible(s => s.Bg(C(4)))
                    .Hover(s => s.Bg(C(5))).Active(s => s.Bg(C(6))));
            });
            Assert.Equal(1, ColorAt(cx, 10, 10), "base");
            cx.Update(_ => fh!.Focus(cx.Window!)); Settle(cx);
            Assert.Equal(3, ColorAt(cx, 10, 10), "focused (no keyboard input yet): focus beats in_focus");
            cx.SimulateKeystrokes("x"); Settle(cx);
            Assert.Equal(4, ColorAt(cx, 10, 10), "keyboard input: focus_visible beats focus");
            cx.SimulateMouseMove(new Point(10, 10)); Settle(cx);
            Assert.Equal(5, ColorAt(cx, 10, 10), "hover beats focus (mouse input clears focus_visible)");
            cx.SimulateKeystrokes("x"); Settle(cx);
            // Upstream HitboxId::is_hovered returns false after keyboard input, so hover and focus_visible never apply together.
            Assert.Equal(4, ColorAt(cx, 10, 10), "keyboard input suppresses hover (window.rs HitboxId::is_hovered)");
            cx.SimulateMouseMove(new Point(11, 10)); Settle(cx);
            Assert.Equal(5, ColorAt(cx, 10, 10), "mouse input: hover again");
            cx.SimulateMouseDown(new Point(10, 10)); Settle(cx);
            Assert.Equal(6, ColorAt(cx, 10, 10), "active beats everything");
            cx.SimulateMouseUp(new Point(10, 10)); cx.SimulateMouseMove(new Point(300, 200)); Settle(cx);
            Assert.Equal(3, ColorAt(cx, 10, 10), "back to focus");
            cx.Dispose();
        });
        t.Test("in_focus applies inside the focused element (needs its own tracked handle); focus applies to the focused element", () =>
        {
            // Upstream FocusHandle::within_focused: the element is the focused element or inside it (window.rs), and
            // compute_style checks it through the element's own tracked focus handle (div.rs).
            FocusHandle? fh = null, ch = null;
            var cx = OpenAway((v, w, c) =>
            {
                fh ??= c.FocusHandle(); ch ??= c.FocusHandle();
                return Ui.Div().Flex().Child(Ui.Div().Flex().Id("parent").TrackFocus(fh).W(200).H(100).Bg(C(1)).Focus(s => s.Bg(C(2)))
                    .Child(Box(7, 50, 50).Id("child").TrackFocus(ch).InFocus(s => s.Bg(C(8))))
                    .Child(Box(10, 50, 50).Id("plain").InFocus(s => s.Bg(C(11)))));
            });
            Assert.Equal(1, ColorAt(cx, 150, 80), "nothing focused");
            Assert.Equal(7, ColorAt(cx, 10, 10), "child: nothing focused");
            cx.Update(_ => fh!.Focus(cx.Window!)); Settle(cx);
            Assert.Equal(2, ColorAt(cx, 150, 80), "parent focused");
            Assert.Equal(8, ColorAt(cx, 10, 10), "child is inside the focused element: in_focus");
            Assert.Equal(10, ColorAt(cx, 60, 10), "no tracked handle: in_focus does not apply");
            cx.Update(_ => ch!.Focus(cx.Window!)); Settle(cx);
            Assert.Equal(1, ColorAt(cx, 150, 80), "parent only contains focus: focus style off (upstream has no focus-within on ancestors)");
            Assert.Equal(8, ColorAt(cx, 10, 10), "child focused itself: within_focused still true");
            cx.Dispose();
        });
        t.Test("group_hover: hovering the group styles a descendant; the descendant's own hover wins", () =>
        {
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Ui.Div().Id("card").Group("card").W(200).H(100).Bg(C(9))
                .Child(Box(1, 50, 50).Id("icon").GroupHover("card", s => s.Bg(C(2))).Hover(s => s.Bg(C(3))))));
            Assert.Equal(1, ColorAt(cx, 10, 10), "base");
            cx.SimulateMouseMove(new Point(150, 80)); Settle(cx);
            Assert.Equal(2, ColorAt(cx, 10, 10), "group hovered");
            cx.SimulateMouseMove(new Point(10, 10)); Settle(cx);
            Assert.Equal(3, ColorAt(cx, 10, 10), "hover beats group_hover");
            cx.Dispose();
        });
        t.Test("group_active beats hover; active beats group_active", () =>
        {
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Ui.Div().Flex().Id("row").Group("row").W(200).H(100).Bg(C(9))
                .Child(Box(1, 50, 50).Id("a").Hover(s => s.Bg(C(2))).GroupActive("row", s => s.Bg(C(3))))
                .Child(Box(4, 50, 50).Id("b").GroupActive("row", s => s.Bg(C(5))).Active(s => s.Bg(C(6))))));
            cx.SimulateMouseMove(new Point(10, 10)); Settle(cx);
            Assert.Equal(2, ColorAt(cx, 10, 10), "hover");
            cx.SimulateMouseDown(new Point(10, 10)); Settle(cx);
            Assert.Equal(3, ColorAt(cx, 10, 10), "group_active beats hover");
            Assert.Equal(5, ColorAt(cx, 60, 10), "sibling gets group_active");
            cx.SimulateMouseUp(new Point(10, 10));
            cx.SimulateMouseMove(new Point(60, 10)); cx.SimulateMouseDown(new Point(60, 10)); Settle(cx);
            Assert.Equal(6, ColorAt(cx, 60, 10), "active beats group_active");
            cx.SimulateMouseUp(new Point(60, 10)); Settle(cx);
            cx.Dispose();
        });
        t.Gap("state text style cascades: hover text color reaches child text", "coord/issues/S-C-hover-state-before-layout.md", () =>
        {
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Ui.Div().Id("b").W(100).H(30).TextColor(Rgba.Black)
                .Hover(s => s.TextColor(Rgba.FromRgb(0xFF0000))).Child("ab")));
            Assert.Equal(Rgba.Black, cx.Scene()!.MonochromeSprites[0].Color);
            cx.SimulateMouseMove(new Point(5, 5)); Settle(cx);
            Assert.Equal(Rgba.FromRgb(0xFF0000), cx.Scene()!.MonochromeSprites[0].Color);
            cx.Dispose();
        });
        t.Test("Disabled (.NET convenience): hover/active no longer apply; default look is 50% opacity + not-allowed cursor", () =>
        {
            bool disabled = true;
            var cx = OpenAway((v, w, c) => Ui.Div().Flex().Child(Box(1, 100, 50).Id("b").Hover(s => s.Bg(C(2))).Active(s => s.Bg(C(3)))
                .Disabled(disabled)));
            var probe = Ui.Div().Id("p").Disabled(true);
            Assert.True(StateStyles.IsDisabled(probe.Interactivity), "inspectors can read the disabled flag");
            Assert.False(StateStyles.IsDisabled(Ui.Div().Id("q").Disabled(false).Interactivity), "not recorded when enabled");
            var q = cx.Scene()!.Quads[0];
            Assert.Near(0.5f, q.Background.Color0.A, 0.01f, "opacity 0.5 multiplies into the background alpha");
            cx.SimulateMouseMove(new Point(10, 10)); cx.SimulateMouseDown(new Point(10, 10)); Settle(cx);
            Assert.Equal(C(1) with { A = 0.5f }, cx.Scene()!.Quads[0].Background.Color0, "no hover/active while disabled");
            cx.SimulateMouseUp(new Point(10, 10));
            disabled = false;
            cx.Update(app => app.Refresh()); Settle(cx);
            Assert.Equal(2, ColorAt(cx, 10, 10), "enabled again: hover applies");
            cx.Dispose();
        });
    });
}
