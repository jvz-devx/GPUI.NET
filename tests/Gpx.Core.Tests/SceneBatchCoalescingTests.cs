namespace Gpx.Core.Tests;

// Painter's-order-preserving batch coalescing (Scene.Finish, BatchCoalescer): fewer batches, byte-identical SoftwareRaster pixels,
// and every pair of primitives that can touch the same pixel (GPU blur margins included) drawn in paint order.
static class SceneBatchCoalescingTests
{
    static readonly Rgba Ink = Rgba.FromRgb(0x202020);
    static readonly Rgba[] Palette = [Rgba.FromRgb(0xe8f0fe), Rgba.FromRgb(0xfde7e9), Rgba.FromRgb(0xe6f4ea), Rgba.FromRgb(0xfef7e0)];

    public static void Register(TestRegistry t) => t.Group("scene batch coalescing", t =>
    {
        t.Test("animation patches match full coalescing on random scenes and recorded card and scroll frames", () =>
        {
            var (monos, polys) = Tiles(new HeadlessAtlas());
            int patched = 0;
            for (int seed = 0; seed < 100; seed++)
                patched += Animate(RandomScene(new Random(seed), monos, polys, 160, seed % 2 == 0));
            Assert.True(patched > 40, $"only {patched} random frames patched");
            using var cards = H.Window(out _, (v, w, c) => Cards(160, 60, 22), 1280, 800);
            using var scroll = H.Window(out _, (v, w, c) => Clipped(-37, 13), 640, 400, scale: 2);
            Assert.True(Animate(cards.Scene()!) > 0);
            Assert.True(Animate(scroll.Scene()!) > 0);
        });

        t.Test("animation damage batches cover every intersecting card and the moved quad in draw order", () =>
        {
            using var cards = H.Window(out _, (v, w, c) => Cards(160, 60, 22), 1280, 800);
            var source = cards.Scene()!;
            var data = source.Capture(default);
            var scene = new Scene { ViewportSize = source.ViewportSize };
            PrimitiveBatch[] clipped = [];
            foreach (int x in new[] { 10, 190, 250 })
            {
                scene.BeginAnimation();
                scene.Replay(data, default, default, source.Mark());
                scene.Insert(new Quad { Bounds = new Bounds(x, 700, 20, 10), ContentMask = new Bounds(0, 0, 1280, 800), Background = Ink });
                var full = DrawOrder(scene);
                foreach (var area in new[] { new IntBounds(0, 0, 80, 20), new IntBounds(x, 700, 10, 10) })
                {
                    int count = scene.DamageBatches(area, ref clipped);
                    Assert.True(count >= 0, "no spatial batch index");
                    var orders = new List<int>();
                    foreach (var batch in clipped.AsSpan(0, count))
                        for (int i = batch.Start; i < batch.Start + batch.Count; i++)
                            orders.Add((int)(batch.Kind == PrimitiveKind.Quad ? scene.Quads[i].Order : scene.MonochromeSprites[i].Order));
                    Assert.True(orders.Count < full.Count / 2);
                    Assert.SequenceEqual(orders.Distinct().Order(), orders);
                    for (int i = 0; i < full.Count; i++)
                    {
                        var p = Pixels(full[i]);
                        if (p.X0 < area.X + area.Width && p.Y0 < area.Y + area.Height && p.X1 > area.X && p.Y1 > area.Y)
                            Assert.True(orders.Contains(i), $"missing {i} in {area}");
                    }
                }
            }
        });

        t.Test("animation glyph upload survives a quad edit but not a glyph edit or a clear", () =>
        {
            using var cards = H.Window(out _, (v, w, c) => Cards(40, 60, 22), 1280, 800);
            var source = cards.Scene()!;
            var data = source.Capture(default);
            var scene = new Scene { ViewportSize = source.ViewportSize };
            long Frame(Rgba tint)
            {
                scene.BeginAnimation();
                scene.Replay(data, default, default, source.Mark());
                scene.Quads.ItemRef(0).Background = tint;
                scene.Finish();
                return scene.GlyphVersion;
            }
            long first = Frame(Rgba.White);
            Assert.True(first != 0, "missing glyph version");
            Assert.Equal(first, Frame(Rgba.Black));
            data.MonochromeSprites[0].Color = Rgba.White;
            Assert.True(first != Frame(Rgba.Black));
            scene.Clear();
            Assert.Equal(0L, scene.GlyphVersion);
        });

        t.Test("500 bordered cards with labels: 1,001 batches become 3 with identical pixels", () =>
        {
            using var cx = H.Window(out _, (v, w, c) => Cards(500, 60, 22), 1280, 800);
            var (before, after) = Pair(cx.Scene()!);
            int was = before.Batches().Count(), now = after.Batches().Count();
            Assert.Equal(1001, was, "bg quad, label, border quad per card in paint order");
            Assert.True(now <= 3, $"coalesced batches: {now}");
            Verify(before, after, cx.PlatformWindow().Atlas);
        });

        t.Test("modal, tooltip and translucent scrim over a card grid stay on top, pixels identical", () =>
        {
            using var cx = H.Window(out _, (v, w, c) => Ui.Div().SizeFull().Bg(Rgba.White)
                .Child(Cards(160, 70, 24))
                .Child(Ui.Div().Absolute().Top(Length.Px(0)).Left(Length.Px(0)).SizeFull().Bg(new Rgba(0, 0, 0, 0.35f)))
                .Child(Ui.Div().Absolute().Top(Length.Px(80)).Left(Length.Px(90)).W(Length.Px(220)).H(Length.Px(120)).Bg(Rgba.White)
                    .Rounded(Length.Px(8)).Border1().BorderColor(Ink).ShadowLg().P(Length.Px(8)).Child("Discard changes?").Child("Cancel"))
                .Child(Ui.Div().Absolute().Top(Length.Px(30)).Left(Length.Px(40)).Bg(new Rgba(0.1f, 0.1f, 0.1f, 0.9f)).P(Length.Px(4))
                    .TextColor(Rgba.White).Child("Tooltip over a label")), 640, 400);
            var (before, after) = Pair(cx.Scene()!);
            int was = before.Batches().Count(), now = after.Batches().Count();
            Assert.True(was > 300 && now < 20, $"batches {was} -> {now}");
            Verify(before, after, cx.PlatformWindow().Atlas);
        });

        t.Test("rows clipped by a scrolled container coalesce without leaking past the clip", () =>
        {
            using var cx = H.Window(out _, (v, w, c) => Clipped(-37, 13), 640, 400, scale: 2);
            var (before, after) = Pair(cx.Scene()!);
            int was = before.Batches().Count(), now = after.Batches().Count();
            Assert.True(now <= 3 && was > 80, $"rows and cards share batches: {was} -> {now}: " +
                string.Join(' ', after.Batches().Select(b => $"{b.Kind}x{b.Count}")));
            Verify(before, after, cx.PlatformWindow().Atlas);
        });

        t.Test("fractional 1.5x layout: siblings that share an edge pixel stay ordered, pixels identical", () =>
        {
            // At 1.5x, rows 18 px tall start at fractional device rows, so each row's background shares a pixel row with the previous
            // row's border: those pairs really overlap and form a chain the coalescer must keep (pixel parity proves it does).
            using var cx = H.Window(out _, (v, w, c) => Clipped(-37.5f, 13.25f), 640, 400, scale: 1.5f);
            var (before, after) = Pair(cx.Scene()!);
            Assert.True(after.Batches().Count() <= before.Batches().Count(), "never more batches than insertion order");
            Verify(before, after, cx.PlatformWindow().Atlas);
        });

        t.Test("randomized overlapping scenes of every kind render byte-identical and keep every overlapping pair in order", () =>
        {
            var atlas = new HeadlessAtlas();
            var (monos, polys) = Tiles(atlas);
            var surfaces = SurfaceImages();
            int scenes = 0, was = 0, now = 0;
            for (int seed = 0; seed < 240; seed++)
            {
                var rng = new Random(seed);
                var source = RandomScene(rng, monos, polys, count: 40 + rng.Next(220), sparse: seed % 3 == 0);
                var (before, after) = Pair(source, minBatches: 0);
                was += before.Batches().Count(); now += after.Batches().Count();
                Verify(before, after, atlas, surfaces, $"seed {seed}");
                scenes++;
            }
            Assert.True(now < was, $"random scenes: {was} -> {now} batches over {scenes} scenes");
            Console.WriteLine($"scene batch coalescing: {scenes} random scenes, {was} -> {now} batches");
        });

        t.Test("shadow blur margins, paths and surfaces keep their place against what they overlap", () =>
        {
            var atlas = new HeadlessAtlas();
            var (monos, _) = Tiles(atlas);
            var s = new Scene { ViewportSize = new IntSize(620, 200) };
            var all = new Bounds(0, 0, 620, 200);
            for (int i = 0; i < 12; i++)
            {
                // Top row: cards 64 px apart, so the next card's shadow reaches this card only through its blur margin (3 x 6 + 2 px).
                // Bottom row: 100 px apart, out of reach, so those cards share batches.
                float x = i < 6 ? 10 + i * 64 : 10 + (i - 6) * 100, y = i < 6 ? 20 : 120;
                s.Insert(new Shadow { Bounds = new Bounds(x, y, 50, 40), BlurRadius = 6, ContentMask = all, Color = new Rgba(0, 0, 0, 0.3f) });
                s.Insert(new Quad { Bounds = new Bounds(x, y, 50, 40), ContentMask = all, Background = Palette[i & 3], BorderColor = Ink, BorderWidths = Edges.All(1) });
                s.Insert(new MonochromeSprite { Bounds = new Bounds(x + 4, y + 10, 8, 10), ContentMask = all, Color = Ink, Tile = monos[i % monos.Length] });
                ReadOnlySpan<PathVertex> tri = [new(new(x + 20, y + 5), new(0, 1)), new(new(x + 45, y + 5), new(0, 1)), new(new(x + 20, y + 35), new(0, 1))];
                s.Insert(new PathPrimitive { ContentMask = all, Color = Background.Solid(new Rgba(0.2f, 0.4f, 0.9f, 0.6f)) }, tri);
                s.Insert(new SurfaceSprite { Bounds = new Bounds(x + 30, y + 25, 16, 12), ContentMask = all, Opacity = 0.8f, SurfaceId = new SurfaceId(1) });
                s.Insert(new Underline { Bounds = new Bounds(x + 2, y + 32, 30, 2), ContentMask = all, Color = Ink, Thickness = 2 });
            }
            var (before, after) = Pair(s, minBatches: 0);
            Verify(before, after, atlas, SurfaceImages());
            var draw = DrawOrder(after);
            int Pos(PrimitiveKind kind, float left, float top) => draw.FindIndex(p => p.Kind == kind && p.Bounds.Left == left && p.Bounds.Top == top);
            for (int i = 1; i < 6; i++)
                Assert.True(Pos(PrimitiveKind.Shadow, 10 + i * 64, 20) > Pos(PrimitiveKind.Quad, 10 + (i - 1) * 64, 20),
                    $"card {i}'s shadow blur reaches card {i - 1}: it must be drawn after that card's quad");
            int was = before.Batches().Count(), now = after.Batches().Count();
            Assert.True(now <= was - 25, $"the bottom row's cards share batches: {was} -> {now}");
        });

        t.Test("sprites from two atlas textures in one layer are grouped by texture", () =>
        {
            var atlas = new HeadlessAtlas();
            var (monos, _) = Tiles(atlas);
            var s = new Scene { ViewportSize = new IntSize(400, 100) };
            var all = new Bounds(0, 0, 400, 100);
            for (int i = 0; i < 40; i++)
            {
                float x = 4 + i * 9;
                s.Insert(new Quad { Bounds = new Bounds(x, 10, 8, 12), ContentMask = all, Background = Palette[i & 3] });
                var tile = monos[i % monos.Length];
                if (i % 2 == 1) tile = tile with { TextureId = new AtlasTextureId(tile.TextureId.Index + 1, AtlasTextureKind.Monochrome) };
                s.Insert(new MonochromeSprite { Bounds = new Bounds(x, 10, 8, 12), ContentMask = all, Color = Ink, Tile = tile });
            }
            var (before, after) = Pair(s, minBatches: 0);
            Assert.Equal(80, before.Batches().Count());
            Assert.Equal(3, after.Batches().Count(), "quads, then one sprite batch per texture");
            Verify(before, after, atlas);
        });

        t.Test("scenes below the batch threshold keep their insertion order and lists untouched", () =>
        {
            var s = new Scene();
            var mask = new Bounds(Point.Zero, new Size(1000, 1000));
            s.Insert(new Quad { Bounds = new Bounds(Point.Zero, new Size(5, 5)), ContentMask = mask });
            ReadOnlySpan<PathVertex> tri = [new(new(10, 20), new(0, 1)), new(new(30, 20), new(0, 1)), new(new(10, 50), new(0, 1))];
            s.Insert(new PathPrimitive { ContentMask = mask }, tri);
            s.Insert(new PathPrimitive { ContentMask = mask }, tri);
            s.Insert(new Quad { Bounds = new Bounds(Point.Zero, new Size(5, 5)), ContentMask = mask, Background = Rgba.Black });
            var forced = s.Clone();
            forced.CoalesceMinBatches = 0;
            Assert.SequenceEqual(new[] { (PrimitiveKind.Quad, 1), (PrimitiveKind.Path, 2), (PrimitiveKind.Quad, 1) }, s.Batches().Select(b => (b.Kind, b.Count)).ToArray());
            Assert.Equal(Rgba.Black, s.Quads[1].Background.Color0, "list order unchanged");
            Assert.Equal(3u, s.Quads[1].Order, "Order unchanged");
            Assert.SequenceEqual(new[] { (PrimitiveKind.Quad, 2), (PrimitiveKind.Path, 2) }, forced.Batches().Select(b => (b.Kind, b.Count)).ToArray());
        });

        t.Test("a scene coalescing cannot help skips the search on similar frames and retries after 60", () =>
        {
            var s = new Scene { ViewportSize = new IntSize(300, 200) };
            var all = new Bounds(0, 0, 300, 200);
            void Stack(int count)
            {
                // Each quad covers the previous underline and each underline its quad: one chain, nothing to coalesce.
                s.Clear();
                for (int i = 0; i < count; i++)
                {
                    s.Insert(new Quad { Bounds = new Bounds(10 + i % 3, 10, 80, 30), ContentMask = all, Background = Palette[i & 3] });
                    s.Insert(new Underline { Bounds = new Bounds(12 + i % 5, 20, 60, 2), ContentMask = all, Color = Ink, Thickness = 1 });
                }
            }
            Stack(100);
            Assert.Equal(200, s.Batches().Count(), "a chain keeps its insertion order");
            var co = s.Coalescer!;
            Assert.False(co.LastSkipped, "the first frame searches");
            for (int frame = 1; frame <= 60; frame++)
            {
                Stack(100 + frame % 3);
                Assert.Equal(2 * (100 + frame % 3), s.Batches().Count());
                Assert.True(co.LastSkipped, $"similar frame {frame} skips the search");
            }
            Stack(100);
            s.Batches().Count();
            Assert.False(co.LastSkipped, "the search runs again after 60 skipped frames");
            s.Clear();
            for (int i = 0; i < 150; i++)
            {
                // A different scene (150 separate quads with an underline each) searches at once and coalesces.
                float x = i % 15 * 20, y = i / 15 * 20;
                s.Insert(new Quad { Bounds = new Bounds(x, y, 18, 18), ContentMask = all, Background = Palette[i & 3] });
                s.Insert(new Underline { Bounds = new Bounds(x + 2, y + 14, 12, 2), ContentMask = all, Color = Ink, Thickness = 1 });
            }
            Assert.Equal(2, s.Batches().Count(), "quads, then underlines");
            Assert.False(co.LastSkipped);
        });

        t.Test("Insert, Replay and Clone after Finish keep painter's order", () =>
        {
            using var cx = H.Window(out _, (v, w, c) => Cards(120, 60, 22), 640, 400);
            var atlas = cx.PlatformWindow().Atlas;
            var (before, after) = Pair(cx.Scene()!);
            Assert.True(after.Batches().Count() <= 3, "coalesced");
            // A translucent quad over everything painted after the scene was finished stays on top in both.
            var overlay = new Quad { Bounds = new Bounds(10.5f, 10.5f, 300, 120), ContentMask = new Bounds(0, 0, 640, 400), Background = new Rgba(1, 0, 0, 0.4f) };
            before.Insert(overlay); after.Insert(overlay);
            var label = after.MonochromeSprites[0];
            label.Bounds = label.Bounds.Offset(new Point(12, 40));
            before.Insert(label); after.Insert(label);
            Verify(before, after, atlas);
            var clone = after.Clone();
            Assert.SequenceEqual(Raster(after, atlas), Raster(clone, atlas), "a clone of a finished scene draws the same pixels");
            Assert.Equal(after.Batches().Count(), clone.Batches().Count());
        });

        t.Test("steady-state Finish and batch walk allocate nothing", () =>
        {
            using var cx = H.Window(out _, (v, w, c) => Cards(500, 60, 22), 1280, 800);
            var (source, _) = Pair(cx.Scene()!);
            var sequence = new List<(PrimitiveKind Kind, int Index)>();
            foreach (var b in source.Batches()) for (int i = b.Start; i < b.Start + b.Count; i++) sequence.Add((b.Kind, i));
            var scene = new Scene { ViewportSize = source.ViewportSize };
            int batches = 0;
            for (int warm = 0; warm < 3; warm++) batches = Frame(scene, source, sequence);
            Assert.True(batches <= 3, $"coalesced batches: {batches}");
            // Read without Alloc's no-GC region, loaded full-suite runs counted 6,768 to 7,936 B here in 17 of 90 runs (the runtime
            // over-count described on Alloc).
            Action frames = () => { for (int frame = 0; frame < 20; frame++) batches += Frame(scene, source, sequence); };
            frames();
            Assert.Equal(0L, Alloc.Measure(frames), "bytes allocated by 20 frames of Clear, Insert, Finish and batch walk");

            // The public walk shares one enumerator per scene; a walk started inside another, or a sequence enumerated again after
            // its first walk handed the enumerator back, still sees every batch.
            var held = scene.Batches();
            var once = held.ToList();
            Assert.Equal(once.Count, held.Count());
            int outer = 0, inner = 0;
            foreach (var b in scene.Batches())
            {
                outer++;
                foreach (var c in held) inner++;
            }
            Assert.Equal(once.Count, outer);
            Assert.Equal(once.Count * once.Count, inner);
            Assert.True(held.SequenceEqual(once), "a held sequence repeats the same batches");
        });

        t.Test("pixel footprint: NaN geometry overlaps everything; an empty clip keeps its rounded-out pixel", () =>
        {
            var nan = PixelRect.Of(new Bounds(float.NaN, 0, 10, 10), new Bounds(0, 0, 100, 100));
            Assert.True(nan.Overlaps(new PixelRect(500, 500, 501, 501)), "NaN bounds act as a barrier");
            var degenerate = PixelRect.Of(new Bounds(10.5f, 0, 2, 4), new Bounds(0, 0, 10.25f, 4));
            Assert.True(degenerate.Overlaps(new PixelRect(10, 0, 11, 1)), "SoftwareRaster rounds an empty fractional clip out to pixel 10");
            Assert.True(PixelRect.Of(new Bounds(0, 0, 10, 10), new Bounds(10, 0, 5, 10)).IsEmpty, "integral edge contact writes no pixel");
            var shadow = ShadowAccess.Footprint(new Shadow { Bounds = new Bounds(20, 20, 10, 10), BlurRadius = 4, ContentMask = new Bounds(0, 0, 100, 100) });
            Assert.Equal(new PixelRect(6, 6, 44, 44), shadow, "drop shadow: bounds + 3 x blur + 2 px");
        });

        t.Test("a clip that starts left of the viewport keeps the edge column SoftwareRaster fills, pixels identical", () =>
        {
            // SoftwareRaster reads the clipped right edge back as left + (right - left), which in float32 rounds above 508 here.
            var mask = new Bounds(-1000.3f, 0, 1e6f, 64);
            var wide = new Bounds(-1362.3274f, 0, 1870.3274f, 40);
            Assert.Equal(508f, wide.Right, "the quad's own right edge is exactly 508");
            Assert.Equal(509, PixelRect.Of(wide, mask).X1, "footprint includes column 508");
            var s = new Scene { ViewportSize = new IntSize(700, 64), ClearColor = Rgba.White };
            s.Insert(new Underline { Bounds = new Bounds(508, 10, 4, 20), ContentMask = mask, Color = new Rgba(0, 0, 1, 1), Thickness = 20 });
            s.Insert(new Quad { Bounds = wide, ContentMask = mask, Background = new Rgba(1, 0, 0, 0.5f) });
            for (int i = 0; i < 20; i++)
            {
                s.Insert(new Quad { Bounds = new Bounds(520 + i * 8, 44, 6, 6), ContentMask = mask, Background = Palette[i & 3] });
                s.Insert(new Underline { Bounds = new Bounds(520 + i * 8, 48, 6, 1), ContentMask = mask, Color = Ink, Thickness = 1 });
            }
            var (before, after) = Pair(s, minBatches: 0);
            Assert.True(after.Batches().Count() < before.Batches().Count(), "coalescing runs");
            Verify(before, after, new HeadlessAtlas());
        });

        t.Test("the work budget counts grid inserts: hundreds of full-viewport layers decline, a few still coalesce", () =>
        {
            var view = new Bounds(0, 0, 3840, 2160);
            Scene Layers(int large)
            {
                var s = new Scene { ViewportSize = new IntSize(3840, 2160) };
                for (int i = 0; i < 2000; i++)
                {
                    float x = i % 64 * 60, y = i / 64 * 40;
                    s.Insert(new Quad { Bounds = new Bounds(x, y, 56, 36), ContentMask = view, Background = Palette[i & 3] });
                    s.Insert(new Underline { Bounds = new Bounds(x + 4, y + 30, 40, 2), ContentMask = view, Color = Ink, Thickness = 1 });
                }
                for (int i = 0; i < large; i++)
                    if ((i & 1) == 0) s.Insert(new Quad { Bounds = view, ContentMask = view, Background = new Rgba(0, 0, 0, 0.05f) });
                    else s.Insert(new Underline { Bounds = view, ContentMask = view, Color = new Rgba(1, 1, 1, 0.05f), Thickness = 1 });
                return s;
            }
            var heavy = Layers(200);
            heavy.Batches().Count();
            var co = heavy.Coalescer!;
            Assert.Equal(co.LastRuns, co.LastBatches, $"200 full-viewport layers keep insertion order (work {co.LastWork})");
            Assert.Equal(0, co.LastMaxLayer, "the search stopped on its budget before assigning every layer");
            var light = Layers(10);
            int batches = light.Batches().Count();
            Assert.True(batches <= 12, $"10 full-viewport layers still coalesce: {light.Coalescer!.LastRuns} -> {batches} batches");
        });
    });

