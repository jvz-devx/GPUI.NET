using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class SplitterTests
{
    const float Eps = 1f;

    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static AccessibilityNode Handle(TestAppContext cx, string label = "Resize") =>
        Ax(cx).Nodes.Single(n => n.Role == AccessibilityRole.Separator && n.Label == label);

    // Fills its pane; wide content is wider and taller than any pane, to check that content cannot push the panes apart.
    static IIntoElement Pane(KitAnchor a, bool wide = false) =>
        Div().FlexGrow(1).FlexBasis(0).MinW(0).MinH(0).OverflowHidden().Child(wide ? Div().W(2000).H(2000) : Div()).AnchoredBy(a);

    sealed class Rig
    {
        public float Width = 600, Height = 300;
        public readonly KitAnchor Root = new(), A = new(), B = new();
        public TestAppContext Cx = null!;
        public bool Vertical, Rtl;

        public static Rig Open(Func<Rig, Splitter> make, bool vertical = false, bool rtl = false)
        {
            var r = new Rig { Vertical = vertical, Rtl = rtl };
            r.Cx = H.Open((w, app) => Div().P(10).Child(Div().FlexShrink0().W(r.Width).H(r.Height).Child(make(r).AnchoredBy(r.Root))));
            return r;
        }

        public void Refresh() { Cx.Update(_ => Cx.Window!.Refresh()); Cx.RunUntilParked(); }
        float Along(Bounds b) => Vertical ? b.Height : b.Width;
        public float SizeA => Along(H.B(A));
        public float SizeB => Along(H.B(B));
        public float Total => Along(H.B(Root));
        public Bounds HandleBounds => Handle(Cx).Bounds;
        public Point HandleCenter => HandleBounds.Center;

        /// <summary>Checks that the first pane, the handle and the second pane follow each other along the split with no gap,
        /// start at the container's start edge, keep their minimums and, when the minimums fit, end at the container's end.</summary>
        public void AssertTiles(float minA, float minB, string what)
        {
            Bounds r = H.B(Root), a = H.B(A), b = H.B(B), h = HandleBounds;
            float aStart, aEnd, hStart, hEnd, bStart, bEnd, rStart, rEnd;
            if (Vertical) { (aStart, aEnd, hStart, hEnd, bStart, bEnd, rStart, rEnd) = (a.Top, a.Bottom, h.Top, h.Bottom, b.Top, b.Bottom, r.Top, r.Bottom); }
            else if (!Rtl) { (aStart, aEnd, hStart, hEnd, bStart, bEnd, rStart, rEnd) = (a.Left, a.Right, h.Left, h.Right, b.Left, b.Right, r.Left, r.Right); }
            else { (aStart, aEnd, hStart, hEnd, bStart, bEnd, rStart, rEnd) = (-a.Right, -a.Left, -h.Right, -h.Left, -b.Right, -b.Left, -r.Right, -r.Left); }
            string at = $"{what}: container {rStart}..{rEnd}, first {aStart}..{aEnd}, handle {hStart}..{hEnd}, second {bStart}..{bEnd}, mins {minA}/{minB}";
            Assert.True(Math.Abs(aStart - rStart) <= Eps, "the first pane starts at the container's start: " + at);
            Assert.True(Math.Abs(aEnd - hStart) <= Eps, "the handle follows the first pane: " + at);
            Assert.True(Math.Abs(hEnd - hStart - Splitter.HandleSize) <= Eps, "the handle keeps its size: " + at);
            Assert.True(Math.Abs(hEnd - bStart) <= Eps, "the second pane follows the handle: " + at);
            Assert.True(aEnd - aStart >= minA - Eps, "the first pane keeps its minimum: " + at);
            Assert.True(bEnd - bStart >= minB - Eps, "the second pane keeps its minimum: " + at);
            if (minA + minB + Splitter.HandleSize <= rEnd - rStart)
                Assert.True(Math.Abs(bEnd - rEnd) <= Eps, "the second pane ends at the container's end: " + at);
            else
                Assert.True(Math.Abs(aEnd - aStart - minA) <= Eps, "when the minimums don't fit, the first pane gets its minimum: " + at);
        }
    }

    public static void Register(TestRegistry t)
    {
        t.Group("splitter", t =>
        {
            t.Test("keyboard: arrows move the handle along the split, Home/End go to the minimums, one tab stop; RTL and stacked", () =>
            {
                var log = new List<double>();
                var r = Rig.Open(r => new Splitter("s", Pane(r.A), Pane(r.B)).DefaultSplit(0.5).MinSizes(100, 150).OnSplitChange((v, _, _) => log.Add(v)));
                Assert.Equal(1, r.Cx.Window!.TabOrder.Count, "the handle is the one tab stop");
                r.AssertTiles(100, 150, "start");
                float start = r.SizeA;
                Assert.True(Math.Abs(start - 300) <= Eps, $"half of 600: {start}");
                r.Cx.SimulateKeystrokes("tab right");
                Assert.True(Math.Abs(r.SizeA - (start + 10)) <= Eps, $"Right grows the first pane by 10: {r.SizeA}");
                r.Cx.SimulateKeystrokes("left left");
                Assert.True(Math.Abs(r.SizeA - (start - 10)) <= Eps, "Left shrinks it");
                r.Cx.SimulateKeystrokes("up down");
                Assert.True(Math.Abs(r.SizeA - (start - 10)) <= Eps, "Up and Down do nothing on a side-by-side split");
                r.Cx.SimulateKeystrokes("home");
                Assert.True(Math.Abs(r.SizeA - 100) <= Eps, "Home goes to the first pane's minimum");
                r.Cx.SimulateKeystrokes("left");
                Assert.True(Math.Abs(r.SizeA - 100) <= Eps, "Left stops at the minimum");
                r.Cx.SimulateKeystrokes("end");
                Assert.True(Math.Abs(r.SizeB - 150) <= Eps, "End goes to the second pane's minimum");
                r.AssertTiles(100, 150, "end");
                int reported = log.Count;
                r.Cx.SimulateKeystrokes("right");
                Assert.Equal(reported, log.Count, "a key that cannot move the handle reports nothing");
                Assert.True(log.All(v => v >= 0 && v <= 1), "reported splits are fractions");

                var rtl = Rig.Open(r => new Splitter("s", Pane(r.A), Pane(r.B)).RightToLeft(), rtl: true);
                rtl.AssertTiles(0, 0, "rtl start");
                rtl.Cx.SimulateKeystrokes("tab left");
                Assert.True(Math.Abs(rtl.SizeA - 310) <= Eps, $"right-to-left: Left grows the first pane, which is on the right: {rtl.SizeA}");
                Assert.True(H.B(rtl.A).Left > H.B(rtl.B).Left, "the first pane is on the right");
                rtl.AssertTiles(0, 0, "rtl after Left");

                var col = Rig.Open(r => new Splitter("s", Pane(r.A), Pane(r.B)).Vertical().DefaultSplit(0.25), vertical: true);
                col.AssertTiles(0, 0, "stacked start");
                Assert.True(Math.Abs(col.SizeA - 75) <= Eps, $"a quarter of 300: {col.SizeA}");
                col.Cx.SimulateKeystrokes("tab down");
                Assert.True(Math.Abs(col.SizeA - 85) <= Eps, "Down grows the top pane");
                col.Cx.SimulateKeystrokes("left right up up");
                Assert.True(Math.Abs(col.SizeA - 65) <= Eps, "Left and Right do nothing when stacked; Up shrinks");
            });

            t.Test("drag follows the pointer without jumping, over wide pane content and past the window edge, within the minimums", () =>
            {
                var r = Rig.Open(r => new Splitter("s", Pane(r.A, wide: true), Pane(r.B, wide: true)).DefaultSplit(0.4).MinSizes(80, 120));
                r.AssertTiles(80, 120, "wide content");
                float start = r.SizeA;
                var h = r.HandleBounds;
                // Grab the handle off its center: the handle moves by the pointer's travel, not to the pointer.
                var grab = new Point(h.Left + 1, h.Center.Y);
                r.Cx.SimulateMouseDown(grab);
                Assert.True(Math.Abs(r.SizeA - start) <= Eps, "pressing does not move the handle");
                r.Cx.SimulateMouseMove(new Point(grab.X + 50, grab.Y + 30), MouseButton.Left);
                Assert.True(Math.Abs(r.SizeA - (start + 50)) <= Eps, $"the handle follows by 50: {r.SizeA}");
                r.AssertTiles(80, 120, "dragging over the second pane");
                r.Cx.SimulateMouseMove(new Point(2000, grab.Y), MouseButton.Left);
                Assert.True(Math.Abs(r.SizeB - 120) <= Eps, "dragging past the window edge stops at the second pane's minimum");
                r.Cx.SimulateMouseMove(new Point(-500, grab.Y), MouseButton.Left);
                Assert.True(Math.Abs(r.SizeA - 80) <= Eps, "dragging the other way stops at the first pane's minimum");
                r.Cx.SimulateMouseUp(new Point(-500, grab.Y));
                r.Cx.SimulateMouseMove(new Point(400, grab.Y));
                Assert.True(Math.Abs(r.SizeA - 80) <= Eps, "after release, moves do nothing");
                Assert.Equal("Resize", Ax(r.Cx).Focused >= 0 ? Ax(r.Cx).Nodes[Ax(r.Cx).Focused].Label : null, "pressing the handle focuses it");
            });

            t.Test("a11y: Separator node with label, percent value, reachable range and orientation (vertical between side-by-side panes, horizontal when stacked); Increment and Decrement; disabled is inert", () =>
            {
                var r = Rig.Open(r => new Splitter("s", Pane(r.A), Pane(r.B)).AriaLabel("Resize sidebar").DefaultSplit(0.25).MinSizes(60, 114));
                var n = Handle(r.Cx, "Resize sidebar");
                Assert.Equal(25.0, n.NumericValue!.Value, "value = the first pane's share in percent");
                Assert.Equal(10.0, n.MinValue!.Value, "min = the first pane's minimum (60 of 600)");
                Assert.Equal(80.0, n.MaxValue!.Value, "max leaves the handle and the second pane's minimum (600 - 6 - 114 = 480)");
                Assert.Equal("25%", n.Value);
                Assert.Equal<AccessibilityOrientation?>(AccessibilityOrientation.Vertical, n.Orientation, "a handle between side-by-side panes is a vertical line");
                var stacked = Rig.Open(r => new Splitter("v", Pane(r.A), Pane(r.B)).Vertical(), vertical: true);
                Assert.Equal<AccessibilityOrientation?>(AccessibilityOrientation.Horizontal, Handle(stacked.Cx).Orientation, "between stacked panes, a horizontal one");
                Assert.True(n.Actions.HasFlag(AccessibilityActions.Increment) && n.Actions.HasFlag(AccessibilityActions.Decrement));
                Assert.True(r.Cx.Update(app => r.Cx.Window!.PerformAccessibilityAction(n.Id, AccessibilityAction.Increment, app)));
                r.Cx.RunUntilParked();
                Assert.True(Math.Abs(r.SizeA - 160) <= Eps, $"Increment grows the first pane by a key step: {r.SizeA}");
                n = Handle(r.Cx, "Resize sidebar");
                Assert.True(Math.Abs(n.NumericValue!.Value - 100.0 * 160 / 600) < 0.1, $"the value follows: {n.NumericValue}");
                r.Cx.Update(app => r.Cx.Window!.PerformAccessibilityAction(n.Id, AccessibilityAction.Decrement, app));
                r.Cx.Update(app => r.Cx.Window!.PerformAccessibilityAction(n.Id, AccessibilityAction.Decrement, app));
                r.Cx.RunUntilParked();
                Assert.True(Math.Abs(r.SizeA - 140) <= Eps, "Decrement shrinks it");

                double? reported = null;
                var d = Rig.Open(r => new Splitter("d", Pane(r.A), Pane(r.B)).Disabled().OnSplitChange((v, _, _) => reported = v));
                Assert.Equal(0, d.Cx.Window!.TabOrder.Count, "a disabled handle is no tab stop");
                var dn = Handle(d.Cx);
                Assert.True(dn.Disabled && !dn.Actions.HasFlag(AccessibilityActions.Increment), "disabled, no actions");
                var c = d.HandleCenter;
                d.Cx.SimulateMouseDown(c);
                d.Cx.SimulateMouseMove(new Point(c.X + 80, c.Y), MouseButton.Left);
                d.Cx.SimulateMouseUp(new Point(c.X + 80, c.Y));
                Assert.True(Math.Abs(d.SizeA - 300) <= Eps && reported is null, "a disabled handle does not drag");
            });

            t.Test("after the container shrinks, the first key moves the handle; a controlled split only reports", () =>
            {
                var r = Rig.Open(r => new Splitter("s", Pane(r.A), Pane(r.B)).DefaultSplit(0.9).MinSizes(50, 100));
                r.Cx.SimulateKeystrokes("tab");
                r.Width = 400;
                r.Refresh();
                r.AssertTiles(50, 100, "shrunk");
                Assert.True(Math.Abs(r.SizeB - 100) <= Eps, "the second pane holds its minimum");
                float clamped = r.SizeA;
                r.Cx.SimulateKeystrokes("left");
                Assert.True(Math.Abs(r.SizeA - (clamped - 10)) <= Eps, $"one Left moves the drawn handle: {clamped} -> {r.SizeA}");

                double split = 0.5;
                var log = new List<double>();
                var c = Rig.Open(r => new Splitter("c", Pane(r.A), Pane(r.B)).Split(split).OnSplitChange((v, _, _) => log.Add(v)));
                c.Cx.SimulateKeystrokes("tab right");
                Assert.Equal(1, log.Count, "the key reports");
                Assert.True(Math.Abs(log[0] - 310.0 / 600) < 1e-6, $"the split for 310 of 600: {log[0]}");
                Assert.True(Math.Abs(c.SizeA - 300) <= Eps, "a controlled split waits for the app");
                split = log[0];
                c.Refresh();
                Assert.True(Math.Abs(c.SizeA - 310) <= Eps, "the app moves it");
                Assert.Throws<ArgumentOutOfRangeException>(() => new Splitter("x", Div(), Div()).MinSizes(-1, 0));
                Assert.Throws<ArgumentOutOfRangeException>(() => new Splitter("x", Div(), Div()).KeyStep(0));
            });

            t.Test("a stacked splitter nested in a pane, without a height, fills and tiles that pane", () =>
            {
                KitAnchor left = new(), top = new(), bottom = new(), outer = new(), inner = new();
                var cx = H.Open((w, app) => Div().P(10).Child(Div().FlexShrink0().W(600).H(300).Child(
                    new Splitter("o", Pane(left), new Splitter("i", Pane(top), Pane(bottom)).Vertical().DefaultSplit(0.25).AnchoredBy(inner))
                        .AnchoredBy(outer))));
                Bounds o = H.B(outer), tp = H.B(top), bt = H.B(bottom), inn = H.B(inner);
                string at = $"outer {o}, inner {inn}, top {tp}, bottom {bt}";
                Assert.True(Math.Abs(inn.Height - 300) <= Eps, "the inner splitter fills the pane's height: " + at);
                Assert.True(Math.Abs(tp.Height - 75) <= Eps, "a quarter for the top pane: " + at);
                Assert.True(Math.Abs(bt.Top - tp.Bottom - Splitter.HandleSize) <= Eps && Math.Abs(bt.Bottom - o.Bottom) <= Eps, "tiles: " + at);
                Assert.True(Math.Abs(H.B(left).Right + Splitter.HandleSize - inn.Left) <= Eps, "the inner splitter starts after the outer handle: " + at);
            });

            t.Test("regress/splitter: panes and handle tile the container and keep their minimums over random drags, keys, actions and resizes", () =>
            {
                Prop.ForAll(g =>
                {
                    bool vertical = g.Bool();
                    bool rtl = !vertical && g.Bool();
                    float minA = g.Pick(0f, 40f, 120f, 250f), minB = g.Pick(0f, 60f, 150f, 300f);
                    double split = g.Pick(0.0, 0.1, 0.5, 0.95, 1.0, (double)g.Float(0, 1));
                    bool wide = g.Bool();
                    var ops = g.List(1, 10, g2 => (g2.Pick("drag", "key", "action", "resize"), g2.Int(-400, 400),
                        g2.Pick("left", "right", "up", "down", "home", "end")));
                    return (vertical, rtl, minA, minB, split, wide, ops);
                }, input =>
                {
                    var (vertical, rtl, minA, minB, split, wide, ops) = input;
                    var r = Rig.Open(r => new Splitter("p", Pane(r.A, wide), Pane(r.B)).Vertical(vertical).RightToLeft(rtl)
                        .DefaultSplit(split).MinSizes(minA, minB), vertical, rtl);
                    if (vertical) r.Height = 400;
                    r.Refresh();
                    r.AssertTiles(minA, minB, "start");
                    r.Cx.SimulateKeystrokes("tab");
                    foreach (var (op, amount, key) in ops)
                    {
                        float total = r.Total, before = r.SizeA;
                        float lo = minA, hi = Math.Max(minA, total - Splitter.HandleSize - minB);
                        float? expect = null;
                        switch (op)
                        {
                            case "drag":
                            {
                                var c = r.HandleCenter;
                                var to = vertical ? new Point(c.X, c.Y + amount) : new Point(c.X + amount, c.Y);
                                r.Cx.SimulateMouseDown(c);
                                r.Cx.SimulateMouseMove(to, MouseButton.Left);
                                r.Cx.SimulateMouseUp(to);
                                expect = Math.Clamp(before + (rtl ? -amount : amount), lo, hi);
                                break;
                            }
                            case "key":
                            {
                                r.Cx.SimulateKeystrokes(key);
                                float grow = rtl ? -10 : 10;
                                expect = (key, vertical) switch
                                {
                                    ("home", _) => lo,
                                    ("end", _) => hi,
                                    ("down", true) => Math.Clamp(before + 10, lo, hi),
                                    ("up", true) => Math.Clamp(before - 10, lo, hi),
                                    ("right", false) => Math.Clamp(before + grow, lo, hi),
                                    ("left", false) => Math.Clamp(before - grow, lo, hi),
                                    _ => before,
                                };
                                break;
                            }
                            case "action":
                            {
                                var n = Handle(r.Cx);
                                r.Cx.Update(app => r.Cx.Window!.PerformAccessibilityAction(n.Id, amount >= 0 ? AccessibilityAction.Increment : AccessibilityAction.Decrement, app));
                                r.Cx.RunUntilParked();
                                expect = Math.Clamp(before + (amount >= 0 ? 10 : -10), lo, hi);
                                break;
                            }
                            case "resize":
                                if (vertical) r.Height = Math.Clamp(r.Height + amount / 2, 40, 440); else r.Width = Math.Clamp(r.Width + amount, 40, 600);
                                r.Refresh();
                                break;
                        }
                        r.AssertTiles(minA, minB, $"after {op} {amount} {key}");
                        if (expect is { } e)
                            Assert.True(Math.Abs(r.SizeA - e) <= Eps, $"after {op} {amount} {key}: first pane {r.SizeA}, expected {e} (was {before}, range {lo}..{hi})");
                        var node = Handle(r.Cx);
                        Assert.Equal<AccessibilityOrientation?>(vertical ? AccessibilityOrientation.Horizontal : AccessibilityOrientation.Vertical, node.Orientation);
                        Assert.True(node.NumericValue >= node.MinValue - 0.1 && node.NumericValue <= node.MaxValue + 0.1,
                            $"after {op}: value {node.NumericValue} outside {node.MinValue}..{node.MaxValue}");
                    }
                }, cases: 60);
            });
        });
    }
}
