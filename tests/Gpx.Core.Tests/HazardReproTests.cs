using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Reproductions of analyzer catalog hazards that have no runtime guard, so the rules' severity rests on observed
// behavior. Each one is bounded so it cannot hang the suite.
static class HazardReproTests
{
    public static void Register(TestRegistry tests)
    {
        // GPX2002. The notify is flushed after the frame ends, marks the rendered view dirty and requests another frame,
        // so an unconditional notify redraws on every vsync. Bounded here at Frames; RunUntilParked would never return
        // without the bound, because it checks its time budget only once no frame is pending.
        tests.Test("hazards/GPX2002: a view that notifies itself in Render draws another frame after every frame", () =>
        {
            const int Frames = 25;
            using var cx = TestAppContext.New(new Size(100, 100));
            int renders = 0;
            var handle = cx.OpenWindow(() => new FnView((_, _, view) =>
            {
                if (++renders <= Frames) view.Notify();
                return Ui.Div().Size(10);
            }));
            cx.RunUntilParked();
            Assert.Equal(Frames + 1, renders);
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
                completedDuringWait = task.Wait(TimeSpan.FromMilliseconds(200));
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
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Div().Id("save").Size(50).OnClick((_, _, _) => FailAsync())));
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
