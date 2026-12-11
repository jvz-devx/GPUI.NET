using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Reproductions of analyzer catalog hazards that have no runtime guard, so the rules' severity rests on observed
// behavior. Each one is bounded so it cannot hang the suite.
static class HazardReproTests
{
    public static void Register(TestRegistry tests)
    {
        // GPX2002. A notify during the draw only invalidates the view for the next frame (GPUI: invalidate_view during a draw
        // phase): no frame is requested and no observer runs. The first frame is the exception, because the view is not yet
        // displayed then, so its notify takes the normal path and draws one more frame. After that the view sits idle until
        // something else asks for a frame, and that frame renders it again.
        tests.Test("hazards/GPX2002: a view that notifies itself in Render draws one extra frame, then waits for another cause", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            // Bounded so the old behavior (a frame after every frame) fails here instead of never parking.
            const int Bound = 25;
            int renders = 0, observed = 0;
            var handle = cx.OpenWindow(() => new FnView((_, _, view) =>
            {
                if (++renders <= Bound) view.Notify();
                return Ui.Div().Size(10);
            }));
            using var observer = cx.App.Observe(handle.RootView, (_, _) => observed++);
            cx.RunUntilParked();
            Assert.Equal(2, renders);
            Assert.False(handle.Window.IsDirty);
            int observedBefore = observed;
            handle.Window.Refresh();
            cx.RunUntilParked();
            Assert.Equal(3, renders);
            Assert.Equal(observedBefore, observed);
            Assert.False(handle.Window.IsDirty);
        });

        // GPX3003. Spawn starts its body on a later dispatcher turn of the main thread, so the main thread blocking on the
        // task stops the only thread that could run it: the wait times out (an untimed .Wait()/.Result never returns).
        tests.Test("hazards/GPX3003: a main-thread wait on a Spawn task cannot complete until the main thread is released", () =>
        {
            using var cx = TestAppContext.New();
            bool started = false;
            Task? task = null;
            bool completedDuringWait = true;
            cx.Update(app =>
            {
                task = app.Spawn(async _ => { started = true; await Task.Yield(); });
#pragma warning disable GPX3003 // this test reproduces the GPX3003 deadlock on purpose, with a timed wait
                completedDuringWait = task.Wait(TimeSpan.FromMilliseconds(200));
#pragma warning restore GPX3003
            });
            Assert.False(completedDuringWait, "the wait on the main thread completed");
            Assert.False(started, "the Spawn body ran while the main thread was blocked");
            cx.RunUntilParked();
            Assert.True(started && task!.IsCompletedSuccessfully, "the Spawn body runs once the main thread pumps again");
        });

        // GPX0001 probe. `(e, w, app) => SaveAsync()` is not async and returns Task, which does not convert to ValueTask, so
        // it skips the [Obsolete] ValueTask guard and binds to the Action overload: the click runs SaveAsync and drops the
        // task, and its fault is lost (a Spawn fault would be rethrown by RunUntilParked).
        tests.Test("hazards/GPX0001: a Task-returning expression lambda binds to OnClick's Action overload and its fault is lost", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var dropped = new List<Task>();
            Task FailAsync() { var task = Task.FromException(new InvalidOperationException("lost")); dropped.Add(task); return task; }
            Action<ClickEvent, Window, App> bound = (_, _, _) => FailAsync();
#pragma warning disable GPX0001 // the hazard this test reproduces; Gpx.Analyzers.Tests "GPX0001/discarded task" covers the diagnostic
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("save").Size(50).OnClick((_, _, _) => FailAsync())));
#pragma warning restore GPX0001
            cx.RunUntilParked();
            cx.SimulateClick(new Point(10, 10));
            cx.RunUntilParked();
            Assert.Equal(1, dropped.Count);
            bound(null!, null!, null!);
            Assert.Equal(2, dropped.Count);
            // Nothing in Gpx saw the faults; observe them here so they are not left to the finalizer.
            foreach (var task in dropped) Assert.True(task.IsFaulted && task.Exception!.InnerException is InvalidOperationException);
        });
    }
}
