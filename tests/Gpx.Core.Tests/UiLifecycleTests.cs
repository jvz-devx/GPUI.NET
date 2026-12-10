using System.Runtime.CompilerServices;
using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static partial class UiLifecycleTests
{
    public static void Register(TestRegistry tests)
    {
        RegisterRegressions(tests);
        RegisterLifecycle(tests);
    }

    static void RegisterLifecycle(TestRegistry tests) => tests.Group("ui lifecycle", tests =>
    {
        RegisterThreadTests(tests);
        tests.Test("throwing prepaint restores the previous absolute offset", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var previous = new Point(11, 13);
            var origin = new Point(17, 19);
            var failure = new InvalidOperationException("prepaint callback failed");
            var element = Ui.Canvas<int>((_, current, _) =>
            {
                Assert.Equal(origin, current.ElementOffset);
                throw failure;
            }, static (_, _, _, _) => { }).IntoElement();
            element.LayoutAsRoot(AvailableSize.MaxContent, window, test.App);

            window.WithAbsoluteElementOffset(previous, () =>
            {
                Assert.Equal(failure, Assert.Throws<InvalidOperationException>(() => element.PrepaintAt(origin, window, test.App)));
                Assert.Equal(previous, window.ElementOffset);
            });
            Assert.Equal(Point.Zero, window.ElementOffset);
        });
        tests.Test("next-frame failure runs other callbacks and leaves Refresh schedulable", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var platform = test.PlatformWindow(window);
            test.RunUntilParked();
            var draws = platform.DrawCount;
            bool secondRan = false;
            var failure = new InvalidOperationException("next-frame callback failed");
            window.OnNextFrame((Action<Window, App>)((_, _) => throw failure));
            window.OnNextFrame((_, _) => secondRan = true);

            Assert.Equal(failure, Assert.Throws<InvalidOperationException>(test.RunUntilParked));
            Assert.True(secondRan);
            window.Refresh();
            test.RunUntilParked();
            Assert.Equal(draws + 1, platform.DrawCount);
        });
        tests.Test("next-frame failure does not stall an animation", () => CheckFrameLoop(window => window.RequestAnimationFrame()));
        tests.Test("next-frame failure does not stall coalesced refreshes", () => CheckFrameLoop(window => window.Refresh()));
        tests.Test("next-frame failure keeps a notified model dirty until it is drawn", () =>
        {
            using var test = TestAppContext.New();
            var model = test.New(() => new Counter());
            var window = test.OpenWindow(() => new FnView((_, _, context) =>
                Ui.Div().Size(10 + model.Read(context).Count).Bg(Rgba.Black))).Window;
            var platform = test.PlatformWindow(window);
            var failure = new InvalidOperationException("next-frame callback failed");
            Assert.Equal(10f, platform.LastScene!.Quads[0].Bounds.Width);
            test.Update(app =>
            {
                model.Update(app, (value, context) => { value.Count = 7; context.Notify(); });
                window.OnNextFrame((Action<Window, App>)((_, _) => throw failure));
            });

            Assert.Equal(failure, Assert.Throws<InvalidOperationException>(test.RunUntilParked));
            Assert.Equal(10f, platform.LastScene!.Quads[0].Bounds.Width);
            Assert.True(window.IsDirty, "a stale scene still needs a frame");
            test.RunUntilParked();
            Assert.Equal(17f, platform.LastScene!.Quads[0].Bounds.Width);
            Assert.False(window.IsDirty);
        });
        tests.Test("presentation failure retains focus listener errors", () =>
        {
            using var test = TestAppContext.New();
            var focus = test.App.FocusHandle();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10).TrackFocus(focus))).Window;
            var focusFailure = new InvalidOperationException("focus listener failed");
            var frameFailure = new InvalidOperationException("frame inspector failed");
            using var subscription = window.OnFocusIn(focus, test.App, (Action<Window, App>)((_, _) => throw focusFailure));
            window.Inspector = new FailingFrameInspector(frameFailure);
            window.Focus(focus);

            var error = Assert.Throws<InvalidOperationException>(test.RunUntilParked);
            window.Inspector = null;

            Assert.Equal(frameFailure, error);
            Assert.True(error.Data["Gpx.CleanupErrors"] is List<Exception> errors && errors.Contains(focusFailure));
        });
        tests.Test("application creation must run on the platform thread", () =>
        {
            var platform = new HeadlessPlatform();
            var error = Task.Run(() => Assert.Throws<InvalidOperationException>(() => Application.New(platform)))
                .GetAwaiter().GetResult();
            Assert.True(error.Message.Contains("platform's main (UI) thread", StringComparison.Ordinal), error.Message);
        });
        tests.Test("focus listener failure runs other listeners and presents the frame", () =>
        {
            using var test = TestAppContext.New();
            var focus = test.App.FocusHandle();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Size(10).TrackFocus(focus))).Window;
            var platform = test.PlatformWindow(window);
            test.RunUntilParked();
            bool secondRan = false;
            var failure = new InvalidOperationException("focus listener failed");
            using var first = window.OnFocusIn(focus, test.App, (Action<Window, App>)((_, _) => throw failure));
            using var second = window.OnFocusIn(focus, test.App, (_, _) => secondRan = true);
            var presents = platform.DrawCount;
            window.Focus(focus);

            Assert.Equal(failure, Assert.Throws<InvalidOperationException>(test.RunUntilParked));
            Assert.True(secondRan);
            Assert.True(platform.DrawCount > presents);
        });
        tests.Test("entity release drops the quit callback capture even with a retained token", () =>
        {
            using var test = TestAppContext.New();
            var (entity, subscription, capture) = RegisterEntityQuit(test);
            entity.Release(test.App);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(subscription.IsActive);
            Assert.False(capture.IsAlive);
            GC.KeepAlive(test);
        });
        tests.Test("quit and window-closed subscriptions can be disposed", () =>
        {
            using var test = TestAppContext.New();
            var window = test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            int quitCalls = 0, closeCalls = 0;
            var quit = test.App.OnQuit(_ => quitCalls++);
            var close = test.App.OnWindowClosed((_, _) => closeCalls++);
            var liveQuit = test.App.OnQuit(_ => quitCalls += 10);
            var liveClose = test.App.OnWindowClosed((_, _) => closeCalls += 10);

            quit.Dispose();
            close.Dispose();
            window.Close();
            test.App.Quit();
            Assert.Equal(10, quitCalls);
            Assert.Equal(10, closeCalls);
            Assert.False(liveQuit.IsActive);
            Assert.False(liveClose.IsActive);
        });
    });

    // 74f577a: App.Windows was the live list, so closing or opening a window while enumerating it threw.
    static void RegisterRegressions(TestRegistry tests) => tests.Test("regress/app: App.Windows is a snapshot that survives closing and opening windows during enumeration", () =>
        Prop.ForAll(g => (Open: g.Int(1, 6), Steps: g.List(1, 6, g => g.Int(0, 2))), c =>
        {
            using var test = TestAppContext.New();
            Window Open() => test.OpenWindow(() => new FnView((_, _, _) => Ui.Div())).Window;
            var expected = Enumerable.Range(0, c.Open).Select(_ => Open()).ToList();
            var snapshot = test.App.Windows;
            var before = snapshot.ToArray();
            int step = 0;
            foreach (var window in test.App.Windows)
            {
                // 0 closes this window, 1 opens one, 2 does both; steps past the list close.
                int op = step < c.Steps.Count ? c.Steps[step++] : 0;
                if (op != 1) { window.Close(); expected.Remove(window); }
                if (op != 0) expected.Add(Open());
            }
            Assert.SequenceEqual(before, snapshot, "a snapshot keeps its windows");
            Assert.SequenceEqual(expected, test.App.Windows, "the new snapshot lists open windows in opening order");
        }, cases: 100));

    sealed class FailingFrameInspector(Exception failure) : IWindowInspector
    {
        public bool CaptureNodes => false;
        public void OnFrame(Window window, FrameReport report) => throw failure;
    }

    static void CheckFrameLoop(Action<Window> requestNext)
    {
        using var test = TestAppContext.New();
        int renders = 0, failures = 0;
        bool running = false;
        var failure = new InvalidOperationException("next-frame callback failed");
        var window = test.OpenWindow(() => new FnView((_, current, _) =>
        {
            renders++;
            if (running && renders < 8) requestNext(current);
            if (renders == 4) current.OnNextFrame((Action<Window, App>)((_, _) => throw failure));
            return Ui.Div().Size(10 + renders).Bg(Rgba.Black);
        })).Window;
        var platform = test.PlatformWindow(window);
        running = true;
        requestNext(window);

        var interval = TimeSpan.FromMilliseconds(20);
        for (int tick = 0; tick < 16; tick++)
        {
            try { test.AdvanceClock(interval); }
            catch (InvalidOperationException error) when (ReferenceEquals(error, failure))
            {
                Assert.Equal(14f, platform.LastScene!.Quads[0].Bounds.Width);
                failures++;
            }
        }

        Assert.Equal(1, failures);
        Assert.Equal(18f, platform.LastScene!.Quads[0].Bounds.Width);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (Entity<Counter>, Subscription, WeakReference) RegisterEntityQuit(TestAppContext test)
    {
        var capture = new object();
        Subscription subscription = null!;
        var entity = test.New<Counter>(context =>
        {
            subscription = context.OnAppQuit((_, _) => GC.KeepAlive(capture));
            return new Counter();
        });
        return (entity, subscription, new WeakReference(capture));
    }
}