    // Reused by Frame so the measured frames allocate nothing; only the allocation test calls Frame.
    static PrimitiveBatch[] s_frameBatches = new PrimitiveBatch[64];

    // Paints a frame like the window does (Clear, Insert in paint order), settles it and walks its batches without allocating.
    static int Frame(Scene scene, Scene source, List<(PrimitiveKind Kind, int Index)> sequence)
    {
        scene.Clear();
        foreach (var (kind, i) in sequence)
        {
            switch (kind)
            {
                case PrimitiveKind.Shadow: scene.Insert(source.Shadows[i]); break;
                case PrimitiveKind.Quad: scene.Insert(source.Quads[i]); break;
                case PrimitiveKind.Underline: scene.Insert(source.Underlines[i]); break;
                case PrimitiveKind.MonochromeSprite: scene.Insert(source.MonochromeSprites[i]); break;
                case PrimitiveKind.PolychromeSprite: scene.Insert(source.PolychromeSprites[i]); break;
                case PrimitiveKind.Surface: scene.Insert(source.Surfaces[i]); break;
                case PrimitiveKind.InsetShadow: scene.Insert(source.InsetShadows[i]); break;
                case PrimitiveKind.Path:
                    var p = source.Paths[i];
                    scene.Insert(p, source.PathVertices.AsSpan().Slice(p.VertexStart, p.VertexCount));
                    break;
            }
        }
        scene.Finish();   // before the spans: coalescing can swap the lists
        int batches = scene.CollectBatches<MonochromeSprite, MonochromeAccess, PolychromeSprite, PolychromeAccess>(
            scene.MonochromeSprites.AsSpan(), scene.PolychromeSprites.AsSpan(), ref s_frameBatches), walked = 0;
        foreach (var b in scene.Batches()) walked++;   // the public walk SoftwareRaster uses
        Assert.Equal(batches, walked);
        return batches;
    }

