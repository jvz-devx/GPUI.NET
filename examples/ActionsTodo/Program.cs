using Gpx;
using Gpx.Examples;

namespace ActionsTodoExample;

public static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        DesktopExample.Run("ActionsTodo", args, (cx, selfTest) =>
        {
            cx.BindKeys(
                new KeyBinding("secondary-enter", new AddTodo(), "TodoList"),
                new KeyBinding("secondary-n", new OpenSummary(), "TodoList"),
                new KeyBinding("secondary-n", new OpenSummary(), "TodoSummary"),
                new KeyBinding("secondary-w", new CloseWindow(), "TodoList"),
                new KeyBinding("secondary-w", new CloseWindow(), "TodoSummary"),
                new KeyBinding("down", new SelectNext(), "TodoItems"),
                new KeyBinding("up", new SelectPrev(), "TodoItems"),
                new KeyBinding("space", new ToggleSelected(), "TodoItems"),
                new KeyBinding("secondary-backspace", new DeleteSelected(), "TodoItems"));

            // The shared model lives at app level; every window gets a handle to the same entity.
            var store = cx.New<TodoStore>(_ => new TodoStore());

            var main = cx.OpenWindow(
                new WindowOptions { Title = "Todos", Bounds = new Bounds(160, 140, 460, 520), BackgroundColor = Palette.Background },
                (window, cx) => cx.New<TodoListView>(c => new TodoListView(store, window, c)));
            var mainNative = main.Window;
            // Closing the main window quits the app.
            main.Window.OnShouldClose((_, app) => { app.Defer(a => a.Quit()); return true; });

            var summary = SummaryView.Open(store, cx);
            var summaryNative = summary.Window;

            if (selfTest is not null) TodoSelfTest.Run(selfTest, cx, store, main, mainNative, summary, summaryNative);
            else if (!SelfTestRunner.NoActivate) { main.Window.Activate(); cx.Activate(true); }
        });
}
