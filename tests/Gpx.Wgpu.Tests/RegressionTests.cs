using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Gpx.Wgpu.Tests;

/// <summary>Display-free property tests, one per fixed renderer bug. Each runs over fake native hooks, so no wgpu-native is needed.</summary>
static unsafe class RegressionTests
{
    public static void Register(TestRegistry tests) => tests.Group("regress", group =>
    {
        // The GPX_FRAME reason and the Mac diagnostics JSON escaped only quotes and backslashes: a newline or tab made them invalid.
        group.Test("diagnostics: GPX_FRAME and the Mac diagnostics JSON escape control characters so every line parses", () =>
        {
            const string nasty = "a\"b\\c\nd\re\tf\u0001g\u001f é 中 😀 \u2028";
            string frame = new WgpuFrameTiming(7, 1.5, null, nasty, 100, null, null, true).ToTraceJson(16);
            using (var doc = System.Text.Json.JsonDocument.Parse(frame))
                Assert.Equal(nasty, doc.RootElement.GetProperty("gpu_ms_reason").GetString(), frame);
            string mac = new Gpx.Platform.Mac.PlatformDiagnostics(nasty, nasty, true, nasty, 7, true, true, 1, nasty, 3, nasty, [], nasty).ToJson();
            using (var doc = System.Text.Json.JsonDocument.Parse(mac))
                foreach (var name in new[] { "platform", "renderer", "metal_device", "shader_library", "os", "fallback_reason" })
                    Assert.Equal(nasty, doc.RootElement.GetProperty(name).GetString(), $"{name}: {mac}");
        });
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
        // d7058e4, R14-WIN
        group.Test("pipelines: each kind is created once, on first use; a failed kind caches nothing", LazyPipelines);
        group.Test("pipelines: a pipeline requested while prewarm is creating it is created once and used", PrewarmSharesSlot);
        group.Test("pipelines: release or device loss during prewarm waits for the running creation and stops the rest", PrewarmStops);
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
            int before = pages.Count;
            // Validate before adding the filtering gap or multiplying the byte count.
            foreach (var invalid in new[] { new IntSize(int.MaxValue, 2), new IntSize(2, int.MaxValue) })
                Assert.Throws<ArgumentException>(() => atlas.GetOrInsertWith(AtlasKey.ForImage(2), () => (invalid, [])));
            Assert.Throws<ArgumentException>(() => renderer.WgpuAtlas.Insert(kind, new IntSize(0, edge), []));
            Assert.Throws<ArgumentException>(() => renderer.WgpuAtlas.Insert(kind, new IntSize(2, 2), new byte[3]));
            Assert.Throws<ArgumentException>(() => renderer.WgpuAtlas.FrameImages.Acquire(new(new IntSize(int.MaxValue, 2), [])));
            Assert.Throws<ArgumentException>(() => renderer.WgpuAtlas.FrameImages.Acquire(new(new IntSize(2, 2), new byte[15])));
            Assert.Equal(before, pages.Count, "failed admission must not allocate a texture");
            Assert.True(atlas.GetOrInsertWith(AtlasKey.ForImage(2), () => (new IntSize(1, 1), new byte[4])) is not null,
                "rejected requests leave the key retryable");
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

    /// <summary>R13-DEDUPE: the Mac SceneSubmit merged the kind lists itself while the wgpu renderer split Scene's batch walk;
    /// both now draw AtlasFrame.CollectBatches, and Scene.Batches walks the same merge (Scene.CollectBatches) in place of its own
    /// cursor. <see cref="MacMergeOracle"/> is the removed Mac merge, verbatim.</summary>
    public static void RegisterBatching(TestRegistry tests) => tests.Group("batching", group =>
        group.Test("Mac, wgpu and Scene.Batches give exactly the batches the former Mac merge built, on scenes of every kind with frame photos",
            SharedBatches));

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_atlasFrame")]
    static extern ref AtlasFrame MacFrame(Gpx.Platform.Mac.SceneSubmit submit);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "BuildBatches")]
    static extern void MacBuild(Gpx.Platform.Mac.SceneSubmit submit, Scene scene);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_batches")]
    static extern ref PrimitiveBatch[] MacBatches(Gpx.Platform.Mac.SceneSubmit submit);

