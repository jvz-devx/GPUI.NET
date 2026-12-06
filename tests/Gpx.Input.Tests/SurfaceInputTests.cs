using Gpx;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class SurfaceInputTests
{
    public static void Register(TestRegistry t) => t.Group("surface", t =>
    {
        t.Test("hit-test/pointer events arrive in surface-local device px; drags keep delivering outside; scroll in device px", () =>
        {
            SurfaceSource? src = null; FocusHandle? fh = null;
            var evs = new List<SurfacePointerEvent>();
            var (cx, h) = Harness.Open((w, c) => Div().Size(Length.Full).Flex().FlexCol()
                .Child(Div().H(20).W(10).FlexNone())
                .Child(Ui.Surface(src ??= SurfaceSource.Create(c)).Id("chart").W(100).H(50).FlexNone().TrackFocus(fh ??= c.FocusHandle())
                    .OnSurfacePointer((e, _, _) => evs.Add(e))));
            float s = cx.Window!.ScaleFactor;
            cx.SimulateMouseMove(new Point(10, 30));
            Assert.SequenceEqual(new[] { SurfacePointerKind.Enter, SurfacePointerKind.Move }, evs.Select(e => e.Kind));
            Assert.Equal(new Point(10 * s, 10 * s), evs[^1].Position, "surface-local device px");
            Assert.Equal(new Size(100 * s, 50 * s), evs[^1].SurfaceSize);
            evs.Clear();
            cx.SimulateMouseDown(new Point(10, 30));
            Assert.Equal(SurfacePointerKind.Down, evs[^1].Kind);
            Assert.Equal(MouseButton.Left, evs[^1].Button);
            Assert.True(cx.Update(app => fh!.IsFocused(cx.Window!)), "pressing a focusable surface focuses it");
            cx.SimulateMouseMove(new Point(150, 100), MouseButton.Left);
            Assert.Equal(SurfacePointerKind.Move, evs[^1].Kind);
            Assert.False(evs[^1].Inside, "drag outside keeps delivering, marked outside");
            Assert.Equal(new Point(150 * s, 80 * s), evs[^1].Position);
            cx.SimulateMouseUp(new Point(150, 100));
            Assert.SequenceEqual(new[] { SurfacePointerKind.Up, SurfacePointerKind.Leave }, evs.TakeLast(2).Select(e => e.Kind));
            evs.Clear();
            cx.SimulateMouseMove(new Point(300, 200));
            Assert.Equal(0, evs.Count, "no events outside without a press");
            cx.SimulateMouseMove(new Point(20, 30));
            cx.SimulateScroll(new Point(20, 30), new Point(0, -3));
            Assert.Equal(SurfacePointerKind.Scroll, evs[^1].Kind);
            Assert.Equal(new Point(0, -3 * s), evs[^1].ScrollDelta);
        });

        t.Test("focus/a focused surface receives keys and actions; Tab reaches it; occluding overlay blocks its pointer events", () =>
        {
            SurfaceSource? src = null; FocusHandle? fh = null, other = null;
            var keys = new List<string>(); int downs = 0; bool overlay = false;
            var (cx, h) = Harness.Open((w, c) => Div().Size(Length.Full).Relative()
                .Child(Div().Id("other").W(30).H(20).TrackFocus(other ??= c.FocusHandle().TabStop(true)))
                .Child(Ui.Surface(src ??= SurfaceSource.Create(c)).Id("chart").Absolute().Left(0).Top(40).W(100).H(50)
                    .TrackFocus(fh ??= c.FocusHandle().TabStop(true)).KeyContext("Chart")
                    .OnKeyDown((e, _, _) => keys.Add(e.Keystroke.ToString()))
                    .OnSurfacePointer((e, _, _) => { if (e.Kind == SurfacePointerKind.Down) downs++; }))
                .When(overlay, d => d.Child(Div().Id("modal").Absolute().Left(0).Top(0).W(400).H(300).Occlude())));
            cx.Update(app => other!.Focus(cx.Window!));
            cx.RunUntilParked();
            cx.SimulateKeystrokes("tab");
            Assert.True(cx.Update(app => fh!.IsFocused(cx.Window!)), "Tab moves focus to the surface");
            Assert.Equal("Chart", cx.Window!.KeyContextPath());
            cx.SimulateKeystrokes("left x");
            Assert.SequenceEqual(new[] { "left", "x" }, keys);
            cx.SimulateClick(new Point(10, 60));
            Assert.Equal(1, downs);
            overlay = true; cx.Window!.Refresh(); cx.RunUntilParked();
            cx.SimulateClick(new Point(10, 60));
            Assert.Equal(1, downs, "an occluding overlay above the surface takes the pointer");
        });
    });
}
