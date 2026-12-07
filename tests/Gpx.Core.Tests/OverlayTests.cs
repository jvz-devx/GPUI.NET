using Gpx.Headless;
using Gpx.Testing;
using System.Reflection;

namespace Gpx.Core.Tests;

// PARITY 2.4: deferred draw + anchored overlays.
static class OverlayTests
{
    static readonly Rgba Red = Rgba.FromRgb(0xff0000), Blue = Rgba.FromRgb(0x0000ff), Green = Rgba.FromRgb(0x00ff00), Gray = Rgba.FromRgb(0x808080);

    static Quad QuadOf(Scene s, Rgba c) => H.Quads(s).Single(q => q.Background.Color0 == c);
    static int IndexOf(Scene s, Rgba c) => Array.FindIndex(H.Quads(s), q => q.Background.Color0 == c);

    public static void Register(TestRegistry t) => t.Group("overlays", t =>
    {
        t.Test("input overlays have no alternate frame hook", () =>
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.True(typeof(Window).GetMethod("InputPaintOverlays", members) is null, "obsolete overlay hook still exists");
            Assert.True(typeof(Window).GetField("_overlaysPainted", members) is null, "obsolete overlay flag still exists");
        });

        t.Test("deferred child keeps its layout position but paints after later siblings", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).FlexCol().Children(
                Ui.Div().H(20),
                Ui.Deferred(Ui.Div().Size(50).Bg(Red)),
                Ui.Div().Size(50).Bg(Blue).Mt(Units.Px(-50))));
            using var _ = cx;
            var s = cx.Scene(h.Window)!;
            Assert.Equal(new Bounds(new Point(0, 20), new Size(50, 50)), QuadOf(s, Red).Bounds, "layout stays in the tree");
            Assert.True(IndexOf(s, Red) > IndexOf(s, Blue), "deferred paints on top of the later sibling");
            Assert.Equal(1, h.Window.DeferredDrawCount);
        });

        t.Test("deferred priority orders overlays; nested deferred draws on top", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Children(
                Ui.Deferred(Ui.Div().Size(10).Bg(Red).Child(Ui.Deferred(Ui.Div().Size(5).Bg(Green)).WithPriority(5))).WithPriority(2),
                Ui.Deferred(Ui.Div().Size(10).Bg(Blue)).WithPriority(1),
                Ui.Div().Size(10).Bg(Gray)));
            using var _ = cx;
            var s = cx.Scene(h.Window)!;
            int gray = IndexOf(s, Gray), blue = IndexOf(s, Blue), red = IndexOf(s, Red), green = IndexOf(s, Green);
            Assert.True(gray < blue && blue < red && red < green, $"order gray {gray} blue {blue} red {red} green {green}");
            Assert.Equal(3, h.Window.DeferredDrawCount);
        });

        t.Test("deferred overlay survives paint-only frames", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Child(Ui.Deferred(Ui.Div().Size(10).Bg(Red))));
            using var _ = cx;
            h.Window.RefreshPaint();
            cx.RunUntilParked();
            Assert.True(h.Window.Diagnostics.PaintOnlyFrames >= 1);
            Assert.Equal(new Size(10, 10), QuadOf(cx.Scene(h.Window)!, Red).Bounds.Size);
        });

        t.Test("anchored switches anchor to stay inside the window", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Child(Ui.Deferred(Ui.Anchored().Position(new Point(350, 250)).Child(Ui.Div().Size(100).Bg(Red)))));
            using var _ = cx;
            Assert.Equal(new Point(250, 150), QuadOf(cx.Scene(h.Window)!, Red).Bounds.Origin, "flipped to the bottom-right anchor");
        });

        t.Test("anchored snap to window and snap with margin", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Children(
                Ui.Deferred(Ui.Anchored().Position(new Point(350, 250)).SnapToWindow().Child(Ui.Div().Size(100).Bg(Red))),
                Ui.Deferred(Ui.Anchored().Position(new Point(350, 250)).SnapToWindowWithMargin(new Edges(8, 8, 8, 8)).Child(Ui.Div().Size(100).Bg(Blue)))));
            using var _ = cx;
            var s = cx.Scene(h.Window)!;
            Assert.Equal(new Point(300, 200), QuadOf(s, Red).Bounds.Origin);
            Assert.Equal(new Point(292, 192), QuadOf(s, Blue).Bounds.Origin);
        });

        t.Test("anchored attach flips a dropdown above its button when below overflows", () =>
        {
            var button = new Bounds(new Point(10, 260), new Size(80, 30));
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Children(
                Ui.Deferred(Ui.Anchored().Attach(button, Anchor.BottomLeft).Offset(new Point(0, 4)).Child(Ui.Div().Size(100).Bg(Red))),
                Ui.Deferred(Ui.Anchored().Attach(new Bounds(new Point(10, 10), new Size(80, 30)), Anchor.BottomLeft).Offset(new Point(0, 4)).Child(Ui.Div().Size(100).Bg(Blue)))));
            using var _ = cx;
            var s = cx.Scene(h.Window)!;
            Assert.Equal(new Point(10, 156), QuadOf(s, Red).Bounds.Origin, "flipped above, offset flipped too");
            Assert.Equal(new Point(10, 44), QuadOf(s, Blue).Bounds.Origin, "fits below: not moved");
        });

        t.Test("anchored local position mode is relative to its laid-out position", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).P(Units.Px(20)).Child(Ui.Anchored().PositionMode(AnchoredPositionMode.Local).Position(new Point(5, 5)).Child(Ui.Div().Size(10).Bg(Red))));
            using var _ = cx;
            Assert.Equal(new Point(25, 25), QuadOf(cx.Scene(h.Window)!, Red).Bounds.Origin);
        });

        t.Test("occluding deferred overlay is on top for hit testing", () =>
        {
            int under = 0, over = 0;
            var (cx, h) = H.Window((v, w, c) => Ui.Div().Size(400).Children(
                Ui.Deferred(Ui.Anchored().Position(new Point(0, 0)).Child(Ui.Div().Id("over").Size(100).Bg(Red).Occlude().OnClick((e, ww, app) => over++))),
                Ui.Div().Id("under").Size(200).Bg(Blue).OnClick((e, ww, app) => under++)));
            using var _ = cx;
            var pw = cx.PlatformWindow(h.Window);
            pw.SimulateInput(new MouseDownEvent(MouseButton.Left, new Point(50, 50), default));
            pw.SimulateInput(new MouseUpEvent(MouseButton.Left, new Point(50, 50), default));
            pw.SimulateInput(new MouseDownEvent(MouseButton.Left, new Point(150, 150), default));
            pw.SimulateInput(new MouseUpEvent(MouseButton.Left, new Point(150, 150), default));
            Assert.Equal(1, over, "overlay clicked");
            Assert.Equal(1, under, "underlying element only gets the click outside the overlay");
        });

        t.Test("DeferDraw outside prepaint throws with a fix", () =>
        {
            var (cx, h) = H.Window((v, w, c) => Ui.Div());
            using var _ = cx;
            var ex = Assert.Throws<InvalidOperationException>(() => h.Window.DeferDraw(Ui.Div().IntoElement(), Point.Zero, 0));
            Assert.True(ex.Message.Contains("Fix:"), ex.Message);
        });
    });
}
