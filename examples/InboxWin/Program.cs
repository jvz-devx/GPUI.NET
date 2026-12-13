// Windows entry point for Inbox. [STAThread]: OLE needs an STA UI thread.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Windows;
using Gpx.Renderer.Wgpu;

namespace InboxExample;

[SupportedOSPlatform("windows")]
public static class Program
{
    [STAThread]
    public static int Main()
    {
        Renderers.Register(new WgpuRendererFactory());
        var platform = new WindowsPlatform();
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
