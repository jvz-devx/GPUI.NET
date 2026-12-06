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

            var reentrant = Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (m, c) => e.Update(app, (m2, c2) => m2.N++))));
            HasFix(reentrant, "re-entrant update");
            Assert.True(reentrant.Message.Contains("re-entrant"), reentrant.Message);
            var readDuring = Assert.Throws<EntityAlreadyBorrowedException>(() => cx.Update(app => e.Update(app, (m, c) => { _ = e.Read(app); })));
            HasFix(readDuring, "read during update");

            cx.Update(app => e.Release(app));
            var released = Assert.Throws<EntityReleasedException>(() => cx.Update(app => e.Update(app, (m, c) => m.N++)));
            HasFix(released, "released entity");
            Assert.True(released.Message.Contains("WeakEntity"), released.Message);

            var prepaint = Assert.Throws<InvalidOperationException>(() => cx.Update(app => Ui.Div().IntoElement().Prepaint(w, app)));
            HasFix(prepaint, "prepaint before layout");
            Assert.True(prepaint.Message.Contains("RequestLayout"), prepaint.Message);
            var paint = Assert.Throws<InvalidOperationException>(() => cx.Update(app => Ui.Div().IntoElement().Paint(w, app)));
            HasFix(paint, "paint before prepaint");
        });
    });
}