    static Div Cards(int count, float w, float h)
    {
        var root = Ui.Div().Flex().FlexWrap().SizeFull().Bg(Rgba.White).TextSize(Length.Px(11));
        for (int i = 0; i < count; i++)
            root.Child(Ui.Div().W(Length.Px(w)).H(Length.Px(h)).Bg(Palette[i & 3]).Rounded(Length.Px(4)).Border1().BorderColor(Ink).Child($"Item {i}"));
        return root;
    }

    // 60 bordered rows in a clipped container scrolled by offset, next to a block of cards. 11 px text fits inside an 18 px row.
    static Div Clipped(float offset, float padding)
    {
        var list = Ui.Div().Id("rows").OverflowHidden().W(Length.Px(300)).H(Length.Px(180)).Bg(Rgba.White).TextSize(Length.Px(11)).Child(
            Ui.Div().Top(Length.Px(offset)).Children(Enumerable.Range(0, 60).Select(i =>
                (IIntoElement)Ui.Div().H(Length.Px(18)).Bg(Palette[i & 3]).Border1().BorderColor(Ink).Child($"Row {i} with some text"))));
        return Ui.Div().SizeFull().P(Length.Px(padding)).Child(list).Child(Cards(40, 50, 20));
    }

    static int Animate(Scene source)
    {
        var scene = new Scene { ViewportSize = source.ViewportSize };
        var data = source.Capture(default);
        int patched = 0;
        // Change style, move across cell boundaries and overlaps, then change two footprints at once.
        int frame = 0;
        foreach (int dx in new[] { 0, 0, 1, 33, -10, 0, 85 })
        {
            scene.BeginAnimation();
            scene.Replay(data, default, default, source.Mark());
            if (scene.Quads.Count == 0) break;
            ref var q = ref scene.Quads.ItemRef(0);
            q.Background = Palette[frame++ & 3];
            q.Bounds = q.Bounds.Offset(new Point(dx, 0));
            if (dx == 85 && scene.Quads.Count > 1) scene.Quads.ItemRef(1).Bounds = q.Bounds;
            var full = scene.Clone();
            Assert.SequenceEqual(full.Batches(), scene.Batches());
            Assert.SequenceEqual(DrawOrder(full), DrawOrder(scene));
            Assert.SequenceEqual(full.Quads.AsSpan().ToArray(), scene.Quads.AsSpan().ToArray());
            Assert.SequenceEqual(full.MonochromeSprites.AsSpan().ToArray(), scene.MonochromeSprites.AsSpan().ToArray());
            if (scene.Patched > 0)
            {
                Assert.Equal(0, scene.Coalesced);
                Assert.Equal(full.Coalescer!.LastMaxLayer, scene.Coalescer!.LastMaxLayer);
                patched++;
            }
        }
        return patched;
    }

