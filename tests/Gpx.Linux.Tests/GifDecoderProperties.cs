using Gpx.Platform.Linux.Imaging;
using Gpx.Testing;

namespace Gpx.Linux.Tests;

// Mutation testing (R11) found GifDecoder's LZW dictionary (prefix chains, the KwKwK code, code-width growth, the 4096-entry cap),
// interlacing, local colour tables and control-extension reset unreached: the existing fixtures and the regress encoder send a
// clear code before every index. These properties encode random animations with a real dictionary LZW encoder and compare every
// composited frame with a model of the GIF89a rules the decoder documents.
static class GifDecoderProperties
{
    sealed record Frame(int X, int Y, int W, int H, int MinCode, int[] Indices, byte[]? Local, bool Interlaced, bool Control,
        int Disposal, int Delay, int Transparent, int[] Clears, int[] Extra, bool EndCode, int Noise, int ShortAt, bool LeadingClear,
        bool ShortControl);

    sealed record Case(int Width, int Height, byte[]? Global, int GlobalNoise, bool Gif87, Frame[] Frames)
    {
        public override string ToString() =>
            $"{Width}x{Height} global {Global?.Length / 3} frames [{string.Join("; ", Frames.Select(f => $"{f.X},{f.Y} {f.W}x{f.H} min {f.MinCode} local {f.Local?.Length / 3}{(f.Interlaced ? " interlaced" : "")}{(f.Control ? $" disposal {f.Disposal} delay {f.Delay} transparent {f.Transparent}" : "")} clears {f.Clears.Length}"))}]";
    }

    static byte[] Table(Gen g) => [.. Enumerable.Range(0, 3 << g.Int(1, 8)).Select(_ => (byte)g.Int(0, 255))];

    static Case Generate(Gen g)
    {
        // Big frames fill the 4096-entry dictionary: 96x96 of 256 colours, or 128x128 of 12 colours (which then reuses late entries).
        bool big = g.Chance(0.1), wide = big && g.Bool();
        int size = wide ? 96 : 128;
        int width = big ? size : g.Int(1, 12), height = big ? size : g.Int(1, 12);
        var global = g.Chance(0.8) ? Table(g) : null;
        var frames = new Frame[big ? 1 : g.Int(1, 4)];
        for (int i = 0; i < frames.Length; i++)
        {
            int w = big ? size : g.Int(1, 12), h = big ? size : g.Int(1, 12), minCode = big ? 8 : g.Int(2, 8);
            // Few distinct indices in small frames build long dictionary chains.
            int distinct = big ? (wide ? 256 : 12) : g.Int(1, Math.Min(6, 1 << minCode));
            // Mostly indices 0..3 in every frame, so one frame's transparent index also appears in the next.
            int[] palette = [.. Enumerable.Range(0, distinct).Select(_ => g.Int(0, g.Chance(0.7) ? Math.Min(3, (1 << minCode) - 1) : (1 << minCode) - 1))];
            int run = 0, current = 0;
            int[] indices = [.. Enumerable.Range(0, w * h).Select(_ => { if (run-- <= 0) { current = g.Pick(palette); run = big ? 0 : g.Int(0, 5); } return current; })];
            frames[i] = new Frame(big ? 0 : g.Int(0, width), big ? 0 : g.Int(0, height), w, h, minCode, indices,
                g.Chance(0.3) ? Table(g) : null, g.Bool(), g.Chance(0.7), g.Int(0, 3), g.Int(0, 300), g.Chance(0.5) ? g.Pick(palette) : -1,
                // Clear codes between pixels, or right after the last one (then followed by the extra codes).
                [.. Enumerable.Range(0, g.Int(0, 2)).Select(_ => g.Chance(0.2) ? w * h : g.Int(1, Math.Max(1, w * h - 1)))],
                // Codes past the frame's last pixel (ignored), sometimes without an end code; random reserved and unused flag bits.
                [.. Enumerable.Range(0, g.Chance(0.3) ? g.Int(1, 12) : 0).Select(_ => g.Pick(palette))], g.Chance(0.8), g.Int(0, 255),
                // A frame whose codes end early (skipped, and its control block with it); a stream without a leading clear code; a
                // control block shorter than 4 bytes (ignored).
                !big && g.Chance(0.1) ? g.Int(0, w * h - 1) : -1, g.Chance(0.7), g.Chance(0.1));
        }
        return new Case(width, height, global, g.Int(0, 255), g.Chance(0.3), frames);
    }

