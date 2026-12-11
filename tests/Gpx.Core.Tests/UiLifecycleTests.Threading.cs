using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static partial class UiLifecycleTests
{
    const string WrongThread = "not the main (UI) thread";
    static readonly Dictionary<string, string> ContextThreadExceptions = new(StringComparer.Ordinal)
    {
        [nameof(Context<Counter>.Listener)] = "Creates a delegate without mutating UI state",
    };

    delegate void RestoreWindowState(ReadOnlySpan<byte> state);

    static void RegisterThreadTests(TestRegistry tests)
    {
        tests.Test("public UI mutators reject a worker", () =>
        {
            using var test = TestAppContext.New();
            var app = test.App;
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var platform = test.PlatformWindow(window);
            platform.PromptResponder = (_, _, _, _) => Task.FromResult(0);
            Context<Counter> context = null!;
            var entity = test.New<Counter>(cx => { context = cx; return new Counter(); });
            var scroll = new ScrollHandle { Window = window };
            var uniform = new UniformListScrollHandle();
            uniform.Base.Window = window;
            var list = new ListState(3) { Window = window };
            using var subscription = app.Observe(entity, (_, _) => { });
            var focus = app.FocusHandle();
            var action = new WindowActions.FocusNext();
            var genericMutators = GenericMutators(app, window, context);
            var failures = Task.Run(() =>
            {
                List<string> failures = [];
                CheckMutators(typeof(Window), window);
                CheckMutators(typeof(App), app);
#pragma warning disable GPX3001 // the test reflects over main-thread mutators off the main thread on purpose to check that each one throws
                CheckMutators(typeof(TextSystem), app.TextSystem);
#pragma warning restore GPX3001
                CheckMutators(typeof(Subscription), subscription);
                CheckMutators(typeof(Context<Counter>), context);
                CheckMutators(typeof(ScrollHandle), scroll);
                CheckMutators(typeof(UniformListScrollHandle), uniform);
                CheckMutators(typeof(ListState), list);
                return failures;

                void CheckMutators([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] Type type, object target)
                {
                    foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (!RequiresThreadCheck(type, method)) continue;
                        var callable = method;
                        if (method.IsGenericMethodDefinition && !genericMutators.TryGetValue(method, out callable!))
                        {
                            failures.Add($"{type.Name}.{method}: add a closed generic test fixture");
                            continue;
                        }

                        string? failure = WorkerFailure(() =>
                        {
                            if (method.Name == nameof(Window.RestoreNativeWindowState) && target is Window owner &&
                                method.GetParameters() is [{ ParameterType: var parameterType }] && parameterType == typeof(ReadOnlySpan<byte>))
                                callable.CreateDelegate<RestoreWindowState>(owner)([]);
                            else if (target is TextSystem text && method.Name == nameof(TextSystem.LayoutLine)) text.LayoutLine("probe", 16, []);
                            else
                                callable.Invoke(callable.IsStatic ? null : target,
                                    callable.GetParameters().Select(parameter => Argument(parameter.ParameterType)).ToArray());
                        });
                        if (failure is not null) failures.Add($"{type.Name}.{method}: {failure}");
                    }
                }

                object? Argument(Type type)
                {
                    if (type == typeof(App)) return app;
                    if (type == typeof(Window)) return window;
                    if (type == typeof(FocusHandle)) return focus;
                    if (type == typeof(IAction)) return action;
                    if (type == typeof(Entity<Counter>)) return entity;
                    if (type == typeof(string)) return "thread probe";
                    if (type == typeof(PromptButton[]) || type == typeof(IReadOnlyList<PromptButton>)) return new[] { PromptButton.Ok("OK") };
                    return null;
                }
            }).GetAwaiter().GetResult();

            if (platform.NativePrompts.Count != 0) failures.Add("Window.Prompt opened a native dialog before rejecting a worker");
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        });
        tests.Test("tracked paint rejects a worker before requesting a frame", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var platform = test.PlatformWindow(window);
            test.RunUntilParked();
            var requests = platform.RequestFrameCount;
            var failure = Task.Run(() => WorkerFailure(() => window.RefreshTrackedPaint())).GetAwaiter().GetResult();
            Assert.True(failure is null, failure ?? "");
            Assert.Equal(requests, platform.RequestFrameCount);
        });
        tests.Test("worker disposal cannot race UI callback delivery", () =>
        {
            using var test = TestAppContext.New();
            var entity = test.New(() => new Counter());
            int calls = 0;
            using var start = new Barrier(2);
            for (int round = 0; round < 200; round++)
            {
                var subscription = test.App.Observe(entity, (_, _) => calls++);
                var worker = Task.Run(() =>
                {
                    start.SignalAndWait();
                    return WorkerFailure(subscription.Dispose);
                });
                start.SignalAndWait();
                test.Update(app => app.Notify(entity.Id));
                var failure = worker.GetAwaiter().GetResult();
                Assert.True(failure is null, failure ?? "");
                Assert.True(subscription.IsActive);
                subscription.Dispose();
                subscription.Dispose();
            }
            test.Update(app => app.Notify(entity.Id));
            Assert.Equal(200, calls);

            int disposals = 0;
            var standalone = new Subscription(() => disposals++);
            var standaloneFailure = Task.Run(() => Assert.Throws<InvalidOperationException>(standalone.Dispose)).GetAwaiter().GetResult();
            Assert.True(standaloneFailure.Message.EndsWith("Dispose it on its creating thread.", StringComparison.Ordinal), standaloneFailure.Message);
            Assert.Equal(0, disposals);
            Assert.True(standalone.IsActive);
            standalone.Dispose();
            standalone.Dispose();
            Assert.Equal(1, disposals);
        });
    }

    static string? WorkerFailure(Action call)
    {
        try { call(); }
        catch (Exception error)
        {
            var cause = error is TargetInvocationException { InnerException: { } inner } ? inner : error;
            return cause is InvalidOperationException && cause.Message.Contains(WrongThread, StringComparison.Ordinal)
                ? null : $"unexpected {cause.GetType().Name}: {cause.Message}";
        }
        return "no thread exception";
    }

    static bool RequiresThreadCheck(Type type, MethodInfo method)
    {
        if (method.GetCustomAttribute<ObsoleteAttribute>() is { IsError: true }) return false;
        if (type == typeof(Context<Counter>) && ContextThreadExceptions.ContainsKey(method.Name)) return false;
        if (method.Name.StartsWith("get_", StringComparison.Ordinal))
            return type == typeof(App) && method.Name is "get_Keymap" or "get_ActionRegistry" or "get_PropagateEvent" ||
                type == typeof(Window) && method.Name == "get_LineHeight" ||
                type == typeof(Context<Counter>) && method.Name == "get_SpawnToken";

        if (type == typeof(Window))
        {
            if (method.IsStatic && method.Name is "set_DebugInput" or "set_DebugInputSink" or "set_PendingInputTimeout" or "set_TooltipDelay") return false;
            return method.Name is not (nameof(Window.BoundsOfElement) or nameof(Window.ContextStack) or nameof(Window.DescribeDispatchPath) or
                nameof(Window.HandlerFor) or nameof(Window.InputSnapshot) or nameof(Window.KeyContextPath) or nameof(Window.LayoutBounds) or
                nameof(Window.ListenerFor) or nameof(Window.NativeWindowState) or nameof(Window.PixelSnap) or nameof(Window.TabbedWindows) or
                nameof(Window.WindowBounds) or nameof(Window.WindowControls) or nameof(Window.WindowDecorations) or nameof(Window.WindowTitle));
        }
        if (type == typeof(App))
            return method.Name is not (nameof(App.CenteredBounds) or nameof(App.FindDisplay) or nameof(App.Global) or nameof(App.HasGlobal) or
                nameof(App.ImageError) or nameof(App.ImageState) or nameof(App.LoadAsset) or nameof(App.TryGlobal));
        if (type == typeof(ScrollHandle)) return method.Name != nameof(ScrollHandle.BoundsForItem);
        if (type == typeof(ListState)) return method.Name != nameof(ListState.BoundsForItem);
        return method.Name != nameof(Subscription.Detach);
    }

    static Dictionary<MethodInfo, MethodInfo> GenericMutators(App app, Window window, Context<Counter> context)
    {
        Delegate[] fixtures =
        [
            (Func<Func<Context<Counter>, Counter>, Entity<Counter>>)app.New<Counter>,
            (Func<Func<Counter>, Entity<Counter>>)app.New<Counter>,
            (Func<Func<Counter>, Counter>)app.GlobalOrDefault<Counter>,
            (Action<Counter>)app.SetGlobal<Counter>,
            (Func<bool>)app.RemoveGlobal<Counter>,
            (Action<Action<Counter, App>>)app.UpdateGlobal<Counter>,
            (Func<Func<Counter, App, string>, string>)app.UpdateGlobal<Counter, string>,
            (Func<Func<App, Task<string>>, Task<string>>)app.Spawn<string>,
            (Func<WindowOptions, Func<Window, App, Entity<FnView>>, WindowHandle<FnView>>)app.OpenWindow<FnView>,
            (Func<Entity<Counter>, Action<Entity<Counter>, App>, Subscription>)app.Observe<Counter>,
            (Func<Action<App>, Subscription>)app.ObserveGlobal<Counter>,
            (Func<Action<Counter, Window?, Context<Counter>>, Subscription>)app.ObserveNew<Counter>,
            (Func<Entity<Counter>, Action<Counter, App>, Subscription>)app.ObserveRelease<Counter>,
            (Func<Entity<Counter>, Action<Entity<Counter>, string, App>, Subscription>)app.Subscribe<Counter, string>,
            (Action<Action<WindowActions.FocusNext, App>>)app.OnAction<WindowActions.FocusNext>,
            (Func<ElementId, App, Func<Window, Context<Counter>, Counter>, Entity<Counter>>)window.UseKeyedState<Counter>,
            (Func<ElementId, App, Func<Counter>, Entity<Counter>>)window.UseKeyedState<Counter>,
            (Func<App, Func<Window, Context<Counter>, Counter>, string, int, Entity<Counter>>)window.UseState<Counter>,
            (Func<App, Func<Counter>, string, int, Entity<Counter>>)window.UseState<Counter>,
            (Func<App, Func<Window, Context<FnView>, FnView>, Entity<FnView>>)window.ReplaceRoot<FnView>,
            (Func<ElementId?, Func<GlobalElementId?, string>, string>)window.WithElementId<string>,
            (Func<GlobalElementId, Func<string?, Window, (string, string)>, string>)window.WithElementState<string, string>,
            (Func<GlobalElementId?, Func<string?, Window, (string, string?)>, string>)window.WithOptionalElementState<string, string>,
            (Func<float?, Func<string>, string>)window.WithRemSize<string>,
            (Func<TextStyleRefinement?, Func<string>, string>)window.WithTextStyle<string>,
            (Action<Action<WindowActions.FocusNext, DispatchPhase, Window, App>>)window.OnAction<WindowActions.FocusNext>,
            (Action<Action<MouseDownEvent, DispatchPhase, Window, App>>)window.OnMouseEvent<MouseDownEvent>,
            (Action<Action<KeyDownEvent, DispatchPhase, Window, App>>)window.OnKeyEvent<KeyDownEvent>,
            (Func<Entity<Counter>, Action<Counter, Entity<Counter>, Context<Counter>>, Subscription>)context.Observe<Counter>,
            (Func<Entity<Counter>, Window, Action<Counter, Entity<Counter>, Window, Context<Counter>>, Subscription>)context.ObserveIn<Counter>,
            (Func<Entity<Counter>, Action<Counter, Entity<Counter>, string, Context<Counter>>, Subscription>)context.Subscribe<Counter, string>,
            (Func<Entity<Counter>, Window, Action<Counter, Entity<Counter>, string, Window, Context<Counter>>, Subscription>)context.SubscribeIn<Counter, string>,
            (Func<Entity<Counter>, Action<Counter, Counter, App>, Subscription>)context.ObserveRelease<Counter>,
            (Func<Entity<Counter>, Window, Action<Counter, Counter, Window, App>, Subscription>)context.ObserveReleaseIn<Counter>,
            (Func<Action<Counter, string, Context<Counter>>, Subscription>)context.SubscribeSelf<string>,
            (Func<Func<WeakEntity<Counter>, App, Task<string>>, Task<string>>)context.Spawn<string>,
        ];
        return fixtures.Select(fixture => fixture.Method).ToDictionary(method => method.GetGenericMethodDefinition());
    }
}
