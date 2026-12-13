using System.Diagnostics.Tracing;

namespace Gpx.Core.Tests;

static class AtlasResidencyTests
{
    public static void Register(TestRegistry t)
    {
        t.Test("oversized images fit the atlas without changing aspect ratio", () =>
        {
            var photos = new[] { new IntSize(8000, 6000), new IntSize(4096, 4096) };
            using var images = TestAppContext.New(new Size(32, 32));
            int selected = -1;
            var imageWindow = images.OpenWindow(() => new FnView((_, _, _) => selected < 0 ? Ui.Empty() :
                Ui.Img(ImageSource.Image(new RgbaImage(photos[selected].Width, photos[selected].Height,
                    new byte[photos[selected].Width * photos[selected].Height * 4]), $"photo-{selected}")).SizeFull()));
            images.PlatformWindow().Atlas.Software.MaxTileSize = 4095;
            foreach (var expected in new[] { new IntSize(4095, 3071), new IntSize(4095, 4095) })
            {
                selected++;
                images.RefreshAndDrain(imageWindow.Window);
                var scene = images.PlatformWindow().LastScene!;
                Assert.Equal(1, scene.PolychromeSprites.Count);
                var tile = scene.PolychromeSprites[0].Tile;
                Assert.Equal(expected, new IntSize(tile.Bounds.Width, tile.Bounds.Height));
            }
        });

        t.AppTest("atlas residency bounds a thousand paint-only glyph sizes", new Size(80, 80), cx =>
        {
            var text = cx.App.TextSystem;
            text.RasterCacheLimit = 64;
            var font = text.ResolveFont(new Font(Font.SystemUi));
            var fontSize = 12f;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => false,
                (_, _, window, _) => window.PaintGlyph(new Point(40, 40), font, new GlyphId(65), fontSize, Rgba.Black)).SizeFull()));
            var atlas = cx.PlatformWindow().Atlas;
            atlas.Residency.EntryBudget = 64;
            atlas.Residency.ByteBudget = 8 * 1024;
            int peak = 0;
            for (int index = 1; index <= 1000; index++)
            {
                long blocking = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
                fontSize = 12f + index * 0.001f;
                cx.RepaintAndDrain(handle.Window);
                Assert.Equal(blocking, GC.GetGCMemoryInfo(GCKind.FullBlocking).Index);
                peak = Math.Max(peak, atlas.TileCount);
                if (index % 64 == 0)
                {
                    Collect();
                    AtlasMaintenance.Collect(atlas);
                }
            }
            Collect();
            AtlasMaintenance.Collect(atlas);
            var tileCount = atlas.TileCount;
            var rasterCount = H.Rasters(text).Count;
            Assert.Equal(1000u, (uint)handle.Window.Diagnostics.PaintOnlyFrames);
            handle.Window.Close();
            cx.RunUntilParked();
            Console.WriteLine($"atlas residency: peak {peak} tiles, {tileCount} after GC, {rasterCount} recipes, {H.Rasters(text).Count} recipes after close");
            Assert.True(peak <= 128, $"atlas residency: peak {peak} tiles between explicit drains");
            Assert.True(tileCount <= 128 && rasterCount <= 128 && H.Rasters(text).Count == 0,
                $"atlas residency: {tileCount} tiles, {rasterCount} recipes, {H.Rasters(text).Count} recipes after close");
        });

        t.AppTest("software image tiles follow the displayed size and leave the active atlas after replacement", new Size(192, 192), cx =>
        {
            cx.App.ImageTileCacheBudget = 0; // Exercise the drop-when-offscreen policy.
            var pixels = new byte[1024 * 1024 * 4];
            int id = 0, edge = 64;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Img(ImageSource.Image(new RgbaImage(1024, 1024, pixels), $"frame-{id}"))
                .W(Length.Px(edge)).H(Length.Px(edge))));
            var atlas = cx.PlatformWindow().Atlas;
            var first = cx.Scene()!.PolychromeSprites[0].Tile;
            Assert.Equal(new IntSize(64, 64), first.Bounds.Size);
            edge = 128;
            cx.RefreshAndDrain(handle.Window);
            Assert.Equal(new IntSize(128, 128), cx.Scene()!.PolychromeSprites[0].Tile.Bounds.Size);

            for (id = 1; id <= 24; id++)
            {
                cx.RefreshAndDrain(handle.Window);
                Assert.Equal(1, atlas.TileCount);
            }
            Assert.Null(atlas.TilePixels(first.TileId));
            GC.KeepAlive(first);
        });

        t.AppTest("atlas residency releases the last tile while idle without a draw or lookup", new Size(64, 64), cx =>
        {
            var atlas = CloseWithRetainedScene(cx);
            Collect();
            Assert.True(SpinWait.SpinUntil(() => atlas.TileCount == 0, TimeSpan.FromSeconds(5)),
                "the retired tile was not drained while idle");
        });

        t.Test("atlas admission/6200 live tiles do not force blocking collections", () =>
        {
            var atlas = new HeadlessAtlas();
            var held = new AtlasTile[6200];
            var pixels = new byte[64];
            Func<(IntSize Size, byte[] Pixels)?> build = () => (new IntSize(4, 4), pixels);
            Collect();
            long blocking = GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;
            for (int index = 0; index < held.Length; index++)
                held[index] = atlas.GetOrInsertWith(AtlasKey.ForImage((uint)index + 1), build)!.Value;
            Assert.Equal(blocking, GC.GetGCMemoryInfo(GCKind.FullBlocking).Index);
            Assert.Equal(held.Length, atlas.TileCount);
            GC.KeepAlive(held);
        });

        t.Test("atlas admission/zoom and slide keep glyph residency bounded", () =>
        {
            CheckGlyphChurn(3000, zoom: true);
            CheckGlyphChurn(1500, zoom: false);
        });

        t.Test("atlas residency budgets backing pages, not tile rectangles", () =>
        {
            const long pageBytes = 1024 * 1024;
            var sync = new object();
            var pages = new AtlasPageBudget(5 * pageBytes);
            var residency = new AtlasResidency(tile => pages.Remove(tile.TextureId.Kind, tile.Padding));
            var held = AllocatePage(sync, pages, residency, 0, AtlasTextureKind.Monochrome, 1024);
            long peak = pages.Bytes;
            for (uint index = 1; index <= 300; index++)
            {
                AllocateDisposablePage(sync, pages, residency, index, nativePage: true);
                peak = Math.Max(peak, pages.Bytes);
            }
            long bound = pages.EmergencyCeiling + 4 * pageBytes;
            Assert.True(peak <= bound, $"{peak} backing bytes exceeded the ceiling plus one page ({bound})");
            Assert.False(pages.Fits(AtlasTextureKind.Polychrome, 1024));
            DrainDroppedPages(residency);
            Assert.Equal(pageBytes, pages.Bytes);
            Assert.Equal(1, pages.Count);
            var large = AllocatePage(sync, pages, residency, 301, AtlasTextureKind.Polychrome, 2048);
            Assert.Equal(17 * pageBytes, pages.Bytes, "dedicated live page may exceed the budget");
            Assert.Equal(2, pages.Count);
            GC.KeepAlive(large.Lease);
            GC.KeepAlive(held.Lease);
            Console.WriteLine($"atlas pages: {peak} peak backing bytes over 300 admissions, {pages.Bytes} with a live oversized page");
        });

        t.Test("atlas emergency needs more growth even after falling below the ceiling", () =>
        {
            const int side = 1024;
            const AtlasTextureKind kind = AtlasTextureKind.Polychrome;
            var sync = new object();
            var pages = new AtlasPageBudget();
            var residency = new AtlasResidency(tile => pages.Remove(tile.TextureId.Kind, tile.Padding));
            var held = new AtlasTile[19];
            for (uint index = 0; index < held.Length; index++)
                held[index] = AllocatePage(sync, pages, residency, index, kind, side);

            for (uint burst = 0; burst < 5; burst++)
            {
                uint extraPages = burst == 0 ? 2u : 10u;
                for (uint page = 0; page < extraPages; page++)
                    AllocateDisposablePage(sync, pages, residency, 20 + 10 * burst + page, nativePage: true);
                pages.MakeRoom(kind, side, residency, nativePage: true);
                DrainDroppedPages(residency);
                Assert.Equal(76L * 1024 * 1024, pages.Bytes);
            }
            Assert.Equal(1, residency.EmergencyCollections);
            GC.KeepAlive(held);
        });

        t.Test("atlas emergency tolerates one unswept 16 MiB page above the ceiling", () =>
        {
            const int side = 2048;
            const AtlasTextureKind kind = AtlasTextureKind.Polychrome;
            const long pageBytes = 16L * 1024 * 1024;
            var pages = new AtlasPageBudget();
            var residency = new AtlasResidency(null);
            int livePages = (int)(pages.EmergencyCeiling / pageBytes) + 1;
            for (int page = 0; page < livePages; page++) pages.Add(kind, side);

            long live = pages.Bytes;
            pages.MakeRoom(kind, side, residency, nativePage: true);
            Assert.Equal(1, residency.EmergencyCollections);
            pages.Add(kind, side);
            long peak = pages.Bytes;
            for (int frame = 0; frame < 8; frame++)
            {
                pages.MakeRoom(kind, side, residency, nativePage: true);
                pages.Add(kind, side);
                peak = Math.Max(peak, pages.Bytes);
                pages.Remove(kind, side);
            }
            Assert.Equal(1, residency.EmergencyCollections);
            Assert.Equal(live + 2 * pageBytes, peak);
        });

        t.Test("atlas residency idle callback releases backing bytes off the finalizer thread", () =>
        {
            var pages = new AtlasPageBudget();
            var released = new TaskCompletionSource<(long Bytes, int Count, bool ThreadPool)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sync = new object();
            AtlasResidency? residency = null;
            residency = new(tile =>
            {
                pages.Remove(tile.TextureId.Kind, tile.Padding);
                released.TrySetResult((pages.Bytes, pages.Count, Thread.CurrentThread.IsThreadPoolThread));
            }, () => { lock (sync) residency!.Collect(); }) { EntryBudget = 0 };
            AllocateDisposablePage(sync, pages, residency, 1);
            Collect();
            Assert.True(released.Task.Wait(TimeSpan.FromSeconds(5)), "the release callback was not invoked while idle");
            Assert.Equal((0L, 0, true), released.Task.Result);
            GC.KeepAlive(residency);
        });

        t.AppTest("atlas residency preserves public scene copies through image replacement", new Size(64, 64), cx =>
        {
            var window = RunImageReplacement(cx);
            Collect();
            cx.RefreshAndDrain(window);
            Assert.Equal(0, cx.PlatformWindow().Atlas.TileCount, "a dead public scene releases its tile on an empty frame");
        });

        t.AppTest("atlas residency releases unmounted scoped images without DropImage", new Size(64, 64), cx =>
        {
            cx.App.ImageTileCacheBudget = 0;
            bool mounted = true;
            int color = 0;
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => mounted
                ? Ui.ImageCache(Ui.RetainAll("scoped")).Child(Ui.Img(Solid(++color)).SizeFull()) : Ui.Empty()));
            var atlas = cx.PlatformWindow().Atlas;
            for (int index = 0; index < 32; index++)
            {
                mounted = false;
                cx.RefreshAndDrain(handle.Window);
                mounted = true;
                cx.RefreshAndDrain(handle.Window);
            }
            mounted = false;
            cx.RefreshAndDrain(handle.Window);
            Collect();
            cx.RefreshAndDrain(handle.Window);
            Assert.Equal(0, atlas.TileCount, "atlas residency after unmount");
        });

        t.AppTest("atlas residency keeps a cached-view image after its decoded entry is dropped", new Size(64, 64), cx =>
        {
            var source = Solid(43);
            var handle = cx.OpenWindow((_, app) =>
            {
                var pane = app.New(() => new FnView((_, _, _) => Ui.Img(source).SizeFull()));
                var cached = pane.ToAnyView().Cached(style => style.SizeFull());
                return app.New(() => new FnView((_, _, _) => cached));
            });
            var atlas = cx.PlatformWindow().Atlas;
            int builds = atlas.BuildCount;
            Assert.True(cx.App.DropImage(source), "initial decoded cache entry exists");
            for (int index = 0; index < 3; index++)
            {
                Collect();
                cx.UpdateAndDrain(app => handle.RootView.Update(app, (_, context) => context.Notify()));
                Assert.Equal((byte)43, cx.Capture()!.Pixels[0]);
            }
            Assert.True(handle.Window.CachedViewReplays > 0, "the image subtree was replayed");
            Assert.Equal(builds, atlas.BuildCount);
        });

        t.Test("atlas residency leases packed renderer frames until replaced", () =>
        {
            var released = new List<uint>();
            var atlas = new AtlasResidency(tile => released.Add(tile.TileId)) { EntryBudget = 2, ByteBudget = 4, PageBudget = 1 };
            var frame = new AtlasFrame();
            BuildPackedFrame(frame, atlas);
            Collect();
            atlas.Collect();
            Assert.Equal(2, atlas.KeyCount, "one warm glyph page and one frame tile");
            Assert.Equal(2, atlas.LiveCount, "one warm tile and one frame tile");
            Assert.Equal(88, Unsafe.SizeOf<MonochromeSpriteData>());
            Assert.Equal(96, Unsafe.SizeOf<PolychromeSpriteData>());
            Assert.Equal(1u, frame.Monos[0].Tile.TileId);
            Assert.False(released.Contains(1));
            frame.Update(new Scene());
            Collect();
            atlas.Collect();
            Assert.True(released.Contains(1));
        });

        t.AppTest("image tile cache skips uploads for fully clipped images", new Size(64, 64), cx =>
        {
            var image = new RgbaImage(8, 8, new byte[256]);
            cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => false, (_, _, window, _) =>
            {
                using var mask = window.PushContentMaskScope(new Bounds(0, 0, 16, 16));
                window.PaintImage(new Bounds(16, 0, 8, 8), default, image, 1);
                window.PaintImage(new Bounds(15, 0, 8, 8), default, image, 2);
            }).SizeFull()));
            Assert.Equal(1, cx.Scene()!.PolychromeSprites.Count);
            Assert.Equal(1, cx.PlatformWindow().Atlas.BuildCount, "only the partially visible tile should upload");
        });

        t.AppTest("image tile cache evicts by bytes in last draw order and reports its budget", new Size(64, 64), cx =>
        {
            ImageSource a = Solid(1, "a"), b = Solid(2, "b");
            var c = ImageSource.Image(new RgbaImage(32, 32, new byte[4096]), "c");
            Assert.Equal<long?>(64L << 20, cx.App.ImageTileCacheBudget);
            cx.App.ImageTileCacheBudget = 2 * 64 * 64 * 4;
            ImageSource current = a;
            var window = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Img(current).SizeFull())).Window;
            window.Diagnostics.ProfileFrames = true;
            FrameProfile Show(ImageSource source)
            {
                current = source;
                cx.RefreshAndDrain(window);
                return window.Diagnostics.LastProfile!;
            }

            Assert.Equal(1, Show(b).AtlasTiles);
            Assert.Equal(0, Show(a).AtlasTiles, "draw a again to make b the oldest");
            var profile = Show(c);
            Assert.Equal(20480L, profile.ImageTileCacheBytes);
            Assert.Equal<long?>(32768, profile.ImageTileCacheBudget);
            Assert.Equal(1L, profile.ImageTileCacheEvictions);
            Assert.True(profile.ToJson().Contains("\"image_tile_cache_bytes\":20480", StringComparison.Ordinal));
            Assert.Equal(0, Show(a).AtlasTiles, "a survived the trim");
            Assert.Equal(1, Show(b).AtlasTiles, "b had to upload again");
        });

        t.AppTest("image tile cache zero drops offscreen tiles but not the visible frame", new Size(64, 64), cx =>
        {
            var source = Solid(1);
            bool show = true;
            var window = cx.OpenWindow(() => new FnView((_, _, _) => show ? Ui.Img(source).SizeFull() : Ui.Empty())).Window;
            var atlas = cx.PlatformWindow().Atlas;
            show = false;
            cx.RefreshAndDrain(window);
            Assert.Equal(1, atlas.TileCount, "the default kept the hidden tile");
            cx.App.ImageTileCacheBudget = 0;
            Assert.Equal(0, atlas.TileCount, "lowering the budget trims immediately");
            show = true;
            cx.RefreshAndDrain(window);
            cx.RefreshAndDrain(window);
            Assert.Equal(2, atlas.BuildCount, "the visible frame still owns its tile");
            show = false;
            cx.RefreshAndDrain(window);
            Assert.Equal(0, atlas.TileCount);
            show = true;
            cx.RefreshAndDrain(window);
            Assert.Equal(3, atlas.BuildCount);
        });

        t.AppTest("image tile cache clears hidden tiles without dropping decoded images", new Size(64, 64), cx =>
        {
            cx.App.ImageTileCacheBudget = null;
            Assert.Throws<ArgumentOutOfRangeException>(() => cx.App.ImageTileCacheBudget = -1);
            var source = Solid(1);
            bool show = true;
            var window = cx.OpenWindow(() => new FnView((_, _, _) => show ? Ui.Img(source).SizeFull() : Ui.Empty())).Window;
            var atlas = cx.PlatformWindow().Atlas;
            window.Diagnostics.ProfileFrames = true;
            show = false;
            cx.RefreshAndDrain(window);
            Assert.Equal(1, atlas.TileCount, "null keeps the tile");
            Assert.True(window.Diagnostics.LastProfile!.ToJson().Contains("\"image_tile_cache_budget\":null", StringComparison.Ordinal));
            cx.App.ClearImageTileCache();
            Assert.Equal(0, atlas.TileCount);
            Assert.Equal(ImageLoadState.Loaded, cx.App.ImageState(source));
            cx.RefreshAndDrain(window);
            Assert.Equal(0L, window.Diagnostics.LastProfile!.ImageTileCacheBytes);
            Assert.Equal(1L, window.Diagnostics.LastProfile!.ImageTileCacheEvictions);
            show = true;
            cx.RefreshAndDrain(window);
            Assert.Equal(2, atlas.BuildCount);
        });

        t.Test("image tile cache pins a dedicated photo page until eviction without invalidating a saved scene", () =>
        {
            var pages = new FramePhotoPages();
            var scene = new Scene();
            var frame = new AtlasFrame();
            var cache = new ImageTileCache();
            var owner = new WindowImages();
            var atlas = new AtlasMaintenance.Collector(static () => { }, null, pages.Cache);
            void Present()
            {
                frame.Update(scene, pages.Cache);
                cache.Present(owner, scene, atlas);
            }

            pages.Paint(scene);
            var saved = scene.Clone();
            Present();
            scene.Clear();
            Present();
            Assert.Equal(1, pages.Resident.Count, "the hidden photo still has a GPU page");
            pages.Paint(scene);
            Present();
            Assert.Equal(1u, pages.Uploads);
            cache.Clear();
            Assert.Equal(1, pages.Resident.Count, "the prepared frame still needs the page");
            scene.Clear();
            Present();
            Assert.Equal(0, pages.Resident.Count);
            frame.Update(saved, pages.Cache);
            Assert.Equal(2u, pages.Uploads);
            Assert.Equal((byte)255, pages.Red);
            var second = new WindowImages();
            cache.Present(second, saved, atlas);
            cache.Detach(second);
            frame.Clear();
            Assert.Equal(1, pages.Resident.Count, "the first window still uses the shared atlas");
            cache.Detach(owner);
            Assert.Equal(0, pages.Resident.Count, "the last window released the cached page");
            GC.KeepAlive(saved);
        });

        t.Test("frame photo pages rehydrate a cached scene range after release", () =>
        {
            var pages = new FramePhotoPages();
            var frame = new AtlasFrame();
            var scene = new Scene();
            var start = scene.Mark();
            pages.Paint(scene);
            var end = scene.Mark();
            var cached = scene.Capture(start);
            frame.Update(scene, pages.Cache);
            var first = frame.Polys[0].Tile.TileId;
            scene.Clear();
            frame.Update(scene, pages.Cache);
            Assert.Equal(0, pages.Resident.Count);
            scene.Replay(cached, start, start, end);
            frame.Update(scene, pages.Cache);
            Assert.True(first != frame.Polys[0].Tile.TileId);
            Assert.True(pages.Resident.Contains(frame.Polys[0].Tile.TileId));
            frame.Clear();
        });

        t.Test("frame photo pages rehydrate a retained scene copy with its original pixels", () =>
        {
            var pages = new FramePhotoPages();
            var scene = new Scene();
            pages.Paint(scene);
            var retained = scene.Clone();
            var frame = new AtlasFrame();
            frame.Update(scene, pages.Cache);
            scene.Clear();
            frame.Update(scene, pages.Cache);
            Assert.Equal(0, pages.Resident.Count);
            pages.Source.Pixels[0] = 0;
            pages.Paint(scene, id: 2);
            frame.Update(scene, pages.Cache);
            Assert.Equal((byte)0, pages.Red);
            frame.Update(retained, pages.Cache);
            Assert.Equal((byte)255, pages.Red);
            Assert.Equal(1, pages.Resident.Count);
            frame.Clear();
        });

        t.Test("frame photo pages stay resident when removed and re-added in the same frame", () =>
        {
            var pages = new FramePhotoPages();
            var scene = new Scene();
            var frame = new AtlasFrame();
            pages.Paint(scene);
            frame.Update(scene, pages.Cache);
            var first = frame.Polys[0].Tile;
            scene.Clear();
            pages.Paint(scene);
            pages.Paint(scene);
            frame.Update(scene, pages.Cache);
            Assert.Equal(first, frame.Polys[0].Tile);
            Assert.Equal(first, frame.Polys[1].Tile);
            Assert.Equal(1u, pages.Uploads);
            frame.Clear();
        });

        t.Test("frame photo sources keep independent snapshots keyed by image id", () =>
        {
            var pages = new FramePhotoPages();
            var first = pages.Cache.GetSource(42, pages.Source, 4095);
            var second = pages.Cache.GetSource(43, pages.Source, 4095);
            Assert.False(ReferenceEquals(first.Lease, second.Lease));
            Assert.True(ReferenceEquals(first.Lease, pages.Cache.GetSource(42, pages.Source with { }, 4095).Lease));
            Assert.True(ReferenceEquals(second.Lease, pages.Cache.GetSource(43, pages.Source, 4095).Lease));
        });

        t.Test("frame photo pages release on window frame cleanup despite retained scene copies", () =>
        {
            var pages = new FramePhotoPages();
            var scene = new Scene();
            pages.Paint(scene);
            var retained = scene.Clone();
            var lastFrame = new AtlasFrame();
            var pendingFrame = new AtlasFrame();
            lastFrame.Update(scene, pages.Cache);
            pendingFrame.Update(retained, pages.Cache);
            pendingFrame.Clear();
            Assert.Equal(1, pages.Resident.Count);
            lastFrame.Clear();
            Assert.Equal(0, pages.Resident.Count);
            GC.KeepAlive(retained);
        });

        t.Test("atlas residency keeps glyph tiles past the warm budget across a GC between frames", () =>
        {
            foreach (int count in new[] { 1000, 3000 })
            {
                var atlas = new HeadlessAtlas();
                var keys = GlyphKeys(count);
                var scene = new Scene { ViewportSize = new IntSize(4000, 4000) };
                PresentTiles(atlas, scene, keys, collect: false);
                int builds = atlas.BuildCount;
                // The window clears its scene before painting; a GC during paint must not drop tiles the last frame presented.
                for (int frame = 0; frame < 10; frame++) PresentTiles(atlas, scene, keys, collect: true);
                Assert.Equal(builds, atlas.BuildCount, $"{count} tiles: tiles rebuilt after a GC between frames");
                Assert.Equal(count, atlas.TileCount, $"{count} tiles: live tiles");
            }
        });

        t.Test("atlas residency lookups past the warm budget allocate nothing", () =>
        {
            var atlas = new HeadlessAtlas();
            var keys = GlyphKeys(2000);
            var held = new AtlasTile[keys.Length];
            for (int index = 0; index < keys.Length; index++) held[index] = atlas.GetOrInsertWith(in keys[index], s_glyphTile)!.Value;
            long bytes = -1;
            for (int attempt = 0; attempt < 8 && bytes != 0; attempt++)
            {
                bytes = Alloc.Measure(() => LookUp(atlas, keys));
            }
            Assert.Equal(keys.Length, atlas.BuildCount);
            Assert.Equal(0L, bytes, "bytes allocated by 2,000 lookups cycling past 1,024 warm entries");
            GC.KeepAlive(held);
        });

        t.AppTest("atlas residency releases the glyph tiles of the last presented scene after the window closes", new Size(800, 600), cx =>
        {
            var font = cx.App.TextSystem.ResolveFont(new Font(Font.SystemUi));
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => false, (_, _, window, _) =>
            {
                for (int index = 0; index < 3000; index++)
                    window.PaintGlyph(new Point(10 + index % 700, 10 + index / 700 * 20), font, new GlyphId((uint)(65 + index % 26)), 8f + index * 0.01f, Rgba.Black);
            }).SizeFull()));
            var atlas = cx.PlatformWindow().Atlas;
            for (int frame = 0; frame < 3; frame++)
            {
                cx.RepaintAndDrain(handle.Window);
            }
            Assert.Equal(3000, atlas.BuildCount);
            handle.Window.Close();
            cx.RunUntilParked();
            Collect();
            Assert.True(SpinWait.SpinUntil(() => atlas.TileCount == 0, TimeSpan.FromSeconds(5)), $"{atlas.TileCount} tiles still live after close");
        });

        t.AppTest("SVG sources and glyph recipes stay bounded until the last window closes", new Size(80, 80), cx =>
        {
            var assets = new SvgAssets();
            cx.App.AssetSource = assets;
            cx.Platform.SvgRasterizer = (_, size) => new RgbaImage(size.Width, size.Height, new byte[size.Width * size.Height * 4]);
            string path = "large/0.svg";
            var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Svg().Path(path).Size(16)));
            var sourceCache = cx.App.Core.Svg.Sources;
            long peakBytes = 0;
            for (int index = 1; index < 257; index++)
            {
                path = $"large/{index}.svg";
                cx.UpdateAndDrain(app => handle.RootView.Update(app, (_, context) => context.Notify()));
                peakBytes = Math.Max(peakBytes, sourceCache.Values.Sum(static data => data?.LongLength ?? 0));
            }
            Assert.Equal(257, assets.Loads);
            Assert.Equal(4L * 1024 * 1024, peakBytes);
            Assert.Equal(64, sourceCache.Count);
            var rasterizations = cx.Platform.SvgRasterizations;
            for (int index = 0; index < 30; index++)
            {
                cx.RepaintAndDrain(handle.Window);
            }
            Assert.Equal(257, assets.Loads);
            Assert.Equal(rasterizations, cx.Platform.SvgRasterizations);
            Assert.Equal(1, handle.Window.Scene.MonochromeSprites.Count);

            for (int index = 0; index < 257; index++) cx.App.Core.Svg.GetOrLoad($"small/{index}.svg");
            Assert.Equal(256, sourceCache.Count);
            Assert.False(sourceCache.ContainsKey("small/0.svg"));
            Assert.True(sourceCache.ContainsKey("small/256.svg"));
            cx.App.Core.Svg.GetOrLoad("oversize/icon.svg");
            Assert.False(sourceCache.ContainsKey("oversize/icon.svg"));

            var text = cx.App.TextSystem;
            var font = text.ResolveFont(new Font(Font.SystemUi));
            int peakRecipes = 0;
            for (int index = 0; index < 30_000; index++)
            {
                text.Raster(new RenderGlyphParams(font, new GlyphId(65), 12f + index * 0.001f, 0, 0, 1, false));
                peakRecipes = Math.Max(peakRecipes, H.Rasters(text).Count);
            }
            Assert.Equal(8192, peakRecipes);
            var second = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Empty()));
            handle.Window.Close();
            Assert.Equal(256, sourceCache.Count);
            Assert.True(H.Rasters(text).Count > 0);
            second.Window.Close();
            Assert.Equal(0, sourceCache.Count);
            Assert.Equal(0, H.Rasters(text).Count);
            Console.WriteLine($"SVG: {peakBytes:N0} peak source bytes, 256-entry cap; glyph recipes: {peakRecipes:N0} peak; both empty after last close");
        });
    }

    sealed class FramePhotoPages
    {
        internal readonly RgbaImage Source = new(1, 1, [255, 0, 0, 255]);
        internal readonly HashSet<uint> Resident = new();
        internal readonly FrameAtlasImages Cache;
        internal uint Uploads;
        internal byte Red;

        internal FramePhotoPages() => Cache = new(Upload, tile => Assert.True(Resident.Remove(tile.TileId)));

        AtlasTile Upload(IntSize size, byte[] pixels)
        {
            var id = ++Uploads;
            Resident.Add(id);
            Red = pixels[2];
            return new(new AtlasTextureId(id, AtlasTextureKind.Polychrome), id, 0, new IntBounds(0, 0, size.Width, size.Height));
        }

        internal void Paint(Scene scene, ulong id = 1)
        {
            var bounds = new Bounds(0, 0, 4, 4);
            scene.Insert(new PolychromeSprite { Tile = Cache.GetSource(id, Source, 4095), Bounds = bounds, ContentMask = bounds });
        }
    }

    static void CheckGlyphChurn(int glyphs, bool zoom)
    {
        using var cx = TestAppContext.New(new Size(800, 600));
        var font = cx.App.TextSystem.ResolveFont(new Font(Font.SystemUi));
        int frame = 0;
        var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Canvas(static (_, _, _) => false, (_, _, window, _) =>
        {
            int visible = zoom && frame == 0 ? glyphs / 2 : glyphs;
            for (int index = 0; index < visible; index++)
            {
                int key = index + (zoom ? 0 : frame * 8);
                float size = 8f + key * 0.01f + (zoom ? frame * 0.0001f : 0);
                window.PaintGlyph(new Point(10 + index % 700, 10 + index / 700 * 20), font, new GlyphId((uint)(65 + key % 26)), size, Rgba.Black);
            }
        }).SizeFull()));
        var atlas = cx.PlatformWindow().Atlas;
        int builds = atlas.BuildCount, peak = atlas.TileCount;
        using var listener = new BlockingGcListener();
        Collect();
        int blocking = InducedCollections(atlas, listener);
        for (frame = 1; frame <= 300; frame++)
        {
            cx.RepaintAndDrain(handle.Window);
            int current = InducedCollections(atlas, listener);
            if (current != blocking)
                Assert.Equal(blocking, current, $"Induced blocking Gen2 during glyph churn (zoom={zoom}, frame={frame})");
            peak = Math.Max(peak, atlas.TileCount);
        }
        Assert.Equal(300 * (zoom ? glyphs : 8), atlas.BuildCount - builds);
        int tail = atlas.TileCount;
        Collect();
        AtlasMaintenance.Collect(atlas);
        Console.WriteLine($"atlas glyph churn (zoom={zoom}): peak {peak}, tail {tail}, drained {atlas.TileCount}; no induced blocking Gen2 during frames");
        Assert.True(peak <= (zoom ? 65_536 : glyphs + 300 * 8), $"{peak} tiles during glyph churn");
        Assert.True(atlas.TileCount <= glyphs * 2, $"{atlas.TileCount} tiles after draining glyph churn");
    }

    static int InducedCollections(HeadlessAtlas atlas, BlockingGcListener listener) => listener.Enabled
        ? listener.ReadThrough(GC.GetGCMemoryInfo(GCKind.FullBlocking).Index) : atlas.Residency.EmergencyCollections;

    sealed class BlockingGcListener : EventListener
    {
        int _lastBlockingIndex;
        int _induced;
        internal bool Enabled { get; private set; }

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name != "Microsoft-Windows-DotNETRuntime") return;
            EnableEvents(source, EventLevel.Informational, (EventKeywords)1);
            Enabled = true;
        }

        protected override void OnEventWritten(EventWrittenEventArgs args)
        {
            if (args.EventName?.StartsWith("GCStart", StringComparison.Ordinal) != true) return;
            if (Read(args, "Depth") != GC.MaxGeneration || Read(args, "Type") != 0) return;
            if (Read(args, "Reason") == 1) Interlocked.Increment(ref _induced);
            Volatile.Write(ref _lastBlockingIndex, Read(args, "Count"));
        }

        static int Read(EventWrittenEventArgs args, string name) => args.PayloadNames?.IndexOf(name) is >= 0 and int index
            ? Convert.ToInt32(args.Payload![index]) : -1;

        internal int ReadThrough(long index)
        {
            if (Volatile.Read(ref _lastBlockingIndex) < index)
                Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _lastBlockingIndex) >= index, TimeSpan.FromSeconds(5)),
                    $"Missing GCStart event for full-blocking Gen2 #{index}");
            return Volatile.Read(ref _induced);
        }
    }

    sealed class SvgAssets : IAssetSource
    {
        public int Loads { get; private set; }

        public byte[]? Load(string path)
        {
            Loads++;
            if (path.StartsWith("large/", StringComparison.Ordinal)) return new byte[65536];
            if (path.StartsWith("oversize/", StringComparison.Ordinal)) return new byte[4 * 1024 * 1024 + 1];
            return [0];
        }

        public IReadOnlyList<string> List(string path) => [];
    }

    static AtlasTile AllocatePage(object sync, AtlasPageBudget pages, AtlasResidency residency, uint id, AtlasTextureKind kind, int side,
        bool nativePage = false)
    {
        lock (sync)
        {
            pages.MakeRoom(kind, side, residency, nativePage);
            pages.Add(kind, side);
            return residency.Track(new(new AtlasTextureId(id, kind), id, side, new IntBounds(0, 0, 1, 1)));
        }
    }

    static void DrainDroppedPages(AtlasResidency residency)
    {
        residency.ShedWarm();
        Collect();
        residency.Collect();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void AllocateDisposablePage(object sync, AtlasPageBudget pages, AtlasResidency residency, uint id, bool nativePage = false)
    {
        var tile = AllocatePage(sync, pages, residency, id, AtlasTextureKind.Polychrome, 1024, nativePage);
        lock (sync)
            residency.Remember(new AtlasKey(AtlasTextureKind.Polychrome,
                new RenderGlyphParams(new FontId(1), new GlyphId(id), 12, 0, 0, 1, true)), tile, 4);
    }

    static readonly Func<(IntSize Size, byte[] Pixels)?> s_glyphTile = static () => (new IntSize(8, 12), new byte[96]);

    static AtlasKey[] GlyphKeys(int count) => Enumerable.Range(0, count).Select(index => new AtlasKey(AtlasTextureKind.Monochrome,
        new RenderGlyphParams(new FontId(3), new GlyphId((uint)index + 1), 16, 0, 0, 1, false))).ToArray();

    // One frame: clear the scene, look up and insert every tile (with a full GC halfway when collect), then present it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void PresentTiles(HeadlessAtlas atlas, Scene scene, AtlasKey[] keys, bool collect)
    {
        scene.Clear();
        InsertTiles(atlas, scene, keys, 0, keys.Length / 2);
        if (collect) Collect();
        InsertTiles(atlas, scene, keys, keys.Length / 2, keys.Length);
        AtlasMaintenance.Collect(atlas, scene);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void InsertTiles(HeadlessAtlas atlas, Scene scene, AtlasKey[] keys, int start, int end)
    {
        var mask = new Bounds(0, 0, 4000, 4000);
        for (int index = start; index < end; index++)
            scene.Insert(new MonochromeSprite
            {
                Bounds = new Bounds(index % 400 * 10, index / 400 * 12, 8, 12), ContentMask = mask, Color = Rgba.Black,
                Tile = atlas.GetOrInsertWith(in keys[index], s_glyphTile)!.Value,
            });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void LookUp(HeadlessAtlas atlas, AtlasKey[] keys)
    {
        foreach (ref readonly var key in keys.AsSpan()) atlas.GetOrInsertWith(in key, s_glyphTile);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static HeadlessAtlas CloseWithRetainedScene(TestAppContext cx)
    {
        var handle = cx.OpenWindow(() => new FnView((_, _, _) => Ui.Img(Solid(51)).SizeFull()));
        var platform = cx.PlatformWindow();
        var held = new Scene { ViewportSize = new IntSize(64, 64) };
        held.Insert(platform.LastScene!.PolychromeSprites[0]);
        handle.Window.Close();
        cx.RunUntilParked();
        Collect();
        Assert.Equal(1, platform.Atlas.Residency.LiveCount);
        Assert.Equal((byte)51, SoftwareRaster.Render(held, platform.Atlas).Pixels[0]);
        return platform.Atlas;
    }

    static ImageSource Solid(int color, string key = "replaced")
    {
        var pixels = new byte[64 * 64 * 4];
        pixels[0] = (byte)color;
        pixels[3] = 255;
        return ImageSource.Image(new RgbaImage(64, 64, pixels), key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Window RunImageReplacement(TestAppContext cx)
    {
        ImageSource? source = Solid(1);
        var handle = cx.OpenWindow(() => new FnView((_, _, _) => source is { } current ? Ui.Img(current).SizeFull() : Ui.Empty()));
        var platform = cx.PlatformWindow();
        var atlas = platform.Atlas;
        var held = new Scene { ViewportSize = new IntSize(64, 64) };
        held.Insert(platform.LastScene!.PolychromeSprites[0]);
        for (int index = 2; index <= 301; index++)
        {
            cx.App.DropImage(source!);
            source = Solid(index);
            cx.RefreshAndDrain(handle.Window);
            Assert.Equal((byte)index, cx.Capture()!.Pixels[0]);
            if (index % 32 == 0) Collect();
        }
        cx.App.DropImage(source!);
        source = null;
        cx.RefreshAndDrain(handle.Window);
        Assert.Null(atlas.TilePixels(held.PolychromeSprites[0].Tile.TileId), "the old tile still occupies the active atlas lookup");
        Collect();
        Assert.Equal((byte)1, SoftwareRaster.Render(held, atlas).Pixels[0]);
        Console.WriteLine($"atlas residency: {atlas.TileCount} tiles with one public scene held after 300 replacements");
        Assert.True(atlas.TileCount <= 2, $"atlas residency: {atlas.TileCount} tiles with one public scene held");
        return handle.Window;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void BuildPackedFrame(AtlasFrame frame, AtlasResidency atlas)
    {
        var scene = new Scene();
        for (uint index = 1; index <= 3; index++)
        {
            var key = new AtlasKey(AtlasTextureKind.Monochrome,
                new RenderGlyphParams(new FontId(1), new GlyphId(index), 12, 0, 0, 1, false));
            var tile = atlas.Track(new(new AtlasTextureId(index, key.Kind), index, 0, new IntBounds(0, 0, 1, 1)));
            atlas.Remember(key, tile, 1);
            if (index == 1) scene.MonochromeSprites.Add(new() { Tile = tile });
        }
        frame.Update(scene);
        scene.Clear();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}
