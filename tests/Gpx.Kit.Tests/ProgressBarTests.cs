using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class ProgressBarTests
{
    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    // Quads painted inside the bar in the primary color, in logical px.
    static List<Bounds> Fills(TestAppContext cx, KitAnchor bar)
    {
        float s = cx.Window!.ScaleFactor;
        var primary = cx.App.KitTheme().Colors.Primary;
        var b = H.B(bar);
        return H.Quads(cx).Where(q => H.Near(q.Background.Color0, primary))
            .Select(q => new Bounds(new Point(q.Bounds.Left / s, q.Bounds.Top / s), new Size(q.Bounds.Width / s, q.Bounds.Height / s)))
            .Where(q => q.Center.Y >= b.Top && q.Center.Y <= b.Bottom && q.Right > b.Left - 1 && q.Left < b.Right + 1).ToList();
    }

    public static void Register(TestRegistry t)
    {
        t.Group("progress", t =>
        {
            t.Test("determinate fill follows the value, clamps to the range and fills from the right when right-to-left", () =>
            {
                double v = 25;
                var a = new KitAnchor(); var r = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.ProgressBar("p", v).Width(Length.Px(200)).AnchoredBy(a))
                    .Child(Kit.ProgressBar("r", v).Width(Length.Px(200)).RightToLeft().AnchoredBy(r)));
                var b = H.B(a); var br = H.B(r);
                var fill = Fills(cx, a).Single();
                Assert.Near(b.Left, fill.Left); Assert.Near(50, fill.Width);
                var rf = Fills(cx, r).Single();
                Assert.Near(br.Right, rf.Right); Assert.Near(50, rf.Width);
                v = 250;
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.Near(200, Fills(cx, a).Single().Width, 0.5f, "a value above the maximum fills the bar");
                v = double.NaN;
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                Assert.True(Fills(cx, a).All(q => q.Width < 0.5f), "NaN shows an empty bar");
            });

            t.Test("a11y: ProgressIndicator with label, numeric value, range and percent text; indeterminate has no value; not focusable", () =>
            {
                double? v = 3;
                var cx = H.Open((w, app) => Div().P(10).W(300).Flex().FlexCol().Gap(8)
                    .Child(Kit.ProgressBar("files", v).Range(0, 8).AriaLabel("Copying files").ValueText(x => $"{x} of 8 files"))
                    .Child(Kit.ProgressBar("upload", 40).AriaLabel("Uploading"))
                    .Child(Kit.ProgressBar("sync", null).AriaLabel("Syncing")));
                var tree = Ax(cx);
                var files = tree.Nodes.Single(n => n.Label == "Copying files");
                Assert.Equal(AccessibilityRole.ProgressIndicator, files.Role);
                Assert.Equal(3.0, files.NumericValue); Assert.Equal(0.0, files.MinValue); Assert.Equal(8.0, files.MaxValue);
                Assert.Equal("3 of 8 files", files.Value);
                Assert.Equal("40%", tree.Nodes.Single(n => n.Label == "Uploading").Value);
                var sync = tree.Nodes.Single(n => n.Label == "Syncing");
                Assert.True(sync.Role == AccessibilityRole.ProgressIndicator && sync.NumericValue is null && sync.Value is null, "indeterminate: no value");
                Assert.Equal(0, cx.Window!.TabOrder.Count, "progress bars are not tab stops");
                Assert.Throws<ArgumentOutOfRangeException>(() => Kit.ProgressBar("x", 0).Range(1, 0));
            });

            t.Test("regress/progress: the indeterminate sweep animates with paint-only frames, no render or layout, and stops when the bar goes away", () =>
            {
                bool busy = true;
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Div().Child("Header text that does not change"))
                    .Child(Kit.ProgressBar("sync", busy ? null : 100).Width(Length.Px(300)).AnchoredBy(a)));
                var d = cx.Window!.Diagnostics;
                long renders = d.RenderPasses, layouts = d.LayoutPasses, paintOnly = d.PaintOnlyFrames;
                var xs = new List<float>();
                for (int i = 0; i < 12; i++)
                {
                    cx.AdvanceClock(ProgressBar.FrameInterval);
                    cx.RunUntilParked();
                    xs.Add(Fills(cx, a).Single().Left);
                }
                Assert.Equal(renders, d.RenderPasses, "no view renders while the bar sweeps");
                Assert.Equal(layouts, d.LayoutPasses, "no layout while the bar sweeps");
                Assert.True(d.PaintOnlyFrames - paintOnly >= 10, $"one paint-only frame per frame interval: {d.PaintOnlyFrames - paintOnly} in 12");
                Assert.True(xs.Distinct().Count() >= 10, "the segment moves every frame: " + string.Join(", ", xs));
                Assert.True(xs.Zip(xs.Skip(1)).Count(p => p.Second > p.First) >= xs.Count - 2, "the segment moves left to right (one wrap allowed): " + string.Join(", ", xs));

                busy = false;
                cx.Update(_ => cx.Window!.Refresh()); cx.RunUntilParked();
                cx.AdvanceClock(ProgressBar.FrameInterval); cx.RunUntilParked();
                long frames = d.Frames;
                for (int i = 0; i < 10; i++) { cx.AdvanceClock(ProgressBar.FrameInterval); cx.RunUntilParked(); }
                Assert.Equal(frames, d.Frames, "no frames once the bar is determinate");
            });

            t.Test("indeterminate sweep: right-to-left runs the other way; reduce motion shows a still bar and requests no frames", () =>
            {
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.ProgressBar("sync", null).RightToLeft().Width(Length.Px(300)).AnchoredBy(a)));
                var xs = new List<float>();
                for (int i = 0; i < 5; i++) { cx.AdvanceClock(ProgressBar.FrameInterval); cx.RunUntilParked(); xs.Add(Fills(cx, a).Single().Left); }
                Assert.True(xs.Zip(xs.Skip(1)).Count(p => p.Second < p.First) >= xs.Count - 2, "right-to-left moves right to left (one wrap allowed): " + string.Join(", ", xs));

                var cx2 = H.Open((w, app) => Div().P(10).Child(Kit.ProgressBar("sync", null).Width(Length.Px(300))));
                cx2.Update(app => app.ReduceMotion = true);
                cx2.Update(_ => cx2.Window!.Refresh()); cx2.RunUntilParked();
                cx2.AdvanceClock(ProgressBar.FrameInterval); cx2.RunUntilParked();
                long frames = cx2.Window!.Diagnostics.Frames;
                for (int i = 0; i < 5; i++) { cx2.AdvanceClock(ProgressBar.FrameInterval); cx2.RunUntilParked(); }
                Assert.Equal(frames, cx2.Window!.Diagnostics.Frames, "no frames with reduce motion");
            });

            t.Test("regress/progress: the fill fraction is in [0, 1] for any value and range", () =>
            {
                Prop.ForAll(g => (g.Pick<double>(double.NaN, double.PositiveInfinity, double.NegativeInfinity, g.Float(-500, 500)), (double)g.Float(-100, 100), (double)g.Float(0, 300)),
                    x =>
                    {
                        var (value, min, span) = x;
                        double f = ProgressBar.Fraction(value, min, min + span);
                        Assert.True(f >= 0 && f <= 1, $"fraction {f}");
                        if (double.IsFinite(value) && span > 0 && value >= min && value <= min + span)
                            Assert.Near((float)((value - min) / span), (float)f, 1e-5f);
                    }, cases: 300);
            });
        });
    }
}
