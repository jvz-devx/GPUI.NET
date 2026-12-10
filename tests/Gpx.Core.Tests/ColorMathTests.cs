using Gpx.Testing;

namespace Gpx.Core.Tests;

// Rgba and Hsla convert, compare and hash on hot paths (every style resolve compares colors). Hsla.ToRgba computes its three
// channels side by side in one vector and both types compare their four floats in one vector; these tests pin every result to the
// scalar formulas and to the members a record struct generates, bit for bit.
static class ColorMathTests
{
    // The conversions as they were written before they were vectorized or inlined.
    static (float R, float G, float B, float A) ReferenceRgba(float h, float s, float l, float a)
    {
        if (s <= 0) return (l, l, l, a);
        float q = l < 0.5f ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        return (Hue(p, q, h + 1f / 3), Hue(p, q, h), Hue(p, q, h - 1f / 3), a);
        static float Hue(float p, float q, float t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1f / 6) return p + (q - p) * 6 * t;
            if (t < 0.5f) return q;
            if (t < 2f / 3) return p + (q - p) * (2f / 3 - t) * 6;
            return p;
        }
    }

    static (float H, float S, float L, float A) ReferenceHsla(float r, float g, float b, float a)
    {
        float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b));
        float l = (max + min) / 2, h = 0, s = 0, d = max - min;
        if (d > 1e-6f)
        {
            s = l > 0.5f ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }
        return (h, s, l, a);
    }

    // What a record struct of four floats generates for Equals, == and GetHashCode.
    readonly record struct Generated(float First, float Second, float Third, float Fourth);

    static readonly float OtherNaN = BitConverter.Int32BitsToSingle(0x7FC00001);
    static readonly float[] Special =
    [
        0f, -0f, 1f, -1f, 0.5f, 1f / 6, 1f / 3, 2f / 3, 5f / 6, MathF.BitDecrement(1f / 6), MathF.BitIncrement(1f / 6),
        MathF.BitDecrement(0.5f), MathF.BitIncrement(0.5f), MathF.BitDecrement(2f / 3), MathF.BitIncrement(2f / 3),
        MathF.BitDecrement(1f), MathF.BitIncrement(1f), 1e-7f, -1e-7f, 1e-6f, 2e-6f, -0.25f, 1.5f, 2f, 7.25f, float.Epsilon,
        float.MaxValue, float.MinValue, float.PositiveInfinity, float.NegativeInfinity, float.NaN, OtherNaN,
    ];

    // The same bits, or NaN on both sides: which NaN an operation returns is not something the scalar formula pins either.
    static bool Same(float expected, float actual) =>
        BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual) || (float.IsNaN(expected) && float.IsNaN(actual));

    static int CheckRgba(float h, float s, float l, float a)
    {
        var expected = ReferenceRgba(h, s, l, a);
        var actual = new Hsla(h, s, l, a).ToRgba();
        if (Same(expected.R, actual.R) && Same(expected.G, actual.G) && Same(expected.B, actual.B) && Same(expected.A, actual.A)) return 1;
        throw new AssertionException($"Hsla({h:R}, {s:R}, {l:R}, {a:R}).ToRgba() is {actual}, the scalar formula gives {expected}");
    }

    static int CheckHsla(float r, float g, float b, float a)
    {
        var expected = ReferenceHsla(r, g, b, a);
        var actual = new Rgba(r, g, b, a).ToHsla();
        if (Same(expected.H, actual.H) && Same(expected.S, actual.S) && Same(expected.L, actual.L) && Same(expected.A, actual.A)) return 1;
        throw new AssertionException($"Rgba({r:R}, {g:R}, {b:R}, {a:R}).ToHsla() is {actual}, the scalar formula gives {expected}");
    }

    public static void Register(TestRegistry tests) => tests.Group("color math", group =>
    {
        group.Test("Hsla.ToRgba gives the bits of the scalar formula on a dense grid, at every sector edge and outside 0..1", () =>
        {
            int checkedCount = 0;
            // 1,025 hues (every sector edge that is a multiple of 1/1024, and the wrap at 0 and 1) by 33 saturations by 33 lightnesses.
            for (int hue = 0; hue <= 1024; hue++)
                for (int saturation = 0; saturation <= 32; saturation++)
                    for (int lightness = 0; lightness <= 32; lightness++)
                        checkedCount += CheckRgba(hue / 1024f, saturation / 32f, lightness / 32f, 1f);
            // Hues in sixths, twelfths and 360ths with their neighbouring floats: the comparisons that pick a sector.
            foreach (int steps in (int[])[6, 12, 360])
                for (int step = -steps; step <= 2 * steps; step++)
                {
                    float hue = step / (float)steps;
                    foreach (float near in (float[])[MathF.BitDecrement(hue), hue, MathF.BitIncrement(hue)])
                        foreach (float saturation in (float[])[0.01f, 0.5f, 1f])
                            foreach (float lightness in (float[])[0.1f, 0.5f, 0.9f])
                                checkedCount += CheckRgba(near, saturation, lightness, 0.5f);
                }
            foreach (float h in Special)
                foreach (float s in Special)
                    foreach (float l in Special)
                        checkedCount += CheckRgba(h, s, l, h);
            var random = new Random(20261209);
            for (int index = 0; index < 200_000; index++)
                checkedCount += CheckRgba(random.NextSingle() * 3 - 1, random.NextSingle() * 1.5f - 0.25f, random.NextSingle() * 1.5f - 0.25f, random.NextSingle());
            Assert.True(checkedCount > 1_300_000, $"{checkedCount} conversions checked");

            // The implicit conversion is the same function.
            Rgba converted = new Hsla(0.6f, 0.5f, 0.4f, 0.3f);
            Assert.Equal(new Hsla(0.6f, 0.5f, 0.4f, 0.3f).ToRgba(), converted);
            Assert.Equal(new Hsla(0.25f, 0.5f, 0.75f, 0.5f), new Hsla(0.25f, 0.5f, 0.75f, 1f).Opacity(0.5f));
        });

        group.Test("Rgba.ToHsla gives the bits of the scalar formula for 8-bit colors, ties between channels and special values", () =>
        {
            int checkedCount = 0;
            // Every third 8-bit step per channel (86 cubed), which includes black, white and channel ties.
            for (int r = 0; r <= 255; r += 3)
                for (int g = 0; g <= 255; g += 3)
                    for (int b = 0; b <= 255; b += 3)
                        checkedCount += CheckHsla(r / 255f, g / 255f, b / 255f, 1f);
            // Every gray and every pair of equal channels: the branches that decide which channel is the largest.
            for (int v = 0; v <= 255; v++)
                for (int other = 0; other <= 255; other += 5)
                {
                    float x = v / 255f, y = other / 255f;
                    checkedCount += CheckHsla(x, x, x, y) + CheckHsla(x, x, y, 1f) + CheckHsla(x, y, x, 1f) + CheckHsla(y, x, x, 1f);
                }
            foreach (float r in Special)
                foreach (float g in Special)
                    foreach (float b in Special)
                        checkedCount += CheckHsla(r, g, b, g);
            var random = new Random(8949);
            for (int index = 0; index < 200_000; index++)
            {
                // Differences around the 1e-6 threshold below which a color counts as gray.
                float channel = random.NextSingle(), spread = random.NextSingle() * 4e-6f;
                checkedCount += CheckHsla(channel, channel + spread, channel - spread, 1f);
                checkedCount += CheckHsla(random.NextSingle() * 2 - 0.5f, random.NextSingle() * 2 - 0.5f, random.NextSingle() * 2 - 0.5f, random.NextSingle());
            }
            Assert.True(checkedCount > 1_000_000, $"{checkedCount} conversions checked");

            Hsla converted = new Rgba(0.2f, 0.4f, 0.6f, 0.8f);
            Assert.Equal(new Rgba(0.2f, 0.4f, 0.6f, 0.8f).ToHsla(), converted);
        });

        group.Test("FromRgb and FromRgba divide every byte by 255, and the Colors helpers agree", () =>
        {
            for (uint value = 0; value <= 255; value++)
            {
                float unit = value / 255f;
                Assert.Equal(new Rgba(unit, 0, 0, 1), Rgba.FromRgb(value << 16));
                Assert.Equal(new Rgba(0, unit, 0, 1), Rgba.FromRgb(value << 8));
                Assert.Equal(new Rgba(0, 0, unit, 1), Rgba.FromRgb(value));
                Assert.Equal(new Rgba(0, 0, unit, 1), Rgba.FromRgb(value | 0xFF000000), "the top byte of 0xRRGGBB is ignored");
                Assert.Equal(new Rgba(unit, 0, 0, 0), Rgba.FromRgba(value << 24));
                Assert.Equal(new Rgba(0, unit, 0, 0), Rgba.FromRgba(value << 16));
                Assert.Equal(new Rgba(0, 0, unit, 0), Rgba.FromRgba(value << 8));
                Assert.Equal(new Rgba(0, 0, 0, unit), Rgba.FromRgba(value));
            }
            var random = new Random(255);
            for (int index = 0; index < 10_000; index++)
            {
                uint hex = (uint)random.NextInt64(0, 1L << 32);
                var expected = new Rgba((hex >> 24) / 255f, ((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f);
                Assert.Equal(expected, Rgba.FromRgba(hex));
                Assert.Equal(expected with { A = 1 }, Rgba.FromRgb(hex >> 8));
                Assert.Equal(expected with { A = 1 }, Colors.Rgb(hex >> 8));
                Assert.Equal(expected with { A = 0.25f }, expected.WithAlpha(0.25f));
                Assert.Equal(expected.A <= 0, expected.IsTransparent);
            }
            Assert.True(new Rgba(1, 1, 1, 0).IsTransparent && new Rgba(1, 1, 1, -1).IsTransparent && !new Rgba(0, 0, 0, 1e-9f).IsTransparent);
        });

        // Mutation testing (R11): every channel of the named colors could change without a failing test.
        group.Test("Transparent is default(Rgba), Black and White are opaque black and white", () =>
        {
            Assert.Equal(default, Rgba.Transparent);
            Assert.Equal(new Rgba(0, 0, 0, 1), Rgba.Black);
            Assert.Equal(new Rgba(1, 1, 1, 1), Rgba.White);
        });

        group.Test("equality and hashing are what a record struct of four floats generates, with NaN and signed zero", () =>
        {
            float[] values = [0f, -0f, 1f, 0.5f, float.NaN, OtherNaN, float.PositiveInfinity, float.NegativeInfinity, float.Epsilon, -1f];
            int compared = 0;
            void Compare(float a, float b, float c, float d, float e, float f, float g, float h)
            {
                bool equal = new Generated(a, b, c, d).Equals(new Generated(e, f, g, h));
                Rgba left = new(a, b, c, d), right = new(e, f, g, h);
                Hsla hueLeft = new(a, b, c, d), hueRight = new(e, f, g, h);
                if (left.Equals(right) != equal || (left == right) != equal || (left != right) == equal || left.Equals((object)right) != equal ||
                    EqualityComparer<Rgba>.Default.Equals(left, right) != equal)
                    throw new AssertionException($"{left} and {right}: equality should be {equal}");
                if (hueLeft.Equals(hueRight) != equal || (hueLeft == hueRight) != equal || (hueLeft != hueRight) == equal || hueLeft.Equals((object)hueRight) != equal ||
                    EqualityComparer<Hsla>.Default.Equals(hueLeft, hueRight) != equal)
                    throw new AssertionException($"{hueLeft} and {hueRight}: equality should be {equal}");
                compared++;
            }
            foreach (float a in values)
                foreach (float b in values)
                    foreach (float c in values)
                        foreach (float d in values)
                        {
                            int hash = new Generated(a, b, c, d).GetHashCode();
                            if (new Rgba(a, b, c, d).GetHashCode() != hash) throw new AssertionException($"hash of {new Rgba(a, b, c, d)}");
                            if (new Hsla(a, b, c, d).GetHashCode() != hash) throw new AssertionException($"hash of {new Hsla(a, b, c, d)}");
                            if (EqualityComparer<Rgba>.Default.GetHashCode(new Rgba(a, b, c, d)) != hash) throw new AssertionException("hash through the comparer");
                            Compare(a, b, c, d, a, b, c, d);
                            foreach (float other in values)
                            {
                                Compare(a, b, c, d, other, b, c, d);
                                Compare(a, b, c, d, a, other, c, d);
                                Compare(a, b, c, d, a, b, other, d);
                                Compare(a, b, c, d, a, b, c, other);
                            }
                        }
            Assert.Equal(10_000 * 41, compared);
            var random = new Random(4);
            for (int index = 0; index < 100_000; index++)
            {
                float a = random.NextSingle(), b = random.NextSingle(), c = random.NextSingle(), d = random.NextSingle();
                Assert.Equal(new Generated(a, b, c, d).GetHashCode(), new Rgba(a, b, c, d).GetHashCode());
                Assert.Equal(new Generated(a, b, c, d).GetHashCode(), new Hsla(a, b, c, d).GetHashCode());
            }

            // As keys: NaN finds NaN, zero finds negative zero, and null is its own key.
            var byColor = new Dictionary<Rgba, int> { [new Rgba(float.NaN, 0f, 1f, 1f)] = 1, [Rgba.Black] = 2 };
            Assert.Equal(1, byColor[new Rgba(OtherNaN, -0f, 1f, 1f)]);
            Assert.Equal(2, byColor[new Rgba(-0f, -0f, -0f, 1f)]);
            Rgba? none = null, black = Rgba.Black;
            Assert.True(none != black && black == Rgba.Black && none == null);
            Assert.False(Rgba.Black.Equals((object)new Hsla(0, 0, 0, 1)), "an Rgba never equals a boxed Hsla");
            Assert.False(Rgba.Black.Equals(null));
        });

        group.Test("conversions, comparisons and hashes allocate nothing", () =>
        {
            var colors = new Rgba[256];
            var hues = new Hsla[256];
            var random = new Random(16);
            for (int index = 0; index < colors.Length; index++)
            {
                colors[index] = new Rgba(random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle());
                hues[index] = new Hsla(random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle());
            }
            var seen = new Dictionary<Rgba, int>(512);
            long Run()
            {
                long sum = 0;
                for (int index = 0; index < colors.Length; index++)
                {
                    var color = colors[index];
                    Rgba converted = hues[index];
                    Hsla back = color;
                    if (converted == color || back.Equals(hues[index]) || color != colors[(index + 1) & 255]) sum++;
                    sum += color.GetHashCode() ^ back.GetHashCode() ^ Rgba.FromRgba((uint)index * 0x01020408u).GetHashCode();
                    seen[color] = index;
                    if (seen.ContainsKey(converted)) sum--;
                    if (EqualityComparer<Rgba>.Default.Equals(color, converted)) sum++;
                }
                return sum;
            }
            long first = Run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            long second = 0;
            for (int round = 0; round < 20; round++) second = Run();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(first, second);
            Assert.Equal(0L, allocated, "bytes allocated by 5,120 conversions with comparisons, hashes and dictionary lookups");
        });
    });
}