    // The same scene twice: insertion order (coalescing off) and coalesced.
    static (Scene Before, Scene After) Pair(Scene source, int minBatches = Scene.DefaultCoalesceMinBatches)
    {
        var before = source.Clone();
        before.CoalesceMinBatches = int.MaxValue;
        var after = source.Clone();
        after.CoalesceMinBatches = minBatches;
        return (before, after);
    }

    static byte[] Raster(Scene s, HeadlessAtlas atlas, IReadOnlyDictionary<SurfaceId, SoftwareRaster.SurfaceImage>? surfaces = null) =>
        SoftwareRaster.Render(s, atlas, surfaces).Pixels;

    // Byte-identical pixels, Order sorted per kind, and every overlapping pair drawn in paint order.
    static void Verify(Scene before, Scene after, HeadlessAtlas atlas, IReadOnlyDictionary<SurfaceId, SoftwareRaster.SurfaceImage>? surfaces = null, string what = "")
    {
        var a = Raster(before, atlas, surfaces);
        var b = Raster(after, atlas, surfaces);
        int diff = 0;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) diff++;
        Assert.Equal(0, diff, $"{what}: bytes that differ from the insertion-order render");
        Assert.Equal(before.PrimitiveCount, after.PrimitiveCount, what);
        AssertSorted(after.Shadows.AsSpan(), p => p.Order, what); AssertSorted(after.Quads.AsSpan(), p => p.Order, what);
        AssertSorted(after.Underlines.AsSpan(), p => p.Order, what); AssertSorted(after.MonochromeSprites.AsSpan(), p => p.Order, what);
        AssertSorted(after.PolychromeSprites.AsSpan(), p => p.Order, what); AssertSorted(after.Surfaces.AsSpan(), p => p.Order, what);
        AssertSorted(after.Paths.AsSpan(), p => p.Order, what); AssertSorted(after.InsetShadows.AsSpan(), p => p.Order, what);