    // Every kind, sprites on two pages per kind and photos on pages of their own, in insertion order or coalesced (Finish reorders
    // the lists by layer, so a kind list's Order values are no longer the insertion sequence).
    static void SharedBatches() => Prop.ForAll(g => (Coalesce: g.Bool(), Photos: g.Int(1, 4),
            Items: g.List(0, 60, g => (Kind: g.Int(0, 9), Pick: g.Int(0, 5), Cell: g.Int(0, 15)))),
        input =>
        {
            var pages = new List<IntSize>();
            using var renderer = FakeRenderer(4096, pages);
            var atlas = renderer.WgpuAtlas;
            var mono = atlas.Insert(AtlasTextureKind.Monochrome, new IntSize(4, 4), Pixels(16));
            var raw = atlas.Insert(AtlasTextureKind.Polychrome, new IntSize(4, 4), Pixels(64));
            // The second page of each kind is fake; its index stays clear of the photo pages the atlas creates.
            AtlasTile[] monos = [mono, mono with { TextureId = new(mono.TextureId.Index + 1000, AtlasTextureKind.Monochrome) }];
            AtlasTile[] raws = [raw, raw with { TextureId = new(raw.TextureId.Index + 1000, AtlasTextureKind.Polychrome) }];
            var photos = Enumerable.Range(0, input.Photos).Select(i => new FrameAtlasImageLease(new IntSize(8 + i, 8), Pixels(64 * 9 * 4))).ToArray();
            var view = new Bounds(0, 0, 64, 64);
            var scene = new Scene { ViewportSize = new IntSize(64, 64), CoalesceMinBatches = input.Coalesce ? 0 : int.MaxValue };
            foreach (var (kind, pick, cell) in input.Items)
            {
                var b = new Bounds(cell % 4 * 16, cell / 4 * 16, 12, 12);
                var color = new Rgba(1, 0, 0, 0.5f);
                switch (kind)
                {
                    case 0: scene.Insert(new Shadow { Bounds = b, ContentMask = view, Color = color, BlurRadius = 1 }); break;
                    case 1: case 9: scene.Insert(new Quad { Bounds = b, ContentMask = view, Background = Background.Solid(color) }); break;
                    case 2: scene.Insert(new Underline { Bounds = b, ContentMask = view, Color = color, Thickness = 1 }); break;
                    case 3: scene.Insert(new MonochromeSprite { Bounds = b, ContentMask = view, Color = color, Tile = monos[pick % 2] }); break;
                    case 4: scene.Insert(new PolychromeSprite { Bounds = b, ContentMask = view, Tile = raws[pick % 2] }); break;
                    case 5: scene.Insert(new PolychromeSprite { Bounds = b, ContentMask = view, Tile = photos[pick % photos.Length].Tile }); break;
                    case 6: scene.Insert(new SurfaceSprite { Bounds = b, ContentMask = view, SurfaceId = new(1) }); break;
                    case 7:
                        scene.Insert(new PathPrimitive { ContentMask = view, Color = Background.Solid(color) },
                            [new(new(b.Left, b.Top), new(0, 1)), new(new(b.Right, b.Top), new(0, 1)), new(new(b.Left, b.Bottom), new(0, 1))]);
                        break;
                    default: scene.Insert(new InsetShadow { Bounds = b, ContentMask = view, Color = color, HoleBounds = b.Inset(Edges.All(2)) }); break;
                }
            }

            var submit = new Gpx.Platform.Mac.SceneSubmit();
            MacFrame(submit).Update(scene, atlas.FrameImages);
            var expected = MacMergeOracle(scene, MacFrame(submit));
            MacBuild(submit, scene);
            // SceneSubmit hands its PrimitiveBatch array to native code as GpxBatch: read it back the same way.
            Assert.Equal(sizeof(Gpx.Platform.Mac.Native.GpxBatch), sizeof(PrimitiveBatch), "GpxBatch and PrimitiveBatch sizes");
            var native = MemoryMarshal.Cast<PrimitiveBatch, Gpx.Platform.Mac.Native.GpxBatch>(MacBatches(submit).AsSpan(0, submit.BatchCount));
            var mac = native.ToArray().Select(b => (b.Kind, b.Start, b.Count, b.TexIndex, b.TexKind));
            Assert.SequenceEqual(expected, mac, "Mac native batches");

            Frame(renderer).Update(scene, atlas.FrameImages);
            CollectBatches(renderer, scene);
            var wgpu = Batches(renderer).AsSpan(0, renderer.LastBatchCount).ToArray()
                .Select(b => ((int)b.Kind, b.Start, b.Count, b.TextureId.Index, (uint)b.TextureId.Kind));
            Assert.SequenceEqual(expected, wgpu, "wgpu batches");

            // Scene.Batches (SoftwareRaster's walk) reads the scene's own sprites: photos keep the placeholder page there.
            var own = new AtlasFrame();
            own.Update(scene);
            var walked = scene.Batches().Select(b => ((int)b.Kind, b.Start, b.Count, b.TextureId.Index, (uint)b.TextureId.Kind));
            Assert.SequenceEqual(MacMergeOracle(scene, own), walked, "Scene.Batches");
            own.Clear();
            MacFrame(submit).Clear();
            GC.KeepAlive(photos);
        });

