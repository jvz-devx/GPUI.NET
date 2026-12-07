using Gpx;
using Gpx.Styling;

namespace WorkbenchExample;

static class WorkbenchApp
{
    public static (WindowHandle<WorkbenchView> Handle, Entity<WorkbenchState> State) OpenWorkbench(
        App app, string title, Func<RendererInfo?> rendererInfo)
    {
        app.BindKeys(WorkbenchKeys.Bindings());
        var state = app.New(() => new WorkbenchState());
        string RendererLabel() => rendererInfo() is { } info ? $"{info.Renderer} · {info.Backend} · {info.Adapter}" : "";

        var handle = app.OpenWindow(
            new WindowOptions { Title = title, Bounds = new Bounds(80, 60, 1280, 820), BackgroundColor = Theme.Light.Colors.Surface },
            (window, context) => context.New<WorkbenchView>(viewContext => new WorkbenchView(state, RendererLabel, window, viewContext)));
        return (handle, state);
    }
}
