using static Gpx.TestShared.H;

namespace Gpx.Wgpu.Tests;

/// <summary>R16-SCROLLGPU: quads under a later opaque quad are not drawn (QuadOcclusion), and a hollow quad (transparent fill,
/// only a border) rasterizes its border bands, not its inside (gpx.wgsl quad_piece). Neither may change a pixel.</summary>
static class OcclusionTests
{
    static Quad Opaque(Bounds b, uint order, float radius = 0, Bounds? mask = null)
    {
        var q = Quad(b, Blue, radius, mask);
        q.Order = order;
        return q;
    }

    static int[] Find(params Quad[] quads)
    {
        var occluded = new int[quads.Length];
        int n = QuadOcclusion.Find(quads, 100, occluded);
        return occluded[..n];
    }

    // Display-free: which quads count as covered.
    public static void Register(TestRegistry t) => t.Group("occlusion", t =>
    {
        t.Test("a later opaque quad covers exactly the quads whose pixel centres it paints at full coverage", () =>
        {
            var full = new Bounds(10, 10, 80, 60);
            Assert.SequenceEqual(new[] { 0 }, Find(Opaque(full, 1), Opaque(full, 2)), "same rectangle, painted later");
            Assert.SequenceEqual(new[] { 1 }, Find(Opaque(full, 2), Opaque(full, 1)), "paint order decides, not the list position");
            var above = Opaque(new Bounds(20, 20, 10, 10), 3);
            Assert.SequenceEqual(new[] { 0 }, Find(Opaque(full, 1), Opaque(full, 2), above), "a quad painted over the occluder stays");
            // Centres of a quad from 10 to 90.4 end at 89.5, inside the occluder's last full-coverage centre 89.5.
            Assert.SequenceEqual(new[] { 0 }, Find(Opaque(new Bounds(10, 10, 80.4f, 60), 1), Opaque(full, 2)));
            // From 10 to 90.6 it reaches the centre 90.5, which the occluder does not paint.
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(new Bounds(10, 10, 80.6f, 60), 1), Opaque(full, 2)));
            // A fractional occluder edge is anti-aliased: the centre 10.5 of an occluder starting at 10.3 has coverage 0.8.
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(full, 1), Opaque(new Bounds(10.3f, 10, 80, 60), 2)));
            // Rounded corners: the quad must stay radius + 0.5 inside the occluder's edges.
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(full, 1), Opaque(full, 2, radius: 4)));
            Assert.SequenceEqual(new[] { 0 }, Find(Opaque(new Bounds(15, 15, 70, 50), 1), Opaque(full, 2, radius: 4)));
        });

        t.Test("only solid fills with alpha 1 occlude, the occluder's mask limits it and the quad's mask counts", () =>
        {
            var full = new Bounds(0, 0, 100, 100);
            var translucent = Opaque(full, 2);
            translucent.Background = Background.Solid(new Rgba(0, 0, 1, 0.99f));
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(full, 1), translucent));
            var gradient = Opaque(full, 2);
            gradient.Background = Background.LinearGradient(90, Blue, Blue);
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(full, 1), gradient), "only solid fills");
            // An occluder clipped to the left half covers a quad inside that half; the mask's right edge is exclusive.
            var left = new Bounds(0, 0, 50, 100);
            Assert.SequenceEqual(new[] { 0 }, Find(Opaque(new Bounds(0, 0, 50, 100), 1), Opaque(full, 2, mask: left)));
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(new Bounds(0, 0, 51, 100), 1), Opaque(full, 2, mask: left)));
            // A wide quad masked to the left half is covered there.
            Assert.SequenceEqual(new[] { 0 }, Find(Opaque(full, 1, mask: left), Opaque(full, 2, mask: left)));
            // Occluders below the minimum area do not count.
            Assert.SequenceEqual(Array.Empty<int>(), Find(Opaque(new Bounds(0, 0, 5, 5), 1), Opaque(new Bounds(0, 0, 8, 8), 2)));
        });

        t.Test("with more opaque quads than occluder slots the largest ones are kept", () =>
        {
            var quads = new List<Quad> { Opaque(new Bounds(0, 0, 200, 200), 0) };
            for (int i = 0; i < QuadOcclusion.MaxOccluders + 4; i++) quads.Add(Opaque(new Bounds(0, 0, 20 + i, 20 + i), (uint)(i + 1)));
            quads.Add(Opaque(new Bounds(0, 0, 300, 300), 100));
            Assert.SequenceEqual(Enumerable.Range(0, quads.Count - 1).ToArray(), Find([.. quads]), "the last, largest quad covers all");
        });
    });

    // On the GPU: rendering with and without these shortcuts must give the same pixels.
    public static void RegisterNative(TestRegistry t) => t.Group("occlusion-pixels", t =>
    {
        t.Test("culled scenes render the same pixels as unculled ones", () =>
        {
            int culled = 0;
            for (int seed = 0; seed < 24; seed++)
            {
                var rng = new Random(seed);
                var scene = NewScene(120, 90, Rgba.White);
                float F(float max) => (float)Math.Round(rng.NextDouble() * max * 4) / 4;   // quarter pixels
                var page = new Bounds(F(20), F(20), 60 + F(40), 40 + F(30));
                for (int i = 0; i < 6; i++)
                {
                    // Under, on the edges of and over the page; some translucent, rounded, bordered or masked.
                    var b = new Bounds(page.Left + F(page.Width) - 10, page.Top + F(page.Height) - 10, 4 + F(40), 4 + F(30));
                    var q = Quad(b, new Rgba((float)rng.NextDouble(), 0.5f, 0.2f, rng.Next(3) == 0 ? 0.5f : 1), radius: rng.Next(3) * 3,
                        border: rng.Next(2), borderColor: Red, mask: rng.Next(3) == 0 ? new Bounds(0, 0, F(120), 90) : null);
                    scene.Insert(q);
                }
                var cover = Quad(page, Green, radius: rng.Next(2) * 4, mask: rng.Next(3) == 0 ? new Bounds(F(30), 0, 120, 90) : null);
                scene.Insert(cover);
                scene.Insert(Quad(page, Green));   // an exact duplicate on top covers the rounded one
                scene.Insert(Quad(new Bounds(page.Left + 2, page.Top + 2, 10, 10), Red, radius: 2));   // drawn over the page
                WR.CullOccludedQuads = false;
                var reference = W(scene, $"occlusion-{seed}-off");
                WR.CullOccludedQuads = true;
                var image = W(scene, $"occlusion-{seed}-on");
                culled += WR.LastCulledQuads;
                AssertSame(reference, image, $"seed {seed}");
            }
            Assert.True(culled > 24, $"the scenes must cull quads ({culled})");
        });

        t.Test("hollow quads render the same pixels as nearly transparent filled ones", () =>
        {
            for (int seed = 0; seed < 24; seed++)
            {
                Scene Build(float fillAlpha)
                {
                    var scene = NewScene(100, 80, Rgba.White);
                    var under = Quad(new Bounds(0, 0, 100, 80), Rgba.White);
                    under.Background = Background.LinearGradient(45, Red, Blue);
                    scene.Insert(under);
                    var r = new Random(2000 + seed);   // the same quads for both fills
                    for (int i = 0; i < 4; i++)
                    {
                        float R(float max) => (float)Math.Round(r.NextDouble() * max * 8) / 8;   // eighth pixels
                        var q = Quad(new Bounds(R(60), R(50), 6 + R(50), 6 + R(40)), new Rgba(0, 1, 0, fillAlpha),
                            mask: r.Next(3) == 0 ? new Bounds(R(50), R(40), 50 + R(50), 40 + R(40)) : null,
                            borderColor: new Rgba(0.1f, 0.2f, 0.9f, r.Next(2) == 0 ? 1 : 0.6f));
                        q.CornerRadii = new Corners(R(10), R(10), R(10), R(10));
                        q.BorderWidths = new Edges(R(4), R(4), R(4), R(4));
                        if (r.Next(3) == 0) q.BorderStyle = BorderStyle.Dashed;
                        scene.Insert(q);
                    }
                    return scene;
                }
                // A fill alpha of 1e-7 rounds to the same 8-bit result but is not hollow, so it draws the whole rectangle.
                var reference = W(Build(1e-7f), $"hollow-{seed}-filled");
                var image = W(Build(0), $"hollow-{seed}-hollow");
                AssertSame(reference, image, $"seed {seed}");
            }
        });
    });

    static void AssertSame(RgbaImage expected, RgbaImage actual, string what)
    {
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
            {
                var e = Px(expected, x, y); var a = Px(actual, x, y);
                if (Math.Abs(e.R - a.R) > 1 || Math.Abs(e.G - a.G) > 1 || Math.Abs(e.B - a.B) > 1 || Math.Abs(e.A - a.A) > 1)
                    throw new AssertionException($"{what}: pixel ({x}, {y}) is {a}, expected {e}");
            }
    }
}
