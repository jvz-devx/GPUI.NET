// Linux entry point for Notes. GPX_NO_ACTIVATE=1 opens the window without asking for focus.
using System.Runtime.Versioning;
using Gpx;
using Gpx.Platform.Linux;
using Gpx.Renderer.Wgpu;

namespace NotesExample;

[SupportedOSPlatform("linux")]
public static class Program
{
    public static int Main()
    {
        Renderers.Register(new WgpuRendererFactory());
        using var platform = new LinuxPlatform();
        Application.New(platform).Run(cx =>
        {
            NotesKeys.Bind(cx);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var (main, _, settings) = NotesApp.Open(cx, () => home);
            NotesApp.QuitWithMainWindow(cx, main, settings);
            if (Environment.GetEnvironmentVariable("GPX_NO_ACTIVATE") != "1") cx.Activate(true);
        });
        return 0;
    }
}
