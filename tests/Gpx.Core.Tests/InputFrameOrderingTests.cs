using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class InputFrameOrderingTests
{
    public static void Register(TestRegistry tests) => tests.Group("input frame ordering", tests =>
    {
        foreach (var route in new[] { "key", "action", "mouse", "immediate action with direct paint" })
            tests.Test($"{route} bubbles before a synchronous frame can replace the input tree", () =>
            {
                using var test = TestAppContext.New(new Size(300, 200));
                var focus = test.App.FocusHandle();
                var order = new List<string>();
                HeadlessWindow platform = null!;
                bool renderedInside = false;
                void Inner(Window window)
                {
                    order.Add("inner");
                    var before = window.FrameCount;
                    if (route == "immediate action with direct paint") window.Draw(paintOnly: true);
                    else platform.ProcessFrameRequest(force: true);
                    renderedInside = before != window.FrameCount;
                }

                var handle = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().SizeFull()
                    .OnKeyDown((_, _, _) => order.Add("outer"))
                    .OnAction<WindowActions.FocusNext>((_, _, _) => order.Add("outer"))
                    .OnMouseDown(MouseButton.Left, (_, _, _) => order.Add("outer"))
                    .Child(Ui.Div().W(100).H(100).TrackFocus(focus)
                        .OnKeyDown((_, window, _) => Inner(window))
                        .OnAction<WindowActions.FocusNext>((_, window, app) => { Inner(window); app.Propagate(); })
                        .OnMouseDown(MouseButton.Left, (_, window, _) => Inner(window)))));
                var window = handle.Window;
                platform = test.PlatformWindow(window);
                test.RunUntilParked();
                test.Update(_ => focus.Focus(window));
                test.RunUntilParked();
                var before = window.FrameCount;

                switch (route)
                {
                    case "key": test.SimulateKeystrokes("a", window); break;
                    case "action": window.DispatchAction(new WindowActions.FocusNext(), test.App); break;
                    case "mouse": test.SimulateMouseDown(new Point(10, 10), window: window); break;
                    default: window.DispatchActionNow(new WindowActions.FocusNext(), test.App); break;
                }

                Assert.False(renderedInside);
                Assert.Equal("inner,outer", string.Join(",", order));
                test.RunUntilParked();
                Assert.Equal(before + 1, window.FrameCount);
            });
    });
}
