using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

static class RootReplacementTests
{
    sealed class Model;

    public static void Register(TestRegistry tests) => tests.Group("root replacement", tests =>
    {
        tests.Test("releases intermediate views and stops their observers", () =>
        {
            using var test = TestAppContext.New();
            var model = test.New(() => new Model());
            var observed = new List<EntityId>();

            FnView Build(Context<FnView> context)
            {
                var id = context.EntityId;
                context.Observe(model, (_, _, _) => observed.Add(id)).Detach();
                return new FnView((_, _, _) => Ui.Div());
            }

            var handle = test.OpenWindow((_, app) => app.New<FnView>(Build));
            int baseline = test.App.EntityCount;
            var first = handle.Window.ReplaceRoot<FnView>(test.App, (_, context) => Build(context));
            var second = handle.Window.ReplaceRoot<FnView>(test.App, (_, context) => Build(context));
            var current = handle.Window.ReplaceRoot<FnView>(test.App, (_, context) => Build(context));

            test.Update(app => app.Notify(model.Id));
            test.RunUntilParked();
            Assert.True(first.IsReleased);
            Assert.True(second.IsReleased);
            Assert.False(handle.RootView.IsReleased);
            Assert.False(current.IsReleased);
            Assert.Equal(current.Id, handle.Window.Root!.EntityId);
            Assert.Equal(baseline + 1, test.App.EntityCount);
            Assert.SequenceEqual(new[] { handle.RootView.Id, current.Id }, observed);
        });
    });
}
