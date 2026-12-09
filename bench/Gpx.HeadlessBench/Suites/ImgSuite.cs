using System.Runtime.InteropServices;
using Gpx.ComponentKit;
using static Gpx.Ui;

namespace Gpx.HeadlessBench.Suites;

/// <summary>
/// Colour maths in bulk, image elements (cached tiles, and tiles the frame has to downsample and upload), and animated
/// elements driven by the headless clock.
/// </summary>
static class ImgSuite
{
    const int ColorCount = 65_536;
    static readonly Size WindowSize = new(1280, 800);

    public static IEnumerable<Scenario> Scenarios()
    {
        // Hsla to Rgba and back for 65,536 colours.
        yield return new Scenario("img", "color-convert-65536", () =>
        {
            var hsla = new Hsla[ColorCount];
            var rng = new Rng(11);
            for (int i = 0; i < hsla.Length; i++) hsla[i] = new Hsla(rng.Unit(), rng.Unit(), rng.Unit(), rng.Unit());
            var rgba = new Rgba[ColorCount];
            var back = new Hsla[ColorCount];
            return new ScenarioRun
            {
                Step = () =>
                {
                    for (int i = 0; i < hsla.Length; i++) rgba[i] = hsla[i].ToRgba();
                    for (int i = 0; i < rgba.Length; i++) back[i] = rgba[i].ToHsla();
                },
                CanonicalSteps = 1,
                Checksum = () => Fnv64.Of(MemoryMarshal.AsBytes(rgba.AsSpan())) ^ Fnv64.Of(MemoryMarshal.AsBytes(back.AsSpan())) * 31,
            };
        });

        // Hex parse, mix, fade and opacity for 65,536 colour pairs.
        yield return new Scenario("img", "color-blend-65536", () =>
        {
            var hex = new uint[ColorCount];
            var rng = new Rng(12);
            for (int i = 0; i < hex.Length; i++) hex[i] = (uint)rng.Next();
            var mixed = new Rgba[ColorCount];
            var faded = new Hsla[ColorCount];
            return new ScenarioRun
            {
                Step = () =>
                {
                    for (int i = 0; i < hex.Length; i++)
                    {
                        var a = Rgba.FromRgba(hex[i]);
                        var b = Rgba.FromRgb(hex[(i + 1) & (ColorCount - 1)]);
                        float t = (i & 255) / 255f;
                        mixed[i] = KitColor.Fade(KitColor.Mix(a, b, t), t).WithAlpha(a.A);
                        faded[i] = ((Hsla)b).Opacity(t);
                    }
                },
                CanonicalSteps = 1,
                Checksum = () => Fnv64.Of(MemoryMarshal.AsBytes(mixed.AsSpan())) ^ Fnv64.Of(MemoryMarshal.AsBytes(faded.AsSpan())) * 31,
            };
        });

        // Six easing curves at 4,096 points each.
        yield return new Scenario("img", "easing-sweep-6x4096", () =>
        {
            Func<float, float>[] curves = [Easing.Linear, Easing.Quadratic, Easing.EaseInOut, Easing.Heartbeat, Easing.EaseOutQuint(), Easing.Bounce(Easing.EaseInOut)];
            var values = new float[curves.Length * 4096];
            return new ScenarioRun
            {
                Step = () =>
                {
                    int at = 0;
                    foreach (var curve in curves)
                        for (int i = 0; i < 4096; i++) values[at++] = curve(i / 4095f);
                },
                CanonicalSteps = 1,
                Checksum = () => Fnv64.Of(MemoryMarshal.AsBytes(values.AsSpan())),
            };
        });

        // 200 decoded 64x64 images shown at 48x48: after the first frame every tile is in the atlas.
        yield return new Scenario("img", "img-200-cached-full-frame", () =>
        {
            var sources = Sources(200, 64);
            var stage = Stage.Open(WindowSize, (_, _, _) => Gallery(sources));
            Expect.AtLeast(stage.Scene.PolychromeSprites.Count, 200, "image sprites");
            return stage.Run(stage.Refresh, detail: () => AtlasCounters(stage));
        });

        yield return new Scenario("img", "img-200-cached-paint", () =>
        {
            var sources = Sources(200, 64);
            var stage = Stage.Open(WindowSize, (_, _, _) => Gallery(sources));
            Expect.AtLeast(stage.Scene.PolychromeSprites.Count, 200, "image sprites");
            return stage.Run(stage.RefreshPaint, detail: () => AtlasCounters(stage));
        });

        // Four new 1024x1024 images every frame, shown at 512x512: each frame premultiplies and downsamples 4 x 1 MP.
        yield return new Scenario("img", "img-downsample-4x1024-to-512", () =>
        {
            byte[] pixels = Pixels(1024, 1024, opaque: false, seed: 99);
            var stage = Stage.Open(new Size(1100, 1100), (view, _, _) =>
            {
                var root = Div().Flex().FlexWrap().SizeFull();
                for (int i = 0; i < 4; i++)
                    root.Child(Img(ImageSource.Image(new RgbaImage(1024, 1024, pixels), FormattableString.Invariant($"big-{view.Tick}-{i}"))).W(512).H(512));
                return root;
            });
            Expect.AtLeast(stage.Scene.PolychromeSprites.Count, 4, "image sprites");
            return stage.Run(stage.NotifyRoot, detail: () => AtlasCounters(stage));
        });

        // 500 divs with a repeating opacity animation; one step is one 16 ms tick of the headless clock.
        yield return new Scenario("img", "animation-500-tick", () =>
        {
            var animation = new Animation(TimeSpan.FromMilliseconds(900)).Repeat().WithEasing(Easing.EaseInOut);
            var stage = Stage.Open(WindowSize, (_, _, _) =>
            {
                var root = Div().Flex().FlexWrap().SizeFull();
                for (int i = 0; i < 500; i++)
                    root.Child(Div().W(10).H(10).Bg(Sample.Color(i)).WithAnimation(i, animation, static (e, t) => e.Opacity(Math.Clamp(t, 0, 1))));
                return root;
            });
            Expect.AtLeast(stage.Scene.Quads.Count, 500, "animated quads");
            var cx = stage.Cx;
            var tick = TimeSpan.FromMilliseconds(16);
            return stage.Run(() =>
            {
                int before = stage.Draws;
                cx.AdvanceClock(tick);
                // A wave that stops an animation asking for frames would otherwise turn this row into a no-op.
                if (stage.Draws == before) stage.Refresh();
            });
        });
    }

