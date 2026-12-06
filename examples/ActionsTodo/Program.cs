using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace ActionsTodoExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Register the wgpu renderer (agent W). With it registered, windows use wgpu; GPX_RENDERER=metal picks the built-in
        // Metal renderer instead. Without this line every window uses Metal.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = SelfTestRunner.Requested(args) ? new SelfTestRunner("ActionsTodo", platform, args) : null;

        Application.New(platform).Run(cx =>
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
            var mainNative = platform.Windows[^1];
            // Closing the main window quits the app.
            main.Window.OnShouldClose((_, app) => { app.Defer(a => a.Quit()); return true; });

            var summary = SummaryView.Open(store, cx);
            var summaryNative = platform.Windows[^1];

            if (selfTest is not null) TodoSelfTest.Run(selfTest, cx, store, main, mainNative, summary, summaryNative);
            else if (!SelfTestRunner.NoActivate) { main.Window.Activate(); cx.Activate(true); }
        });
        return selfTest?.ExitCode ?? 0;
    }
}
