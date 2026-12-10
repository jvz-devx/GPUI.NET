using Gpx;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

// Property tests for historical fixes pinned by R12-SUSPECTS.
static class RegressSuspectsInputTests
{
    public static void Register(TestRegistry t) => t.Group("regress/inspector layout styles", t =>
    {
        // ef78ce2: with the inspector on, a hover or press whose style only paints ran a paint-only frame, so the inspector
        // reported the layout style from before the state change (Interactivity RefreshActive and Window.UpdateHoverWatches)
        t.Test("after any mix of hovers and presses on paint-only state styles the inspector's styles match a full refresh", () =>
            Prop.ForAll(g => (Boxes: g.List(1, 4, g => (Hover: g.Bool(), Active: g.Bool())),
                Events: g.List(1, 8, g => (Kind: g.Int(0, 2), Box: g.Int(-1, 3)))), c =>
            {
                using var cx = TestAppContext.New(new Size(400, 100));
                var win = cx.OpenWindow(() => new TestView((w, vc) =>
                {
                    var root = Div().Flex().FlexRow();
                    for (int i = 0; i < c.Boxes.Count; i++)
                    {
                        int k = i;
                        var box = Div().Id("b" + k).W(80).H(80).Bg(Rgba.FromRgb((uint)(0x101010 * (k + 1))));
                        if (c.Boxes[i].Hover) box.Hover(s => s.Bg(Rgba.FromRgb((uint)(0x200000 + k))));
                        if (c.Boxes[i].Active) box.Active(s => s.Bg(Rgba.FromRgb((uint)(0x002000 + k))));
                        root.Child(box);
                    }
                    return root;
                })).Window;
                win.Diagnostics.Enabled = true;
                cx.Update(_ => win.Refresh());
                cx.RunUntilParked();
                var pw = cx.PlatformWindow(win);
                List<(string, Background?)> Styles() =>
                    [.. win.Diagnostics.Nodes.Where(n => n.Id is not null).Select(n => (n.Id!.ToString()!, n.LayoutStyle?.Background))];
                bool pressed = false;
                foreach (var (kind, box) in c.Events)
                {
                    var p = box >= 0 && box < c.Boxes.Count ? new Point(80 * box + 40, 40) : new Point(380, 90);
                    if (kind == 1 && !pressed) { pw.SimulateInput(new MouseDownEvent(MouseButton.Left, p, default)); pressed = true; }
                    else if (kind == 2 && pressed) { pw.SimulateInput(new MouseUpEvent(MouseButton.Left, p, default)); pressed = false; }
                    else pw.SimulateInput(new MouseMoveEvent(p, pressed ? MouseButton.Left : null, default));
                    cx.RunUntilParked();
                    var seen = Styles();
                    cx.Update(_ => win.Refresh());
                    cx.RunUntilParked();
                    Assert.SequenceEqual(Styles(), seen, $"after {(kind, box)}: the inspector's layout styles are those of a full refresh");
                }
            }, cases: 120));
    });
}
