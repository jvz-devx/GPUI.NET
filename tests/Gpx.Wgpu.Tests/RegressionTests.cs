using System.Runtime.CompilerServices;
using Gpx.Renderer.Wgpu;
using Gpx.Renderer.Wgpu.Native;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

/// <summary>Display-free property tests, one per fixed renderer bug. Each runs over fake native hooks, so no wgpu-native is needed.</summary>
static unsafe class RegressionTests
{
    public static void Register(TestRegistry tests) => tests.Group("regress", group =>
    {
        // d420af6
        group.Test("atlas: a dedicated page is the tile plus its gap and no page exceeds the device limit", DedicatedPages);
        // 9be8e87
        group.Test("atlas: MaxTileSize is the exact admission bound at every device limit", MaxTileSizeBound);
        // 2c76eff
        group.Test("atlas: frame photo pages are exactly the photos the current frame shows", FramePhotoPages);
        // 2c76eff
        group.Test("batching: every sprite batch names the one real atlas page its sprites sample", PhotoBatches);
        // 2abc258
        group.Test("readback: a late map callback never decides another request and userdata never points at the stack", LateReadbacks);
        // d7058e4
        group.Test("pipelines: a failed set releases every handle it created and a later set is cached whole", PartialPipelines);
        // f5ac44e
        group.Test("context: holders never get a lost context and each context is torn down once, after its last holder", ContextLifetime);
    });

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Limits>k__BackingField")]
    static extern ref WGPULimits DeviceLimits(WgpuContext context);

    static byte[]? s_pixels;
    static byte[] Pixels(long length) => s_pixels is { } p && p.Length >= length ? p : s_pixels = new byte[length];

    /// <summary>A renderer over a fake context with the given device limit; every created atlas texture size goes to <paramref name="pages"/>.</summary>
    static WgpuRenderer FakeRenderer(uint limit, List<IntSize> pages, Action<nint>? release = null)
    {
        var context = new WgpuContext(() => { }, () => { });
        DeviceLimits(context).MaxTextureDimension2D = limit;
        return new WgpuRenderer(context, null, (_, d) => { pages.Add(new((int)d->Size.Width, (int)d->Size.Height)); return pages.Count; },
            new(_ => 0, (_, _, _) => { }, release ?? (_ => { })));
    }

    static void DedicatedPages() => Prop.ForAll(g => (
            Limit: g.Pick(2048u, 3000u, 4096u, 8192u),
            Tiles: g.List(1, 6, g => (Mono: g.Bool(), Swap: g.Bool(), W: g.Int(1, 4095), H: g.Int(1024, 4095)))),
        input =>
        {
            var pages = new List<IntSize>();
            using var renderer = FakeRenderer(input.Limit, pages);
            var atlas = renderer.WgpuAtlas;
            var held = new List<AtlasTile>();
            foreach (var (mono, swap, rawW, rawH) in input.Tiles)
            {
                // At least one edge reaches 1024, past the shared 1024 page: shared pages would grow through native copies.
                int w = Math.Min(swap ? rawH : rawW, atlas.MaxSize - 1), h = Math.Min(swap ? rawW : rawH, atlas.MaxSize - 1);
                var kind = mono ? AtlasTextureKind.Monochrome : AtlasTextureKind.Polychrome;
                int before = pages.Count;
                var tile = atlas.Insert(kind, new IntSize(w, h), Pixels((long)w * h * 4));
                held.Add(tile);
                var page = atlas.TextureSize(tile.TextureId);
                Assert.True(tile.Bounds.X >= 0 && tile.Bounds.Y >= 0 && tile.Bounds.X + w <= page.Width && tile.Bounds.Y + h <= page.Height,
                    $"tile {w}x{h} at {tile.Bounds.X},{tile.Bounds.Y} outside its {page.Width}x{page.Height} page");
                Assert.Equal(before + 1, pages.Count, $"tile {w}x{h} did not get its own page");
                Assert.Equal(new IntSize(w + 1, h + 1), pages[^1], $"dedicated page for {w}x{h}");
                Assert.Equal(new IntSize(w + 1, h + 1), page);
            }
            foreach (var created in pages)
                Assert.True(created.Width <= atlas.MaxSize && created.Height <= atlas.MaxSize,
                    $"page {created.Width}x{created.Height} exceeds the {atlas.MaxSize} limit");
            GC.KeepAlive(held);
        }, cases: 100);