        var paint = DrawOrder(before);
        var draw = DrawOrder(after);
        Assert.Equal(paint.Count, draw.Count, $"{what}: every primitive is drawn once");
        var slots = new Dictionary<Prim, Queue<int>>();
        for (int i = 0; i < paint.Count; i++)
        {
            if (!slots.TryGetValue(paint[i], out var q)) slots[paint[i]] = q = new();
            q.Enqueue(i);
        }
        var drawPos = new int[paint.Count];
        for (int d = 0; d < draw.Count; d++)
        {
            Assert.True(slots.TryGetValue(draw[d], out var q) && q.Count > 0, $"{what}: drawn primitive {draw[d]} was painted");
            drawPos[q!.Dequeue()] = d;
        }
        var px = paint.Select(Pixels).ToArray();
        for (int i = 0; i < paint.Count; i++)
            for (int j = i + 1; j < paint.Count; j++)
                if (Overlap(px[i], px[j]) && drawPos[i] > drawPos[j])
                    throw new AssertionException($"{what}: {paint[j]} (painted {j}) is drawn before {paint[i]} (painted {i}) although they overlap");
    }

    delegate uint OrderOf<T>(T item);
    static void AssertSorted<T>(ReadOnlySpan<T> items, OrderOf<T> order, string what)
    {
        for (int i = 1; i < items.Length; i++)
            if (order(items[i - 1]) >= order(items[i])) throw new AssertionException($"{what}: {typeof(T).Name} list not sorted by Order at {i}");
    }

    readonly record struct Prim(PrimitiveKind Kind, Bounds Bounds, Bounds Mask, Rgba Color, Rgba Extra, float Blur, AtlasTextureId Texture);

    // Primitives in the order the batches draw them (insertion order when coalescing is off).
    static List<Prim> DrawOrder(Scene s)
    {
        var list = new List<Prim>();
        foreach (var b in s.Batches())
            for (int i = b.Start; i < b.Start + b.Count; i++)
                list.Add(b.Kind switch
                {
                    PrimitiveKind.Shadow => new(b.Kind, s.Shadows[i].Bounds, s.Shadows[i].ContentMask, s.Shadows[i].Color, default, s.Shadows[i].BlurRadius, default),
                    PrimitiveKind.Quad => new(b.Kind, s.Quads[i].Bounds, s.Quads[i].ContentMask, s.Quads[i].Background.Color0, s.Quads[i].BorderColor, 0, default),
                    PrimitiveKind.Underline => new(b.Kind, s.Underlines[i].Bounds, s.Underlines[i].ContentMask, s.Underlines[i].Color, default, 0, default),
                    PrimitiveKind.MonochromeSprite => new(b.Kind, s.MonochromeSprites[i].Bounds, s.MonochromeSprites[i].ContentMask, s.MonochromeSprites[i].Color, default, 0, s.MonochromeSprites[i].Tile.TextureId),
                    PrimitiveKind.PolychromeSprite => new(b.Kind, s.PolychromeSprites[i].Bounds, s.PolychromeSprites[i].ContentMask, default, default, s.PolychromeSprites[i].Opacity, s.PolychromeSprites[i].Tile.TextureId),
                    PrimitiveKind.Surface => new(b.Kind, s.Surfaces[i].Bounds, s.Surfaces[i].ContentMask, default, default, s.Surfaces[i].Opacity, default),
                    PrimitiveKind.Path => new(b.Kind, s.Paths[i].Bounds, s.Paths[i].ContentMask, s.Paths[i].Color.Color0, default, 0, default),
                    _ => new(b.Kind, s.InsetShadows[i].Bounds, s.InsetShadows[i].ContentMask, s.InsetShadows[i].Color, default, s.InsetShadows[i].BlurRadius, default),
                });
        return list;
    }

    // Independent model of the pixels any renderer may write: SoftwareRaster's floor/ceil of bounds ∩ mask; drop shadows also cover
    // the GPU blur quad (bounds + 1.5 x blur + 1 px), widened here to 3 x blur + 2 px like the coalescer.
    static (double X0, double Y0, double X1, double Y1) Pixels(Prim p)
    {
        double l = p.Bounds.Left, t = p.Bounds.Top, r = p.Bounds.Right, b = p.Bounds.Bottom;
        if (p.Kind == PrimitiveKind.Shadow) { double m = 3 * Math.Max(p.Blur, 0) + 2; l -= m; t -= m; r += m; b += m; }
        l = Math.Max(l, p.Mask.Left); t = Math.Max(t, p.Mask.Top); r = Math.Min(r, p.Mask.Right); b = Math.Min(b, p.Mask.Bottom);
        if (r <= l || b <= t) return (0, 0, 0, 0);
        return (Math.Floor(l), Math.Floor(t), Math.Ceiling(r), Math.Ceiling(b));
    }

    static bool Overlap((double X0, double Y0, double X1, double Y1) a, (double X0, double Y0, double X1, double Y1) b) =>
        a.X0 < b.X1 && b.X0 < a.X1 && a.Y0 < b.Y1 && b.Y0 < a.Y1;

    // Glyph-like coverage tiles and translucent image tiles in a headless atlas.
    static (AtlasTile[] Monos, AtlasTile[] Polys) Tiles(HeadlessAtlas atlas)
    {
        var rng = new Random(7);
        var monos = new AtlasTile[12];
        for (int i = 0; i < monos.Length; i++)
        {
            int w = 4 + rng.Next(9), h = 6 + rng.Next(9);
            var px = new byte[w * h];
            rng.NextBytes(px);
            var key = new AtlasKey(AtlasTextureKind.Monochrome, new RenderGlyphParams(new FontId(9), new GlyphId((uint)i + 1), 12, 0, 0, 1, false));
            monos[i] = atlas.GetOrInsertWith(key, () => (new IntSize(w, h), px)) ?? throw new AssertionException("mono tile");
        }
        var polys = new AtlasTile[4];
        for (int i = 0; i < polys.Length; i++)
        {
            int w = 6 + rng.Next(10), h = 6 + rng.Next(10);
            var px = new byte[w * h * 4];
            for (int p = 0; p < w * h; p++)
            {
                byte a = (byte)rng.Next(256);
                px[p * 4] = (byte)(rng.Next(256) * a / 255); px[p * 4 + 1] = (byte)(rng.Next(256) * a / 255); px[p * 4 + 2] = (byte)(rng.Next(256) * a / 255); px[p * 4 + 3] = a;
            }
            polys[i] = atlas.GetOrInsertWith(AtlasKey.ForImage(0xC0A1E5CE00UL + (ulong)i), () => (new IntSize(w, h), px)) ?? throw new AssertionException("poly tile");
        }
        return (monos, polys);
    }

    static Dictionary<SurfaceId, SoftwareRaster.SurfaceImage> SurfaceImages()
    {
        var px = new byte[8 * 8 * 4];
        for (int i = 0; i < 64; i++) { px[i * 4] = (byte)(i * 4); px[i * 4 + 1] = 200; px[i * 4 + 2] = (byte)(255 - i * 4); px[i * 4 + 3] = (byte)(128 + i); }
        return new() { [new SurfaceId(1)] = new SoftwareRaster.SurfaceImage(1, new IntSize(8, 8), px) };
    }

    // Every primitive kind with translucent colors, fractional and clipped geometry. Sparse scenes place small primitives on a grid
    // (many coalescible runs); dense ones pile them into a small area (mostly ordered).
    static Scene RandomScene(Random rng, AtlasTile[] monos, AtlasTile[] polys, int count, bool sparse)
    {
        var s = new Scene { ViewportSize = new IntSize(160, 120), ClearColor = Rgba.White };
        var all = new Bounds(0, 0, 160, 120);
        float F(float max) => rng.Next(4) == 0 ? (float)(rng.NextDouble() * max) : rng.Next((int)max) + rng.Next(4) * 0.25f;
        Rgba C() => new((float)rng.NextDouble(), (float)rng.NextDouble(), (float)rng.NextDouble(), rng.Next(3) switch { 0 => 1f, 1 => 0.5f, _ => (float)rng.NextDouble() });
        for (int i = 0; i < count; i++)
        {
            Bounds b;
            if (sparse) { int cell = rng.Next(16 * 10); b = new Bounds(cell % 16 * 10 + F(2), cell / 16 * 12 + F(2), 1 + F(9), 1 + F(10)); }
            else b = new Bounds(F(150) - 10, F(110) - 10, 1 + F(rng.Next(6) == 0 ? 120 : 30), 1 + F(rng.Next(6) == 0 ? 90 : 24));
            var mask = rng.Next(5) == 0 ? new Bounds(F(100), F(80), 10 + F(90), 10 + F(70)) : all;
            switch (rng.Next(10))
            {
                case 0:
                    s.Insert(new Shadow { Bounds = b, BlurRadius = rng.Next(3) == 0 ? 0 : F(8), CornerRadii = Corners.All(F(4)), ContentMask = mask, Color = C() });
                    break;
                case 1:
                    s.Insert(new InsetShadow { Bounds = b, BlurRadius = F(4), ContentMask = mask, Color = C(), HoleBounds = b.Inset(Edges.All(1 + F(3))), CornerRadii = Corners.All(F(3)) });
                    break;
                case 2:
                    s.Insert(new Underline { Bounds = b with { Size = b.Size with { Height = 1 + F(4) } }, ContentMask = mask, Color = C(), Thickness = 1 + F(2), Wavy = (uint)rng.Next(2) });
                    break;
                case 3:
                case 4:
                {
                    var tile = monos[rng.Next(monos.Length)];
                    if (rng.Next(3) == 0) tile = tile with { TextureId = new AtlasTextureId(tile.TextureId.Index + 1, AtlasTextureKind.Monochrome) };
                    s.Insert(new MonochromeSprite { Bounds = b, ContentMask = mask, Color = C(), Tile = tile });
                    break;
                }
                case 5:
                    s.Insert(new PolychromeSprite { Bounds = b, ContentMask = mask, Opacity = rng.Next(2) == 0 ? 1 : (float)rng.NextDouble(), CornerRadii = Corners.All(F(3)), Tile = polys[rng.Next(polys.Length)], Grayscale = (uint)rng.Next(2) });
                    break;
                case 6:
                {
                    ReadOnlySpan<PathVertex> tri = [new(new(b.Left, b.Top), new(0, 1)), new(new(b.Right, b.Top + F(b.Height + 1)), new(0, 1)), new(new(b.Left + F(b.Width + 1), b.Bottom), new(0, 1))];
                    s.Insert(new PathPrimitive { ContentMask = mask, Color = rng.Next(3) == 0 ? Background.LinearGradient(F(360), C(), C()) : Background.Solid(C()) }, tri);
                    break;
                }
                case 7:
                    s.Insert(new SurfaceSprite { Bounds = b, ContentMask = mask, Opacity = (float)rng.NextDouble(), CornerRadii = Corners.All(F(3)), SurfaceId = new SurfaceId(1) });
                    break;
                default:
                    s.Insert(new Quad
                    {
                        Bounds = b, ContentMask = mask, CornerRadii = Corners.All(F(5)), BorderColor = rng.Next(2) == 0 ? C() : Rgba.Transparent,
                        BorderWidths = Edges.All(rng.Next(3) == 0 ? 1 + F(2) : 0), BorderStyle = (BorderStyle)rng.Next(2),
                        Background = rng.Next(4) switch { 0 => Background.LinearGradient(F(360), C(), C()), 1 => Background.Checkerboard(C(), 1 + F(3)), _ => Background.Solid(C()) },
                    });
                    break;
            }
        }
        return s;
    }
}
