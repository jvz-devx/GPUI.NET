using Gpx.Headless;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// Display-list work without a window: building a scene of 1,000 interleaved quads, shadows and glyph sprites, merging it into
/// draw batches (Scene.Batches) and copying it (Scene.Clone, which the headless window does on every present). One step repeats
/// the operation 16 times so it lands well above timer resolution. The checksum is the scene hash and the pixels the software
/// raster makes of the scene, as for frame scenarios. It leaves out the batch sequence, so a tree that merges batches keeps the
/// checksum, while one that breaks paint order changes the pixels. The batch count is in the detail only. The clone row takes
/// both halves from the copy, so it shares a checksum with the build row only while Clone copies everything.
/// </summary>
static class SceneSuite
{
    const int Repeats = 16;

    public static IEnumerable<Scenario> Scenarios()
    {
        yield return new Scenario("scene", "build-1000-mixed", () =>
        {
            var world = new World();
            return world.Run(() => { for (int r = 0; r < Repeats; r++) world.Build(1000); });
        });

        yield return new Scenario("scene", "batches-1000-mixed", () =>
        {
            var world = new World();
            world.Build(1000);
            long sink = 0;
            return world.Run(() => { for (int r = 0; r < Repeats; r++) sink += world.CountBatches(); }, () => GC.KeepAlive(sink));
        });

        yield return new Scenario("scene", "clone-1000-mixed", () =>
        {
            var world = new World();
            world.Build(1000);
            Scene? copy = null;
            return world.Run(() => { for (int r = 0; r < Repeats; r++) copy = world.Scene.Clone(); }, output: () => copy);
        });

        yield return new Scenario("scene", "build-batches-10000-mixed", () =>
        {
            var world = new World();
            long sink = 0;
            return world.Run(() => { world.Build(10_000); sink += world.CountBatches(); }, () => GC.KeepAlive(sink));
        });
    }

    sealed class World
    {
        public readonly Scene Scene = new() { ViewportSize = new IntSize(1280, 720), ClearColor = Rgba.White, ScaleFactor = 1 };
        readonly HeadlessAtlas _atlas = new();
        readonly List<AtlasTile> _tiles = new();
        static readonly Bounds Mask = new(0, 0, 1280, 720);
        Scene? _checked;
        ulong _sceneHash, _pixelHash;

        public World() => RasterSuite.GlyphTiles(_atlas, _tiles, 64);

        /// <summary>Clears and refills the scene in paint order: a card (shadow, quad) followed by a short run of glyphs, with
        /// the run length varying so batches differ in size.</summary>
        public void Build(int primitives)
        {
            var scene = Scene;
            scene.Clear();
            int n = 0, card = 0;
            while (n < primitives)
            {
                var bounds = new Bounds(card % 40 * 32f, card / 40 % 22 * 32f, 28, 28);
                scene.Insert(new Shadow { Bounds = bounds, ContentMask = Mask, BlurRadius = 3, CornerRadii = Corners.All(4), Color = new Rgba(0, 0, 0, 0.25f) });
                n++;
                if (n < primitives)
                {
                    scene.Insert(new Quad { Bounds = bounds, ContentMask = Mask, Background = Background.Solid(Sample.Color(card)), CornerRadii = Corners.All(4) });
                    n++;
                }
                int glyphs = 1 + card % 5;
                for (int g = 0; g < glyphs && n < primitives; g++, n++)
                    scene.Insert(new MonochromeSprite
                    {
                        Bounds = new Bounds(bounds.Left + 2 + g * 5, bounds.Top + 8, 7, 12), ContentMask = Mask, Color = Rgba.Black, Tile = _tiles[(card + g) % _tiles.Count],
                    });
                card++;
            }
        }

        public int CountBatches()
        {
            int batches = 0;
            foreach (var batch in Scene.Batches()) batches += batch.Count > 0 ? 1 : 0;
            return batches;
        }

        /// <param name="step">The timed operation.</param>
        /// <param name="keepAlive">Reads the step's result at cleanup, so the step cannot be optimised away.</param>
        /// <param name="output">The scene the step made, when that is not the world's own scene.</param>
        public ScenarioRun Run(Action step, Action? keepAlive = null, Func<Scene?>? output = null) => new()
        {
            Step = step,
            CanonicalSteps = 1,
            Checksum = () =>
            {
                var scene = output is null ? Scene : output() ?? throw new ScenarioShapeException("the step made no scene");
                _checked = scene;
                _sceneHash = SceneHash.Of(scene);
                var image = SoftwareRaster.Render(scene, _atlas);
                var px = Fnv64.New();
                px.Add(image.Width); px.Add(image.Height);
                px.Add(image.Pixels);
                _pixelHash = px.Value;
                var h = Fnv64.New();
                h.Add(_sceneHash);
                h.Add(_pixelHash);
                return h.Value;
            },
            Detail = () => $"batches={CountBatches()} {SceneHash.Counts(Scene)} scene={_sceneHash:x16} px={_pixelHash:x16}",
            Picture = () => _checked is null ? null : SoftwareRaster.Render(_checked, _atlas),
            Cleanup = () => { keepAlive?.Invoke(); GC.KeepAlive(_tiles); },
        };
    }
}