    static void MaxTileSizeBound() => Prop.ForAll(g => (Limit: (uint)g.Int(1, 16384), Mono: g.Bool(), Square: g.Bool(), Edge: g.Int(1, 4096)),
        input =>
        {
            var pages = new List<IntSize>();
            using var renderer = FakeRenderer(input.Limit, pages);
            IPlatformAtlas atlas = renderer.Atlas;
            int max = atlas.MaxTileSize;
            Assert.True(max is >= 1023 and <= 4095, $"MaxTileSize {max} at device limit {input.Limit}");
            var kind = input.Mono ? AtlasTextureKind.Monochrome : AtlasTextureKind.Polychrome;
            int edge = Math.Min(input.Edge, max);
            var size = input.Square ? new IntSize(max, max) : new IntSize(max, edge);
            var tile = atlas.GetOrInsertWith(AtlasKey.ForImage(1), () => (size, Pixels((long)size.Width * size.Height * 4)));
            Assert.Equal(size, tile is { } t ? new IntSize(t.Bounds.Width, t.Bounds.Height) : default, "tile at MaxTileSize");
            Assert.Throws<ArgumentException>(() => renderer.WgpuAtlas.Insert(kind, new IntSize(max + 1, edge), Pixels((long)(max + 1) * edge * 4)));
        }, cases: 60);

