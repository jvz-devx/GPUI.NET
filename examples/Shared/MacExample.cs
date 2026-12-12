using Gpx.Platform.Mac;
using Gpx.Renderer.Wgpu;

namespace Gpx.Examples;

static class MacExample
{
    public static int Run(string name, string[] args, Action<App, SelfTestRunner?> open)
    {
        // Registered wgpu is the default. GPX_RENDERER=metal selects the built-in renderer.
        Renderers.Register(new WgpuRendererFactory());
        var platform = new MacPlatform();
        var test = SelfTestRunner.Requested(args) ? new SelfTestRunner(name, platform, args) : null;
        Application.New(platform).Run(cx => open(cx, test));
        return test?.ExitCode ?? 0;
    }
}