    static byte[] Encode(Case c)
    {
        var bytes = new List<byte>(c.Gif87 ? "GIF87a"u8.ToArray() : "GIF89a"u8.ToArray());
        int GlobalBits(byte[] table) => (int)Math.Log2(table.Length / 3) - 1;
        bytes.AddRange([(byte)c.Width, (byte)(c.Width >> 8), (byte)c.Height, (byte)(c.Height >> 8),
            (byte)(c.Global is null ? c.GlobalNoise & 0x7F : 0x80 | (c.GlobalNoise & 0x78) | GlobalBits(c.Global)), 0, 0]);
        if (c.Global is not null) bytes.AddRange(c.Global);
        bytes.AddRange([0x21, 0xFE, 4, .. "note"u8, 0]); // comment extension: skipped
        foreach (var f in c.Frames)
        {
            if (f.ShortControl) bytes.AddRange([0x21, 0xF9, 3, 9, 1, 0, 0]);
            else if (f.Control)
                bytes.AddRange([0x21, 0xF9, 4, (byte)(f.Noise & 0xE2 | f.Disposal << 2 | (f.Transparent >= 0 ? 1 : 0)), (byte)f.Delay, (byte)(f.Delay >> 8),
                    (byte)Math.Max(0, f.Transparent), 0]);
            bytes.AddRange([0x2C, (byte)f.X, (byte)(f.X >> 8), (byte)f.Y, (byte)(f.Y >> 8), (byte)f.W, (byte)(f.W >> 8), (byte)f.H, (byte)(f.H >> 8),
                (byte)((f.Local is null ? f.Noise & 0x3F : 0x80 | (f.Noise & 0x38) | GlobalBits(f.Local)) | (f.Interlaced ? 0x40 : 0))]);
            if (f.Local is not null) bytes.AddRange(f.Local);
            bytes.Add((byte)f.MinCode);
            var stored = f.Interlaced ? InterlacedOrder(f.H).SelectMany(y => f.Indices.Skip(y * f.W).Take(f.W)) : f.Indices;
            byte[] data = f.ShortAt >= 0
                ? [.. Lzw(f.MinCode, [.. stored.Take(f.ShortAt)], f.Clears, true, f.LeadingClear), (byte)f.Noise, (byte)(f.Noise ^ 0x5A), (byte)~f.Noise]
                : Lzw(f.MinCode, [.. stored, .. f.Extra], f.Clears, f.EndCode, f.LeadingClear);
            foreach (var block in data.Chunk(255)) { bytes.Add((byte)block.Length); bytes.AddRange(block); }
            bytes.Add(0);
        }
        bytes.Add(0x3B);
        return [.. bytes];
    }

    // Image rows in the order an interlaced frame stores them (GIF89a appendix E: four passes).
    static IEnumerable<int> InterlacedOrder(int h) =>
        new[] { (0, 8), (4, 8), (2, 4), (1, 2) }.SelectMany(p => Enumerable.Range(0, h).Where(y => y >= p.Item1 && (y - p.Item1) % p.Item2 == 0));

    // GIF LZW: LSB-first variable-width codes, a dictionary of up to 4096 entries (no new entries after that), and extra clear codes
    // before the indices at the given positions.
    static byte[] Lzw(int minCode, int[] indices, int[] clearsAt, bool endCode, bool leadingClear)
    {
        int clear = 1 << minCode, end = clear + 1;
        var output = new List<byte>();
        int buffer = 0, bits = 0, width = minCode + 1, decoderNext = clear + 2, encoderNext = clear + 2;
        bool firstAfterClear = true;
        var dictionary = new Dictionary<(int, int), int>();
        void Emit(int code)
        {
            buffer |= code << bits; bits += width;
            while (bits >= 8) { output.Add((byte)buffer); buffer >>= 8; bits -= 8; }
            if (code == clear) { width = minCode + 1; decoderNext = encoderNext = clear + 2; dictionary.Clear(); firstAfterClear = true; return; }
            if (firstAfterClear) { firstAfterClear = false; return; }
            // The decoder adds its entry one code later than the encoder and widens its codes when the next entry needs another bit.
            if (decoderNext < 4096 && ++decoderNext == 1 << width && width < 12) width++;
        }
        if (leadingClear) Emit(clear);
        int prefix = -1;
        for (int i = 0; i < indices.Length; i++)
        {
            int k = indices[i];
            if (clearsAt.Contains(i) && prefix >= 0) { Emit(prefix); Emit(clear); prefix = -1; }
            if (prefix < 0) { prefix = k; continue; }
            if (dictionary.TryGetValue((prefix, k), out int code)) { prefix = code; continue; }
            Emit(prefix);
            if (encoderNext < 4096) dictionary[(prefix, k)] = encoderNext++;
            prefix = k;
        }
        if (prefix >= 0) Emit(prefix);
        if (endCode) Emit(end);
        if (bits > 0) output.Add((byte)buffer);
        return [.. output];
    }

