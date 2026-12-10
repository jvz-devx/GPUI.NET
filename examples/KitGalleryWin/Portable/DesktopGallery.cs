using Gpx;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace KitGalleryExample;

static class DesktopGallery
{
    internal static int MainLoop(string[] args, string name, Func<IPlatform> createPlatform,
        Func<IPlatform, Window, IKitDriver> createDriver)
    {
        bool useRegistry = false;
        var seen = new HashSet<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string flag = args[i];
            bool value = flag is "--only" or "--filter" or "--results" or "--out" or "--timeout";
            if ((!value && flag is not ("--self-test" or "--list")) || !seen.Add(flag) ||
                (value && (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--", StringComparison.Ordinal))))
            {
                Console.Error.WriteLine($"Unknown, repeated or incomplete gallery option: {flag}");
                return 2;
            }
            useRegistry |= flag is "--list" or "--only" or "--filter" or "--results";
        }
        if (useRegistry)
            return TestRunner.Run(name, args, registry =>
                registry.Test($"{name}/self-test", () => Assert.Equal(0, Launch(true), "gallery self-test")));
        return Launch(KitSelfTestRunner.Requested(args));

        int Launch(bool selfTest)
        {
            var evidence = selfTest ? new KitSelfTestRunner(name, name, args) : null;
            try
            {
                Renderers.Register(new WgpuRendererFactory());
                var platform = createPlatform();
                Application.New(platform).Run(cx =>
                {
                    cx.BindKeys(new KeyBinding("secondary-k", new OpenPalette(), "KitGallery"));
                    var handle = cx.OpenWindow(new WindowOptions
                    {
                        Title = "Gpx Kit Gallery", Bounds = new Bounds(100, 70, 1120, 820),
                        Focus = !KitSelfTestRunner.NoActivate,
                        BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface
                    }, (window, app) => app.New<GalleryView>(c => new GalleryView(window, c)));
                    if (evidence is not null)
                        PortableKitSelfTest.Run(evidence, cx, handle, createDriver(platform, handle.Window));
                    else if (!KitSelfTestRunner.NoActivate)
                        cx.Activate(true);
                });
            }
            catch (Exception ex) when (evidence is not null) { evidence.Fatal("gallery", ex); }
            return evidence?.ExitCode ?? 0;
        }
    }
}
