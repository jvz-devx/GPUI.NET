using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class CoreCallbackRegressionTests
{
    static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);
    static readonly Point ClickPoint = new(25, 20);

    static void RejectOnWorker(Action callback, string operation)
    {
        var error = Task.Run(() => Assert.Throws<InvalidOperationException>(callback))
            .WaitAsync(WaitLimit).GetAwaiter().GetResult();
        Assert.True(error.Message.StartsWith(operation + " was called from thread", StringComparison.Ordinal), error.Message);
    }

    static Entity<Counter> NewWithQuitHook(TestAppContext test, Action onQuit) => test.New<Counter>(context =>
    {
        context.OnAppQuit((_, _) => onQuit());
        return new Counter();
    });

    static Div ClickTarget(Action<ClickEvent, Window, App> onClick) => Ui.Div().Id("target").Size(100).OnClick(onClick);

    static void AssertQuit(TestAppContext test, int hookCalls)
    {
        Assert.Equal(1, hookCalls);
        Assert.True(test.Platform.IsQuit);
        Assert.Equal(0, test.App.EntityCount);
    }

    public static void Register(TestRegistry tests) => tests.Group("core-callback-regressions", tests =>
    {
        tests.Test("quit inside an entity update waits for the lease", () =>
        {
            using var test = TestAppContext.New();
            int hookCalls = 0;
            var entity = NewWithQuitHook(test, () => hookCalls++);
            entity.Update(test.App, (_, context) =>
            {
                context.Quit();
                Assert.False(test.Platform.IsQuit);
                Assert.Equal(0, hookCalls);
            });
            AssertQuit(test, hookCalls);
            test.App.Quit();
            AssertQuit(test, hookCalls);
        });

        tests.Test("quit inside a listener lets the handler finish", () =>
        {
            using var test = TestAppContext.New();
            int hookCalls = 0, afterQuit = 0;
            test.OpenWindow((_, app) => app.New<FnView>(context =>
            {
                context.OnAppQuit((_, _) => hookCalls++);
                return new FnView((_, _, render) => ClickTarget(render.Listener<ClickEvent>((_, _, _, listener) =>
                {
                    listener.Quit();
                    Assert.Equal(0, hookCalls);
                    afterQuit++;
                })));
            }));

            test.SimulateClick(ClickPoint);
            AssertQuit(test, hookCalls);
            Assert.Equal(1, afterQuit);
        });

        tests.Test("deferred quit finishes when update throws and preserves the original error", () =>
        {
            using var test = TestAppContext.New();
            int hookCalls = 0;
            var entity = NewWithQuitHook(test, () => hookCalls++);
            var expected = new FormatException("after Quit");
            var error = Assert.Throws<FormatException>(() => entity.Update(test.App, (Action<Counter, Context<Counter>>)((_, context) =>
            {
                context.Quit();
                throw expected;
            })));
            Assert.Equal(expected, error);
            AssertQuit(test, hookCalls);
        });

        tests.Test("worker close leaves window and root intact until UI close", () =>
        {
            using var test = TestAppContext.New();
            int released = 0, closed = 0, tabChanges = 0;
            test.App.OnWindowClosed((_, _) => closed++);
            using var tabs = test.App.SystemWindowTabs.Observe(_ => tabChanges++);
            var handle = test.OpenWindow((_, app) => app.New<FnView>(context =>
            {
                context.OnRelease((_, _) => released++);
                return new FnView((_, _, _) => Ui.Div());
            }));
            int tabBaseline = tabChanges;
            var window = handle.Window;
            var platform = test.PlatformWindow(window);

            RejectOnWorker(window.Close, "Window.Close");
            Assert.False(window.IsClosed);
            Assert.True(test.App.Windows.Contains(window));
            Assert.True(test.Platform.OpenWindows.Contains(platform));
            Assert.Equal(0, released);
            Assert.Equal(0, closed);
            Assert.Equal(tabBaseline, tabChanges);

            window.Close();
            test.RunUntilParked();
            Assert.True(window.IsClosed);
            Assert.Equal(1, released);
            Assert.Equal(1, closed);
            Assert.Equal(tabBaseline + 1, tabChanges);
            Assert.Equal(0, test.App.EntityCount);
            Assert.False(test.Platform.OpenWindows.Contains(platform));
        });

        tests.Test("worker title change leaves platform title and subsequent tab notifications intact", () =>
        {
            using var test = TestAppContext.New();
            int tabChanges = 0;
            var tabs = test.App.SystemWindowTabs;
            using var tabObserver = tabs.Observe(_ => tabChanges++);
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var platform = test.PlatformWindow(window);
            int tabBaseline = tabChanges;
            var originalTitle = platform.Title;

            RejectOnWorker(() => window.SetTitle("worker title"), "Window.SetTitle");
            test.RunUntilParked();
            Assert.Equal(originalTitle, platform.Title);
            Assert.Equal(tabBaseline, tabChanges);

            window.SetTitle("UI title");
            test.RunUntilParked();
            Assert.Equal("UI title", platform.Title);
            Assert.Equal(tabBaseline + 1, tabChanges);
            tabs.SetVisible(!tabs.IsVisible);
            test.RunUntilParked();
            Assert.Equal(tabBaseline + 2, tabChanges);
        });

        tests.Test("worker window mutators and quit-hook registration reject before writing", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var platform = test.PlatformWindow(window);
            var originalSize = platform.ContentSize;

            RejectOnWorker(window.Minimize, "Window.Minimize");
            Assert.False(platform.IsMinimized);
            window.Minimize();
            Assert.True(platform.IsMinimized);
            RejectOnWorker(window.Activate, "Window.Activate");
            Assert.True(platform.IsMinimized);
            window.Activate();
            Assert.False(platform.IsMinimized);
            RejectOnWorker(() => window.Resize(new Size(123, 123)), "Window.Resize");
            Assert.Equal(originalSize, platform.ContentSize);
            RejectOnWorker(() => window.SetWindowEdited(true), "Window.SetWindowEdited");
            Assert.False(platform.IsEdited);

            int hookCalls = 0;
            Context<Counter>? captured = null;
            var entity = test.New(() => new Counter());
            entity.Update(test.App, (_, context) => { captured = context; });
            var entityContext = Assert.NotNull(captured);
            RejectOnWorker(() => entityContext.OnAppQuit((_, _) => hookCalls++), "OnAppQuit");
            test.App.Quit();
            Assert.Equal(0, hookCalls);
        });

        tests.Test("activation delivers observers, updates last-active and retries a deferred frame after an error", () =>
        {
            using var test = TestAppContext.New();
            test.App.Core.FrameThrottling = true;
            var anchor = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var other = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var handle = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div()));
            var window = handle.Window;
            var tabs = test.App.SystemWindowTabs;
            tabs.SyncTabGroup([tabs.Tabs(other.Id)![0], tabs.Tabs(window.Id)![0]]);
            tabs.UpdateLastActive(other.Id);
            Assert.Equal(other.Id, tabs.NextTabGroupWindow(anchor.Id)!.Id);

            int laterCalls = 0, scopedCalls = 0;
            var expected = new FormatException("activation observer");
            using var bad = window.ObserveActivation((Action<Window, App>)((_, _) => throw expected));
            using var later = window.ObserveActivation((_, _) => laterCalls++);
            test.New<Counter>(context =>
            {
                context.ObserveWindowActivation(window, (_, _, _) => scopedCalls++);
                return new Counter();
            });

            Assert.Equal(expected, Assert.Throws<FormatException>(() => test.SimulateWindowActivation(false, window)));
            Assert.Equal(1, laterCalls);
            Assert.Equal(1, scopedCalls);
            test.AdvanceClock(TimeSpan.FromMilliseconds(100));
            var view = handle.RootView.Read(test.App);
            int priorRenders = view.Renders;
            window.Refresh();
            test.AdvanceClock(TimeSpan.FromMilliseconds(5));
            Assert.Equal(priorRenders, view.Renders, "the frame is deferred while inactive");

            Assert.Equal(expected, Assert.Throws<FormatException>(() => test.SimulateWindowActivation(true, window)));
            test.RunUntilParked();
            Assert.Equal(2, laterCalls);
            Assert.Equal(2, scopedCalls);
            Assert.Equal(window.Id, tabs.NextTabGroupWindow(anchor.Id)!.Id);
            Assert.Equal(priorRenders + 1, view.Renders, "activation retries the frame before the deadline");
        });

        tests.Test("keyboard layout delivers every observer each time and preserves the first error", () =>
        {
            using var test = TestAppContext.New();
            List<int> calls = [];
            var expected = new FormatException("first layout observer");
            var secondary = new ArgumentException("second layout observer");
            var tertiary = new InvalidOperationException("third layout observer");
            using var first = test.App.ObserveKeyboardLayout((Action<App>)(_ => { calls.Add(1); throw expected; }));
            using var second = test.App.ObserveKeyboardLayout((Action<App>)(_ => { calls.Add(2); throw secondary; }));
            using var third = test.App.ObserveKeyboardLayout((Action<App>)(_ => { calls.Add(3); throw tertiary; }));
            using var last = test.App.ObserveKeyboardLayout(_ => calls.Add(4));

            var error = Assert.Throws<FormatException>(() => test.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout("de", "German")));
            Assert.Equal(expected, error);
            Assert.SequenceEqual([secondary, tertiary], (IEnumerable<Exception>)error.Data["Gpx.CleanupErrors"]!);
            Assert.Equal(expected, Assert.Throws<FormatException>(() => test.Platform.SimulateKeyboardLayoutChange(new KeyboardLayout("fr", "French"))));
            Assert.SequenceEqual([1, 2, 3, 4, 1, 2, 3, 4], calls);
        });

        tests.Test("raw headless input captures UI context and restores the caller's context", () =>
        {
            using var test = TestAppContext.New();
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finished = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            int mainThread = Environment.CurrentManagedThreadId, handlerThread = 0;
            SynchronizationContext? captured = null;
            test.OpenWindow(() => new FnView((_, _, _) => ClickTarget(async (_, _, _) =>
            {
                handlerThread = Environment.CurrentManagedThreadId;
                captured = SynchronizationContext.Current;
                await resume.Task;
                finished.SetResult(Environment.CurrentManagedThreadId);
            })));

            var callerContext = SynchronizationContext.Current;
            test.SimulateClick(ClickPoint);
            resume.SetResult();
            Assert.True(SpinWait.SpinUntil(() =>
            {
                test.RunUntilParked();
                return finished.Task.IsCompleted;
            }, WaitLimit), "click continuation did not finish");
            Assert.Equal(mainThread, handlerThread);
            Assert.Equal(mainThread, finished.Task.GetAwaiter().GetResult());
            Assert.Equal(test.App.Core.SyncContext, captured);
            Assert.Equal(callerContext, SynchronizationContext.Current);
        });
    });
}
