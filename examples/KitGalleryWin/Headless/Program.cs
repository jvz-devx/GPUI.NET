// KitGallery portable self-test on the headless platform (lane X3, K2): see KitGalleryHeadless.csproj. Without GPX_SELFTEST=1 /
// --self-test it opens the gallery headless, draws one frame and exits 0 (there is nothing to look at).
using Gpx;
using Gpx.Headless;

namespace KitGalleryExample;

public static class Program
{
    public static int Main(string[] args)
    {
        var t = KitSelfTestRunner.Requested(args) ? new KitSelfTestRunner("KitGalleryHeadless", "headless", args) : null;
        float scale = float.TryParse(Environment.GetEnvironmentVariable("GPX_HEADLESS_SCALE"), System.Globalization.CultureInfo.InvariantCulture, out var sc) && sc > 0 ? sc : 1;
        try
        {
            var size = new Size(1120, 820);
            if (Environment.GetEnvironmentVariable("GPX_GALLERY_SIZE") is { } configured)
            {
                var parts = configured.Split('x');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int width) || !int.TryParse(parts[1], out int height) || width <= 0 || height <= 0)
                    throw new ArgumentException("GPX_GALLERY_SIZE must be a positive width and height, for example 644x461.");
                size = new Size(width, height);
            }
            var platform = new HeadlessPlatform(size, scale);
            Application.New(platform).Run(cx =>
            {
                cx.BindKeys(new KeyBinding("secondary-k", new OpenPalette(), "KitGallery"));
                var handle = cx.OpenWindow(
                    new WindowOptions { Title = "Gpx Kit Gallery", Bounds = new Bounds(new Point(100, 70), size), BackgroundColor = Gpx.Styling.Theme.Light.Colors.Surface },
                    (window, cx) => cx.New<GalleryView>(c => new GalleryView(window, c)));
                var native = platform.OpenWindows[^1];
                if (t is not null) PortableKitSelfTest.Run(t, cx, platform.Dispatcher, handle,
                    new CallbackKitDriver(native, native.SimulateInput, text => native.InputHandler?.ReplaceTextInRange(null, text), "headless-platforminput", true));
                else platform.Dispatcher.DispatchOnMainThread(cx.Quit);
            });
        }
        catch (Exception e) { if (t is null) throw; t.Fatal("Main", e); }
        return t?.ExitCode ?? 0;
    }
}

