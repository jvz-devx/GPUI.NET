using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class LifecycleBoundaryTests
{
    sealed class Model : IEventEmitter<int>
    {
        public int Value { get; set; }
    }

    sealed record View(Func<Window, Context<View>, IIntoElement> Build) : IRender<View>
    {
        public IIntoElement Render(Window window, Context<View> cx) => Build(window, cx);
        public static View Empty() => new((_, _) => Ui.Empty());
    }

    sealed record SampleAction : IAction;
    sealed class ElementState(Action dispose) : IDisposable { public void Dispose() => dispose(); }

    public static void Register(TestRegistry tests)
    {
        tests.Group("regress", RegisterRegressions);
        tests.Group("lifecycle boundaries", RegisterBoundaries);
    }

    static void RegisterRegressions(TestRegistry tests)
    {
        // Notify observers on a few entities, some throwing; each notifies other entities when it runs (a healthy observer
        // only entities after its own, so healthy chains end). A reference model of the effect queue predicts the run order:
        // a throwing observer must not stop the observers after it, and must not run again in the same flush however often
        // it re-notifies; a second flush runs it again. A failing observer stops re-notifying after 8 calls, so a regressed
        // build ends too.
        // d46e913, c9968da
        tests.Test("effects: a failing notify observer runs once per flush and never stops the observers after it", () =>
            Prop.ForAll(g =>
            {
                int entities = g.Int(2, 4);
                var observers = g.List(1, 6, g =>
                {
                    int entity = g.Int(0, entities - 1);
                    bool throws = g.Chance(0.4);
                    var targets = throws ? g.List(0, 3, g => g.Int(0, entities - 1))
                        : entity == entities - 1 ? [] : g.List(0, 2, g => g.Int(entity + 1, entities - 1));
                    return (Entity: entity, Throws: throws, Targets: targets);
                });
                return (Entities: entities, Observers: observers, Start: g.Int(0, entities - 1));
            }, c =>
            {
                using var harness = TestAppContext.New();
                var models = Enumerable.Range(0, c.Entities).Select(_ => harness.New(() => new Model())).ToArray();
                var errors = c.Observers.Select((_, index) => new InvalidOperationException($"observer {index}")).ToArray();
                var calls = new int[c.Observers.Count];
                var log = new List<int>();
                for (int index = 0; index < c.Observers.Count; index++)
                {
                    int observer = index;
                    var spec = c.Observers[observer];
                    harness.App.Observe(models[spec.Entity], (Action<Entity<Model>, App>)((_, app) =>
                    {
                        log.Add(observer);
                        if (!spec.Throws || ++calls[observer] <= 8)
                            foreach (int target in spec.Targets) models[target].Notify(app);
                        if (spec.Throws) throw errors[observer];
                    }));
                }

                // The model: notifications queue once per entity until delivered, observers run in registration order, and an
                // observer that threw is skipped until the flush ends.
                List<int> Expected(out List<Exception> raised)
                {
                    var order = new List<int>();
                    var thrown = new List<Exception>();
                    var queue = new Queue<int>();
                    var pending = new HashSet<int>();
                    var failed = new HashSet<int>();
                    void Notify(int entity) { if (pending.Add(entity)) queue.Enqueue(entity); }
                    Notify(c.Start);
                    while (queue.TryDequeue(out int entity))
                    {
                        pending.Remove(entity);
                        for (int observer = 0; observer < c.Observers.Count; observer++)
                        {
                            var spec = c.Observers[observer];
                            if (spec.Entity != entity || failed.Contains(observer)) continue;
                            order.Add(observer);
                            foreach (int target in spec.Targets) Notify(target);
                            if (!spec.Throws) continue;
                            failed.Add(observer);
                            thrown.Add(errors[observer]);
                        }
                    }
                    raised = thrown;
                    return order;
                }

                for (int flush = 0; flush < 2; flush++)
                {
                    log.Clear();
                    var expected = Expected(out var raised);
                    Exception? actual = null;
                    try { models[c.Start].Notify(harness.App); }
                    catch (Exception error) { actual = error; }
                    Assert.SequenceEqual(expected, log, $"observer run order in flush {flush}");
                    if (raised.Count == 0) Assert.True(actual is null, $"unexpected {actual?.Message}");
                    else if (raised.Count == 1) Assert.True(ReferenceEquals(raised[0], actual), $"expected {raised[0].Message}, got {actual?.Message ?? "nothing"}");
                    else Assert.SequenceEqual(raised, (actual as AggregateException)?.InnerExceptions ?? (IEnumerable<Exception>)[actual!], $"errors in flush {flush}");
                    Assert.Equal(0, harness.App.Diagnostics.PendingEffects);
                }
            }));
    }

    static void RegisterBoundaries(TestRegistry group)
    {
        group.Test("foreign entity and window handles fail without side effects", ForeignHandles);
        group.Test("closing a provisional first window cannot quit its owner", RejectedOpen);
        group.Test("close finishes disposal after a throwing element state", ThrowingClose);
        group.Test("quit is one-shot and completes teardown after a throwing callback", ThrowingQuit);
        group.Test("throwing spawn cancellation cleans both entities and observers", ThrowingCancellation);
        group.Test("construction rollback runs child cleanup and preserves the builder error", ConstructionRollback);
        group.Test("nested replacement roots stay with the target until close", ReplacementRoots);
        group.Test("closing inside a replacement builder does not publish its view", CloseDuringReplacement);
        group.Test("a released context cannot lazily start a new scope", LateScope);
        group.Test("observer disposal, endpoint release and window close unlink captures", ObserverLifetimes);
        group.Test("disposed first visibility and tab observers collect before window close", FirstWindowObserverLifetimes);
        group.Test("failed observers do not strand queued notifications or retry forever", FailedNotify);
        group.Test("failed global observer does not repeat on its own update", FailedGlobalObserver);
        group.Test("failed event subscriber does not repeat on its own emission", FailedEventSubscriber);
        group.Test("headless Send stops waiting at quit without running the delegate", HeadlessSend);
        group.Test("paint redraw is pending without layout and PaintQuad requires paint", FrameDemand);
        group.Test("off-thread guidance uses the public background executor", ThreadGuidance);
    }

    static void ForeignHandles()
    {
        using var owner = TestAppContext.New(seed: 1);
        using var other = TestAppContext.New(seed: 2);
        var foreign = owner.New(() => new Model());
        var local = other.New(() => new Model());
        Assert.Equal(foreign.Id, local.Id);
        int invoked = 0;
        other.App.Observe(local, (_, _) => invoked++);
        Assert.Throws<InvalidOperationException>(() => foreign.Read(other.App));
        Assert.Throws<InvalidOperationException>(() => foreign.Update(other.App, (_, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => foreign.Notify(other.App));
        Assert.Throws<InvalidOperationException>(() => foreign.Release(other.App));
        Assert.Throws<InvalidOperationException>(() => other.App.Observe(foreign, (_, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => other.App.Subscribe<Model, int>(foreign, (_, _, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => other.App.ObserveRelease(foreign, (_, _) => invoked++));

        var focus = owner.App.FocusHandle();
        var foreignFocus = other.App.FocusHandle();
        var handle = owner.OpenWindow(() => new View((_, _) => Ui.Div().TrackFocus(focus)));
        var window = handle.Window;
        owner.App.OnAction<SampleAction>((_, _) => invoked++);
        other.App.OnAction<SampleAction>((_, _) => invoked++);
        Assert.Throws<InvalidOperationException>(() => ((AnyWindowHandle)handle).Update(other.App, (_, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => handle.Update(other.App, (_, _, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => handle.Read(other.App));
        Assert.Throws<InvalidOperationException>(() => window.ReplaceRoot<View>(other.App, (_, _) => { invoked++; return View.Empty(); }));
        Assert.Throws<InvalidOperationException>(() => window.OnFocusIn(focus, other.App, (_, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => window.OnFocusOut(focus, other.App, (_, _, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => window.OnFocusIn(foreignFocus, owner.App, (_, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => window.OnFocusOut(foreignFocus, owner.App, (_, _, _) => invoked++));
        Assert.Throws<InvalidOperationException>(() => window.Focus(foreignFocus));
        Assert.Throws<InvalidOperationException>(() => focus.Focus(window, other.App));
        Assert.Throws<InvalidOperationException>(() => window.DispatchAction(new SampleAction(), other.App));
        Assert.Throws<InvalidOperationException>(() => window.DispatchActionNow(new SampleAction(), other.App));
        Assert.Throws<InvalidOperationException>(() => foreignFocus.DispatchAction(new SampleAction(), window, owner.App));
        Assert.Throws<InvalidOperationException>(() => other.ForWindow(window));
        local.Update(other.App, (_, context) =>
        {
            Assert.Throws<InvalidOperationException>(() => context.ObserveIn(local, window, (_, _, _, _) => invoked++));
            Assert.Throws<InvalidOperationException>(() => context.SubscribeIn<Model, int>(local, window, (_, _, _, _, _) => invoked++));
        });
        window.Focus(focus);
        owner.Draw();
        window.Blur();
        owner.Draw();
        Assert.Equal(0, invoked);
        Assert.Equal(0, foreign.Read(owner.App).Value);
        Assert.Equal(1, other.App.EntityCount);
        local.Notify(other.App);
        Assert.Equal(1, invoked);
        foreign.Release(owner.App);
        Assert.True(foreign.IsReleased);
        Assert.False(local.IsReleased);
    }

    static void RejectedOpen()
    {
        using var owner = TestAppContext.New();
        using var other = TestAppContext.New();
        owner.App.SetQuitMode(QuitMode.LastWindowClosed);
        var local = owner.New(() => new Model());
        var foreign = other.New(View.Empty);
        int closed = 0, provisionalReleased = 0, tabChanges = 0;
        owner.App.OnWindowClosed((_, _) => closed++);
        using var tabObserver = owner.App.SystemWindowTabs.Observe(_ => tabChanges++);
        foreach (bool closeInsideBuilder in new[] { false, true })
        {
            Assert.Throws<InvalidOperationException>(() => owner.App.OpenWindow(new(), (window, app) =>
            {
                app.New<Model>(context => { context.OnRelease((_, _) => provisionalReleased++); return new Model(); });
                if (closeInsideBuilder) window.Close();
                return foreign;
            }));
        }
        Assert.Equal(0, closed);
        Assert.Equal(0, tabChanges);
        Assert.False(owner.Platform.IsQuit);
        Assert.Equal(0, owner.Platform.OpenWindows.Count);
        Assert.Equal(2, provisionalReleased);
        Assert.False(foreign.IsReleased);
        local.Update(owner.App, (value, _) => value.Value++);
        Assert.Equal(1, local.Read(owner.App).Value);
    }

    static void ThrowingClose()
    {
        using var harness = TestAppContext.New();
        var failure = new FormatException("first disposer failed");
        int attempts = 0, closed = 0;
        harness.App.OnWindowClosed((_, _) => closed++);
        var handle = harness.OpenWindow(() => new View((_, _) => Ui.Canvas(
            (_, _, _) => 0,
            (_, _, window, _) =>
            {
                SetState(window, "first", () => { attempts++; throw failure; });
                SetState(window, "second", () => attempts++);
            })));
        var platformWindow = harness.PlatformWindow(handle.Window);
        var error = Assert.Throws<FormatException>(handle.Window.Close);
        Assert.True(ReferenceEquals(failure, error));
        Assert.Equal(2, attempts);
        Assert.Equal(1, closed);
        Assert.Equal(0, harness.App.Windows.Count);
        Assert.Equal(0, harness.Platform.OpenWindows.Count);
        Assert.True(platformWindow.IsDisposed);
        handle.Window.Close();
        Assert.Equal(2, attempts);
    }

    static void SetState(Window window, string key, Action dispose) => window.WithElementId(key, id =>
        window.WithElementState<ElementState, int>(id!, (cached, _) => (0, cached ?? new ElementState(dispose))));

    static void ThrowingQuit()
    {
        using var harness = TestAppContext.New();
        var disposalFailure = new InvalidOperationException("element disposer failed during quit");
        var handle = harness.OpenWindow(() => new View((_, _) => Ui.Canvas(
            (_, _, _) => 0,
            (_, _, window, _) => SetState(window, "quit", () => throw disposalFailure))));
        var failure = new FormatException("OnQuit failed");
        int callbacks = 0, platformQuits = 0, released = 0;
        harness.Platform.OnQuit(() => platformQuits++);
        harness.App.OnQuit((Action<App>)(app => { callbacks++; if (callbacks == 1) app.Quit(); throw failure; }));
        harness.App.OnQuit(app => { Assert.True(handle.IsOpen); callbacks++; });
        harness.App.New<Model>(context =>
        {
            context.OnRelease((_, app) =>
            {
                Assert.Throws<InvalidOperationException>(() => app.New(() => new Model()));
                Assert.Throws<InvalidOperationException>(() => app.OpenWindow(new(), (_, cx) => cx.New(View.Empty)));
                released++;
            });
            return new Model();
        });
        var error = Assert.Throws<FormatException>(harness.Quit);
        Assert.True(ReferenceEquals(failure, error));
        Assert.True(error.Data["Gpx.CleanupErrors"] is List<Exception> cleanup && cleanup.Contains(disposalFailure));
        harness.App.Quit();
        Assert.Equal(2, callbacks);
        Assert.Equal(1, platformQuits);
        Assert.Equal(1, released);
        Assert.False(handle.IsOpen);
        Assert.True(harness.Platform.IsQuit);
        Assert.Equal(0, harness.App.EntityCount);
        Assert.Equal(0, harness.Platform.OpenWindows.Count);
    }

    static void ThrowingCancellation()
    {
        using var harness = TestAppContext.New();
        Entity<Model>? child = null;
        int released = 0, ownerCancelled = 0;
        var failure = new FormatException("cancel failed");
        var parent = harness.New<Model>(context =>
        {
            context.SpawnToken.Register(() => ownerCancelled++);
            context.OnRelease((_, _) => released++);
            child = context.New<Model>(childContext =>
            {
                childContext.SpawnToken.Register(() => throw failure);
                childContext.OnRelease((_, _) => released++);
                return new Model();
            });
            return new Model();
        });
        var subscription = harness.App.Observe(child!, (Action<Entity<Model>, App>)((_, _) => throw new Exception("unexpected notify")));
        var error = Assert.Throws<AggregateException>(() => parent.Release(harness.App));
        Assert.True(ReferenceEquals(failure, error.InnerException));
        Assert.True(parent.IsReleased && child!.IsReleased);
        Assert.False(subscription.IsActive);
        Assert.Equal(0, harness.App.EntityCount);
        Assert.Equal(0, harness.App.Diagnostics.ActiveSubscriptions);
        Assert.Equal(2, released);
        Assert.Equal(1, ownerCancelled);
    }

    static void ConstructionRollback()
    {
        using var harness = TestAppContext.New();
        var primary = new FormatException("builder failed");
        int released = 0, observed = 0, partial = 0;
        Subscription? childObserver = null, parentObserver = null;
        var error = Assert.Throws<FormatException>(() => harness.New<Model>(context =>
        {
            context.OnRelease((_, _) => partial++);
            parentObserver = harness.App.ObserveRelease(context.Entity, (_, _) => partial++);
            var child = context.New<Model>(childContext =>
            {
                childContext.OnRelease((Action<Model, App>)((_, _) => { released++; throw new InvalidOperationException("child cleanup failed"); }));
                return new Model();
            });
            childObserver = harness.App.ObserveRelease(child, (_, _) => observed++);
            throw primary;
        }));
        Assert.True(ReferenceEquals(primary, error));
        Assert.Equal(1, released);
        Assert.Equal(1, observed);
        Assert.Equal(0, partial);
        Assert.False(childObserver!.IsActive || parentObserver!.IsActive);
        Assert.Equal(0, harness.App.Diagnostics.LiveEntities);
        Assert.Equal(0, harness.App.Diagnostics.ActiveSubscriptions);
        Assert.Equal(0, harness.App.Diagnostics.PendingEffects);
    }

    static void ReplacementRoots()
    {
        using var harness = TestAppContext.New();
        var handle = harness.OpenWindow(View.Empty);
        Entity<View>? inner = null;
        Task? pending = null;
        int started = 0, closedRejections = 0;
        var window = handle.Window;
        var outer = window.ReplaceRoot<View>(harness.App, (_, context) =>
        {
            inner = window.ReplaceRoot<View>(context, (_, _) => View.Empty());
            pending = context.Spawn((_, _) => { started++; return Task.CompletedTask; });
            context.SpawnToken.Register(() =>
            {
                Assert.Throws<InvalidOperationException>(() => window.ReplaceRoot<View>(harness.App, (_, _) => { started++; return View.Empty(); }));
                closedRejections++;
            });
            return View.Empty();
        });
        Assert.True(ReferenceEquals(outer, window.Root!.Entity));
        window.Close();
        harness.RunUntilParked();
        Assert.True(handle.RootView.IsReleased && inner!.IsReleased && outer.IsReleased);
        Assert.True(pending!.IsCanceled);
        Assert.Equal(0, harness.App.EntityCount);
        Assert.Equal(0, started);
        Assert.Equal(1, closedRejections);
    }

    static void CloseDuringReplacement()
    {
        using var harness = TestAppContext.New();
        var handle = harness.OpenWindow(View.Empty);
        var window = handle.Window;
        var original = window.Root;
        Assert.Throws<InvalidOperationException>(() => window.ReplaceRoot<View>(harness.App, (_, _) =>
        {
            window.Close();
            return View.Empty();
        }));
        Assert.True(ReferenceEquals(original, window.Root));
        Assert.Equal(0, harness.App.EntityCount);
    }

    static void LateScope()
    {
        using var harness = TestAppContext.New();
        Context<Model>? captured = null;
        var entity = harness.New<Model>(context => { captured = context; return new Model(); });
        entity.Release(harness.App);
        int started = 0;
        var task = captured!.Spawn((_, _) => { started++; return Task.CompletedTask; });
        harness.RunUntilParked();
        Assert.True(captured.SpawnToken.IsCancellationRequested && task.IsCanceled);
        Assert.Equal(0, started);
    }

    static void ObserverLifetimes()
    {
        using var harness = TestAppContext.New();
        foreach (string unsubscribe in new[] { "dispose", "publisher", "subscriber", "window" })
        {
            var result = RegisterAndUnlink(harness.App, unsubscribe);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Assert.False(result.Payload.IsAlive, unsubscribe + " retained callback captures");
            if (result.ClosedWindow is { } closed) Assert.False(closed.IsAlive, "quiet publisher retained a closed window");
            foreach (var registration in result.Registrations) Assert.False(registration.IsActive);
            Assert.Equal(0, harness.App.Diagnostics.ActiveSubscriptions);
            GC.KeepAlive(result.Registrations);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference Payload, WeakReference? ClosedWindow, Subscription[] Registrations) RegisterAndUnlink(App app, string unsubscribe)
    {
        var publisher = app.New(() => new Model());
        var subscriber = app.New(() => new Model());
        var payload = new byte[128 * 1024];
        var reference = new WeakReference(payload);
        if (unsubscribe == "window")
        {
            var window = app.OpenWindow(new(), (_, root) => root.New(View.Empty)).Window;
            var visibility = window.ObserveWindowVisibility((_, _, _) => GC.KeepAlive(payload));
            var tabAction = window.ObserveSystemWindowTabActions((_, _, _) => GC.KeepAlive(payload));
            var registrations = subscriber.Update(app, (_, cx) => new[]
            {
                cx.ObserveIn(publisher, window, (_, _, _, _) => GC.KeepAlive(payload)),
                cx.SubscribeIn<Model, int>(publisher, window, (_, _, _, _, _) => GC.KeepAlive(payload)),
                visibility, tabAction,
            });
            window.Close();
            return (reference, new WeakReference(window), registrations);
        }

        var subscription = subscriber.Update(app, (_, cx) => cx.Observe(publisher, (_, _, _) => GC.KeepAlive(payload)));
        if (unsubscribe == "publisher") publisher.Release(app);
        else if (unsubscribe == "subscriber") subscriber.Release(app);
        else { subscription.Dispose(); subscription.Dispose(); }
        return (reference, null, [subscription]);
    }

    static void FirstWindowObserverLifetimes()
    {
        using var harness = TestAppContext.New();
        var visibility = new WeakReference(null);
        var tabAction = new WeakReference(null);
        var visibilityToken = Subscription.Inactive;
        var tabActionToken = Subscription.Inactive;
        var window = harness.App.OpenWindow(new(), (opened, app) =>
        {
            visibilityToken = RegisterFirstWindowObserver<WindowVisibility>(opened.ObserveWindowVisibility, visibility);
            tabActionToken = RegisterFirstWindowObserver<SystemWindowTabAction>(opened.ObserveSystemWindowTabActions, tabAction);
            return app.New(View.Empty);
        }).Window;
        Assert.True(visibilityToken.IsActive && tabActionToken.IsActive);
        visibilityToken.Dispose();
        tabActionToken.Dispose();
        Assert.False(visibilityToken.IsActive || tabActionToken.IsActive);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        bool visibilityAlive = visibility.IsAlive, tabActionAlive = tabAction.IsAlive;
        GC.KeepAlive(visibilityToken);
        GC.KeepAlive(tabActionToken);
        Assert.False(window.IsClosed);
        Assert.True(!visibilityAlive && !tabActionAlive,
            $"Disposed captures still alive: visibility={visibilityAlive}, tab action={tabActionAlive}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Subscription RegisterFirstWindowObserver<T>(Func<Action<T, Window, App>, Subscription> observe, WeakReference reference)
    {
        var payload = new object();
        reference.Target = payload;
        return observe((_, _, _) => GC.KeepAlive(payload));
    }

    static void FailedNotify()
    {
        using var harness = TestAppContext.New();
        var source = harness.New(() => new Model());
        var before = harness.New(() => new Model());
        var after = harness.New(() => new Model());
        var log = new List<string>();
        int failures = 0;
        var first = new FormatException("first");
        var second = new InvalidOperationException("second");
        harness.App.Observe(before, (_, _) => log.Add("before"));
        var secondFailure = harness.App.Observe(after, (Action<Entity<Model>, App>)((_, _) => { log.Add("after"); throw second; }));
        harness.App.Observe(source, (_, app) => { if (failures == 0) before.Notify(app); log.Add("healthy"); });
        harness.App.Observe(source, (Action<Entity<Model>, App>)((_, app) =>
        {
            log.Add("failure");
            if (++failures <= 32) { after.Notify(app); source.Notify(app); source.Notify(app); }
            throw first;
        }));
        var error = Assert.Throws<AggregateException>(() => source.Notify(harness.App));
        Assert.SequenceEqual(new Exception[] { first, second }, error.InnerExceptions);
        Assert.SequenceEqual(["healthy", "failure", "before", "after", "healthy"], log);
        Assert.Equal(0, harness.App.Diagnostics.PendingEffects);
        secondFailure.Dispose();
        Assert.True(ReferenceEquals(first, Assert.Throws<FormatException>(() => source.Notify(harness.App))));
        Assert.Equal(2, failures);
    }

    static void FailedGlobalObserver()
    {
        using var harness = TestAppContext.New();
        var app = harness.App;
        app.SetGlobal(new Model());
        var failure = new FormatException("global observer failed");
        int calls = 0;
        var delivered = new List<int>();
        using var failing = app.ObserveGlobal<Model>((Action<App>)(cx =>
        {
            if (++calls < 8) cx.UpdateGlobal<Model>((model, _) => model.Value++);
            throw failure;
        }));
        using var healthy = app.ObserveGlobal<Model>(cx => delivered.Add(cx.Global<Model>().Value));

        var error = Assert.Throws<FormatException>(() => app.UpdateGlobal<Model>((model, _) => model.Value++));
        Assert.True(ReferenceEquals(failure, error));
        Assert.Equal(1, calls);
        Assert.SequenceEqual([2, 2], delivered);
        Assert.Equal(0, app.Diagnostics.PendingEffects);
    }

    static void FailedEventSubscriber()
    {
        using var harness = TestAppContext.New();
        var app = harness.App;
        var source = harness.New(() => new Model());
        var failure = new FormatException("event subscriber failed");
        int calls = 0;
        var delivered = new List<int>();
        using var failing = app.Subscribe<Model, int>(source, (Action<Entity<Model>, int, App>)((entity, value, cx) =>
        {
            if (++calls < 8) entity.Update(cx, (_, context) => context.Emit(value + 1));
            throw failure;
        }));
        using var healthy = app.Subscribe<Model, int>(source, (_, value, _) => delivered.Add(value));

        var error = Assert.Throws<FormatException>(() => source.Update(app, (_, cx) => cx.Emit(1)));
        Assert.True(ReferenceEquals(failure, error));
        Assert.Equal(1, calls);
        Assert.SequenceEqual([1, 2], delivered);
        Assert.Equal(0, app.Diagnostics.PendingEffects);
    }

    static void HeadlessSend()
    {
        using var harness = TestAppContext.New();
        SynchronizationContext? captured = null;
        var spawn = harness.App.Spawn(_ => { captured = SynchronizationContext.Current; return Task.CompletedTask; });
        harness.RunUntilParked();
        Assert.True(spawn.IsCompletedSuccessfully);
        int ran = 0;
        var queued = Worker(() => captured!.Send(_ => Interlocked.Increment(ref ran), null));
        Assert.True(SpinWait.SpinUntil(() => harness.Dispatcher.QueuedCount == 1, TimeSpan.FromSeconds(5)));
        harness.Quit();
        Assert.True(queued.Join(TimeSpan.FromSeconds(1)), "queued Send did not return after quit");
        var next = Worker(() => captured!.Send(_ => Interlocked.Increment(ref ran), null));
        Assert.True(next.Join(TimeSpan.FromSeconds(1)), "post-quit Send did not return");
        captured!.Send(_ => ran++, null);
        harness.RunUntilParked();
        Assert.Equal(0, ran);
    }

    static Thread Worker(ThreadStart action)
    {
        var thread = new Thread(action) { IsBackground = true };
        thread.Start();
        return thread;
    }

    static void FrameDemand()
    {
        using var harness = TestAppContext.New();
        var window = harness.OpenWindow(View.Empty).Window;
        var paints = window.Diagnostics.PaintOnlyFrames;
        var layouts = window.Diagnostics.RenderPasses;
        Assert.False(window.IsDirty);
        window.RefreshPaint();
        Assert.True(window.IsDirty);
        harness.RunUntilParked();
        Assert.False(window.IsDirty);
        Assert.Equal(paints + 1, window.Diagnostics.PaintOnlyFrames);
        Assert.Equal(layouts, window.Diagnostics.RenderPasses);
        var error = Assert.Throws<InvalidOperationException>(() => window.PaintQuad(Ui.Fill(new Bounds(0, 0, 10, 10), Colors.Rgb(0xff0000))));
        Assert.True(error.Message.Contains("Window.PaintQuad was called during Idle"));
        Assert.True(error.Message.Contains("Canvas paint callback"));
    }

    static void ThreadGuidance()
    {
        using var harness = TestAppContext.New(seed: 4);
        var model = harness.New(() => new Model());
        Exception? failure = null;
        var worker = Worker(() =>
        {
            try { model.Read(harness.App); }
            catch (Exception error) { failure = error; }
        });
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        Assert.True(failure is InvalidOperationException && failure.Message.Contains("cx.BackgroundExecutor.Run"));
        var task = harness.App.Spawn(async app =>
        {
            var result = await app.BackgroundExecutor.Run(() => 42);
#pragma warning disable GPX4003 // the model outlives the harness; the test checks the guidance path back to the main thread
            model.Update(app, (state, _) => state.Value = result);
#pragma warning restore GPX4003
        });
        harness.RunUntilParked();
        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(42, model.Read(harness.App).Value);
    }
}
