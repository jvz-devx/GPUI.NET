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
                    // 418db0f: a closed window takes no new callback (it would never run, and the window would keep it alive).
                    var late = RegisterLate(window);
                    test.RunUntilParked();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    Assert.False(late.TryGetTarget(out _), "a callback registered after the close is still held by the window");
                    Assert.False(window.IsDirty, "a callback registered after the close made the window dirty");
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

        // fix 7e66a4a, fa7d80c: a throwing focus listener skipped later listeners and the present; a failing present lost the
        // focus listener errors
        tests.Test("regress/focus-events: each matching listener runs once per change, the frame presents and errors are kept", () =>
            Prop.ForAll(g => (Listeners: g.List(1, 6, g => (Target: g.Int(0, 3), In: g.Bool(), Throws: g.Chance(0.4))),
                Moves: g.List(1, 5, g => (Target: g.Int(-1, 2), PresentFails: g.Chance(0.25)))), input =>
            {
                using var test = TestAppContext.New();
                var handles = Enumerable.Range(0, 4).Select(_ => test.App.FocusHandle()).ToArray();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(100).TrackFocus(handles[3])
                    .Child(Ui.Div().Size(10).TrackFocus(handles[0]))
                    .Child(Ui.Div().Size(10).TrackFocus(handles[1]))
                    .Child(Ui.Div().Size(10).TrackFocus(handles[2])))).Window;
                var platform = test.PlatformWindow(window);
                test.RunUntilParked();
                var calls = new int[input.Listeners.Count];
                var raised = new List<Exception>();
                for (int i = 0; i < input.Listeners.Count; i++)
                {
                    int index = i;
                    var (target, entering, throws) = input.Listeners[i];
                    void Ran()
                    {
                        calls[index]++;
                        if (!throws) return;
                        var error = new InvalidOperationException($"listener {index} failed");
                        raised.Add(error);
                        throw error;
                    }
                    if (entering) window.OnFocusIn(handles[target], test.App, (_, _) => Ran());
                    else window.OnFocusOut(handles[target], test.App, (_, _, _) => Ran());
                }
                static int[] Path(int target) => target < 0 ? [] : [3, target];
                int current = -1;
                foreach (var (target, presentFails) in input.Moves)
                {
                    var before = Path(current);
                    var after = Path(target);
                    var expected = new int[calls.Length];
                    for (int i = 0; i < calls.Length; i++)
                    {
                        var (handle, entering, _) = input.Listeners[i];
                        bool wasIn = before.Contains(handle), isIn = after.Contains(handle);
                        expected[i] = calls[i] + (entering ? (!wasIn && isIn ? 1 : 0) : (wasIn && !isIn ? 1 : 0));
                    }
                    raised.Clear();
                    var presentFailure = new InvalidOperationException("present failed");
                    if (presentFails) window.Inspector = new FailingInspector(presentFailure);
                    int draws = platform.DrawCount;
                    if (target < 0) window.Blur(); else window.Focus(handles[target]);
                    Exception? thrown = null;
                    try { test.RunUntilParked(); }
                    catch (InvalidOperationException error) { thrown = error; }
                    window.Inspector = null;
                    current = target;

                    Assert.SequenceEqual(expected, calls, "listener calls");
                    if (!before.SequenceEqual(after)) Assert.True(platform.DrawCount > draws, "the focus frame was not presented");
                    if (presentFails && platform.DrawCount > draws)
                    {
                        Assert.True(ReferenceEquals(presentFailure, thrown), $"expected the present failure, got {thrown?.Message ?? "nothing"}");
                        var kept = thrown!.Data["Gpx.CleanupErrors"] as List<Exception> ?? [];
                        foreach (var error in raised) Assert.True(kept.Contains(error), $"{error.Message} was lost behind the present failure");
                    }
                    else if (raised.Count > 0) Assert.True(ReferenceEquals(raised[0], thrown), $"expected {raised[0].Message}, got {thrown?.Message ?? "nothing"}");
                    test.RunUntilParked();
                }
            }, cases: 100));

        // fix 62bb6ba: replaced, answered and closed fallback prompts leaked their views
        tests.Test("regress/prompts: fallback views live only while shown, caller views survive and every prompt completes", () =>
            Prop.ForAll(g => g.List(1, 8, g => g.Pick("fallback", "owned", "answer", "pump")), ops =>
            {
                using var test = TestAppContext.New();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                test.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
                var focus = test.App.FocusHandle();
                var view = test.New(() => new OwnedPromptView(focus));
                test.RunUntilParked();
                int baseline = test.App.EntityCount;
                var done = new List<(Task<int> Task, int? Answer)>();
                (Task<int> Task, bool Fallback)? shown = null;
                foreach (var op in ops)
                {
                    switch (op)
                    {
                        case "fallback" or "owned":
                            if (op == "owned") test.App.SetPromptBuilder((_, _, _, _, handle, owner, app) => handle.WithView(view, focus, owner, app));
                            else test.App.ResetPromptBuilder();
                            if (shown is { } replaced) done.Add((replaced.Task, null));
                            shown = (window.Prompt(PromptLevel.Info, "Continue?", null, PromptButton.Ok("OK"), PromptButton.Cancel("Cancel")), op == "fallback");
                            break;
                        case "answer" when shown is { } open:
                            if (open.Fallback) test.SimulateKeystrokes("enter", window);
                            else view.Update(test.App, (_, context) => context.Emit(new PromptResponse(0)));
                            done.Add((open.Task, 0));
                            shown = null;
                            break;
                    }
                    test.RunUntilParked();
                    Assert.Equal(baseline + (shown is { Fallback: true } ? 1 : 0), test.App.EntityCount, $"entities after {op}");
                    Assert.False(view.IsReleased, "the caller-owned prompt view was released");
                    foreach (var (task, answer) in done)
                        Assert.True(answer is { } index ? task.IsCompletedSuccessfully && task.Result == index : task.IsCanceled, "a finished prompt did not complete");
                    if (shown is { } pending) Assert.False(pending.Task.IsCompleted, "the shown prompt completed early");
                }
                window.Close();
                test.RunUntilParked();
                if (shown is { } last) Assert.True(last.Task.IsCanceled, "closing did not cancel the shown prompt");
                Assert.Equal(baseline - 1, test.App.EntityCount);
                Assert.False(view.IsReleased, "the caller-owned prompt view was released");
            }, cases: 60));

        // fix 4a6b9a7, 6bd03ca: replacing a root leaked the previous replacement or released the typed root, and replacement
        // roots outlived their window
        tests.Test("regress/replace-root: only the current replacement and the typed root stay alive and close releases both", () =>
            Prop.ForAll(g => g.List(0, 5, g => g.Pick("replace", "nested", "close-inside")), ops =>
            {
                using var test = TestAppContext.New();
                var handle = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
                var window = handle.Window;
                test.RunUntilParked();
                int baseline = test.App.EntityCount;
                var replaced = new List<Entity<FnView>>();
                Entity<FnView>? current = null;
                foreach (var op in ops)
                {
                    if (op == "close-inside")
                    {
                        var root = window.Root;
                        Assert.Throws<InvalidOperationException>(() => window.ReplaceRoot<FnView>(test.App, (owner, _) =>
                        {
                            owner.Close();
                            return new FnView((_, _, _) => Ui.Div());
                        }));
                        Assert.True(ReferenceEquals(root, window.Root), "a builder that closed the window published its view");
                        break;
                    }
                    Entity<FnView>? inner = null;
                    var next = window.ReplaceRoot<FnView>(test.App, (owner, context) =>
                    {
                        if (op == "nested") inner = owner.ReplaceRoot<FnView>(context, (_, _) => new FnView((_, _, _) => Ui.Div()));
                        return new FnView((_, _, _) => Ui.Div());
                    });
                    if (current is not null) replaced.Add(current);
                    if (inner is not null) replaced.Add(inner);
                    current = next;
                    test.RunUntilParked();
                    Assert.Equal(baseline + 1, test.App.EntityCount);
                    Assert.True(ReferenceEquals(next, window.Root!.Entity), "the last replacement is not the root");
                    Assert.False(handle.RootView.IsReleased, "the typed root was released");
                    foreach (var old in replaced) Assert.True(old.IsReleased, "a replaced root is still alive");
                }
                if (!window.IsClosed) window.Close();
                test.RunUntilParked();
                Assert.Equal(0, test.App.EntityCount);
                Assert.True(handle.RootView.IsReleased && (current?.IsReleased ?? true), "close did not release the roots");
            }));

        // fix abd1c00: element state was lost on a throw, leaked when the window closed inside its callback, or borrowed twice
        tests.Test("regress/element-state: each state is disposed exactly once and a throw keeps the prior state", () =>
            Prop.ForAll(g => g.List(1, 10, g => (Key: g.Int(0, 2), Op: g.Pick("keep", "replace", "throw", "nested", "close", "close-throw"))), ops =>
            {
                using var test = TestAppContext.New();
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
                var ids = Enumerable.Range(0, 3).Select(i => new GlobalElementId(new ElementId("regress-state-" + i))).ToArray();
                var held = new OwnedState?[3];
                var all = new List<OwnedState>();
                OwnedState New() { var state = new OwnedState(); all.Add(state); return state; }
                foreach (var (key, op) in ops)
                {
                    var failure = new InvalidOperationException("state callback failed");
                    OwnedState? stored = null;
                    Exception? thrown = null;
                    try
                    {
                        window.WithElementState<OwnedState, bool>(ids[key], (prior, owner) =>
                        {
                            Assert.True(ReferenceEquals(held[key], prior), "the borrowed state is not the one last stored");
                            switch (op)
                            {
                                case "replace": return (true, stored = New());
                                case "throw": throw failure;
                                case "nested":
                                    Assert.Throws<InvalidOperationException>(() => owner.WithElementState<OwnedState, bool>(ids[key], (_, _) => (true, New())));
                                    break;
                                case "close": owner.Close(); break;
                                case "close-throw": owner.Close(); throw failure;
                            }
                            return (true, stored = prior ?? New());
                        });
                    }
                    catch (InvalidOperationException error) when (ReferenceEquals(error, failure)) { thrown = error; }
                    if (op is "throw" or "close-throw") Assert.True(ReferenceEquals(failure, thrown), "the callback failure was not rethrown");
                    if (window.IsClosed) break;
                    if (stored is not null) held[key] = stored;
                    foreach (var state in all) Assert.Equal(held.Contains(state) ? 0 : 1, state.Disposals, "disposals of a state while open");
                }
                if (!window.IsClosed) window.Close();
                foreach (var state in all) Assert.Equal(1, state.Disposals, "disposals after close");
            }));
    }

    sealed class FailingInspector(Exception failure) : IWindowInspector
    {
        public bool CaptureNodes => false;
        public void OnFrame(Window window, FrameReport report) => throw failure;
    }

    sealed class OwnedPromptView(FocusHandle focus) : IRender<OwnedPromptView>, IEventEmitter<PromptResponse>
    {
        public IIntoElement Render(Window window, Context<OwnedPromptView> cx) => Ui.Div().TrackFocus(focus);
    }

    sealed class OwnedState : IDisposable
    {
        public int Disposals;
        public void Dispose() => Disposals++;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference<object> RegisterLate(Window window)
    {
        var payload = new object();
        window.OnNextFrame((_, _) => GC.KeepAlive(payload));
        return new WeakReference<object>(payload);
    }
}
