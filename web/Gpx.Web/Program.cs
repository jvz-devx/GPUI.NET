using CounterExample;
using Gpx;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("browser")]

static class Program
{
    static void Main(string[] args) => Gpx.Platform.Web.WebPlatform.Start(args.FirstOrDefault() switch
    {
        "Text" => Editor.Open,
        "Counter" => Open,
        _ => app => KitGalleryExample.GalleryView.Open(app),
    });

    internal static void Open(App cx)
    {
        cx.BindKeys(
            new KeyBinding("up", new Increment(), "Counter"),
            new KeyBinding("down", new Decrement(), "Counter"),
            new KeyBinding("secondary-0", new Reset(), "Counter"));
        cx.OpenWindow(new WindowOptions { Title = "Gpx Counter", BackgroundColor = Theme.Background },
            (window, app) => app.New<Counter>(c => new Counter(window, c)));
    }
}