    static string AtlasCounters(Stage stage)
    {
        var atlas = stage.Cx.PlatformWindow(stage.Window).Atlas;
        return $"tiles={atlas.TileCount} builds={atlas.BuildCount}";
    }

    static IIntoElement Gallery(ImageSource[] sources)
    {
        var root = Div().Flex().FlexWrap().SizeFull();
        for (int i = 0; i < sources.Length; i++)
        {
            var image = Img(sources[i]).W(48).H(48);
            if (i % 4 == 1) image.Rounded(6);
            if (i % 4 == 2) image.ObjectFit(ObjectFit.Cover);
            if (i % 4 == 3) image.Opacity(0.8f);
            root.Child(image);
        }
        return root;
    }

    static ImageSource[] Sources(int count, int side)
    {
        var sources = new ImageSource[count];
        for (int i = 0; i < count; i++)
            sources[i] = ImageSource.Image(new RgbaImage(side, side, Pixels(side, side, i % 2 == 0, (ulong)i + 1)), FormattableString.Invariant($"img-{i}"));
        return sources;
    }

    /// <summary>Random RGBA. Translucent images get a third of their pixels opaque and a sixth fully clear, so every
    /// premultiply branch shows up.</summary>
    static byte[] Pixels(int width, int height, bool opaque, ulong seed)
    {
        var pixels = new byte[checked(width * height * 4)];
        var rng = new Rng(seed);
        for (int i = 0; i + 8 <= pixels.Length; i += 8) System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(pixels.AsSpan(i), rng.Next());
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (opaque) { pixels[i] = 255; continue; }
            int pick = pixels[i] % 6;
            if (pick < 2) pixels[i] = 255; else if (pick == 2) pixels[i] = 0;
        }
        return pixels;
    }
}
