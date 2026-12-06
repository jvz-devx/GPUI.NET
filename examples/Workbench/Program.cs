using Gpx;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace WorkbenchExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Register the wgpu renderer (agent W). With it registered, windows use wgpu; GPX_RENDERER=metal picks the built-in
        // Metal renderer instead. Without this line every window uses Metal.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = Gpx.Examples.SelfTestRunner.Requested(args) ? new Gpx.Examples.SelfTestRunner("Workbench", platform, args) : null;

        Application.New(platform).Run(cx =>
        {
            cx.BindKeys(
                new KeyBinding("cmd-k", new OpenPalette(), "Workbench"),
                new KeyBinding("cmd-1", new ShowOrders(), "Workbench"),
                new KeyBinding("cmd-2", new ShowSurface(), "Workbench"),
                new KeyBinding("cmd-b", new ToggleSidebar(), "Workbench"),
                new KeyBinding("cmd-]", new WidenSidebar(), "Workbench"),
                new KeyBinding("cmd-[", new NarrowSidebar(), "Workbench"),
                new KeyBinding("cmd-f", new FocusFilter(), "Workbench"));

            // The app state lives at app level, outside any window (GPUI: cx.new(|_| State::default())).
            var state = cx.New<WorkbenchState>(() => new WorkbenchState());
            MacWindow? native = null;
            string RendererLabel()
            {
                if (native is null) return "";
                var ri = ((IPlatformWindow)native).RendererInfo;
                return ri is null ? "" : $"{ri.Renderer} · {ri.Backend} · {ri.Adapter}";
            }

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Workbench", Bounds = new Bounds(80, 60, 1280, 820), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface },
                (window, cx) => cx.New<WorkbenchView>(c => new WorkbenchView(state, RendererLabel, window, c)));
            native = platform.Windows[^1];

            if (selfTest is not null) WorkbenchSelfTest.Run(selfTest, cx, state, handle, native);
            else if (!Gpx.Examples.SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? 0;
    }
}
