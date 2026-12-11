using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// DX2.b: exceptions for common misuse name the fix.
static class ErrorTests
{
    sealed class Model { public int N; }

    static void HasFix(Exception ex, string what)
    {
        Assert.True(ex.Message.Contains("Fix:"), what + ": message names the fix: " + ex.Message);
    }

    public static void Register(TestRegistry t) => t.Group("errors", t =>
    {
        t.Test("actionable exceptions name the fix: re-entrant update, read during update, released entity, element phases called out of order", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div()));
            var w = h.Window;
            Entity<Model> e = null!;
            cx.Update(app => e = app.New(() => new Model()));

#pragma warning disable GPX1001 // deliberate re-entrant update and read: the test checks the runtime guard's message
            var reentrant = Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (m, c) => e.Update(app, (m2, c2) => m2.N++))));
            HasFix(reentrant, "re-entrant update");
            Assert.True(reentrant.Message.Contains("re-entrant"), reentrant.Message);
            var readDuring = Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (m, c) => { _ = e.Read(app); })));
#pragma warning restore GPX1001
            HasFix(readDuring, "read during update");

            cx.Update(app => e.Release(app));
            var released = Assert.Throws<EntityReleasedException>(() => cx.Update(app => e.Update(app, (m, c) => m.N++)));
            HasFix(released, "released entity");
            Says(released, "was released", "WeakEntity", "TryUpdate", "IsReleased");

            var prepaint = Assert.Throws<InvalidOperationException>(() => cx.Update(app => Ui.Div().IntoElement().Prepaint(w, app)));
            HasFix(prepaint, "prepaint before layout");
            Assert.True(prepaint.Message.Contains("RequestLayout"), prepaint.Message);
            var paint = Assert.Throws<InvalidOperationException>(() => cx.Update(app => Ui.Div().IntoElement().Paint(w, app)));
            HasFix(paint, "paint before prepaint");
        });

        // R12-DX: each guard message names the misused API, says why it is refused and gives the fix.
        t.Test("guard messages name the API, the reason and the fix: threads, quit, null builder, closed window, foreign app, focus, paint phase, action args, test window", () =>
        {
            var platform = new HeadlessPlatform();
            var offMain = Assert.Throws<InvalidOperationException>(() => Task.Run(() => Application.New(platform)).GetAwaiter().GetResult());
            Says(offMain, "Application.New was called from thread", "main (UI) thread", "Fix:", "Task.Run");

            using (var cx = TestAppContext.New(new Size(100, 100)))
            {
#pragma warning disable GPX3001 // the test calls App.New off the main thread on purpose to check the guard's message
                var worker = Assert.Throws<InvalidOperationException>(() => Task.Run(() => cx.App.New(() => new Model())).GetAwaiter().GetResult());
#pragma warning restore GPX3001
                Says(worker, "not the main (UI) thread", "Fix:", "BackgroundExecutor");

                var nullBuilder = Assert.Throws<InvalidOperationException>(() => cx.Update(app => app.New<Model>(() => null!)));
                Says(nullBuilder, "New<Model>", "returned null", "Fix: return a new Model");

                var window = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div())).Window;
                cx.RunUntilParked();
                var closed = Assert.Throws<InvalidOperationException>(() => cx.OpenWindow((w, app) =>
                {
                    w.Close();
                    return app.New(() => new FnView((_, _, _) => Ui.Div()));
                }));
                Says(closed, "Cannot create FnView for window", "the window is closed", "Fix:", "IsClosed");

                var paint = Assert.Throws<InvalidOperationException>(() => window.PaintQuad(Ui.Fill(new Bounds(0, 0, 10, 10), Colors.Rgb(0xff0000))));
                Says(paint, "Window.PaintQuad was called during Idle", "only valid in the paint phase", "Fix:");

                using var other = TestAppContext.New(new Size(100, 100));
                Entity<Model> foreign = null!;
                other.Update(app => foreign = app.New(() => new Model()));
                var foreignEntity = Assert.Throws<InvalidOperationException>(() => cx.Update(app => foreign.Update(app, (m, _) => m.N++)));
                Says(foreignEntity, "belongs to a different application", "Fix:", "application that created the entity");

                var foreignWindow = Assert.Throws<InvalidOperationException>(() => Ui.Div().IntoElement().RequestLayout(window, other.App));
                Says(foreignWindow, $"Window {window.Id.Value} belongs to a different application", "Fix:", "opened the window");

                var foreignFocus = Assert.Throws<InvalidOperationException>(() => cx.Update(_ => window.Focus(other.App.FocusHandle())));
                Says(foreignFocus, "focus handle belongs to a different application", "Fix:", "cx.FocusHandle()");

                cx.Quit();
                var afterQuit = Assert.Throws<InvalidOperationException>(() => cx.App.New(() => new Model()));
                Says(afterQuit, "Cannot create an entity or open a window", "quitting", "Fix:", "before calling Quit");
            }

            var registry = new ActionRegistry();
            registry.Register<ErrorAction>("errors::needs_args", args => args is null ? throw new ArgumentException("expected a count") : new ErrorAction());
            var badArgs = Assert.Throws<ActionBuildException>(() => registry.Build("errors::needs_args"));
            Says(badArgs, "invalid arguments for 'errors::needs_args'", "expected a count", "Fix:", "[\"errors::needs_args\"");

            using (var empty = TestAppContext.New(new Size(100, 100)))
            {
                var noWindow = Assert.Throws<InvalidOperationException>(() => empty.Draw());
                Says(noWindow, "TestAppContext has no window", "Fix:", "cx.OpenWindow");
            }
        });
    });

    sealed record ErrorAction : IAction;

    static void Says(Exception ex, params string[] phrases)
    {
        foreach (var phrase in phrases)
            Assert.True(ex.Message.Contains(phrase, StringComparison.Ordinal), $"message says \"{phrase}\": {ex.Message}");
    }
}
