using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Core.Tests;

// Lane C4: observe_displays (gpui/src/app.rs:2010) with headless SimulateDisplayAdded/Removed/Changed, open_with_system
// (platform.rs:496, app.rs:2316), container_query (elements/container_query.rs:33), image_cache + RetainAllImageCache + retain_all +
// Img::image_cache (elements/image_cache.rs:15, img.rs:226) @7c643f45.
static class PlatformElementIntegrationTests
{
    static PlatformDisplay D(uint id, float x, float w = 1280, float h = 800, float hz = 60) =>
        new(id, false, new Bounds(new Point(x, 0), new Size(w, h)), new Bounds(new Point(x, 0), new Size(w, h)), 1, hz);

    static byte[] Png(byte r)
    {
        var px = new byte[4 * 4 * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 3] = 255; }
        return HeadlessPng.Encode(new RgbaImage(4, 4, px));
    }

    public static void Register(TestRegistry t)
    {
        t.Group("displays-observe", RegisterDisplays);
        t.Group("open-with-system", t => t.Test("App.OpenWithSystem hands the path to the platform (headless records it, nothing opens); an empty path throws", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            cx.App.OpenWithSystem("/tmp/report.pdf");
            Assert.SequenceEqual(new[] { "/tmp/report.pdf" }, cx.Platform.OpenedWithSystem);
#pragma warning disable GPX0103 // the test checks the runtime rejection
            Assert.Throws<ArgumentException>(() => cx.App.OpenWithSystem(""));
#pragma warning restore GPX0103
            Assert.Equal(1, cx.Platform.OpenedWithSystem.Count, "nothing recorded for the rejected call");
        }));
        t.Group("container-query", RegisterContainerQuery);
        t.Group("image-cache", RegisterImageCache);
    }

    static void RegisterDisplays(TestRegistry t)
    {
        t.Test("hot-plug: observers see Added, Changed (bounds, refresh rate) and Removed after the platform reports; removed first; no-difference reports and disposed observers see nothing", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            var log = new List<string>();
            var sub = cx.App.ObserveDisplays((e, app) => log.Add($"{e.Kind}:{e.DisplayId}:{e.Changes}:{app.Displays.Count}"));
            cx.Platform.SimulateDisplayAdded(D(2, 1920));
            Assert.Equal(0, log.Count, "reported from the main-thread queue, not inside the platform call");
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { "Added:2:None:2" }, log, "observer reads the new display list");
            cx.Platform.SimulateDisplayChanged(D(2, 1920, 2560, 1440)); cx.RunUntilParked();
            cx.Platform.SimulateDisplayChanged(D(2, 1920, 2560, 1440, 120)); cx.RunUntilParked();
            Assert.SequenceEqual(new[] { "Added:2:None:2", "Changed:2:Bounds:2", "Changed:2:RefreshRate:2" }, log);
            cx.Platform.SimulateDisplaysChanged(); cx.RunUntilParked();
            Assert.Equal(3, log.Count, "a report without a difference fires nothing");
            cx.Platform.SimulatedDisplays.Add(D(3, 4480));
            cx.Platform.SimulateDisplayRemoved(2); cx.RunUntilParked();
            Assert.SequenceEqual(new[] { "Removed:2:None:2", "Added:3:None:2" }, log.Skip(3).ToArray(), "removed before added, one report");
            sub.Dispose();
            cx.Platform.SimulateDisplayRemoved(3); cx.RunUntilParked();
            Assert.Equal(5, log.Count, "disposed observer");
            Assert.Throws<ArgumentException>(() => cx.Platform.SimulateDisplayRemoved(3));
            Assert.Throws<ArgumentException>(() => cx.Platform.SimulateDisplayAdded(D(1, 0)));
        });
        t.Test("Application.Run re-reads the displays before the launch callback (upstream Application::run calls displays_changed)", () =>
        {
            var p = new HeadlessPlatform();
            var app = Application.New(p);
            var log = new List<string>();
            app.App.ObserveDisplays((e, _) => log.Add($"{e.Kind}:{e.DisplayId}"));
            p.SimulatedDisplays.Add(D(5, 1920)); // known only once the platform runs; no notification
            app.Run(cx => { log.Add("launched"); cx.Quit(); });
            Assert.SequenceEqual(new[] { "Added:5", "launched" }, log);
        });
    }

    static void RegisterContainerQuery(TestRegistry t)
    {
        t.Test("renders from its laid-out size, fills its parent by default, follows a resize; the content is placed at its origin", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 200), 1);
            var sizes = new List<Size>(); Bounds content = default;
            float width = 200;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Flex().FlexRow().Size(Length.Full)
                .Child(Ui.Div().W(40).H(10).FlexNone())
                .Child(Ui.Div().W(width).H(100).FlexNone().Child(Ui.ContainerQuery((size, w2, app) =>
                {
                    sizes.Add(size);
                    return Ui.Canvas((b, _, _) => { content = b; return 0; }, (_, _, _, _) => { }).W(size.Width < 150 ? 10 : 20).H(5);
                })))));
            Assert.Equal(new Size(200, 100), sizes[^1], "fills its 200x100 parent");
            Assert.Equal(new Bounds(40, 0, 20, 5), content, "wide branch, at the element's origin");
            width = 100; h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(new Size(100, 100), sizes[^1]);
            Assert.Equal(new Bounds(40, 0, 10, 5), content, "narrow branch after the parent shrank");
        });
        t.Test("its size comes from its style and parent only: larger content does not grow it", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 300), 1);
            Bounds below = default; Size given = default;
            cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Flex().FlexCol().Size(Length.Full)
                .Child(Ui.ContainerQuery((s, _, _) => { given = s; return Ui.Div().W(500).H(500); }).W(120).H(30))
                .Child(Ui.Canvas((b, _, _) => { below = b; return 0; }, (_, _, _, _) => { }).W(10).H(10))));
            Assert.Equal(new Size(120, 30), given);
            Assert.Equal(30f, below.Top, "the next sibling starts right below the 30 px element");
        });
        // R14-FLEX: its default height is 100%, which needs a parent of definite height (CSS flexbox §9.8)
        t.Test("inside an item that an items-center row does not stretch its 100% height acts as auto (0 tall, not the item's content height); stretching the item gives it the row's height", () =>
        {
            using var cx = TestAppContext.New(new Size(400, 200), 1);
            Size given = default; bool stretch = false;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Flex().FlexRow().ItemsCenter().Size(Length.Full)
                .Child(Ui.Div().Flex().W(200).When(stretch, d => d.SelfStretch())
                    .Child(Ui.ContainerQuery((s, _, _) => { given = s; return Ui.Div(); }))
                    .Child(Ui.Div().W(0).H(50)))));
            Assert.Equal(new Size(200, 0), given, "the item is 50 tall from its content, but that height is not definite, so 100% acts as auto");
            stretch = true; h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(new Size(200, 200), given, "SelfStretch makes the item's height definite");
        });
    }

    static void RegisterImageCache(TestRegistry t)
    {
        t.Test("Img inside Ui.ImageCache(entity) loads into that cache, not the app's; each cache loads once; Remove makes the next frame reload", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            int decodes = 0;
            cx.Platform.ImageDecoder = bytes => { Interlocked.Increment(ref decodes); return HeadlessPng.Decode(bytes); };
            var src = ImageSource.Bytes("cached-dot", Png(255));
            var a = cx.New<RetainAllImageCache>(_ => new RetainAllImageCache());
            var b = cx.New<RetainAllImageCache>(_ => new RetainAllImageCache());
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Flex().FlexCol()
                .Child(Ui.ImageCache(a).Child(Ui.Img(src)).Child(Ui.Img(src)))
                .Child(Ui.ImageCache(b).Child(Ui.Div().Child(Ui.Img(src))))
                .Child(Ui.Img(src))));
            cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Loaded, cx.Read(a).State(src));
            Assert.Equal(1, cx.Read(a).Count); Assert.Equal(1, cx.Read(a).LoadCount, "two Imgs, one load in cache a");
            Assert.Equal(1, cx.Read(b).Count, "a nested descendant uses cache b");
            Assert.Equal(1, cx.App.CachedImageCount, "the Img outside any ImageCache uses the app-wide cache");
            Assert.Equal(3, decodes, "one decode per cache");
            Assert.True(cx.Read(a).Remove(src));
            h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(2, cx.Read(a).LoadCount, "removed: loaded again");
            Assert.Equal(4, decodes);
            cx.Read(b).Clear();
            Assert.Equal(0, cx.Read(b).Count);
        });
        t.Test("the innermost ImageCache wins, Img.ImageCache overrides it; Ui.RetainAll keeps one cache per element id while the element is rendered", () =>
        {
            using var cx = TestAppContext.New(new Size(100, 100), 1);
            int decodes = 0;
            cx.Platform.ImageDecoder = bytes => { Interlocked.Increment(ref decodes); return HeadlessPng.Decode(bytes); };
            var one = ImageSource.Bytes("cached-one", Png(10)); var two = ImageSource.Bytes("cached-two", Png(20)); var three = ImageSource.Bytes("cached-three", Png(30));
            var a = cx.New<RetainAllImageCache>(_ => new RetainAllImageCache());
            var b = cx.New<RetainAllImageCache>(_ => new RetainAllImageCache());
            bool gallery = true;
            var h = cx.OpenWindow(() => new FnView((v, w, c) => Ui.Div().Flex().FlexCol()
                .Child(Ui.ImageCache(a).Child(Ui.ImageCache(b).Child(Ui.Img(one)).Child(Ui.Img(two).ImageCache(a))))
                .When(gallery, d => d.Child(Ui.ImageCache(Ui.RetainAll("gallery")).Child(Ui.Img(three))))));
            cx.RunUntilParked();
            Assert.Equal(ImageLoadState.Loaded, cx.Read(b).State(one), "innermost cache");
            Assert.Equal(ImageLoadState.None, cx.Read(a).State(one));
            Assert.Equal(ImageLoadState.Loaded, cx.Read(a).State(two), "Img.ImageCache(a) inside ImageCache(b)");
            Assert.Equal(ImageLoadState.None, cx.Read(b).State(two));
            Assert.Equal(0, cx.App.CachedImageCount, "nothing in the app-wide cache");
            Assert.Equal(3, decodes);
            for (int i = 0; i < 3; i++) { h.Window.Refresh(); cx.RunUntilParked(); }
            Assert.Equal(3, decodes, "RetainAll keeps its cache across frames");
            gallery = false; h.Window.Refresh(); cx.RunUntilParked();
            gallery = true; h.Window.Refresh(); cx.RunUntilParked();
            Assert.Equal(4, decodes, "the element left the tree for a frame: its cache was dropped, a new one loads again");
        });
    }
}