    // The Mac SceneSubmit.BuildBatches before R13-DEDUPE, verbatim apart from collecting into a list.
    static List<(int Kind, int Start, int Count, uint TexIndex, uint TexKind)> MacMergeOracle(Scene scene, AtlasFrame atlasFrame)
    {
        var batches = new List<(int, int, int, uint, uint)>();
        void Add(PrimitiveKind kind, int start, int count, AtlasTextureId tex) => batches.Add(((int)kind, start, count, tex.Index, (uint)tex.Kind));
        var sh = scene.Shadows.AsSpan(); var qu = scene.Quads.AsSpan(); var un = scene.Underlines.AsSpan();
        var mo = atlasFrame.Monos; var po = atlasFrame.Polys; var sf = scene.Surfaces.AsSpan();
        var pa = scene.Paths.AsSpan(); var ins = scene.InsetShadows.AsSpan();
        int s = 0, q = 0, u = 0, m = 0, p = 0, f = 0, a = 0, n = 0;
        while (true)
        {
            uint best = uint.MaxValue; var kind = PrimitiveKind.Quad;
            if (s < sh.Length && sh[s].Order < best) { best = sh[s].Order; kind = PrimitiveKind.Shadow; }
            if (q < qu.Length && qu[q].Order < best) { best = qu[q].Order; kind = PrimitiveKind.Quad; }
            if (u < un.Length && un[u].Order < best) { best = un[u].Order; kind = PrimitiveKind.Underline; }
            if (m < mo.Length && mo[m].Order < best) { best = mo[m].Order; kind = PrimitiveKind.MonochromeSprite; }
            if (p < po.Length && po[p].Order < best) { best = po[p].Order; kind = PrimitiveKind.PolychromeSprite; }
            if (f < sf.Length && sf[f].Order < best) { best = sf[f].Order; kind = PrimitiveKind.Surface; }
            if (a < pa.Length && pa[a].Order < best) { best = pa[a].Order; kind = PrimitiveKind.Path; }
            if (n < ins.Length && ins[n].Order < best) { best = ins[n].Order; kind = PrimitiveKind.InsetShadow; }
            if (best == uint.MaxValue) return batches;
            uint limit = uint.MaxValue;
            if (kind != PrimitiveKind.Shadow && s < sh.Length) limit = Math.Min(limit, sh[s].Order);
            if (kind != PrimitiveKind.Quad && q < qu.Length) limit = Math.Min(limit, qu[q].Order);
            if (kind != PrimitiveKind.Underline && u < un.Length) limit = Math.Min(limit, un[u].Order);
            if (kind != PrimitiveKind.MonochromeSprite && m < mo.Length) limit = Math.Min(limit, mo[m].Order);
            if (kind != PrimitiveKind.PolychromeSprite && p < po.Length) limit = Math.Min(limit, po[p].Order);
            if (kind != PrimitiveKind.Surface && f < sf.Length) limit = Math.Min(limit, sf[f].Order);
            if (kind != PrimitiveKind.Path && a < pa.Length) limit = Math.Min(limit, pa[a].Order);
            if (kind != PrimitiveKind.InsetShadow && n < ins.Length) limit = Math.Min(limit, ins[n].Order);
            int st;
            switch (kind)
            {
                case PrimitiveKind.Shadow: st = s; while (s < sh.Length && sh[s].Order < limit) s++; Add(kind, st, s - st, default); break;
                case PrimitiveKind.Quad: st = q; while (q < qu.Length && qu[q].Order < limit) q++; Add(kind, st, q - st, default); break;
                case PrimitiveKind.Surface: st = f; while (f < sf.Length && sf[f].Order < limit) f++; Add(kind, st, f - st, default); break;
                case PrimitiveKind.InsetShadow: st = n; while (n < ins.Length && ins[n].Order < limit) n++; Add(kind, st, n - st, default); break;
                case PrimitiveKind.Path: st = a; while (a < pa.Length && pa[a].Order < limit) a++; Add(kind, st, a - st, default); break;
                case PrimitiveKind.Underline: st = u; while (u < un.Length && un[u].Order < limit) u++; Add(kind, st, u - st, default); break;
                case PrimitiveKind.MonochromeSprite:
                {
                    st = m; var tex = mo[m].Tile.TextureId;
                    while (m < mo.Length && mo[m].Order < limit && mo[m].Tile.TextureId == tex) m++;
                    Add(kind, st, m - st, tex); break;
                }
                case PrimitiveKind.PolychromeSprite:
                {
                    st = p; var tex = po[p].Tile.TextureId;
                    while (p < po.Length && po[p].Order < limit && po[p].Tile.TextureId == tex) p++;
                    Add(kind, st, p - st, tex); break;
                }
                default: return batches;   // unreachable: every kind chosen above has a case
            }
        }
    }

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

