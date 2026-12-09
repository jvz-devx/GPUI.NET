using Gpx;
using Gpx.ComponentKit;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

/// <summary>OS file drops, force-touch pressure, pinch, and the platform accessibility adapter.</summary>
static class ExternalInputTests
{
    public static void Register(TestRegistry t)
    {
        t.Group("filedrop", t =>
        {
            t.Test("os-files/dropped on an OnDrop<ExternalPaths> target; DragOver style while over; exit cancels; outside is refused", () =>
            {
                var over = Rgba.FromRgb(0x00aa00);
                var dropped = new List<string>();
                var (cx, h) = Harness.Open((w, c) => Div().Flex().FlexRow()
                    .Child(Div().Id("elsewhere").W(100).H(100))
                    .Child(Div().Id("target").W(100).H(100).Bg(Rgba.White)
                        .DragOver<ExternalPaths>(s => s.Bg(over))
                        .OnDrop<ExternalPaths>((p, _, _) => dropped.AddRange(p.Paths))));
                var w = cx.Window!;
                cx.SimulateFileDragOver(new Point(150, 50), ["/tmp/a.txt", "/tmp/b.png"]);
                Assert.True(w.ActiveDrag?.Value is ExternalPaths, "the OS drag is the active drag");
                Assert.True(InteractionTests.HasQuad(cx, over), "drag-over style while files hover the target");
                cx.SimulateFileDragExit();
                Assert.True(w.ActiveDrag is null, "exit cancels");
                Assert.False(InteractionTests.HasQuad(cx, over));
                Assert.Equal(0, dropped.Count);

                Assert.False(cx.SimulateFileDrop(new Point(50, 50), ["/tmp/a.txt"]), "no drop target there: refused");
                Assert.True(w.ActiveDrag is null);
                Assert.Equal(0, dropped.Count);

                Assert.True(cx.SimulateFileDrop(new Point(150, 50), ["/tmp/a.txt", "/tmp/b.png"]), "target took the files");
                Assert.SequenceEqual(new[] { "/tmp/a.txt", "/tmp/b.png" }, dropped);
                Assert.True(w.ActiveDrag is null);
                Assert.False(InteractionTests.HasQuad(cx, over));
            });
        });

        t.Group("gestures", t =>
        {
            t.Test("pressure+pinch/reach the hovered element (capture before bubble); pinch capture sees every pinch", () =>
            {
                var log = new List<string>();
                var (cx, h) = Harness.Open((w, c) => Div().Id("outer").Size(300)
                    .CapturePinch((e, _, _) => log.Add($"capture-pinch {e.Delta}"))
                    .CaptureMousePressure((e, _, _) => log.Add("capture-pressure"))
                    .Child(Div().Id("inner").W(100).H(100)
                        .OnMousePressure((e, _, _) => log.Add($"pressure {e.Stage} {e.Pressure}"))
                        .OnPinch((e, _, _) => log.Add($"pinch {e.Delta} {e.Phase}"))));
                cx.SimulateMouseMove(new Point(50, 50));
                cx.SimulateMousePressure(new Point(50, 50), 0.5f, PressureStage.Force);
                Assert.SequenceEqual(new[] { "capture-pressure", "pressure Force 0.5" }, log);
                log.Clear();
                cx.SimulatePinch(new Point(50, 50), 0.25f, TouchPhase.Started);
                Assert.SequenceEqual(new[] { "capture-pinch 0.25", "pinch 0.25 Started" }, log);
                log.Clear();
                cx.SimulatePinch(new Point(250, 250), -0.1f);
                Assert.SequenceEqual(new[] { "capture-pinch -0.1" }, log, "outside inner: only the capture listener");
            });
        });

        t.Group("a11y-platform", t =>
        {
            t.Test("adapter/IPlatformWindow.Accessibility gets an adapter: Active, Tree, TreeChanged and Perform map to the window", () =>
            {
                int saves = 0;
                var (cx, h) = Harness.Open((w, c) => Div().Id("root").Child(Kit.Button("Save").Id("save").OnClick((_, _, _) => saves++)));
                var w = cx.Window!;
                var ax = w.PlatformAccessibility;
                Assert.True(ax is not null, "adapter created on the first frame");
                Assert.False(ax!.Active);
                int changes = 0; AccessibilityTree? last = null;
                ax.TreeChanged += tree => { changes++; last = tree; };
                ax.Active = true;
                cx.RunUntilParked();
                Assert.True(w.AccessibilityActive, "Active turns collection on");
                Assert.Equal(1, changes);
                Assert.True(ReferenceEquals(last, ax.Tree) && ax.Tree.Find("view-1/root/save") is { Role: AccessibilityRole.Button });
                Assert.True(ax.Perform("view-1/root/save", AccessibilityAction.Click), "press through the platform adapter");
                Assert.Equal(1, saves);
                Assert.False(ax.Perform("view-1/root/gone", AccessibilityAction.Click));
            });
        });
    }
}
