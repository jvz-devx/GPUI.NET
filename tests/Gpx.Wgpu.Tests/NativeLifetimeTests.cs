using System.Runtime.CompilerServices;
using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

static unsafe class NativeLifetimeTests
{
    static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    public static void Register(TestRegistry tests) => tests.Group("native-lifetime", group =>
    {
        group.Test("timing shutdown retains slots until worker and callback finish", TimingShutdown);
        group.Test("renderer closes targets before deferred GPU cleanup", TargetShutdown);
        group.Test("borrowed atlas rejects writes during deferred GPU cleanup", AtlasShutdown);
        group.Test("closed atlas diagnostics and maintenance do not drain pending retirements", AtlasMaintenanceShutdown);
        group.Test("atlas backing texture admissions bound the sweep peak", AtlasPageAdmissions);
        group.Test("atlas pressure backs off with pinned pages", PinnedAtlasPressure);
        group.Test("atlas admits unrelated keys and shares one in-flight build per key", AtlasPressureRetriesKey);
        group.Test("cleanup waits for an admitted atlas mutation", ActiveAtlasShutdown);
        group.Test("renderer closes atlas admission before a cold builder returns", ColdBuilderShutdown);
        group.Test("reentrant disposal retains an admitted frame", ActiveFrameShutdown);
        group.Test("readback timeout leaves no stack userdata for a late callback", LateReadback);
        group.Test("pipeline creation releases partial handles before retrying", PartialPipelines);
        group.Test("atlas emergency bounds unpaced churn above the pinned ceiling", EmergencyAtlasPressure);
        group.Test("atlas replaces a maximum-size page without an emergency collection", MaximumAtlasPage);
        group.Test("atlas fits dedicated pages to each image dimension", DedicatedAtlasPages);
        group.Test("atlas frame photos release native pages with retained scenes", FrameAtlasPages);
        group.Test("atlas frame photo churn above the emergency ceiling does not collect", FrameAtlasPressure);
        group.Test("atlas admits fitted images at a 4096 device limit", FittedAtlasImages);
        if (Environment.GetEnvironmentVariable("GPX_PROBE_BLOCKING_SURFACE_DISPOSE") == "1")
            group.Test("window dispose waits for swapchain release", BlockingSurfaceShutdown);
    });

    static void TimingShutdown()
    {
        using var leaveWorker = new ManualResetEventSlim();
        using var enteredPoll = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        WGPUCallbackInfo registration = default;
        int releases = 0;
        var context = new WgpuContext(enteredPoll.Set, () => { Interlocked.Increment(ref releases); released.Set(); }, callback => registration = callback);
        var renderer = new WgpuRenderer(context, null);
        renderer.StartTimingWorker(() => leaveWorker.Wait());
        renderer.MapSlot(0);
        try
        {
            renderer.Dispose();
            Assert.True(renderer.OwnsTimingSlots, "timing slots freed while worker was still alive");
            Assert.Equal(0, Volatile.Read(ref releases));
            var duplicate = new Thread(renderer.Dispose) { IsBackground = true };
            duplicate.Start();
            Assert.True(duplicate.Join(Limit), "second disposer waited on the first cleanup");
            leaveWorker.Set();
            Assert.True(enteredPoll.Wait(Limit), "cleanup did not get past the worker join");
            Assert.True(renderer.OwnsTimingSlots, "timing slots freed while callback was still outstanding");
            Assert.Equal(0, Volatile.Read(ref releases));
            CompleteMap(registration, WGPUMapAsyncStatus.Aborted);
            Assert.True(released.Wait(Limit), "cleanup did not release context after callback completion");
            Assert.False(renderer.OwnsTimingSlots);
            Assert.Equal(1, Volatile.Read(ref releases));
        }
        finally { leaveWorker.Set(); }
    }