    // The decoder's documented model: a transparent canvas the size of the screen; each frame is drawn clipped to it (transparent
    // index and indices past the table leave the canvas alone), copied out with its delay, then disposed (2: clear its rectangle,
    // 3: restore the canvas from before it). A frame without any colour table or with too few codes is skipped.
    static List<(byte[] Pixels, int DelayMs)> Expected(Case c)
    {
        var canvas = new byte[c.Width * c.Height * 4];
        var frames = new List<(byte[], int)>();
        foreach (var f in c.Frames)
        {
            var table = f.Local ?? c.Global;
            if (table is null || f.ShortAt >= 0) continue;
            var before = (byte[])canvas.Clone();
            bool control = f.Control && !f.ShortControl;
            int transparent = control ? f.Transparent : -1, disposal = control ? f.Disposal : 0;
            for (int y = 0; y < f.H; y++)
                for (int x = 0; x < f.W; x++)
                {
                    int index = f.Indices[y * f.W + x], cx = f.X + x, cy = f.Y + y;
                    if (index == transparent || index * 3 >= table.Length || cx < 0 || cy < 0 || cx >= c.Width || cy >= c.Height) continue;
                    int o = (cy * c.Width + cx) * 4;
                    canvas[o] = table[index * 3]; canvas[o + 1] = table[index * 3 + 1]; canvas[o + 2] = table[index * 3 + 2]; canvas[o + 3] = 255;
                }
            frames.Add(((byte[])canvas.Clone(), control ? f.Delay * 10 : 0));
            if (disposal == 2)
                for (int y = Math.Max(0, f.Y); y < Math.Min(c.Height, f.Y + f.H); y++)
                    for (int x = Math.Max(0, f.X); x < Math.Min(c.Width, f.X + f.W); x++)
                        canvas.AsSpan((y * c.Width + x) * 4, 4).Clear();
            else if (disposal == 3) canvas = before;
        }
        return frames;
    }

