// Linux entry point for Inbox. GPX_NO_ACTIVATE=1 opens the window without asking for focus.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Renderer.Wgpu;

namespace InboxExample;

[SupportedOSPlatform("linux")]
public static class Program
{
    public static int Main()
    {
        Renderers.Register(new WgpuRendererFactory());
        using var platform = new LinuxPlatform();
        Application.New(platform).Run(cx =>
        {
            InboxApp.Bind(cx);
            var main = InboxApp.Open(cx);
            cx.OnWindowClosed((app, id) => { if (id == main.Id) app.Quit(); });
            if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
        });
        return 0;
    }
}
