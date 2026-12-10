using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Analyzer catalog GPX6005: Window input registrations write into the frame being built. Made outside a frame (a listener,
// an Update, a Spawn body, a next-frame callback) they land in a buffer the next frame clears, so they were dropped silently.
static class InputFrameGuardTests
{
    sealed record Ping : IAction;

    static readonly (string Name, Action<Window, App, FocusHandle> Register)[] Registrations =
    [
        ("OnMouseEvent", (w, _, _) => w.OnMouseEvent<MouseDownEvent>((_, _, _, _) => { })),
        ("OnKeyEvent", (w, _, _) => w.OnKeyEvent<KeyDownEvent>((_, _, _, _) => { })),
        ("OnModifiersChanged", (w, _, _) => w.OnModifiersChanged((_, _, _) => { })),
        ("OnAction", (w, _, _) => w.OnAction<Ping>((_, _, _, _) => { })),
        ("OnActionListener", (w, _, _) => w.OnActionListener(typeof(Ping), (_, _, _, _) => { })),
        ("SetKeyContext", (w, _, _) => w.SetKeyContext(new KeyContext("Guard"))),
        ("SetFocusHandle", (w, app, focus) => w.SetFocusHandle(focus, app)),
        ("HandleInput", (w, app, focus) => w.HandleInput(focus, null!, app)),
        ("InsertHitbox", (w, _, _) => w.InsertHitbox(new Bounds(0, 0, 10, 10))),
        ("SetCursorStyle", (w, _, _) => w.SetCursorStyle(CursorStyle.PointingHand, w.InsertHitbox(new Bounds(0, 0, 10, 10)))),
        ("SetWindowCursorStyle", (w, _, _) => w.SetWindowCursorStyle(CursorStyle.PointingHand)),
    ];

    public static void Register(TestRegistry tests)
    {
        tests.Test("guards/input-frame: window input registrations throw outside a frame and work during paint", () =>
            Prop.ForAll(g => (Index: g.Int(0, Registrations.Length - 1), NextFrame: g.Bool()), input =>
            {
                var (name, register) = Registrations[input.Index];
                using var cx = TestAppContext.New(new Size(100, 100));
                var focus = cx.New<FocusHandle>(c => c.FocusHandle()).Read(cx.App);
                int painted = 0;
                var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas((_, _, _) => 0, (_, _, w, app) =>
                {
                    w.PushDispatchNode();
                    register(w, app, focus);
                    w.PopDispatchNode();
                    painted++;
                }).Size(10))).Window;
                cx.RunUntilParked();
                Assert.True(painted > 0, $"{name}: paint ran");

                // Outside a frame: from an Update (as in a listener or Spawn body) or from a next-frame callback.
                InvalidOperationException? error = null;
                void Attempt(Window w, App app)
                {
                    try { register(w, app, focus); }
                    catch (InvalidOperationException e) { error = e; }
                }
                if (input.NextFrame)
                {
                    window.OnNextFrame(Attempt);
                    window.Refresh();
                    cx.RunUntilParked();
                }
                else cx.Update(app => Attempt(window, app));
                Assert.True(error is not null, $"{name} outside a frame did not throw");
                // SetCursorStyle needs a hitbox, and InsertHitbox throws first.
                string reported = name == "SetCursorStyle" ? "InsertHitbox" : name;
                Assert.True(error!.Message.Contains($"Window.{reported} was called outside a frame") && error.Message.Contains("Fix:"), error.Message);
            }, cases: 60));

        // The hazard itself: a key listener registered from an Update never fires. Without the guard this fails only on the
        // last assertion, after showing the listener was dropped.
        tests.Test("guards/input-frame: a key listener registered outside a frame is reported, not silently dropped", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var focus = cx.New<FocusHandle>(c => c.FocusHandle()).Read(cx.App);
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().TrackFocus(focus).Size(10))).Window;
            cx.Update(_ => focus.Focus(window));
            cx.RunUntilParked();
            int fired = 0;
            bool threw = false;
            cx.Update(_ =>
            {
                try { window.OnKeyEvent<KeyDownEvent>((_, _, _, _) => fired++); }
                catch (InvalidOperationException) { threw = true; }
            });
            window.Refresh();
            cx.RunUntilParked();
            cx.SimulateKeystrokes("a", window);
            cx.RunUntilParked();
            Assert.Equal(0, fired, "a registration made outside a frame is dropped by the next frame");
            Assert.True(threw, "the dropped registration was not reported");
        });
    }
}
