using Gpx.Testing;

namespace Gpx.Core.Tests;

// Scene.Capture and Scene.Replay, the scene half of cached-view replay: a captured range replayed into a later scene draws the
// same primitives in the same order.
static class SceneReplayTests
{
    public static void Register(TestRegistry t) => t.Group("scene replay", t =>
    {
        // Capture makes every Order and every path's VertexStart relative to the mark; Replay moves both onto the new scene. Before
        // this test nothing pinned the VertexStart half: a Capture that skipped it still passed every Core test, while a replayed
        // path then drew other triangles.
        t.Test("a sub-range replayed into another scene paints the same primitives, paths on their own triangles, in the same order", () =>
        {
            Prop.ForAll(g => (Seed: g.Int(0, int.MaxValue), Before: g.Int(0, 30), Range: g.Int(1, 40), Prefix: g.Int(0, 30), Reuse: g.Bool()), x =>
            {
                var rng = new Random(x.Seed);
                var source = new Scene();
                Fill(source, rng, x.Before);
                var origin = source.Mark();
                var marks = new List<SceneMark> { origin };
                for (int i = 0; i < x.Range; i++) { Fill(source, rng, 1); marks.Add(source.Mark()); }
                // Reuse: capture into storage that already holds a larger capture of the same frame, as a cached view does.
                var range = source.Capture(origin, x.Reuse ? source.Capture(marks[0]) : null);
                int a = rng.Next(marks.Count), b = rng.Next(marks.Count);
                var (start, end) = (marks[Math.Min(a, b)], marks[Math.Max(a, b)]);
                var target = new Scene();
                Fill(target, rng, x.Prefix);
                var at = target.Mark();
                target.Replay(range, origin, start, end);
                Assert.SequenceEqual(Painted(source, start, end), Painted(target, at, target.Mark()));
            });
        });
    });

    static readonly Bounds All = new(0, 0, 200, 200);

    static void Fill(Scene s, Random rng, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var b = new Bounds(rng.Next(150), rng.Next(150), 1 + rng.Next(40), 1 + rng.Next(40));
            switch (rng.Next(8))
            {
                case 0: s.Insert(new Shadow { Bounds = b, ContentMask = All, BlurRadius = rng.Next(3), Color = Rgba.Black }); break;
                case 1: s.Insert(new Quad { Bounds = b, ContentMask = All, Background = Background.Solid(Rgba.Black) }); break;
                case 2: s.Insert(new Underline { Bounds = b, ContentMask = All, Color = Rgba.Black, Thickness = 1 }); break;
                case 3: s.Insert(new MonochromeSprite { Bounds = b, ContentMask = All, Color = Rgba.Black, Tile = new AtlasTile { TileId = (uint)rng.Next(9) } }); break;
                case 4: s.Insert(new PolychromeSprite { Bounds = b, ContentMask = All, Opacity = 1, Tile = new AtlasTile { TileId = (uint)rng.Next(9) } }); break;
                case 5: s.Insert(new SurfaceSprite { Bounds = b, ContentMask = All, Opacity = 1, SurfaceId = new SurfaceId((ulong)rng.Next(9)) }); break;
                case 6:
                {
                    var tri = new PathVertex[3 * (1 + rng.Next(3))];
                    for (int v = 0; v < tri.Length; v++) tri[v] = new(new(b.Left + rng.Next(40), b.Top + rng.Next(40)), new(0, 1));
                    s.Insert(new PathPrimitive { ContentMask = All, Color = Background.Solid(Rgba.Black) }, tri);
                    break;
                }
                default: s.Insert(new InsetShadow { Bounds = b, ContentMask = All, Color = Rgba.Black, HoleBounds = b }); break;
            }
        }
    }

    // The primitives added between two marks in paint order, Order relative to the first mark, each path as its vertices.
    static List<string> Painted(Scene s, SceneMark from, SceneMark to)
    {
        var all = new List<(uint Order, string What)>();
        void Add<T>(PrimitiveList<T> list, int first, int end, Func<T, uint> order, Func<T, string> what) where T : struct
        {
            for (int i = first; i < end; i++) all.Add((order(list[i]) - from.Order, what(list[i])));
        }
        Add(s.Shadows, from.Shadows, to.Shadows, p => p.Order, p => $"shadow {p.Bounds}");
        Add(s.Quads, from.Quads, to.Quads, p => p.Order, p => $"quad {p.Bounds}");
        Add(s.Underlines, from.Underlines, to.Underlines, p => p.Order, p => $"underline {p.Bounds}");
        Add(s.MonochromeSprites, from.MonochromeSprites, to.MonochromeSprites, p => p.Order, p => $"mono {p.Bounds} {p.Tile.TileId}");
        Add(s.PolychromeSprites, from.PolychromeSprites, to.PolychromeSprites, p => p.Order, p => $"poly {p.Bounds} {p.Tile.TileId}");
        Add(s.Surfaces, from.Surfaces, to.Surfaces, p => p.Order, p => $"surface {p.Bounds} {p.SurfaceId}");
        Add(s.Paths, from.Paths, to.Paths, p => p.Order,
            p => $"path {p.Bounds} {string.Join(' ', s.PathVertices.AsSpan().Slice(p.VertexStart, p.VertexCount).ToArray().Select(v => v.Xy))}");
        Add(s.InsetShadows, from.InsetShadows, to.InsetShadows, p => p.Order, p => $"inset {p.Bounds}");
        all.Sort((x, y) => x.Order.CompareTo(y.Order));
        return all.Select(p => $"{p.Order} {p.What}").ToList();
    }
}
