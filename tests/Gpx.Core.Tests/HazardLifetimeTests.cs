namespace Gpx.Core.Tests;

// R11 lifetime hunt: callbacks must not outlive the entity, window or app that registered them.
static class HazardLifetimeTests
{
    public static void Register(TestRegistry tests)
    {
        // fix "R11-HAZ: Cancel app-level observers when the entity that registered them is released"
        tests.AppProperty("regress/lifetime: app observers registered from an entity context stop when the entity is released",
            g => (Kind: g.Int(0, 5), FireBefore: g.Bool(), Owned: g.Bool()), (input, test) =>
            {
                int calls = 0, fired = 0;
                Subscription? sub = null;
                var parent = test.New(() => new Counter());
                var observer = test.Update(app =>
                {
                    if (input.Owned) return parent.Update(app, (_, cx) => cx.New<Counter>(c => { sub = Observe(c, input.Kind, () => calls++); return new Counter(); }));
                    return app.New<Counter>(c => { sub = Observe(c, input.Kind, () => calls++); return new Counter(); });
                });
                test.RunUntilParked();
                if (input.FireBefore)
                {
                    Fire(test, input.Kind, ref fired);
                    Assert.Equal(1, calls, "a live entity's observer runs");
                }
                test.UpdateAndDrain(app => (input.Owned ? (AnyEntity)parent : observer).Release(app));
                int before = calls;
                Fire(test, input.Kind, ref fired);
                Assert.Equal(before, calls, $"observer kind {input.Kind} ran after its entity was released");
                Assert.False(sub!.IsActive, "subscription still active after its entity was released");
            }, cases: 60);

        // fix "R11-HAZ: Load cached images outside the requesting spawn's scope"
        tests.AppProperty("regress/lifetime: an image first requested from a cancelled spawn still finishes loading",
            g => (DelayMs: g.Int(1, 5000), Pixels: g.Int(1, 8)), (input, test) =>
            {
                var source = ImageSource.Bytes($"cancelled-{input.Pixels}", HeadlessPng.Encode(new RgbaImage(input.Pixels, 1, new byte[input.Pixels * 4])));
                var owner = test.New(() => new Counter());
                test.Update(app => owner.Update(app, (_, cx) => cx.Spawn(async (_, a) =>
                {
                    try { await a.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(input.DelayMs)); }
                    catch (OperationCanceledException) { a.PreloadImage(source); }
                })));
                test.RunUntilParked();
                test.UpdateAndDrain(app => owner.Release(app));
                Assert.True(test.App.ImageState(source) != ImageLoadState.None, "the cancelled spawn's cleanup requested the image");
                test.AdvanceClock(TimeSpan.FromSeconds(10));
                test.RunUntilParked();
                Assert.Equal(ImageLoadState.Loaded, test.App.ImageState(source), "a shared image load must not die with the requesting spawn");
            }, cases: 40);

        // fix "R11-HAZ: Run release callbacks before the platform stops when quit is queued inside an update"
        tests.AppProperty("regress/lifetime: quit runs quit hooks, then release callbacks, then stops the platform, from any depth",
            g => (Where: g.Int(0, 3), Entities: g.Int(1, 5), DeferAfter: g.Bool()), (input, test) =>
            {
                var log = new List<string>();
                var core = test.App.Core;
                test.Platform.OnQuit(() => log.Add("platform"));
                var entities = new List<Entity<Counter>>();
                for (int i = 0; i < input.Entities; i++)
                {
                    int id = i;
                    entities.Add(test.New<Counter>(cx =>
                    {
                        cx.OnRelease((_, _) => log.Add(core.ShutDown ? "late release" : "release"));
                        cx.OnAppQuit((_, _) => log.Add("hook"));
                        return new Counter();
                    }));
                }
                test.RunUntilParked();
                void Quit(App app)
                {
                    app.Quit();
                    if (input.DeferAfter && input.Where != 0) app.Defer(_ => log.Add(core.ShutDown ? "late defer" : "defer"));
                }
                switch (input.Where)
                {
                    case 0: Quit(test.App); break;
                    case 1: test.Update(Quit); break;
                    case 2: entities[0].Update(test.App, (_, cx) => Quit(cx)); break;
                    default: test.Update(app => app.Defer(Quit)); break;
                }
                test.RunUntilParked();
                Assert.True(test.Platform.IsQuit, "platform quit");
                Assert.False(log.Any(entry => entry.StartsWith("late", StringComparison.Ordinal)), "a callback ran after shutdown: " + string.Join(",", log));
                var order = log.Where(entry => entry != "defer").ToArray();
                var expected = Enumerable.Repeat("hook", input.Entities).Concat(Enumerable.Repeat("release", input.Entities)).Append("platform").ToArray();
                Assert.Equal(string.Join(",", expected), string.Join(",", order));
            }, cases: 80);