    static readonly string[] s_kinds = ["shadow", "quad", "underline", "mono", "poly", "surface", "path", "inset_shadow"];
    const WGPUTextureFormat Format = WGPUTextureFormat.RGBA8Unorm;
    const string PrewarmThread = "gpx-wgpu-prewarm";

    /// <summary>The kind a fake pipeline creation was asked for, from its vertex entry point ("vs_quad"); -1 for the coverage pipeline.</summary>
    static int KindOf(WGPURenderPipelineDescriptor* descriptor)
    {
        string entry = descriptor->Vertex.EntryPoint.ToString();
        return entry == "vs_path_cov" ? -1 : Array.IndexOf(s_kinds, entry["vs_".Length..]);
    }

    // R14-WIN: the context created all 8 pipelines of a format on the first frame (387-409 ms of FXC on the R14 VM's D3D12).
    // Each kind is now created alone, on first use; a failure caches nothing and leaves no handle behind.
    static void LazyPipelines() => Prop.ForAll(g => g.List(1, 30, g => (Kind: g.Int(0, WgpuContext.KindCount - 1), Fail: g.Chance(0.2))), requests =>
    {
        var context = new WgpuContext(() => { }, () => { });
        var set = context.PipelinesFor(Format);
        var created = new Dictionary<int, nint>();
        var calls = new int[WgpuContext.KindCount];
        nint next = 0;
        bool fail = false;
        nint Create(nint device, WGPURenderPipelineDescriptor* descriptor)
        {
            int kind = KindOf(descriptor);
            calls[kind]++;
            return fail ? 0 : ++next;
        }
        foreach (var (kind, failNow) in requests)
        {
            fail = failNow;
            bool had = created.TryGetValue(kind, out var known);
            int before = calls[kind];
            if (failNow && !had)
            {
                var error = Assert.Throws<InvalidOperationException>(() => context.Pipeline(set, kind, Create));
                Assert.Equal($"wgpu render pipeline '{s_kinds[kind]}' creation failed", error.Message);
                Assert.Equal(0, (long)set.Handles[kind], $"a failed '{s_kinds[kind]}' was cached");
                continue;
            }
            nint handle = context.Pipeline(set, kind, Create);
            if (had)
            {
                Assert.Equal(known, handle, $"'{s_kinds[kind]}' changed after it was cached");
                Assert.Equal(before, calls[kind], $"a cached '{s_kinds[kind]}' was created again");
            }
            else created[kind] = handle;
            for (int other = 0; other < WgpuContext.KindCount; other++)
                Assert.Equal(created.TryGetValue(other, out var h) ? h : 0, set.Handles[other], $"slot '{s_kinds[other]}' after requesting '{s_kinds[kind]}'");
        }
        Assert.True(ReferenceEquals(set, context.PipelinesFor(Format)), "the format's slots were replaced");
        Assert.Equal(created.Count, (int)next, "pipelines created besides the requested kinds");
    });