    static void FramePhotoPages() => Prop.ForAll(g => (
            Sizes: g.List(1, 8, g => (W: g.Int(1, 64), H: g.Int(1, 64))),
            Frames: g.List(1, 12, g => g.List(0, 10, g => g.Int(0, 7)))),
        input =>
        {
            var pages = new List<IntSize>();
            var live = new HashSet<nint>();
            using var renderer = FakeRenderer(4096, pages, texture => Assert.True(live.Remove(texture), $"texture {texture} released twice"));
            var atlas = renderer.WgpuAtlas;
            var photos = input.Sizes.Select(s => new FrameAtlasImageLease(new IntSize(s.W, s.H), Pixels(s.W * s.H * 4))).ToArray();
            var frame = new AtlasFrame();
            var scene = new Scene();
            foreach (var shown in input.Frames)
            {
                scene.Clear();
                foreach (int i in shown)
                {
                    var photo = photos[i % photos.Length];
                    var bounds = new Bounds(0, 0, photo.Size.Width, photo.Size.Height);
                    scene.Insert(new PolychromeSprite { Tile = photo.Tile, Bounds = bounds, ContentMask = bounds });
                }
                int created = pages.Count;
                frame.Update(scene, atlas.FrameImages);
                for (int t = created; t < pages.Count; t++) live.Add(t + 1);
                var expected = shown.Select(i => i % photos.Length).Distinct().Select(i => $"{photos[i].Size.Width + 1}x{photos[i].Size.Height + 1}").Order();
                var resident = live.Select(t => $"{pages[(int)t - 1].Width}x{pages[(int)t - 1].Height}").Order();
                Assert.Equal(string.Join(" ", expected), string.Join(" ", resident), "resident photo pages");
            }
            frame.Clear();
            Assert.Equal(0, live.Count, "pages left after the frame was cleared");
            GC.KeepAlive(photos);
        }, cases: 100);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_atlasFrame")]
    static extern ref AtlasFrame Frame(WgpuRenderer renderer);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "CollectBatches")]
    static extern void CollectBatches(WgpuRenderer renderer, Scene scene);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_batches")]
    static extern ref PrimitiveBatch[] Batches(WgpuRenderer renderer);

    static void PhotoBatches() => Prop.ForAll(g => (Photos: g.Int(1, 5), Sprites: g.List(0, 40, g => (Kind: g.Int(0, 2), Pick: g.Int(0, 4)))),
        input =>
        {
            var pages = new List<IntSize>();
            using var renderer = FakeRenderer(4096, pages);
            var atlas = renderer.WgpuAtlas;
            var raw = Enumerable.Range(0, 2).Select(_ => atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(4, 4), Pixels(64))).ToArray();
            var photos = Enumerable.Range(0, input.Photos).Select(i => new FrameAtlasImageLease(new IntSize(8 + i, 8), Pixels(64 * 9 * 4))).ToArray();
            var scene = new Scene();
            float y = 0;
            foreach (var (kind, pick) in input.Sprites)
            {
                var bounds = new Bounds(0, y++, 8, 8);
                if (kind == 0) scene.Insert(new Quad { Bounds = bounds, ContentMask = bounds, Background = Background.Solid(Rgba.White) });
                else scene.Insert(new PolychromeSprite { Tile = kind == 1 ? raw[pick % raw.Length] : photos[pick % photos.Length].Tile, Bounds = bounds, ContentMask = bounds });
            }
            scene.Finish();
            Frame(renderer).Update(scene, atlas.FrameImages);
            CollectBatches(renderer, scene);
            var polys = Frame(renderer).Polys;
            var covered = new SortedDictionary<int, int>();
            foreach (var batch in Batches(renderer).AsSpan(0, renderer.LastBatchCount))
            {
                if (batch.Kind != PrimitiveKind.PolychromeSprite) continue;
                Assert.False(batch.TextureId.Index == FrameAtlasImageLease.TextureIndex, $"batch {batch} samples the photo placeholder page");
                for (int i = batch.Start; i < batch.Start + batch.Count; i++)
                    Assert.Equal(batch.TextureId, polys[i].Tile.TextureId, $"sprite {i} in batch {batch}");
                covered.Add(batch.Start, batch.Count);
            }
            int next = 0;
            foreach (var (start, count) in covered) { Assert.Equal(next, start, "batches skip or repeat sprites"); next += count; }
            Assert.Equal(polys.Length, next, "batches cover every sprite");
            GC.KeepAlive(photos);
            GC.KeepAlive(raw);
        });

    enum Map { Success, Aborted, Error, Timeout }

    static void LateReadbacks() => Prop.ForAll(g => g.List(1, 12, g => (Own: g.Pick(Map.Success, Map.Aborted, Map.Error, Map.Timeout, Map.Timeout),
            Late: g.List(0, 3, g => (Pick: g.Int(0, 99), Status: g.Pick(Map.Success, Map.Aborted, Map.Error))))),
        requests =>
        {
            var expired = new List<WGPUCallbackInfo>();
            int current = 0;
            int marker = 0;
            long stack = (long)&marker;
            using var renderer = new WgpuRenderer(new WgpuContext(() => { }, () => { }, callback =>
            {
                Assert.True(Math.Abs((long)callback.Userdata1 - stack) > 1024 * 1024, "readback userdata points into the stack");
                var (own, late) = requests[current];
                foreach (var (pick, status) in late)
                {
                    if (expired.Count == 0) break;
                    var stale = expired[pick % expired.Count];
                    expired.Remove(stale);
                    CompleteMap(stale, Status(status));
                }
                if (own == Map.Timeout) expired.Add(callback);
                else CompleteMap(callback, Status(own));
            }), null);
            for (current = 0; current < requests.Count; current++)
            {
                var own = requests[current].Own;
                if (own == Map.Success) { renderer.MapReadback(0, 16, 0); continue; }
                var error = Assert.Throws<InvalidOperationException>(() => renderer.MapReadback(0, 16, 0));
                Assert.Equal($"readback map failed ({(own == Map.Timeout ? "timeout" : own.ToString())})", error.Message, $"request {current}");
            }
            foreach (var stale in expired) CompleteMap(stale, WGPUMapAsyncStatus.Aborted);
        });

    static WGPUMapAsyncStatus Status(Map map) => map switch
    {
        Map.Success => WGPUMapAsyncStatus.Success,
        Map.Aborted => WGPUMapAsyncStatus.Aborted,
        _ => WGPUMapAsyncStatus.Error,
    };

    static void CompleteMap(WGPUCallbackInfo registration, WGPUMapAsyncStatus status)
    {
        var callback = (delegate* unmanaged[Cdecl]<WGPUMapAsyncStatus, WGPUStringView, void*, void*, void>)registration.Callback;
        callback(status, WGPUStringView.Null, registration.Userdata1, registration.Userdata2);
    }

    static void PartialPipelines() => Prop.ForAll(g => g.List(0, 3, g => g.Int(1, WgpuContext.KindCount)), failures =>
    {
        var context = new WgpuContext(() => { }, () => { });
        var live = new HashSet<nint>();
        nint next = 0;
        int attempt = 0, call = 0;
        nint Create(nint device, WGPURenderPipelineDescriptor* descriptor)
        {
            if (attempt < failures.Count && ++call == failures[attempt]) return 0;
            live.Add(++next);
            return next;
        }
        void Release(nint handle) => Assert.True(live.Remove(handle), $"pipeline {handle} released twice or never created");
        foreach (int failAt in failures)
        {
            call = 0;
            var error = Assert.Throws<InvalidOperationException>(() => context.Pipelines(WGPUTextureFormat.RGBA8Unorm, Create, Release));
            string[] kinds = ["shadow", "quad", "underline", "mono", "poly", "surface", "path", "inset_shadow"];
            Assert.Equal($"wgpu render pipeline '{kinds[failAt - 1]}' creation failed", error.Message);
            Assert.Equal(0, live.Count, $"a set failing at pipeline {failAt} kept {live.Count} handles");
            attempt++;
        }
        var set = context.Pipelines(WGPUTextureFormat.RGBA8Unorm, Create, Release);
        Assert.Equal(WgpuContext.KindCount, live.Count);
        Assert.True(set.All(live.Contains), "the cached set holds a released or foreign handle");
        long created = next;
        Assert.True(ReferenceEquals(set, context.Pipelines(WGPUTextureFormat.RGBA8Unorm, Create, Release)), "a complete set was not cached");
        Assert.Equal(created, (long)next, "a cache hit created pipelines");
    });

    sealed class Tracked
    {
        public readonly WgpuContext Context;
        public int Refs = 1, Teardowns;
        public Tracked() => Context = new WgpuContext(() => { }, () => Teardowns++);
    }

    enum Op { Acquire, Release, Retain, Lose, OverRelease }

    static void ContextLifetime() => Prop.ForAll(g => g.List(1, 30, g => (Op: g.Pick(Op.Acquire, Op.Acquire, Op.Release, Op.Retain, Op.Lose, Op.OverRelease), Pick: g.Int(0, 99))),
        ops =>
        {
            H.ResetWgpu();
            Assert.Null(WgpuContext.Current, "a shared wgpu context is alive before the test");
            var all = new List<Tracked>();
            var holders = new List<Tracked>();
            Tracked? shared = null;
            try
            {
                foreach (var (op, pick) in ops)
                {
                    var held = holders.Count > 0 ? holders[pick % holders.Count] : null;
                    switch (op)
                    {
                        case Op.Acquire:
                            bool reuse = shared is { } s && !s.Context.DeviceLost;
                            var got = WgpuContext.Acquire(() => { var t = new Tracked(); all.Add(t); return t.Context; });
                            Assert.False(got.DeviceLost, "Acquire returned a lost context");
                            var tracked = all.Single(t => ReferenceEquals(t.Context, got));
                            if (reuse) { Assert.True(ReferenceEquals(tracked, shared), "Acquire replaced a healthy context"); tracked.Refs++; }
                            else Assert.True(ReferenceEquals(tracked, all[^1]) && tracked.Refs == 1, "Acquire reused a lost context");
                            shared = tracked;
                            holders.Add(tracked);
                            break;
                        case Op.Release when held is not null:
                            held.Context.Release();
                            holders.Remove(held);
                            if (--held.Refs == 0 && ReferenceEquals(held, shared)) shared = null;
                            break;
                        case Op.Retain when held is not null:
                            if (held.Context.DeviceLost) Assert.Throws<InvalidOperationException>(() => held.Context.Retain());
                            else { held.Context.Retain(); held.Refs++; holders.Add(held); }
                            break;
                        case Op.OverRelease when all.FirstOrDefault(t => t.Refs == 0) is { } released:
                            released.Context.Release();
                            break;
                        case Op.Lose when held is not null:
                            held.Context.SimulateDeviceLost();
                            break;
                    }
                    foreach (var t in all)
                        Assert.Equal(t.Refs == 0 ? 1 : 0, t.Teardowns, $"context {all.IndexOf(t)} with {t.Refs} holders torn down {t.Teardowns} times");
                    Assert.True(ReferenceEquals(shared?.Context, WgpuContext.Current), "shared context");
                    Assert.Equal(shared?.Refs ?? 0, WgpuContext.References);
                }
            }
            finally
            {
                foreach (var t in holders) t.Context.Release();
            }
            Assert.True(all.All(t => t.Teardowns == 1), "a context was not torn down exactly once after all holders released");
            Assert.Null(WgpuContext.Current);
        });
}