    public static void Register(TestRegistry t)
    {
        t.Test("regress/gif: dictionary LZW, interlaced rows, local tables and every disposal composite like the GIF89a model", () =>
            Prop.ForAll(Generate, c =>
            {
                var expected = Expected(c);
                var decoded = GifDecoder.Decode(Encode(c));
                if (expected.Count == 0) { Assert.Null(decoded, "no frame has a colour table"); return; }
                var frames = Assert.NotNull(decoded, "decode").Frames;
                Assert.Equal(expected.Count, frames.Count, "frames");
                for (int i = 0; i < frames.Count; i++)
                {
                    Assert.Equal((c.Width, c.Height, c.Width * c.Height * 4), (frames[i].Image.Width, frames[i].Image.Height, frames[i].Image.Pixels.Length), $"frame {i} size");
                    Assert.Equal(TimeSpan.FromMilliseconds(expected[i].DelayMs), frames[i].Delay, $"frame {i} delay");
                    for (int p = 0; p < expected[i].Pixels.Length; p++)
                        if (expected[i].Pixels[p] != frames[i].Image.Pixels[p])
                            throw new AssertionException($"frame {i} pixel {p / 4 % c.Width},{p / 4 / c.Width} channel {p % 4}: expected {expected[i].Pixels[p]}, got {frames[i].Image.Pixels[p]}");
                }
            }));
        t.Test("regress/gif: an animation of 4096 frames decodes and one of 4097 returns null", () =>
        {
            byte[] Animation(int count)
            {
                var bytes = new List<byte>("GIF89a"u8.ToArray()) { 1, 0, 1, 0, 0x80, 0, 0, 1, 2, 3, 4, 5, 6 };
                for (int i = 0; i < count; i++) bytes.AddRange([0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0]); // clear, 0, end
                bytes.Add(0x3B);
                return [.. bytes];
            }
            Assert.Equal(4096, Assert.NotNull(GifDecoder.Decode(Animation(4096))).Frames.Count);
            Assert.Null(GifDecoder.Decode(Animation(4097)));
        });
        // GifDecoder.Decode: "A truncated file keeps the frames read so far".
        t.Test("regress/gif: every truncation of an animation decodes without throwing to a prefix of its frames", () =>
            Prop.ForAll(g =>
            {
                var c = Generate(g);
                int length = Encode(c).Length;
                // Every cut of a small file, 40 random cuts of a big one.
                return (Case: c, Cuts: length <= 400 ? [.. Enumerable.Range(0, length)] : g.List(40, 40, r => r.Int(0, length - 1)));
            }, x =>
            {
                byte[] bytes = Encode(x.Case);
                var full = GifDecoder.Decode(bytes)?.Frames ?? [];
                foreach (int at in x.Cuts)
                {
                    var cut = GifDecoder.Decode(bytes.AsSpan(0, at))?.Frames ?? [];
                    Assert.True(cut.Count <= full.Count, $"{cut.Count} frames from {at} of {bytes.Length} bytes, {full.Count} in the whole file");
                    for (int i = 0; i < cut.Count; i++)
                    {
                        Assert.Equal(full[i].Delay, cut[i].Delay, $"cut {at}: frame {i} delay");
                        Assert.SequenceEqual(full[i].Image.Pixels, cut[i].Image.Pixels, $"cut {at}: frame {i} pixels");
                    }
                }
            }, cases: 150));
        t.Test("regress/gif: a colour table cut short ends the decode, and its bytes never parse as more blocks", () =>
        {
            byte[] frame = [0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0]; // 1x1, index 0
            // A whole frame, then a frame that announces a 256-entry local table but is followed only by another whole frame.
            byte[] gif = [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 10, 20, 30, 40, 50, 60, .. frame, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x87, .. frame, 0x3B];
            Assert.Equal(1, Assert.NotNull(GifDecoder.Decode(gif)).Frames.Count);
        });
        // ImageLimits: "a damaged header must not allocate gigabytes", wherever the frame descriptor sits.
        t.Test("regress/gif: a frame descriptor past the image limits returns null, also as the last bytes of the file", () =>
        {
            byte[] frame = [0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0];
            byte[] start = [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 10, 20, 30, 40, 50, 60, .. frame];
            foreach (byte[] size in new byte[][] { [0, 0, 1, 0], [1, 0, 0, 0], [0x01, 0x80, 1, 0], [0xFF, 0xFF, 0xFF, 0xFF] })
            {
                byte[] descriptor = [0x2C, 0, 0, 0, 0, .. size, 0];
                Assert.Null(GifDecoder.Decode([.. start, .. descriptor]), "at the end");
                Assert.Null(GifDecoder.Decode([.. start, .. descriptor, 2, 2, 0x44, 0x01, 0, 0x3B]), "followed by data");
            }
        });
        t.Test("regress/image-sniff: IsGif and IsPng accept their signatures from exactly their length", () =>
        {
            byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 0];
            foreach (byte[] gif in new byte[][] { [.. "GIF87a"u8, 0], [.. "GIF89a"u8, 0] })
                for (int n = 0; n <= 7; n++) Assert.Equal(n >= 6, GifDecoder.IsGif(gif.AsSpan(0, n)), $"{n} bytes of GIF");
            for (int n = 0; n <= 9; n++) Assert.Equal(n >= 8, PngDecoder.IsPng(png.AsSpan(0, n)), $"{n} bytes of PNG");
            Assert.False(GifDecoder.IsGif("GIF88a"u8) || PngDecoder.IsPng([137, 80, 78, 71, 13, 10, 26, 11]));
        });
    }
}