        // fix "R11-HAZ: Close a window whose root view is released"
        tests.AppProperty("regress/lifetime: releasing a window's current root view closes the window instead of failing every frame",
            g => (Kind: g.Int(0, 2), DrawFirst: g.Bool(), InEffect: g.Bool(), Others: g.Int(0, 2)), (input, test) =>
            {
                var others = Enumerable.Range(0, input.Others).Select(_ => test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10))).Window).ToList();
                var handle = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(20)));
                var window = handle.Window;
                if (input.DrawFirst) test.RunUntilParked();
                AnyEntity? replacement = null;
                if (input.Kind > 0) test.Update(app => replacement = window.ReplaceRoot<FnView>(app, (_, _) => new FnView((_, _, _) => Ui.Div().Size(30))));
                if (input.DrawFirst) test.RunUntilParked();
                int closed = 0;
                test.Update(app => app.OnWindowClosed((_, id) => { if (id == window.Id) closed++; }));
                // Kind 0 releases the original root, 1 the replacement (the current root), 2 the original after it was replaced.
                AnyEntity victim = input.Kind == 1 ? replacement! : handle.RootView;
                bool current = input.Kind != 2;
                test.Update(app =>
                {
                    if (input.InEffect) app.Defer(a => victim.Release(a));
                    else victim.Release(app);
                });
                test.RunUntilParked();
                Assert.Equal(current, window.IsClosed, current ? "the window closes with its root view" : "a replaced root's release leaves the window open");
                Assert.Equal(current ? 1 : 0, closed, "window-closed observers");
                if (!current) { test.Draw(window); test.RunUntilParked(); }
                foreach (var other in others) { Assert.False(other.IsClosed, "other windows stay open"); test.Draw(other); }
            }, cases: 40);

        // fix "R11-HAZ: Cancel an in-window prompt whose caller-owned view was released"
        tests.Test("regress/lifetime: releasing a caller-owned prompt view cancels the prompt and frames keep drawing", () =>
            Prop.ForAll(g => (DrawFirst: g.Bool(), Prompts: g.Int(1, 3), Size: g.Float(50, 600), HadFocus: g.List(3, 3, h => h.Bool())), input =>
            {
                using var test = TestAppContext.New(new Size(input.Size, input.Size));
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(20))).Window;
                test.RunUntilParked();
                var focus = test.App.FocusHandle();
                var before = test.App.FocusHandle();
                Entity<PromptView>? view = null;
                test.App.SetPromptBuilder((_, _, _, _, handle, win, app) =>
                {
                    view = app.New(() => new PromptView(focus));
                    return handle.WithView(view, focus, win, app);
                });
                for (int i = 0; i < input.Prompts; i++)
                {
                    // Before the prompt, another element's handle has focus, or nothing does. The cancel gives it back
                    // (cbf5743 left focus on the released prompt's handle).
                    bool hadFocus = input.HadFocus[i];
                    test.Update(_ => { if (hadFocus) window.Focus(before); else window.Blur(); });
                    var answer = window.Prompt(PromptLevel.Info, "Continue?", null, PromptButton.Ok("OK"));
                    Assert.Equal((FocusId?)focus.Id, window.FocusedHandle?.Id, "the prompt takes focus");
                    if (input.DrawFirst) test.RunUntilParked();
                    test.Update(app => view!.Release(app));
                    test.Draw(window);
                    test.RunUntilParked();
                    Assert.True(answer.IsCanceled, "a prompt whose view was released is cancelled");
                    Assert.False(window.HasActivePrompt, "the released prompt is no longer active");
                    Assert.Equal(hadFocus ? before.Id : (FocusId?)null, window.FocusedHandle?.Id, "focus is back where it was before the prompt");
                }
                test.App.SetPromptBuilder(FallbackPrompt.Builder);
                var next = window.Prompt(PromptLevel.Info, "Next?", null, PromptButton.Ok("OK"));
                test.RunUntilParked();
                test.SimulateKeystrokes("enter", window);
                test.RunUntilParked();
                Assert.True(next.IsCompletedSuccessfully, "the window still answers prompts");
            }, cases: 40));

        // R12-REVIEW4 finding 4: the released-view cancel ran Focus(previous) whatever the focus was by then, so focus the
        // app moved in the update that released the view (or any time after the prompt took focus) went back to the
        // element that had it before the prompt. Steps interleave the release (alone or with a focus move in the same
        // update, P4's shape) with focus moves, blurs, forced draws and parks. Oracle: at the frame that cancels the prompt,
        // focus on the prompt's handle or inside the prompt goes back to the previous focus (or nowhere); anywhere else it
        // stays.
        tests.AppProperty("regress/lifetime: cancelling a released prompt moves focus back only while focus is still on the prompt",
            g => (HadFocus: g.Bool(), Steps: g.List(1, 8, h => h.Pick("release", "release", "release+chosen", "before", "chosen", "prompt", "inner", "blur", "draw", "park"))), (input, test) =>
            {
                var scenario = new PromptFocusScenario(test);
                var window = scenario.Open();
                var answer = scenario.Show(window, input.HadFocus);
                var promptFocus = scenario.Prompt;
                Assert.Equal((FocusId?)promptFocus.Id, window.FocusedHandle?.Id, "the prompt takes focus");
                FocusHandle? expected = promptFocus;
                bool released = false, cancelled = false;
                void Settle(string step)
                {
                    if (answer.IsCanceled && !cancelled)
                    {
                        Assert.True(released, "a prompt whose view is alive was cancelled");
                        cancelled = true;
                        if (expected is not null && (expected.Id == promptFocus.Id || expected.Id == scenario.Inner.Id))
                            expected = input.HadFocus ? scenario.Before : null;
                    }
                    if (released && step is "draw" or "park") Assert.True(cancelled, $"a {step} after the release left the prompt open");
                    Assert.Equal(expected?.Id, window.FocusedHandle?.Id, $"focus after {step}");
                }
                foreach (var step in input.Steps)
                {
                    scenario.Step(window, step);
                    released |= step is "release" or "release+chosen";
                    expected = step switch
                    {
                        "before" => scenario.Before,
                        "chosen" or "release+chosen" => scenario.Chosen,
                        "prompt" => promptFocus,
                        "inner" => scenario.Inner,
                        "blur" => null,
                        _ => expected,
                    };
                    Settle(step);
                }
                scenario.Step(window, "release");
                released = true;
                test.RunUntilParked();
                Settle("park");
                Assert.False(window.HasActivePrompt, "the released prompt is no longer active");
            }, cases: 120, size: new Size(200, 200));

        // fix "R11-HAZ: Run no app code from platform callbacks or posted continuations after quit"
        tests.AppProperty("regress/lifetime: after quit, menu actions, reopen, posted continuations and focus listeners run no app code",
            g => (Kind: g.Int(0, 3), Nested: g.Bool(), Repeat: g.Int(1, 3)), (input, test) =>
            {
                var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(20))).Window;
                test.RunUntilParked();
                int ran = 0;
                test.App.OnAction<Ping>((_, _) => ran++);
                test.Application.OnReopen(_ => ran++);
                SynchronizationContext? captured = null;
                test.Update(_ => captured = SynchronizationContext.Current);
                var focus = test.App.FocusHandle();
                if (input.Nested) test.Update(app => app.Quit()); else test.Quit();
                test.RunUntilParked();
                Assert.True(test.App.Core.ShutDown, "the app shut down");
                for (int i = 0; i < input.Repeat; i++)
                {
                    switch (input.Kind)
                    {
                        case 0: test.Platform.SimulateMenuAction(new Ping()); break;
                        case 1: test.Platform.SimulateReopen(); break;
                        case 2: captured!.Post(_ => ran++, null); break;
                        default:
                            var sub = window.OnFocusIn(focus, test.App, (Action<Window, App>)((_, _) => ran++));
                            Assert.False(((Subscription)sub).IsActive, "a focus listener on a closed window is inactive");
                            break;
                    }
                    test.RunUntilParked();
                }
                Assert.Equal(0, ran, $"kind {input.Kind} ran app code after quit");
            }, cases: 40);
    }

