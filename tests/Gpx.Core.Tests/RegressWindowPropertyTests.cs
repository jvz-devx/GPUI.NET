using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Property tests that pin fixed window lifecycle and frame scheduling bugs. Each test names the fixing commits above it.
static class RegressWindowPropertyTests
{
    public static void Register(TestRegistry tests)
    {
        // fix 418db0f, 32941b1, 36bd74f: a close stopped too late, a throw skipped later callbacks or stranded pending work
        tests.Test("regress/next-frame: callbacks run once in order up to a close and a failure never strands pending work", () =>
            Prop.ForAll(g => (Notify: g.Bool(), Ops: g.List(1, 6, g => g.Pick("ok", "throw", "notify", "close"))), input =>
            {
                using var test = TestAppContext.New();
                var model = test.New(() => new Counter());
                int renders = 0;
                var window = test.OpenWindow(() => new FnView((_, _, cx) =>
                {
                    renders++;
                    return Ui.Div().Size(10 + model.Read(cx).Count).Bg(Rgba.Black);
                })).Window;
                var platform = test.PlatformWindow(window);
                test.RunUntilParked();
                var ops = input.Ops;
                var ran = new int[ops.Count];
                Exception? expected = null;
                test.Update(app =>
                {
                    if (input.Notify) model.Update(app, (value, context) => { value.Count++; context.Notify(); });
                    for (int i = 0; i < ops.Count; i++)
                    {
                        int index = i;
                        window.OnNextFrame((current, app) =>
                        {
                            ran[index]++;
                            switch (ops[index])
                            {
                                case "throw":
                                    var error = new InvalidOperationException($"callback {index} failed");
                                    expected ??= error;
                                    throw error;
                                case "notify": model.Update(app, (value, context) => { value.Count++; context.Notify(); }); break;
                                case "close": current.Close(); break;
                            }
                        });
                    }
                });
                int closeAt = ops.IndexOf("close");
                int rendersBefore = renders, drawsBefore = platform.DrawCount;
                Exception? thrown = null;
                try { test.RunUntilParked(); }
                catch (InvalidOperationException error) { thrown = error; }

                for (int i = 0; i < ops.Count; i++)
                    Assert.Equal(closeAt >= 0 && i > closeAt ? 0 : 1, ran[i]);
                Assert.True(ReferenceEquals(expected, thrown), $"expected {expected?.Message ?? "no error"}, got {thrown?.Message ?? "no error"}");
                if (closeAt >= 0)
                {
                    Assert.True(window.IsClosed);
                    Assert.Equal(rendersBefore, renders);
                    Assert.Equal(drawsBefore, platform.DrawCount);
                    return;
                }
                test.RunUntilParked();
                Assert.False(window.IsDirty, "the window is still dirty after the pump");
                Assert.True(platform.DrawCount > drawsBefore, "no frame was presented after the callbacks");
                Assert.Equal(10f + model.Read(test.App).Count, platform.LastScene!.Quads[0].Bounds.Width);
            }, cases: 100));

        // fix 0bc7a6f, 82a6a29, 7acb2ed, 4d46380: platform callbacks and frames ran inside an update or an input walk, or a
        // frame blocked by an input walk waited for a later turn
        tests.Test("regress/frame-blocking: updates and input walks never draw or observe mid-walk and present within the turn", () =>
            Prop.ForAll(g => g.List(1, 8, g => (Kind: g.Pick("update", "key", "action", "pump"),
                Steps: g.List(0, 4, g => (Op: g.Pick("resize", "move", "force", "refresh", "notify", "paint"), W: g.Int(50, 400), H: g.Int(50, 300))))), script =>
            {
                using var test = TestAppContext.New(new Size(300, 200));
                var model = test.New(() => new Counter());
                var focus = test.App.FocusHandle();
                var violations = new List<string>();
                var order = new List<string>();
                bool inUpdate = false, inWalk = false;
                (string Op, int W, int H)[] walkSteps = [];
                HeadlessWindow platform = null!;
                void Check(string what) { if (inUpdate || inWalk) violations.Add($"{what} ran inside {(inUpdate ? "an update" : "an input walk")}"); }
                void Inner(Window window, App app)
                {
                    order.Add("inner");
                    inWalk = true;
                    foreach (var step in walkSteps) Run(step, window, app);
                }
                void Run((string Op, int W, int H) step, Window window, App app)
                {
                    switch (step.Op)
                    {
                        case "resize": window.Resize(new Size(step.W, step.H)); break;
                        case "move": platform.OnMoved!(); break;
                        case "force": platform.ProcessFrameRequest(force: true); break;
                        case "refresh": window.Refresh(); break;
                        case "notify": model.Update(app, (value, context) => { value.Count++; context.Notify(); }); break;
                        case "paint": window.Draw(paintOnly: true); break;
                    }
                }
                var handle = test.OpenWindow((window, app) => app.New<FnView>(cx =>
                {
                    cx.ObserveWindowBounds(window, (_, _, _) => Check("a bounds observer"));
                    return new FnView((_, _, context) =>
                    {
                        Check("render");
                        return Ui.Div().SizeFull()
                            .OnKeyDown((_, _, _) => { order.Add("outer"); inWalk = false; })
                            .OnAction<WindowActions.FocusNext>((_, _, _) => { order.Add("outer"); inWalk = false; })
                            .Child(Ui.Div().Size(10 + model.Read(context).Count).Bg(Rgba.Black).TrackFocus(focus)
                                .OnKeyDown((_, current, app) => Inner(current, app))
                                .OnAction<WindowActions.FocusNext>((_, current, app) => { Inner(current, app); app.Propagate(); }));
                    });
                }));
                var window = handle.Window;
                platform = test.PlatformWindow(window);
                test.RunUntilParked();
                test.Update(_ => focus.Focus(window));
                test.RunUntilParked();

                foreach (var (kind, steps) in script)
                {
                    switch (kind)
                    {
                        case "update":
                            test.Update(app =>
                            {
                                inUpdate = true;
                                try { foreach (var step in steps) Run(step, window, app); }
                                finally { inUpdate = false; }
                            });
                            break;
                        case "key":
                            walkSteps = steps.Where(step => step.Op != "resize" && step.Op != "move").ToArray();
                            order.Clear();
                            long frames = window.FrameCount;
                            platform.SimulateInput(new KeyDownEvent(Keystroke.Parse("a")));
                            Assert.Equal("inner,outer", string.Join(",", order));
                            if (walkSteps.Any(step => step.Op is "force" or "paint"))
                                Assert.True(window.FrameCount > frames, "a frame blocked by the input walk was not presented in the same turn");
                            platform.SimulateInput(new KeyUpEvent(Keystroke.Parse("a")));
                            break;
                        case "action":
                            walkSteps = steps.Where(step => step.Op != "resize" && step.Op != "move").ToArray();
                            order.Clear();
                            window.DispatchActionNow(new WindowActions.FocusNext(), test.App);
                            Assert.Equal("inner,outer", string.Join(",", order));
                            break;
                        default: test.RunUntilParked(); break;
                    }
                    Assert.Equal(0, violations.Count, string.Join("; ", violations));
                }
                test.RunUntilParked();
                Assert.Equal(0, violations.Count, string.Join("; ", violations));
                Assert.False(window.IsDirty, "the window is still dirty after the pump");
                var scene = test.Scene(window)!;
                Assert.Equal(new IntSize((int)window.ViewportSize.Width, (int)window.ViewportSize.Height), scene.ViewportSize);
                Assert.Equal(10f + model.Read(test.App).Count, scene.Quads[0].Bounds.Width);
            }, cases: 100));
    }
}
