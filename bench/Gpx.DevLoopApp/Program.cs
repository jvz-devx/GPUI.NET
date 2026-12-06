using System.Diagnostics;
using Gpx;
using Gpx.Platform.Mac;

namespace DevLoopApp;

/// <summary>Root view: a header, the edited label and 40 styled rows (enough layout and text to be a realistic small frame).
/// With GPX_TRACE_STARTUP or GPX_TRACE_FRAMES set it prints, on every render, the label it rendered:
/// <c>GPX_DEVLOOP {"uptime_ns":..,"label":"..","render":n}</c> — the dev-loop benchmark uses it to prove an edit became visible.</summary>
sealed class DevLoopView : IRender<DevLoopView>
{
    static readonly bool Trace = Environment.GetEnvironmentVariable("GPX_TRACE_STARTUP") is not null
                                 || Environment.GetEnvironmentVariable("GPX_TRACE_FRAMES") is not null;
    int _renders;

    public IIntoElement Render(Window window, Context<DevLoopView> cx)
    {
        string label = Edit.Label();
        _renders++;
        if (Trace)
            Console.Error.WriteLine($"GPX_DEVLOOP {{\"uptime_ns\":{Stopwatch.GetTimestamp()},\"label\":\"{label.Replace("\"", "")}\",\"render\":{_renders}}}");
        var root = Ui.Div().Flex().FlexCol().Gap2().P4().SizeFull()
            .Bg(Colors.Rgb(0x1e1e2e)).TextColor(Colors.Rgb(0xcdd6f4))
            .Child(Ui.Text("Gpx dev-loop benchmark"))
            .Child(Ui.Div().Id("devloop-label").P4().Bg(Colors.Rgb(0x313244)).Child(Ui.Text(label)));
        for (int i = 0; i < 40; i++)
            root = root.Child(Ui.Div().Flex().Gap2().Child(Ui.Text($"row {i}")).Child(Ui.Text(new string('x', i % 17 + 3))));
        return root;
    }
}

static class Program
{
    static void Main()
    {
        var platform = new MacPlatform();
        Application.New(platform).Run(cx =>
        {
            var handle = cx.OpenWindow(new WindowOptions { Title = "Gpx dev loop" }, (window, app) => app.New<DevLoopView>(() => new DevLoopView()));
#if GPX_DEVTOOLS
            // Dev builds only: element inspector (cmd-alt-i). GPX_DEVTOOLS_SELFTEST=<dir> runs the DX10 Mac self-test and quits.
            var inspector = Gpx.DevTools.Inspector.Install(handle.Window);
            if (Environment.GetEnvironmentVariable("GPX_DEVTOOLS_SELFTEST") is { Length: > 0 } outDir)
                _ = DevToolsSelfTest.Run(cx, handle.Window, platform.Windows[^1], inspector, outDir);
#endif
        });
    }
}
