// Headless tests for example code. Pattern (GPUI: #[gpui::test] fn t(cx: &mut TestAppContext)):
//   1. TestAppContext.New(size)            — an App on the deterministic headless platform (no AppKit, no GPU)
//   2. cx.OpenWindow(...)                  — open a window with your root view
//   3. cx.Draw()                           — run one frame (render → layout → prepaint → paint) so hitboxes exist
//   4. cx.SimulateClick/Keystrokes/Input   — synthetic input through the same dispatch path the Mac platform uses
//   5. Assert on entity state (handle.Read(cx.App)) or on the captured scene/pixels
using ActionsTodoExample;
using CounterExample;
using Gpx;
using Gpx.Examples;
using Gpx.Headless;
using Gpx.Testing;

return TestRunner.Run("CounterTests", args, Counter, Todo);

static void Counter(TestRegistry t) => t.Group("counter", t =>
{
    // Shared setup: a 360×240 window showing the Counter view, drawn once.
    static (TestAppContext Cx, WindowHandle<Counter> Window) Open()
    {
        var cx = TestAppContext.New(new Size(360, 240));
        cx.Update(app => app.BindKeys(
            new KeyBinding("up", new Increment(), "Counter"),
            new KeyBinding("down", new Decrement(), "Counter"),
            new KeyBinding("secondary-0", new Reset(), "Counter")));
        var window = cx.OpenWindow((w, app) => app.New<Counter>(c => new Counter(w, c)));
        cx.Draw();
        return (cx, window);
    }

    t.Test("clicking + twice counts 2", () =>
    {
        var (cx, window) = Open();
        using var _ = cx;
        cx.SimulateClick(Probe.CenterOf("increment"));
        cx.SimulateClick(Probe.CenterOf("increment"));
        Assert.Equal(2, window.Read(cx.App).Count);
    });

    t.Test("up/down keys work inside the Counter key context", () =>
    {
        var (cx, window) = Open();
        using var _ = cx;
        cx.SimulateKeystrokes("up up up down");
        Assert.Equal(2, window.Read(cx.App).Count);
    });

    t.Test("cmd-0 dispatches Reset", () =>
    {
        var (cx, window) = Open();
        using var _ = cx;
        cx.SimulateKeystrokes("up up");
        cx.SimulateKeystrokes("secondary-0");
        Assert.Equal(0, window.Read(cx.App).Count);
    });

    t.Test("actions can be dispatched directly, like a menu would", () =>
    {
        var (cx, window) = Open();
        using var _ = cx;
        Assert.True(cx.DispatchAction(new Increment()), "Increment should be handled by the focused Counter");
        Assert.Equal(1, window.Read(cx.App).Count);
    });

    t.Test("the label re-renders after a state change", () =>
    {
        using var ui = UiSession.OpenHeadless<Counter>((window, cx) => new Counter(window, cx), out var view);
        // The count is the first text node; the key hint under the buttons is plain text, so it is one too.
        var count = ui.GetByRole(AccessibilityRole.StaticText).First();
        Assert.Equal("0", view.Read(ui.App).DisplayedCount);
        ui.Expect(count).ToHaveText("0");
        ui.GetByRole(AccessibilityRole.Button, "+").Click();
        Assert.Equal("1", view.Read(ui.App).DisplayedCount);
        ui.Expect(count).ToHaveText("1");
    });
});

static void Todo(TestRegistry t) => t.Group("todo-store", t =>
{
    // Models are plain entities: no window needed to test observe/subscribe semantics.
    t.Test("Add/Toggle/ClearDone notify observers and emit events", () =>
    {
        using var cx = TestAppContext.New();
        var store = cx.New<TodoStore>(() => new TodoStore());
        var events = new List<TodoEvent>();
        int notified = 0;
        cx.Update(app =>
        {
            app.Subscribe<TodoStore, TodoEvent>(store, (_, e, _) => events.Add(e)).Detach();
            app.Observe(store, (_, _) => notified++).Detach();
        });

        cx.Update(app => store.Update(app, (s, c) => s.Add("write docs", c)));
        cx.Update(app => store.Update(app, (s, c) => s.Add("  ", c)));          // ignored: blank
        cx.Update(app => store.Update(app, (s, c) => s.Toggle(s.Items[0].Id, c)));
        cx.Update(app => store.Update(app, (s, c) => s.ClearDone(c)));
        cx.RunUntilParked();

        Assert.Equal(0, cx.Read(store).Items.Count);
        Assert.SequenceEqual(["ItemAdded", "ItemToggled", "DoneCleared"], events.Select(e => e.GetType().Name));
        Assert.Equal(3, notified);
    });

    t.Test("a released subscriber stops receiving events", () =>
    {
        using var cx = TestAppContext.New();
        var store = cx.New<TodoStore>(() => new TodoStore());
        int seen = 0;
        var sub = cx.Update(app => app.Subscribe<TodoStore, TodoEvent>(store, (_, _, _) => seen++));
        cx.Update(app => store.Update(app, (s, c) => s.Add("one", c)));
        sub.Dispose();
        cx.Update(app => store.Update(app, (s, c) => s.Add("two", c)));
        cx.RunUntilParked();
        Assert.Equal(1, seen);
    });
});