#pragma warning disable GPX8003 // test-local action, never registered by name
    sealed record Ping : IAction;
#pragma warning restore GPX8003

    sealed class PromptView(FocusHandle focus) : IRender<PromptView>, IEventEmitter<PromptResponse>
    {
        public IIntoElement Render(Window window, Context<PromptView> cx) => Ui.Div().Size(40).TrackFocus(focus);
    }

    sealed class Marker;
    sealed class Spawned;

    static Subscription Observe(Context<Counter> cx, int kind, Action hit) => kind switch
    {
        0 => cx.ObserveGlobal<Marker>(_ => hit()),
        1 => cx.ObserveAppearance(_ => hit()),
        2 => cx.ObserveKeyboardLayout(_ => hit()),
        3 => cx.OnThermalStateChange(_ => hit()),
        4 => cx.OnPowerModeChange(_ => hit()),
        _ => cx.ObserveNew<Spawned>((_, _, _) => hit()),
    };

    static void Fire(TestAppContext test, int kind, ref int fired)
    {
        bool flip = (fired++ & 1) == 0;
        switch (kind)
        {
            case 0: test.Update(app => app.SetGlobal(new Marker())); break;
            case 1: test.Platform.SimulateAppearanceChange(flip ? WindowAppearance.Dark : WindowAppearance.Light); break;
            case 2: test.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout(flip ? "a" : "b", "layout")); break;
            case 3: test.Platform.SimulateThermalStateChange(flip ? ThermalState.Serious : ThermalState.Fair); break;
            case 4: test.Platform.SimulatePowerModeChange(flip ? PowerMode.LowPower : PowerMode.HighPower); break;
            default: test.Update(app => app.New(() => new Spawned())); break;
        }
        test.RunUntilParked();
    }
}

