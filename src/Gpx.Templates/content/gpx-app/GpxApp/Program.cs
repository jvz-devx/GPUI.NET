using Gpx;
using Gpx.Desktop;

namespace GpxAppNamespace;

public static class Program
{
    // [STAThread]: Windows needs a single-threaded UI thread for OLE drag and drop. Other systems ignore it.
    [STAThread]
    public static int Main(string[] args)
    {
        int exitCode = 0;
        // DesktopApp picks Win32, AppKit or Wayland/X11 for the OS the app starts on.
        DesktopApp.Run(app =>
        {
            var window = app.OpenWindow(new WindowOptions { Title = "GpxApp", Bounds = new Bounds(200, 200, 480, 320) },
                (_, cx) => cx.New(() => new MainView())).Window;
            if (args.Contains("--smoke")) Smoke(app, window, code => exitCode = code);
            else app.Activate(true);
        });
        return exitCode;
    }

    // --smoke: draw three frames, print which renderer drew them and quit. Scripts and CI use it to check that the app starts on
    // a real desktop. Delete it if you do not need it.
    // global::Gpx.App in full: in a project named My.App or My.Gpx, the short name means your own namespace.
    static void Smoke(global::Gpx.App app, Window window, Action<int> setExitCode) => app.Spawn(async app =>
    {
        int frames = 0;
        for (int i = 0; i < 3; i++)
        {
            var drawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.OnNextFrame((_, _) => drawn.TrySetResult());
            window.Refresh();
            if (await Task.WhenAny(drawn.Task, Task.Delay(TimeSpan.FromSeconds(10))) == drawn.Task) frames++;
        }
        Console.WriteLine($"smoke: {frames}/3 frames drawn by {window.RendererName}");
        setExitCode(frames == 3 ? 0 : 1);
        app.Quit();
    });
}
