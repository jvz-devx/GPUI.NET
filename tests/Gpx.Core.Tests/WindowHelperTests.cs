using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

sealed record HelperSave : IAction;

// GPUI Window helpers: highest_precedence_binding_for_action(_in, _in_context), bindings_for_action_in(_context),
// listener_for, handler_for, replace_root.
static class WindowHelperTests
{
    sealed class Root : IRender<Root>
    {
        public FocusHandle? Editor, Panel;
        public IIntoElement Render(Window window, Context<Root> cx)
        {
            Editor ??= cx.FocusHandle(); Panel ??= cx.FocusHandle();
            return Ui.Div().SizeFull().KeyContext("Workspace").Bg(Rgba.FromRgb(0xff0000))
                .Child(Ui.Div().KeyContext("Editor").W(20).H(20).TrackFocus(Editor))
                .Child(Ui.Div().KeyContext("Panel").W(20).H(20).TrackFocus(Panel));
        }
    }

    sealed class Counter { public int N; }

    sealed class Other : IRender<Other>
    {
        public int Renders;
        public IIntoElement Render(Window window, Context<Other> cx) { Renders++; return Ui.Div().SizeFull().Bg(Rgba.FromRgb(0x0000ff)); }
    }

    static string? Keys(KeyBinding? b) => b is null ? null : string.Join(" ", b.Keystrokes);

    public static void Register(TestRegistry t) => t.Group("window-helpers", t =>
    {
        t.Test("binding queries: highest precedence for the focused element, for another focus handle, and in a given key context", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var h = cx.OpenWindow(() => new Root());
            var w = h.Window;
            cx.Update(app => app.BindKeys(
                new KeyBinding("ctrl-x", new HelperSave()),
                new KeyBinding("ctrl-s", new HelperSave(), "Editor"),
                new KeyBinding("cmd-s", new HelperSave(), "Editor"),
                new KeyBinding("ctrl-p", new HelperSave(), "Panel")));
            cx.RunUntilParked();
            var root = cx.Read(h.RootView);
            cx.Update(app => root.Panel!.Focus(w));
            cx.RunUntilParked();
            cx.Update(app =>
            {
                Assert.Equal("ctrl-p", Keys(w.HighestPrecedenceBindingForAction(new HelperSave(), app)), "focused panel: its binding wins over the global one");
                var inEditor = w.BindingsForActionIn(new HelperSave(), root.Editor!, app).Select(Keys).ToArray();
                Assert.Equal("ctrl-x,ctrl-s,cmd-s", string.Join(",", inEditor), "bindings if the editor were focused, keymap order");
                Assert.Equal("cmd-s", Keys(w.HighestPrecedenceBindingForActionIn(new HelperSave(), root.Editor!, app)), "last added wins");
                Assert.Equal("ctrl-x,ctrl-s,cmd-s", string.Join(",", w.BindingsForActionInContext(new HelperSave(), KeyContext.Parse("Editor"), app).Select(Keys)), "in context Editor");
                Assert.Equal("ctrl-x", Keys(w.HighestPrecedenceBindingForActionInContext(new HelperSave(), KeyContext.Parse("Other"), app)), "unknown context: only the global binding");
                Assert.Equal(0, w.BindingsForActionIn(new HelperSave(), app.FocusHandle(), app).Count, "a handle that was not rendered has no bindings");
            });
        });

        t.Test("ListenerFor / HandlerFor update the entity through its context; ReplaceRoot renders the new root view", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100));
            var h = cx.OpenWindow(() => new Root());
            var w = h.Window;
            Entity<Counter> counter = null!;
            cx.Update(app => counter = app.New(() => new Counter()));
            int notified = 0;
            cx.Update(app => app.Observe(counter, (_, _) => notified++).Detach());
            var listener = w.ListenerFor<Counter, int>(counter, (v, e, win, c) => { v.N += e; c.Notify(); });
            var handler = w.HandlerFor(counter, (v, win, c) => { v.N *= 10; c.Notify(); });
            cx.Update(app => listener(3, w, app));
            cx.Update(app => handler(w, app));
            cx.RunUntilParked();
            Assert.Equal(30, cx.Read(counter).N, "listener then handler ran against the entity");
            Assert.True(notified >= 1, "Notify went through the entity's context");

            Assert.True(cx.Capture(w)!.GetPixel(50, 50).R > 0.9f, "old root red");
            Entity<Other> other = null!;
            cx.Update(app => other = w.ReplaceRoot<Other>(app, (win, c) => { Assert.True(ReferenceEquals(win, w), "build gets the window"); return new Other(); }));
            cx.RunUntilParked();
            Assert.Equal(other.Id, w.Root!.EntityId, "window root replaced");
            Assert.Equal(1, cx.Read(other).Renders, "new root rendered");
            var px = cx.Capture(w)!.GetPixel(50, 50);
            Assert.True(px.B > 0.9f && px.R < 0.1f, $"new root painted, got {px}");
        });
    });
}
