// Windows entry point for Notes. [STAThread]: the file dialogs and OLE need an STA UI thread.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Windows;
using Gpx.Renderer.Wgpu;

namespace NotesExample;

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
            NotesKeys.Bind(cx);
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var (main, _, settings) = NotesApp.Open(cx, () => documents);
            NotesApp.QuitWithMainWindow(cx, main, settings);
            if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
        });
        return 0;
    }
}
