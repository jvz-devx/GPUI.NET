using Gpx;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace ShowcaseExample;

public static class Program
{
    public static int Main(string[] args)
    {
        // Register the wgpu renderer (agent W). With it registered, windows use wgpu; GPX_RENDERER=metal picks the built-in
        // Metal renderer instead. Without this line every window uses Metal.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var selfTest = SelfTestRunner.Requested(args) ? new SelfTestRunner("Showcase", platform, args) : null;
        var bench = Environment.GetEnvironmentVariable("GPX_BENCH");
        int exitCode = 0;

        Application.New(platform).Run(cx =>
        {
            BindKeys(cx);
            var state = cx.New<ShowcaseState>(_ => new ShowcaseState());

            MacWindow? native = null;
            string[] RendererLines()
            {
                if (native is null) return ["(window not open yet)"];
                var info = ((IPlatformWindow)native).RendererInfo;
                var st = native.FrameStats;
                return
                [
                    $"{info.Renderer} · {info.Backend} · {info.Adapter} ({info.DeviceType}{(info.IsSoftware ? ", software" : "")})",
                    $"frames presented {st.FramesPresented:N0} · last encode {st.CpuEncodeMs:0.00} ms · last GPU {(st.GpuEnd > st.GpuStart ? $"{st.GpuMs:0.00} ms" : "n/a")}",
                    "(stats refresh when the state changes; an idle window draws no frames)",
                ];
            }

            var handle = cx.OpenWindow(
                new WindowOptions { Title = "Gpx Showcase", Bounds = new Bounds(120, 90, 1100, 720), MinSize = new Size(760, 480), BackgroundColor = Palette.Light.Background },
                (window, cx) => cx.New<ShowcaseView>(c => new ShowcaseView(state, RendererLines, "…", window, c)));
            native = platform.Windows[^1];
            // The header label is fixed per window; recreate is unnecessary: the view reads RendererLines lazily.
            handle.Update(cx, (v, w, c) => v.SetRendererLabel(native.RendererName, c));

            if (selfTest is not null) ShowcaseSelfTest.Run(selfTest, cx, handle, native);
            else if (bench == "scroll") ShowcaseBench.RunScroll(cx, handle, native, code => exitCode = code);
            else if (!SelfTestRunner.NoActivate) cx.Activate(true);
        });
        return selfTest?.ExitCode ?? exitCode;
    }

    static void BindKeys(App cx) => cx.BindKeys(
        new KeyBinding("secondary-=", new Increment(), "Showcase"),
        new KeyBinding("secondary--", new Decrement(), "Showcase"),
        new KeyBinding("secondary-0", new ResetClicks(), "Showcase"),
        new KeyBinding("secondary-d", new ToggleDark(), "Showcase"),
        new KeyBinding("secondary-e", new ToggleZebra(), "Showcase"),
        new KeyBinding("secondary-l", new FocusNote(), "Showcase"),
        new KeyBinding("secondary-j", new FocusList(), "Showcase"),
        new KeyBinding("down", new SelectNext(), "Rows"),
        new KeyBinding("up", new SelectPrev(), "Rows"),
        new KeyBinding("home", new SelectFirst(), "Rows"),
        new KeyBinding("end", new SelectLast(), "Rows"),
        new KeyBinding("pagedown", new PageDown(), "Rows"),
        new KeyBinding("pageup", new PageUp(), "Rows"));
}