    static void TargetShutdown()
    {
        using var enteredPoll = new ManualResetEventSlim();
        using var finishPoll = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { enteredPoll.Set(); finishPoll.Wait(); }, released.Set);
        var renderer = new WgpuRenderer(context, new BlockingBackend(() => { }));
        var store = SurfaceStore(renderer);
        var entry = new WgpuSurfaceStore.Entry { Size = new IntSize(4, 4) };
        var id = new SurfaceId(71);
        using var target = new WgpuSurfaceTarget(renderer, store, id, entry, contextReference: null);
        entry.Target = target;
        SurfaceEntries(store).Add(id.Value, entry);
        using var disposed = new ManualResetEventSlim();
        var disposer = new Thread(() =>
        {
            renderer.Dispose();
            disposed.Set();
        }) { IsBackground = true };
        disposer.Start();
        try
        {
            Assert.True(enteredPoll.Wait(Limit));
            Assert.True(disposed.Wait(Limit), "Dispose waited for a stalled GPU poll after worker shutdown");
            Assert.Equal(0, renderer.SurfaceCount, "idle renderer did not dispose its surface store synchronously");
            Assert.False(target.IsValid);
            Assert.False(((INativeSurfaceTarget)target).Present(1));
            Assert.Throws<ObjectDisposedException>(() => _ = target.Texture);
            Assert.False(released.IsSet, "context released during GPU poll");
        }
        finally
        {
            finishPoll.Set();
            disposer.Join(Limit);
            released.Wait(Limit);
        }
    }

    static void AtlasShutdown()
    {
        using var enteredPoll = new ManualResetEventSlim();
        using var finishPoll = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int creates = 0;
        var context = new WgpuContext(() => { enteredPoll.Set(); finishPoll.Wait(); }, released.Set);
        var renderer = new WgpuRenderer(context, null, (device, descriptor) => { creates++; return 0; });
        var atlas = renderer.WgpuAtlas;
        IPlatformAtlas borrowed = renderer.Atlas;
        var cachedKey = new AtlasKey(AtlasTextureKind.Monochrome, default);
        Assert.Null(borrowed.GetOrInsertWith(cachedKey, () => null));

        var dispose = Task.Run(renderer.Dispose);
        try
        {
            Assert.True(enteredPoll.Wait(Limit), "cleanup did not enter the gated poll");
            Assert.True(dispose.Wait(Limit), "Dispose waited for the GPU poll");
            Assert.Throws<ObjectDisposedException>(() => atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(4, 4), new byte[16]));
            bool built = false;
            Assert.Throws<ObjectDisposedException>(() => borrowed.GetOrInsertWith(AtlasKey.ForImage(2), () => { built = true; return null; }));
            Assert.Throws<ObjectDisposedException>(() => borrowed.GetOrInsertWith(cachedKey, () => null));
            Assert.False(built, "a closed atlas invoked the tile factory");
            Assert.Equal(0, creates, "a closed atlas called the native allocator");
            atlas.Dispose();
            Assert.Equal(1, atlas.Count, "atlas resources were cleared before the GPU poll finished");
            Assert.False(released.IsSet, "context released during GPU poll");
        }
        finally
        {
            finishPoll.Set();
            dispose.Wait(Limit);
            released.Wait(Limit);
        }
        Assert.True(released.IsSet, "cleanup did not finish after the GPU poll");
        Assert.Equal(0, atlas.Count);
    }

    static void AtlasMaintenanceShutdown()
    {
        using var enteredPoll = new ManualResetEventSlim();
        using var finishPoll = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int pageReleases = 0;
        var context = new WgpuContext(() => { enteredPoll.Set(); finishPoll.Wait(); }, released.Set);
        var renderer = new WgpuRenderer(context, null, (device, descriptor) => 1,
            new(_ => 0, (_, _, _) => { }, _ => Interlocked.Increment(ref pageReleases)));
        var atlas = renderer.WgpuAtlas;
        var dispose = Task.Run(() => HoldAtlasTileUntilClosed(renderer));
        try
        {
            Assert.True(enteredPoll.Wait(Limit), "cleanup did not enter the gated poll");
            Assert.True(dispose.Wait(Limit), "Dispose waited for the GPU poll");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, atlas.Count);
            Assert.Equal(1, atlas.TextureCount(AtlasTextureKind.Polychrome));
            Assert.Equal(0, Volatile.Read(ref pageReleases), "a getter drained the atlas during GPU cleanup");
            AtlasMaintenance.Collect(atlas);
            Assert.Equal(0, Volatile.Read(ref pageReleases), "maintenance drained the atlas during GPU cleanup");
            Assert.Equal(1, atlas.Count);
            Assert.Equal(1, atlas.TextureCount(AtlasTextureKind.Polychrome));
        }
        finally
        {
            finishPoll.Set();
            dispose.Wait(Limit);
            released.Wait(Limit);
        }
        Assert.True(released.IsSet, "renderer did not finish cleanup");
        Assert.Equal(1, Volatile.Read(ref pageReleases));
        Assert.Equal(0, atlas.Count);
        Assert.Equal(0, atlas.TextureCount(AtlasTextureKind.Polychrome));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void HoldAtlasTileUntilClosed(WgpuRenderer renderer)
    {
        var tile = renderer.WgpuAtlas.GetOrInsertWith(AtlasKey.ForImage(1), () => (new IntSize(4, 4), new byte[64]));
        Assert.True(tile.HasValue);
        renderer.Dispose();
        GC.KeepAlive(tile);
    }

    static void AtlasPageAdmissions()
    {
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        long resident = 0, peak = 0;
        int nextTexture = 0;
        var bytesByTexture = new Dictionary<nint, long>();
        using var renderer = new WgpuRenderer(context, null, (device, descriptor) =>
        {
            var bytesPerPixel = descriptor->Format == WGPUTextureFormat.R8Unorm ? 1 : 4;
            var bytes = (long)descriptor->Size.Width * descriptor->Size.Height * bytesPerPixel;
            long current = Interlocked.Add(ref resident, bytes);
            peak = Math.Max(peak, current);
            bytesByTexture.Add(++nextTexture, bytes);
            return nextTexture;
        }, new(_ => 0, (_, _, _) => { }, texture =>
        {
            Assert.True(bytesByTexture.Remove(texture, out var bytes));
            Interlocked.Add(ref resident, -bytes);
        }));
        var atlas = renderer.WgpuAtlas;
        var size = new IntSize(1023, 1023);
        var held = atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(4, 4), new byte[16]);
        var pixels = new byte[size.Width * size.Height * 4];
        for (int index = 0; index < 200; index++)
        {
            AdmitDroppedPage(atlas, size, pixels);
            Thread.Sleep(15);
        }
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref resident) == 512 * 512, TimeSpan.FromSeconds(5)),
            $"native page worker left {Volatile.Read(ref resident):N0} backing bytes resident");
        Console.WriteLine($"atlas seam: peak {peak:N0}, tail {Volatile.Read(ref resident):N0} backing bytes across {nextTexture} texture admissions");
        Assert.Equal(201, nextTexture);
        Assert.True(peak <= 256L * 1024 * 1024, $"backing texture peak was {peak:N0} bytes");
        Assert.Equal(0, atlas.Residency.EmergencyCollections);
        Assert.Equal(1, atlas.TextureCount(AtlasTextureKind.Monochrome));
        GC.KeepAlive(held);
        renderer.Dispose();
        Assert.True(released.Wait(Limit));
        Assert.Equal(0L, resident);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void AdmitDroppedPage(WgpuAtlas atlas, IntSize size, byte[] pixels) => atlas.Insert(AtlasTextureKind.Polychrome, size, pixels);

    static void PinnedAtlasPressure()
    {
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        int nextTexture = 0;
        using var renderer = new WgpuRenderer(context, null, (device, descriptor) => ++nextTexture,
            new(_ => 0, (_, _, _) => { }, _ => { }));
        var atlas = renderer.WgpuAtlas;
        var size = new IntSize(1023, 1023);
        var pixels = new byte[size.Width * size.Height];
        var pinned = new AtlasTile[24];
        int collections = GC.CollectionCount(GC.MaxGeneration);
        long start = Environment.TickCount64;
        for (int index = 0; index < pinned.Length; index++)
            pinned[index] = atlas.Insert(AtlasTextureKind.Monochrome, size, pixels);
        long admissionMilliseconds = Environment.TickCount64 - start;
        Assert.True(SpinWait.SpinUntil(() => GC.CollectionCount(GC.MaxGeneration) > collections, TimeSpan.FromSeconds(5)),
            "native page pressure did not request a full collection");
        Thread.Sleep(350);
        int sweeps = GC.CollectionCount(GC.MaxGeneration) - collections;
        Assert.True(sweeps <= 3 + admissionMilliseconds / 50, $"{sweeps} full GC requests with no new pages after the burst");
        Assert.Equal(0, atlas.Residency.EmergencyCollections);
        Assert.Equal(24, atlas.TextureCount(AtlasTextureKind.Monochrome));
        Assert.Equal(pinned.Length, nextTexture);
        GC.KeepAlive(pinned);
        renderer.Dispose();
        Assert.True(released.Wait(Limit));
    }

    static void AtlasPressureRetriesKey()
    {
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        int nextTexture = 0;
        using var renderer = new WgpuRenderer(context, null, (device, descriptor) => ++nextTexture,
            new(_ => 0, (_, _, _) => { }, _ => { }));
        var atlas = renderer.WgpuAtlas;
        var size = new IntSize(1023, 1023);
        var pixels = new byte[size.Width * size.Height * 4];
        var pins = new AtlasTile[4];
        for (int index = 0; index < pins.Length; index++) pins[index] = atlas.Insert(AtlasTextureKind.Polychrome, size, pixels);
        var key = AtlasKey.ForImage(42);
        using var entered = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        var first = Task.Run(() => atlas.GetOrInsertWith(key, () =>
        {
            entered.Set();
            Assert.True(finish.Wait(TimeSpan.FromSeconds(10)));
            return (size, pixels);
        }));
        Task<AtlasTile?>? same = null;
        try
        {
            Assert.True(entered.Wait(Limit));
            same = Task.Run(() => atlas.GetOrInsertWith(key, () => throw new InvalidOperationException("reserved key rebuilt")));
            var unrelated = Task.Run(() => atlas.GetOrInsertWith(AtlasKey.ForImage(43), () => (size, pixels)));
            Assert.True(unrelated.Wait(Limit), "an unrelated key waited for the cold builder");
            Assert.True(unrelated.Result.HasValue);
        }
        finally { finish.Set(); }
        Assert.True(first.Wait(Limit) && same!.Wait(Limit));
        Assert.True(first.Result.HasValue && same!.Result.HasValue);
        Assert.Equal(first.Result!.Value.TileId, same!.Result!.Value.TileId);
        Assert.Equal(6, nextTexture);
        GC.KeepAlive(pins);
        renderer.Dispose();
        Assert.True(released.Wait(Limit));
    }

    static void EmergencyAtlasPressure()
    {
        const long pageBytes = 1024L * 1024 * 4;
        long ceiling = new AtlasPageBudget().EmergencyCeiling;
        var pins = new AtlasTile[checked((int)(ceiling / pageBytes) + 3)];
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        long resident = 0, peak = 0;
        int nextTexture = 0, pinnedReleases = 0;
        using var renderer = new WgpuRenderer(context, null, (_, descriptor) =>
        {
            Assert.Equal(1024u, descriptor->Size.Width);
            Assert.Equal(1024u, descriptor->Size.Height);
            peak = Math.Max(peak, Interlocked.Add(ref resident, pageBytes));
            return ++nextTexture;
        }, new(_ => 0, (_, _, _) => { }, texture =>
        {
            if (texture <= pins.Length) Interlocked.Increment(ref pinnedReleases);
            Interlocked.Add(ref resident, -pageBytes);
        }));
        var atlas = renderer.WgpuAtlas;
        var size = new IntSize(1023, 1023);
        var pixels = new byte[size.Width * size.Height * 4];
        for (int index = 0; index < pins.Length; index++)
            pins[index] = atlas.GetOrInsertWith(AtlasKey.ForImage((ulong)index + 1), () => (size, pixels))!.Value;

        int pinnedEmergencies = atlas.Residency.EmergencyCollections;
        Assert.True(pinnedEmergencies is >= 1 and <= 2, $"pinned admission triggered {pinnedEmergencies} emergencies");
        long pinnedBytes = pins.Length * pageBytes;
        Assert.Equal(pinnedBytes, Volatile.Read(ref resident));
        for (int index = 0; index < 600; index++) AdmitDroppedPage(atlas, size, pixels);
        Assert.True(peak <= pinnedBytes + ceiling, $"{peak:N0} peak bytes with {pinnedBytes:N0} pinned and a {ceiling:N0}-byte ceiling");
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref resident) == pinnedBytes, TimeSpan.FromSeconds(5)),
            $"native page worker left {Volatile.Read(ref resident):N0} bytes with {pinnedBytes:N0} pinned");
        Assert.Equal(0, Volatile.Read(ref pinnedReleases));
        for (int index = 0; index < pins.Length; index++)
        {
            var tile = atlas.GetOrInsertWith(AtlasKey.ForImage((ulong)index + 1),
                () => throw new InvalidOperationException("a pinned atlas tile was rebuilt"));
            Assert.Equal(pins[index].TileId, tile!.Value.TileId);
            Assert.Equal(new IntSize(1024, 1024), atlas.TextureSize(tile.Value.TextureId));
        }
        GC.KeepAlive(pins);
        renderer.Dispose();
        Assert.True(released.Wait(Limit));
        Assert.Equal(0L, Volatile.Read(ref resident));
    }

    static void MaximumAtlasPage()
    {
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        DeviceLimits(context).MaxTextureDimension2D = 8192;
        int nextTexture = 0, textureReleases = 0;
        using var renderer = new WgpuRenderer(context, null, (_, _) => ++nextTexture,
            new(_ => 0, (_, _, _) => { }, _ => Interlocked.Increment(ref textureReleases)));
        var atlas = renderer.WgpuAtlas;
        var heldGlyph = atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(4, 4), new byte[16]);
        var size = new IntSize(4095, 4095);
        var pixels = new byte[size.Width * size.Height * 4];
        var first = atlas.Insert(AtlasTextureKind.Polychrome, size, pixels);
        Assert.Equal(0, atlas.Residency.EmergencyCollections);
        var replacement = atlas.Insert(AtlasTextureKind.Polychrome, size, pixels);
        Assert.Equal(0, atlas.Residency.EmergencyCollections);
        Assert.Equal(new IntSize(4096, 4096), atlas.TextureSize(first.TextureId));
        Assert.Equal(new IntSize(4096, 4096), atlas.TextureSize(replacement.TextureId));
        Assert.Equal(3, nextTexture);
        Assert.Equal(0, Volatile.Read(ref textureReleases));
        GC.KeepAlive(first);
        GC.KeepAlive(replacement);
        GC.KeepAlive(heldGlyph);
        renderer.Dispose();
        Assert.True(released.Wait(Limit));
        Assert.Equal(3, Volatile.Read(ref textureReleases));
    }

    static void DedicatedAtlasPages()
    {
        var context = new WgpuContext(() => { }, () => { });
        DeviceLimits(context).MaxTextureDimension2D = 4096;
        IntSize created = default;
        int nextTexture = 0;
        using var renderer = new WgpuRenderer(context, null, (_, descriptor) =>
        {
            created = new((int)descriptor->Size.Width, (int)descriptor->Size.Height);
            return ++nextTexture;
        }, new(_ => 0, (_, _, _) => { }, _ => { }));
        var atlas = renderer.WgpuAtlas;
        IntSize[] sizes = [new(1024, 768), new(1024, 1024), new(1025, 16), new(1920, 1080), new(2100, 100), new(3000, 2000)];
        foreach (var size in sizes)
        {
            var tile = atlas.Insert(AtlasTextureKind.Polychrome, size, new byte[size.Width * size.Height * 4]);
            Assert.Equal(new IntSize(size.Width + 1, size.Height + 1), created);
            Assert.Equal(created, atlas.TextureSize(tile.TextureId));
        }
    }

    static void FittedAtlasImages()
    {
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        DeviceLimits(context).MaxTextureDimension2D = 4096;
        int nextTexture = 0;
        using var renderer = new WgpuRenderer(context, null, (_, _) => ++nextTexture,
            new(_ => 0, (_, _, _) => { }, _ => { }));
        var atlas = renderer.Atlas;
        Assert.Equal(4095, atlas.MaxTileSize);
        var pixels = new byte[8000 * 6000 * 4];
        var large = new RgbaImage(8000, 6000, pixels);
        var square = new RgbaImage(4096, 4096, pixels);
        var first = atlas.GetOrInsertWith(AtlasKey.ForImage(1), () => Window.BuildImageTile(large, atlas.MaxTileSize));
        var second = atlas.GetOrInsertWith(AtlasKey.ForImage(2), () => Window.BuildImageTile(square, atlas.MaxTileSize));
        Assert.Equal(new IntSize(4095, 3071), new IntSize(first!.Value.Bounds.Width, first.Value.Bounds.Height));
        Assert.Equal(new IntSize(4095, 4095), new IntSize(second!.Value.Bounds.Width, second.Value.Bounds.Height));
        Assert.Equal(2, nextTexture);
        renderer.Dispose();
        Assert.True(released.Wait(Limit));
    }

    static void FrameAtlasPages()
    {
        using var cleanup = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, cleanup.Set);
        DeviceLimits(context).MaxTextureDimension2D = 4096;
        int created = 0, released = 0;
        using var renderer = new WgpuRenderer(context, null, (_, _) => ++created,
            new(_ => 0, (_, _, _) => { }, _ => Interlocked.Increment(ref released)));
        var atlas = renderer.WgpuAtlas;
        var heldRaw = atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(4, 4), new byte[64]);
        var photo = new RgbaImage(512, 512, new byte[512 * 512 * 4]);
        var bounds = new Bounds(0, 0, 512, 512);
        var scene = new Scene();
        var tile = atlas.FrameImages.GetSource(42, photo, 4095);
        scene.Insert(new PolychromeSprite { Tile = tile, Bounds = bounds, ContentMask = bounds });
        var retained = scene.Clone();
        var frame = new AtlasFrame();
        frame.Update(scene, atlas.FrameImages);
        Assert.Equal(new IntSize(513, 513), atlas.TextureSize(frame.Polys[0].Tile.TextureId));
        Assert.Equal(2, created);
        scene.Clear();
        frame.Update(scene, atlas.FrameImages);
        Assert.Equal(1, released);
        Assert.Equal(new IntSize(512, 512), atlas.TextureSize(heldRaw.TextureId));
        frame.Update(retained, atlas.FrameImages);
        Assert.Equal(3, created);
        renderer.Dispose();
        Assert.True(cleanup.Wait(Limit));
        Assert.Equal(3, Volatile.Read(ref released));
        frame.Clear();
        Assert.Equal(3, Volatile.Read(ref released));
        GC.KeepAlive(heldRaw);
        GC.KeepAlive(retained);
    }

    static void FrameAtlasPressure()
    {
        const int visible = 12, frames = 36;
        var context = new WgpuContext(() => { }, () => { });
        DeviceLimits(context).MaxTextureDimension2D = 4096;
        int nextTexture = 0;
        long backing = 0, peak = 0;
        var bytes = new long[visible + frames];
        using var renderer = new WgpuRenderer(context, null, (_, descriptor) =>
        {
            long page = (long)descriptor->Size.Width * descriptor->Size.Height * 4;
            backing += page;
            peak = Math.Max(peak, backing);
            bytes[++nextTexture] = page;
            return nextTexture;
        }, new(_ => 0, (_, _, _) => { }, texture => backing -= bytes[(int)texture]));
        var atlas = renderer.WgpuAtlas;
        var size = new IntSize(1920, 1080);
        var pixels = new byte[size.Width * size.Height * 4];
        var snapshots = new AtlasTile[visible + frames];
        for (int index = 0; index < snapshots.Length; index++) snapshots[index] = new FrameAtlasImageLease(size, pixels).Tile;
        var frame = new AtlasFrame();
        var scene = new Scene();
        var bounds = new Bounds(0, 0, 1920, 1080);
        long pageBytes = (long)(size.Width + 1) * (size.Height + 1) * 4;
        for (int first = 0; first < frames; first++)
        {
            scene.Clear();
            for (int index = first; index < first + visible; index++)
                scene.Insert(new PolychromeSprite { Tile = snapshots[index], Bounds = bounds, ContentMask = bounds });
            frame.Update(scene, atlas.FrameImages);
            Assert.Equal(visible * pageBytes, backing);
        }
        Assert.Equal(0, atlas.Residency.EmergencyCollections);
        Assert.Equal((visible + 1) * pageBytes, peak);
        frame.Clear();
        Assert.Equal(0L, backing);
        GC.KeepAlive(snapshots);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Limits>k__BackingField")]
    static extern ref WGPULimits DeviceLimits(WgpuContext context);

    static void ColdBuilderShutdown()
    {
        using var entered = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        int creates = 0;
        using var renderer = new WgpuRenderer(new WgpuContext(() => { }, released.Set), null,
            (_, _) => ++creates, new(_ => 0, (_, _, _) => { }, _ => { }));
        var atlas = renderer.WgpuAtlas;
        var caller = Task.Run(() => Assert.Throws<ObjectDisposedException>(() => atlas.GetOrInsertWith(AtlasKey.ForImage(9), () =>
        {
            entered.Set();
            Assert.True(finish.Wait(TimeSpan.FromSeconds(10)));
            return (new IntSize(4, 4), new byte[64]);
        })));
        try
        {
            Assert.True(entered.Wait(Limit));
            var close = Task.Run(renderer.Dispose);
            Assert.True(close.Wait(Limit) && released.Wait(Limit), "cleanup waited for an unadmitted cold builder");
        }
        finally { finish.Set(); }
        Assert.True(caller.Wait(Limit));
        Assert.Equal(0, creates);
    }

    static void ActiveAtlasShutdown()
    {
        using var enteredCreate = new ManualResetEventSlim();
        using var finishCreate = new ManualResetEventSlim();
        using var enteredPoll = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(enteredPoll.Set, released.Set);
        var renderer = new WgpuRenderer(context, null, (device, descriptor) =>
        {
            enteredCreate.Set();
            finishCreate.Wait();
            return 0;
        });
        var atlas = renderer.WgpuAtlas;
        var insert = Task.Run(() => Assert.Throws<InvalidOperationException>(() => atlas.GetOrInsertWith(
            new AtlasKey(AtlasTextureKind.Monochrome, default), () => (new IntSize(4, 4), new byte[16]))));
        Task? dispose = null;
        try
        {
            Assert.True(enteredCreate.Wait(Limit), "atlas did not reach the native allocator");
            dispose = Task.Run(renderer.Dispose);
            Assert.True(dispose.Wait(Limit), "Dispose waited for an admitted atlas mutation");
            Assert.False(enteredPoll.Wait(TimeSpan.FromMilliseconds(500)), "cleanup polled before the admitted atlas mutation returned from native code");
        }
        finally
        {
            finishCreate.Set();
            insert.Wait(Limit);
            dispose?.Wait(Limit);
            released.Wait(Limit);
        }
        Assert.True(insert.IsCompleted, "atlas mutation did not complete when the native allocator returned");
        Assert.Equal("atlas texture 512x512 allocation failed", insert.Result.Message);
        Assert.True(enteredPoll.IsSet, "cleanup did not poll after the admitted mutation");
        Assert.True(released.IsSet, "cleanup did not release context after the admitted mutation");
    }

    static void ActiveFrameShutdown()
    {
        using var released = new ManualResetEventSlim();
        var context = new WgpuContext(() => { }, released.Set);
        var renderer = new WgpuRenderer(context, new BlockingBackend(() => { }));
        context.SimulateDeviceLost();
        bool releasedInsideFrame = false;
        bool rejectedNewFrame = false;
        renderer.FallbackRequested += _ =>
        {
            renderer.Dispose();
            releasedInsideFrame = released.IsSet;
            try { renderer.Draw(new Scene()); }
            catch (ObjectDisposedException) { rejectedNewFrame = true; }
        };
        renderer.Draw(new Scene());
        Assert.False(releasedInsideFrame, "reentrant Dispose released GPU resources inside the admitted frame");
        Assert.True(rejectedNewFrame);
        Assert.True(released.Wait(Limit));
    }

    static void BlockingSurfaceShutdown()
    {
        using var enteredRelease = new ManualResetEventSlim();
        using var leaveRelease = new ManualResetEventSlim();
        using var disposed = new ManualResetEventSlim();
        var disposer = new Thread(() =>
        {
            var renderer = new WgpuRenderer(new WgpuContext(() => { }, () => { }), new BlockingBackend(() =>
            {
                enteredRelease.Set();
                leaveRelease.Wait();
            }));
            renderer.Dispose();
            disposed.Set();
        }) { IsBackground = true };
        disposer.Start();
        try
        {
            Assert.True(enteredRelease.Wait(Limit));
            Assert.False(disposed.Wait(TimeSpan.FromMilliseconds(500)), "Dispose returned during the gated swapchain release");
        }
        finally { leaveRelease.Set(); disposer.Join(Limit); }
        Assert.True(disposed.IsSet, "Dispose did not return after swapchain release completed");
        Console.WriteLine("    Dispose stayed blocked until the fake swapchain release was unblocked");
    }

    static void LateReadback()
    {
        WGPUCallbackInfo expired = default;
        int registrations = 0;
        using var renderer = new WgpuRenderer(new WgpuContext(() => { }, () => { }, callback =>
        {
            switch (++registrations)
            {
                case 1: expired = callback; break;
                case 2: CompleteMap(expired, WGPUMapAsyncStatus.Aborted); break;
                case 3: CompleteMap(callback, WGPUMapAsyncStatus.Success); break;
                case 4: CompleteMap(callback, WGPUMapAsyncStatus.Aborted); break;
            }
        }), null);
        var timeout = Assert.Throws<InvalidOperationException>(() => renderer.MapReadback(0, 16, 0));
        Assert.Equal("readback map failed (timeout)", timeout.Message);

        int stackMarker = 0;
        Assert.True(Math.Abs((long)expired.Userdata1 - (long)&stackMarker) > 1024 * 1024,
            "native callback retained userdata pointing into the returned readback stack frame");

        Assert.Equal("readback map failed (timeout)", Assert.Throws<InvalidOperationException>(() => renderer.MapReadback(0, 16, 0)).Message);
        renderer.MapReadback(0, 16, 0);
        Assert.Equal("readback map failed (Aborted)", Assert.Throws<InvalidOperationException>(() => renderer.MapReadback(0, 16, 0)).Message);
    }

    static void CompleteMap(WGPUCallbackInfo registration, WGPUMapAsyncStatus status)
    {
        var callback = (delegate* unmanaged[Cdecl]<WGPUMapAsyncStatus, WGPUStringView, void*, void*, void>)registration.Callback;
        callback(status, WGPUStringView.Null, registration.Userdata1, registration.Userdata2);
    }

    static void PartialPipelines()
    {
        var context = new WgpuContext(() => { }, () => { });
        var released = new List<nint>();
        const WGPUTextureFormat format = WGPUTextureFormat.RGBA8Unorm;
        int created = 0;
        nint Create(nint device, WGPURenderPipelineDescriptor* descriptor) => ++created == 3 ? 0 : created;

        var failure = Assert.Throws<InvalidOperationException>(() => context.Pipelines(format, Create, released.Add));
        Assert.Equal("wgpu render pipeline 'underline' creation failed", failure.Message);
        Assert.SequenceEqual<nint>([1, 2], released, "partial pipeline releases");

        var pipelines = context.Pipelines(format, Create, released.Add);
        Assert.SequenceEqual(Enumerable.Range(4, WgpuContext.KindCount).Select(handle => (nint)handle), pipelines);
        Assert.True(ReferenceEquals(pipelines, context.Pipelines(format, Create, released.Add)), "completed pipeline set was not cached");
        Assert.Equal(WgpuContext.KindCount + 3, created, "cache hit created more pipelines");
        Assert.SequenceEqual<nint>([1, 2], released, "successful pipelines should remain owned by the cache");
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_surfaces")]
    static extern ref WgpuSurfaceStore SurfaceStore(WgpuRenderer renderer);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_entries")]
    static extern ref Dictionary<ulong, WgpuSurfaceStore.Entry> SurfaceEntries(WgpuSurfaceStore store);

    sealed class BlockingBackend(Action dispose) : ISurfaceBackend
    {
        public SurfaceCaps? GetCapabilities(nint adapter) => null;
        public void Configure(WGPUSurfaceConfiguration* config) => throw new NotSupportedException();
        public WGPUSurfaceGetCurrentTextureStatus GetCurrentTexture(out nint texture) => throw new NotSupportedException();
        public WGPUStatus Present() => throw new NotSupportedException();
        public void Dispose() => dispose();
    }
}