// Drive both prompt properties with the same window and update boundaries. Install listeners before Show.
sealed class PromptFocusScenario(TestAppContext test)
{
    public readonly FocusHandle Before = test.App.FocusHandle();
    public readonly FocusHandle Chosen = test.App.FocusHandle();
    public readonly FocusHandle Prompt = test.App.FocusHandle();
    public readonly FocusHandle Inner = test.App.FocusHandle();
    Entity<NestedPromptView>? view;
    bool released, answered;

    sealed class NestedPromptView(FocusHandle focus, FocusHandle inner) : IRender<NestedPromptView>, IEventEmitter<PromptResponse>
    {
        public IIntoElement Render(Window window, Context<NestedPromptView> cx) =>
            Ui.Div().Size(40).TrackFocus(focus).Child(Ui.Div().Size(10).TrackFocus(inner));
    }

    public Window Open()
    {
        var window = test.OpenWindow(() => new FnView((_, _, _) =>
            Ui.Div().Size(100).Child(Ui.Div().Size(10).TrackFocus(Before)).Child(Ui.Div().Size(10).TrackFocus(Chosen)))).Window;
        test.RunUntilParked();
        return window;
    }

    public Task<int> Show(Window window, bool hadFocus)
    {
        test.App.SetPromptBuilder((_, _, _, _, handle, win, app) =>
        {
            view = app.New(() => new NestedPromptView(Prompt, Inner));
            return handle.WithView(view, Prompt, win, app);
        });
        test.Update(_ => { if (hadFocus) window.Focus(Before); else window.Blur(); });
        var answer = window.Prompt(PromptLevel.Info, "Continue?", null, PromptButton.Ok("OK"));
        test.RunUntilParked();
        return answer;
    }

    public void Step(Window window, string step)
    {
        switch (step)
        {
            case "release":
                if (!released) test.Update(app => view!.Release(app));
                released = true;
                break;
            case "release+chosen": // REVIEW4 P4: both operations in the same update
                test.Update(app => { if (!released) view!.Release(app); window.Focus(Chosen); });
                released = true;
                break;
            case "answer":
                if (!released && !answered) test.Update(app => view!.Update(app, (_, c) => c.Emit(new PromptResponse(0))));
                answered = true;
                break;
            case "blur": test.Update(_ => window.Blur()); break;
            case "draw": test.Draw(window); break;
            case "park": test.RunUntilParked(); break;
            default:
                var target = step switch { "before" => Before, "chosen" => Chosen, "prompt" => Prompt, _ => Inner };
                test.Update(_ => window.Focus(target));
                break;
        }
    }
}