    /// <summary>A fake creation that blocks on the prewarm thread's first pipeline until <paramref name="proceed"/> is set.</summary>
    sealed class BlockingCreate(ManualResetEventSlim entered, ManualResetEventSlim proceed, Action<string>? log = null)
    {
        public readonly int[] Calls = new int[WgpuContext.KindCount + 1];   // last: coverage
        public int FirstKind = -2;
        long _next;
        public nint Create(nint device, WGPURenderPipelineDescriptor* descriptor)
        {
            int kind = KindOf(descriptor);
            Interlocked.Increment(ref Calls[kind < 0 ? WgpuContext.KindCount : kind]);
            bool prewarm = Thread.CurrentThread.Name == PrewarmThread;
            if (prewarm && Interlocked.CompareExchange(ref FirstKind, kind, -2) == -2)
            {
                log?.Invoke("begin");
                entered.Set();
                Assert.True(proceed.Wait(10_000), "test never released the blocked creation");
                log?.Invoke("end");
            }
            else log?.Invoke(prewarm ? "prewarm" : "caller");
            return (nint)Interlocked.Increment(ref _next);
        }
    }

    // R14-WIN: a frame that needs a pipeline the prewarm thread is compiling waits for that one and uses it; it never compiles
    // a second copy. Deterministic: the requester is released only after it is seen waiting on the slot (or creating its own).
    static void PrewarmSharesSlot()
    {
        using var entered = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        using var contended = new ManualResetEventSlim();
        var fake = new BlockingCreate(entered, proceed, what => { if (what == "caller") contended.Set(); });
        var context = new WgpuContext(() => { }, () => { });
        context.PipelineWait = _ => contended.Set();
        try
        {
            context.StartPrewarm(Format, fake.Create);
            Assert.True(entered.Wait(10_000), "prewarm did not start");
            int kind = fake.FirstKind;
            Assert.Equal((int)PrimitiveKind.Quad, kind, "prewarm starts with quads");
            var set = context.PipelinesFor(Format);
            nint got = 0;
            var requester = new Thread(() => got = context.Pipeline(set, kind, fake.Create));
            requester.Start();
            Assert.True(contended.Wait(10_000), "the requester neither waited for the slot nor created the pipeline");
            proceed.Set();
            requester.Join();
            context.WaitPrewarm();
            Assert.Equal(1, fake.Calls[kind], "the contended pipeline was created twice");
            Assert.Equal(1L, (long)got, "the requester did not get the pipeline the prewarm created");
            Assert.Equal(1L, (long)set.Handles[kind]);
            for (int k = 0; k <= WgpuContext.KindCount; k++) Assert.Equal(1, fake.Calls[k], $"prewarm created {(k < WgpuContext.KindCount ? s_kinds[k] : "coverage")} {fake.Calls[k]} times");
            context.StartPrewarm(Format, fake.Create);
            context.WaitPrewarm();
            Assert.Equal(WgpuContext.KindCount + 1, fake.Calls.Sum(), "a second prewarm of the same format created pipelines");
        }
        finally { proceed.Set(); context.Release(); }
    }

    // R14-WIN: the last Release while prewarm compiles waits for that one creation, creates nothing after it, and only then tears
    // the context down. Device loss stops prewarm the same way and a lost context starts none.
    static void PrewarmStops()
    {
        foreach (bool lose in new[] { false, true })
        {
            using var entered = new ManualResetEventSlim();
            using var proceed = new ManualResetEventSlim();
            var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var fake = new BlockingCreate(entered, proceed, log.Enqueue);
            var context = new WgpuContext(() => { }, () => log.Enqueue("teardown"));
            context.StartPrewarm(Format, fake.Create);
            Assert.True(entered.Wait(10_000), "prewarm did not start");
            Thread? releaser = null;
            if (lose) context.SimulateDeviceLost();
            else
            {
                releaser = new Thread(context.Release);
                releaser.Start();
                Assert.False(releaser.Join(200), "teardown ran while prewarm was still creating a pipeline");
            }
            proceed.Set();
            releaser?.Join();
            context.WaitPrewarm();
            if (lose)
            {
                context.StartPrewarm(WGPUTextureFormat.BGRA8Unorm, fake.Create);
                context.WaitPrewarm();
                context.Release();
            }
            Assert.Equal("begin,end,teardown", string.Join(",", log), lose ? "device lost during prewarm" : "release during prewarm");
            Assert.Equal(1, fake.Calls.Sum());
        }
    }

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
