using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class SliderTests
{
    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static bool OnStep(double v, double min, double step) =>
        step <= 0 || Math.Abs((v - min) / step - Math.Round((v - min) / step)) < 1e-6;

    public static void Register(TestRegistry t)
    {
        t.Group("slider", t =>
        {
            t.Test("keyboard: arrows step, Page Up/Down jump, Home/End go to the ends; one tab stop; disabled is skipped", () =>
            {
                double v = 50;
                var log = new List<double>();
                var cx = H.Open((w, app) => Div().P(10).W(300).Flex().FlexCol().Gap(8)
                    .Child(Kit.Slider("volume", v).Range(0, 100).Step(5).AriaLabel("Volume").OnChange((x, w2, _) => { log.Add(x); v = x; w2.Refresh(); }))
                    .Child(Kit.Slider("off", 10).Disabled().OnChange((x, _, _) => log.Add(-1))));
                Assert.Equal(1, cx.Window!.TabOrder.Count, "the disabled slider is no tab stop");
                cx.SimulateKeystrokes("tab right up");
                Assert.Equal(60.0, v);
                cx.SimulateKeystrokes("left down down");
                Assert.Equal(45.0, v);
                cx.SimulateKeystrokes("pageup");
                Assert.Equal(55.0, v, "Page Up jumps a tenth of the range");
                cx.SimulateKeystrokes("pagedown pagedown");
                Assert.Equal(35.0, v);
                cx.SimulateKeystrokes("end");
                Assert.Equal(100.0, v);
                cx.SimulateKeystrokes("right pageup");
                Assert.Equal(100.0, v, "no change past the maximum");
                cx.SimulateKeystrokes("home left");
                Assert.Equal(0.0, v);
                Assert.SequenceEqual(new[] { 55.0, 60, 55, 50, 45, 55, 45, 35, 100, 0 }, log, "one call per change, none at the ends");
            });

            t.Test("keys pressed before the next frame step from the last reported value", () =>
            {
                double v = 0;
                var cx = H.Open((w, app) => Div().P(10).W(300).Child(Kit.Slider("s", v).OnChange((x, w2, _) => { v = x; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab");
                var pw = cx.PlatformWindow();
                for (int i = 0; i < 3; i++) pw.SimulateInput(new KeyDownEvent(Keystroke.Parse("right")));
                cx.RunUntilParked();
                Assert.Equal(3.0, v);
            });

            t.Test("click on the track moves the thumb there, dragging follows; vertical and right-to-left count from the minimum end", () =>
            {
                double h = 0, r = 0, vert = 0;
                var ah = new KitAnchor(); var ar = new KitAnchor(); var av = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(12)
                    .Child(Kit.Slider("h", h).TrackLength(Length.Px(216)).OnChange((x, w2, _) => { h = x; w2.Refresh(); }).AnchoredBy(ah))
                    .Child(Kit.Slider("r", r).TrackLength(Length.Px(216)).RightToLeft().OnChange((x, w2, _) => { r = x; w2.Refresh(); }).AnchoredBy(ar))
                    .Child(Kit.Slider("v", vert).Vertical().TrackLength(Length.Px(216)).OnChange((x, w2, _) => { vert = x; w2.Refresh(); }).AnchoredBy(av)), new Size(640, 480));
                // The thumb's center travels 200 px: from 8 px inside the start edge to 8 px inside the end edge.
                var b = H.B(ah);
                cx.SimulateClick(new Point(b.Left + 8 + 50, b.Center.Y));
                Assert.Equal(25.0, h, "click a quarter along");
                cx.SimulateMouseDown(new Point(b.Left + 8 + 100, b.Center.Y));
                cx.SimulateMouseMove(new Point(b.Left + 8 + 150, b.Center.Y + 40), MouseButton.Left);
                Assert.Equal(75.0, h, "the drag follows the pointer off the track");
                cx.SimulateMouseMove(new Point(b.Right + 100, b.Center.Y), MouseButton.Left);
                Assert.Equal(100.0, h, "past the end clamps to the maximum");
                cx.SimulateMouseUp(new Point(b.Right + 100, b.Center.Y));
                cx.SimulateMouseMove(new Point(b.Left, b.Center.Y));
                Assert.Equal(100.0, h, "moves after the release do nothing");

                var br = H.B(ar);
                cx.SimulateClick(new Point(br.Left + 8 + 50, br.Center.Y));
                Assert.Equal(75.0, r, "right-to-left: the minimum is on the right");
                var bv = H.B(av);
                cx.SimulateClick(new Point(bv.Center.X, bv.Bottom - 8 - 50));
                Assert.Equal(25.0, vert, "vertical: the minimum is at the bottom");

                Assert.True(Math.Abs(Thumb(cx, ah).Center.X - (b.Right - 8)) < 0.5f, $"thumb at the maximum: {Thumb(cx, ah)} in {b}");
                Assert.True(Math.Abs(Thumb(cx, ar).Center.X - (br.Left + 8 + 50)) < 0.5f, $"rtl thumb where clicked: {Thumb(cx, ar)} in {br}");
                Assert.True(Math.Abs(Thumb(cx, av).Center.Y - (bv.Bottom - 8 - 50)) < 0.5f, $"vertical thumb where clicked: {Thumb(cx, av)} in {bv}");
            });

            t.Test("right-to-left swaps Left and Right; vertical steps up with Up and Right", () =>
            {
                double r = 50, v = 50;
                var cx = H.Open((w, app) => Div().P(10).W(300).Flex().FlexCol().Gap(8)
                    .Child(Kit.Slider("r", r).RightToLeft().OnChange((x, w2, _) => { r = x; w2.Refresh(); }))
                    .Child(Kit.Slider("v", v).Vertical().OnChange((x, w2, _) => { v = x; w2.Refresh(); })));
                cx.SimulateKeystrokes("tab left left right");
                Assert.Equal(51.0, r);
                cx.SimulateKeystrokes("tab up right down down down");
                Assert.Equal(49.0, v);
            });

            t.Test("a11y: Slider node with label, value, range, step and value text; Increment and Decrement step it", () =>
            {
                double v = 0.3;
                var cx = H.Open((w, app) => Div().P(10).W(300).Child(Kit.Slider("opacity", v).Range(0, 1).Step(0.1).AriaLabel("Opacity")
                    .ValueText(x => $"{x * 100:0} %").OnChange((x, w2, _) => { v = x; w2.Refresh(); })));
                var tree = Ax(cx);
                var n = tree.Nodes.Single(n => n.Role == AccessibilityRole.Slider);
                Assert.Equal("Opacity", n.Label);
                Assert.Equal(0.3, n.NumericValue); Assert.Equal(0.0, n.MinValue); Assert.Equal(1.0, n.MaxValue); Assert.Equal(0.1, n.Step);
                Assert.Equal("30 %", n.Value);
                Assert.True(n.Actions.HasFlag(AccessibilityActions.Increment) && n.Actions.HasFlag(AccessibilityActions.Decrement), $"actions {n.Actions}");
                Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(n.Id, AccessibilityAction.Increment, app)));
                cx.RunUntilParked();
                Assert.Equal(0.4, v, "Increment steps up, without float drift");
                n = Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.Slider);
                Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(n.Id, AccessibilityAction.Decrement, app)));
                cx.Update(app => cx.Window!.PerformAccessibilityAction(n.Id, AccessibilityAction.Decrement, app));
                cx.RunUntilParked();
                Assert.Equal(0.2, v);
            });

            t.Test("a11y: a slider is horizontal by default and vertical with .Vertical()", () =>
            {
                var cx = H.Open((w, app) => Div().P(10).W(300).Flex().Gap(8)
                    .Child(Kit.Slider("h", 1).AriaLabel("H").OnChange((_, _, _) => { }))
                    .Child(Kit.Slider("v", 1).Vertical().AriaLabel("V").OnChange((_, _, _) => { })));
                var tree = Ax(cx);
                Assert.Equal<AccessibilityOrientation?>(AccessibilityOrientation.Horizontal, tree.Nodes.Single(n => n.Label == "H").Orientation);
                Assert.Equal<AccessibilityOrientation?>(AccessibilityOrientation.Vertical, tree.Nodes.Single(n => n.Label == "V").Orientation);
            });

            t.Test("invalid range and step throw; a value outside the range shows clamped", () =>
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.Slider("s", 0).Range(5, 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.Slider("s", 0).Range(double.NaN, 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.Slider("s", 0).Step(-1));
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.Slider("s", 0).PageStep(0));
                var cx = H.Open((w, app) => Div().P(10).W(300).Child(Kit.Slider("s", 250).Range(0, 100)));
                Assert.Equal(100.0, Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.Slider).NumericValue);
            });

            t.Test("regress/slider: a shown value is always in [min, max], on a step from min, and showing it again keeps it", () =>
            {
                Prop.ForAll(g =>
                {
                    double min = Math.Round(g.Float(-1000, 1000), g.Int(0, 3));
                    double span = Math.Round(g.Float(0, 1000), g.Int(0, 3));
                    double step = g.Pick(0, 1, 0.1, 0.25, 3, 7.5, 0.01, Math.Round(g.Float(0.001f, 500), 3), span);
                    double value = g.Pick<double>(double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.MaxValue, min, min + span, g.Float(-3000, 3000));
                    return (min, max: min + span, step, value);
                }, x =>
                {
                    double v = Slider.Normalize(x.value, x.min, x.max, x.step);
                    Assert.True(v >= x.min && v <= x.max, $"{v} outside [{x.min}, {x.max}]");
                    Assert.True(OnStep(v, x.min, x.step), $"{v} is not on a step of {x.step} from {x.min}");
                    Assert.Equal(v, Slider.Normalize(v, x.min, x.max, x.step), "normalizing twice changes the value");
                    if (double.IsFinite(x.value) && x.value >= x.min && x.value <= x.max && x.step > 0 && OnStep(x.value, x.min, x.step))
                        Assert.True(Math.Abs(v - x.value) < 1e-6 * Math.Max(1, Math.Abs(x.value)), $"an allowed value {x.value} moved to {v}");
                }, cases: 500);
            });

            t.Test("regress/slider: every value reported by keys, clicks and drags is in [min, max] and on a step", () =>
            {
                Prop.ForAll(g =>
                {
                    double min = g.Int(-50, 50), span = g.Pick(0, 1, 9, 10, 100, 37);
                    double step = g.Pick(1, 3, 0.5, 4, 0);
                    bool vertical = g.Bool(), rtl = g.Bool();
                    var ops = g.List(1, 14, g2 => g2.Pick("right", "left", "up", "down", "pageup", "pagedown", "home", "end", "click", "drag")
                        + ":" + g2.Float(-0.2f, 1.2f).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return (min, max: min + span, step, vertical, rtl, ops);
                }, x =>
                {
                    double v = x.min;
                    var reported = new List<double>();
                    var a = new KitAnchor();
                    var cx = H.Open((w, app) => Div().P(30).Child(Kit.Slider("s", v).Range(x.min, x.max).Step(x.step).Vertical(x.vertical).RightToLeft(x.rtl)
                        .TrackLength(Length.Px(180)).OnChange((nv, w2, _) => { reported.Add(nv); v = nv; w2.Refresh(); }).AnchoredBy(a)), new Size(400, 400));
                    cx.SimulateKeystrokes("tab");
                    foreach (var op in x.ops)
                    {
                        var parts = op.Split(':');
                        float f = float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                        var b = H.B(a);
                        var p = x.vertical ? new Point(b.Center.X, b.Top + f * b.Height) : new Point(b.Left + f * b.Width, b.Center.Y);
                        if (parts[0] == "click") cx.SimulateClick(p);
                        else if (parts[0] == "drag")
                        {
                            cx.SimulateMouseDown(b.Center);
                            cx.SimulateMouseMove(p, MouseButton.Left);
                            cx.SimulateMouseUp(p);
                        }
                        else cx.SimulateKeystrokes(parts[0]);
                    }
                    var node = Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.Slider);
                    Assert.Equal<AccessibilityOrientation?>(x.vertical ? AccessibilityOrientation.Vertical : AccessibilityOrientation.Horizontal, node.Orientation);
                    Assert.Equal<double?>(v, node.NumericValue, "the accessible value follows the last interaction");
                    foreach (var r in reported)
                    {
                        Assert.True(r >= x.min && r <= x.max, $"reported {r} outside [{x.min}, {x.max}]");
                        Assert.True(OnStep(r, x.min, x.step), $"reported {r} not on a step of {x.step}");
                    }
                    for (int i = 1; i < reported.Count; i++) Assert.True(reported[i] != reported[i - 1], "the same value reported twice in a row");
                }, cases: 40);
            });
        });
    }

    static Bounds Thumb(TestAppContext cx, KitAnchor slider)
    {
        float s = cx.Window!.ScaleFactor;
        var b = H.B(slider);
        var q = H.Quads(cx).Single(q => MathF.Abs(q.Bounds.Width - 16 * s) < 0.5f && MathF.Abs(q.Bounds.Height - 16 * s) < 0.5f
            && MathF.Abs(q.BorderWidths.Top - 2 * s) < 0.1f && b.Contains(new Point((q.Bounds.Left + q.Bounds.Right) / 2 / s, (q.Bounds.Top + q.Bounds.Bottom) / 2 / s)));
        return new Bounds(new Point(q.Bounds.Left / s, q.Bounds.Top / s), new Size(q.Bounds.Width / s, q.Bounds.Height / s));
    }
}
