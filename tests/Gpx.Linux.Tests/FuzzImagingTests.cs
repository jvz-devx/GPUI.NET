using System.Buffers.Binary;
using System.IO.Compression;
using Gpx.Platform.Linux.Imaging;
using Gpx.Testing;
using static Gpx.Testing.FuzzImages;

namespace Gpx.Linux.Tests;

// Structured fuzzing of the Linux image decoders (R12-FUZZ). Each property builds valid files, damages them in format-aware ways (CRCs
// re-sealed, length fields set to edge values, chunks and frames duplicated or reordered, huge declared sizes) and holds each decoder
// to its documented contract: null or a whole image, never an exception, no hang, and no allocation in proportion to a declared size
// beyond the limits the decoders document (ImageLimits: 512 MiB of RGBA per image and of kept animation frames, 512 MiB of JPEG
// coefficients). Each case's allowance is computed from the size its header declares: a header ImageLimits refuses allows only
// allocation in proportion to the input.
static class FuzzImagingTests
{
    const long MiB = 1 << 20;
    static readonly TimeSpan Hang = TimeSpan.FromSeconds(10);

    // The RGBA bytes of one image of the declared size when ImageLimits admits it, else 0 (the decoder refuses it before allocating).
    static long Frame(int w, int h) => ImageLimits.Fits(w, h) ? 4L * w * h : 0;

    // PNG: the decoder reads only an IHDR that is the first chunk.
    static long PngCanvas(byte[] b) =>
        b.Length >= 24 && b.AsSpan(12, 4).SequenceEqual("IHDR"u8) ? Frame(BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20))) : 0;

    // GIF: the logical screen; a side of 0 takes the first frame's extent, which may be anything ImageLimits admits.
    static long GifCanvas(byte[] b)
    {
        if (b.Length < 10) return 0;
        int sw = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(6)), sh = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(8));
        return sw == 0 || sh == 0 ? ImageLimits.MaxFrameBytes : Frame(sw, sh);
    }

    // Canvas, its disposal copy and the kept frames (ImageLimits.FitsAnimation: at most 4,096 canvases and 512 MiB); per input byte,
    // LZW output scratch (a 12-bit code expands to at most 4,096 indices).
    static long GifAllowed(byte[] b)
    {
        long canvas = GifCanvas(b);
        return 2 * canvas + Math.Min(ImageLimits.MaxAnimationBytes, ImageLimits.MaxFrames * canvas) + 8192L * b.Length + 8 * MiB;
    }

    // JPEG: the largest frame any SOF0-2 marker in the file declares (the decoder reads one), as (coefficient bytes, RGBA bytes).
    // Coefficients are at most 8 bytes a pixel (4 components at 4x4 sampling, padded to 32-pixel MCUs) and at most 512 MiB.
    static (long Coefficients, long Canvas) JpegFrame(byte[] b)
    {
        long coefficients = 0, canvas = 0;
        static long Pad(int side) => (side + 31L) / 32 * 32;
        for (int p = 0; p + 10 <= b.Length; p++)
        {
            if (b[p] != 0xFF || b[p + 1] is not (0xC0 or 0xC1 or 0xC2)) continue;
            int h = b[p + 5] << 8 | b[p + 6], w = b[p + 7] << 8 | b[p + 8];
            if (Frame(w, h) == 0) continue;
            canvas = Math.Max(canvas, Frame(w, h));
            coefficients = Math.Max(coefficients, Math.Min(ImageLimits.MaxFrameBytes, 8 * Pad(w) * Pad(h)));
        }
        return (coefficients, canvas);
    }

    // Coefficients, planes of half their size, the image and its oriented copy; per input byte, Huffman lookup tables (4.5 KB for a
    // 17-byte table) and the input copy.
    static long JpegAllowed(byte[] b)
    {
        var (coefficients, canvas) = JpegFrame(b);
        return coefficients + coefficients / 2 + 2 * canvas + 512L * b.Length + 8 * MiB;
    }

    // WebP: the canvas of a VP8X header (animated or not), or the size in a VP8L or VP8 bitstream header.
    static (long Canvas, bool Extended) WebPFrame(byte[] b)
    {
        if (b.Length < 30) return (0, false);
        var tag = b.AsSpan(12, 4);
        if (tag.SequenceEqual("VP8X"u8)) return (Frame(1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16)), true);
        if (tag.SequenceEqual("VP8L"u8))
        {
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(21));
            return (Frame(1 + (int)(bits & 0x3FFF), 1 + (int)(bits >> 14 & 0x3FFF)), false);
        }
        if (tag.SequenceEqual("VP8 "u8))
            return (Frame(BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(26)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(28)) & 0x3FFF), false);
        return (0, false);
    }

    // The image and its oriented copy, or for an animation up to 512 MiB of frames (ImageLimits.FitsAnimation); the input copy.
    static long WebPAllowed(byte[] b)
    {
        var (canvas, extended) = WebPFrame(b);
        return 2 * canvas + (extended && canvas > 0 ? ImageLimits.MaxAnimationBytes : 0) + 16L * b.Length + 8 * MiB;
    }

    public static void Register(TestRegistry t)
    {
        Fuzzing(t);
        // R12-FUZZ GifDecoder.Lzw: every frame allocated its declared fw*fh indices before reading data; 2 KB of empty 32768x1024
        // frames allocated 2 GB (fuzz/gif seed 0x15976898edf256c3).
        t.Test("regress/gif-lzw-alloc: frames with little or no data allocate in proportion to the data, not to their declared size", () =>
            Prop.ForAll(g =>
            {
                int min = g.Int(2, 8);
                var frames = g.List(1, 40, g =>
                {
                    var (w, h) = g.Chance(0.05) ? (65535, 65535) : g.Pick((32768, 1024), (8192, 4096), (5792, 5792), (g.Int(1, 32768), g.Int(1, 1024)));
                    return new GifFrame(0, 0, w, h, null, g.Bool(), min, Fuzz.Bytes(g, g.Int(0, 12)), -1);
                });
                return new Case(GifFile(4, 4, Fuzz.Bytes(g, 3 << min), frames, trailer: g.Bool()), false);
            }, c =>
            {
                var bytes = c.Bytes;
                // A 4x4 canvas; each data byte holds at most one 9-bit code here, and a code expands to at most 4,096 indices.
                Fuzz.NoThrow(Fuzz.Run(() => GifDecoder.Decode(bytes), Hang), 1 * MiB + 8192L * bytes.Length, "GifDecoder.Decode");
            }, cases: 100, seed: 0x52313246555a5a10));

        // R12-FUZZ JpegDecoder.Restart: each restart interval searched the rest of the scan for its RST marker; a 349 KB progressive
        // file with DRI 1 and no markers took over 10 s (seed 0x0a841f0331efb108).
        t.Test("regress/jpeg-restart: a long scan whose restart markers are missing decodes in linear time", () =>
            Prop.ForAll(g =>
            {
                var segments = Segments(g.Bool() ? LinuxImagingTests.Baseline : LinuxImagingTests.Progressive);
                int sof = segments.FindIndex(x => x.Marker is 0xC0 or 0xC2), sos = segments.FindIndex(x => x.Marker == 0xDA);
                var frame = (byte[])segments[sof].Body.Clone();
                frame[1] = 1024 >> 8; frame[2] = 0; frame[3] = 32768 >> 8; frame[4] = 0; // 32768x1024: 0.5M MCUs at 8x8
                segments[sof] = segments[sof] with { Body = frame };
                byte fill = g.Pick((byte)0, (byte)g.Int(1, 0xFE));
                segments[sos] = segments[sos] with { Entropy = Enumerable.Repeat(fill, g.Int(256 << 10, 1 << 20)).ToArray() };
                int interval = g.Int(1, 4);
                segments.Insert(sos, new(0xDD, [0, (byte)interval], []));
                return new Case(JpegFile(g, segments, edgeLength: false), false);
            }, c =>
            {
                var bytes = c.Bytes;
                // A linear decoder reads 1 MB of scan in well under a second; scanning the rest of the scan for every missing marker
                // takes minutes.
                var outcome = Fuzz.Run(() => JpegDecoder.Decode(bytes), TimeSpan.FromSeconds(10));
                Fuzz.NoThrow(outcome, JpegAllowed(bytes), "JpegDecoder.Decode");
            }, cases: 12, seed: 0x52313246555a5a11));

        // R13-REVIEW5 finding 1: ImageLimits capped a frame at 32M pixels, so a 48 MP photo (195 MB of RGBA) or a 20000 x 4000
        // panorama decoded nowhere but macOS, where upstream decodes up to its 512 MiB allocation cap. The cap is now 512 MiB of RGBA.
        t.Test("regress/image-limits: a PNG of up to 512 MiB of RGBA decodes, at the cap and in the square case", () =>
        {
            foreach (var (w, h) in new[] { (32768, 4096), (11585, 11585) })
            {
                var file = GreyPng(w, h, wholeRows: true);
                var image = Fuzz.NoThrow(Fuzz.Run(() => PngDecoder.Decode(file), TimeSpan.FromSeconds(120)), 4L * w * h + 16L * file.Length + 8 * MiB, $"PngDecoder.Decode {w}x{h}");
                Assert.NotNull(image, $"{w}x{h} ({4L * w * h >> 20} MiB of RGBA) decodes");
                Assert.Equal((w, h), (image!.Width, image.Height), "size");
                var px = image.Pixels;
                Assert.Equal((0, 0, 0, 255), (px[^4], px[^3], px[^2], px[^1]), "the last pixel is opaque black");
            }
        });

        // The other half: past 512 MiB of RGBA or 32768 a side, PNG, GIF and JPEG headers are refused before the image is allocated.
        t.Test("regress/image-limits: a PNG, GIF or JPEG header just past 512 MiB of RGBA or 32768 a side is refused before allocating", () =>
            Prop.ForAll(g =>
            {
                // One row (or column) more than the cap allows at this side: 4096 gives 32769, past the side limit too.
                static (int, int) JustOver(int side) => (side, (int)(ImageLimits.MaxFrameBytes / 4 / side) + 1);
                var (w, h) = g.Int(0, 3) switch
                {
                    0 => JustOver(g.Pick(32768, 16384, 11586, 8193, 4096)),
                    1 => JustOver(g.Int(4096, 32768)),
                    2 => (g.Int(32769, 65535), g.Int(1, 64)),
                    _ => (g.Int(11586, 32768), g.Int(11586, 32768)),
                };
                return g.Bool() ? (W: w, H: h) : (W: h, H: w);
            }, c =>
            {
                Assert.False(ImageLimits.Fits(c.W, c.H), $"{c.W}x{c.H} is past a limit");
                var png = GreyPng(c.W, c.H, wholeRows: false);
                Assert.Null(Fuzz.NoThrow(Fuzz.Run(() => PngDecoder.Decode(png), Hang), 16L * png.Length + 1 * MiB, $"PngDecoder.Decode {c.W}x{c.H}"), "PNG");
                byte[] palette = [0, 0, 0, 255, 255, 255];
                GifFrame Pixel() => new(0, 0, 1, 1, null, false, 2, Lzw(2, [1]), -1);
                var gif = GifFile(c.W, c.H, palette, [Pixel(), Pixel()], trailer: true);
                Assert.Null(Fuzz.NoThrow(Fuzz.Run(() => GifDecoder.Decode(gif), Hang), 8192L * gif.Length + 1 * MiB, $"GifDecoder.Decode {c.W}x{c.H}"), "GIF");
                var segments = Segments(LinuxImagingTests.Baseline);
                int sof = segments.FindIndex(x => x.Marker is 0xC0 or 0xC2);
                var frame = (byte[])segments[sof].Body.Clone();
                frame[1] = (byte)(c.H >> 8); frame[2] = (byte)c.H; frame[3] = (byte)(c.W >> 8); frame[4] = (byte)c.W;
                segments[sof] = segments[sof] with { Body = frame };
                var jpeg = JpegFile(null!, segments, edgeLength: false);
                Assert.Null(Fuzz.NoThrow(Fuzz.Run(() => JpegDecoder.Decode(jpeg), Hang), 512L * jpeg.Length + 1 * MiB, $"JpegDecoder.Decode {c.W}x{c.H}"), "JPEG");
            }, cases: 120, seed: 0x52313356524c3501));
    }

    static void Fuzzing(TestRegistry t) => t.Group("fuzz", t =>
    {
        t.Test("png: Decode returns null or a whole image for any damage to a valid file, within its size limits", () =>
            Prop.ForAll(PngCase, c =>
            {
                // One canvas and its oriented copy, plus the input held as IDAT and row scratch.
                var image = Fuzz.NoThrow(Fuzz.Run(() => PngDecoder.Decode(c.Bytes), Hang), 2 * PngCanvas(c.Bytes) + 16 * c.Bytes.Length + 8 * MiB, "PngDecoder.Decode");
                if (image is not null) CheckImage(image);
                if (c.Valid) Assert.Equal((long)c.W * c.H, image is null ? -1 : (long)image.Width * image.Height, "an undamaged file decodes");
            }, cases: 300, seed: 0x52313246555a5a01));

        t.Test("gif: Decode returns null or whole frames for any damage to a valid file, within its size limits", () =>
            Prop.ForAll(GifCase, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => GifDecoder.Decode(c.Bytes), Hang), GifAllowed(c.Bytes), "GifDecoder.Decode");
                if (image is not null) CheckFrames(image);
                if (c.Valid) Assert.NotNull(image, "an undamaged file decodes");
            }, cases: 300, seed: 0x52313246555a5a02));

        t.Test("jpeg: Decode returns null or a whole image for any damage to a valid file, within its size limits", () =>
            Prop.ForAll(JpegCase, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => JpegDecoder.Decode(c.Bytes), Hang), JpegAllowed(c.Bytes), "JpegDecoder.Decode");
                if (image is not null) CheckImage(image);
                if (c.Valid) Assert.NotNull(image, "an undamaged file decodes");
            }, cases: 300, seed: 0x52313246555a5a03));

        t.Test("exif: Read gives an orientation of 1 to 8 for any TIFF block", () =>
            Prop.ForAll(g => g.Chance(0.2) ? Fuzz.Bytes(g, g.Int(0, 40)) : Tiff(g, mutate: g.Chance(0.7)), tiff =>
            {
                int orientation = Fuzz.NoThrow(Fuzz.Run(() => ImageOrientation.Read(tiff), Hang), 64 * 1024, "ImageOrientation.Read");
                Assert.True(orientation is >= 1 and <= 8, $"orientation {orientation}");
            }, cases: 500, seed: 0x52313246555a5a04));

        t.Test("webp: Decode returns null or whole frames for any damage to a valid file", () =>
            Prop.ForAll(g => new Case(WebPCase(g), false), c =>
            {
                var bytes = c.Bytes;
                var image = Fuzz.NoThrow(Fuzz.Run(() => LinuxImages.Decode(bytes), Hang), WebPAllowed(bytes), "WebPDecoder.Decode");
                if (image is not null) CheckFrames(image);
            }, cases: 150, seed: 0x52313246555a5a05));

        t.Test("svg: Render returns null or an image of the asked size for damaged SVG text, sizes and transforms", () =>
            Prop.ForAll(SvgCase, c =>
            {
                var image = Fuzz.NoThrow(Fuzz.Run(() => LinuxSvg.Render(c.Svg, c.Size, c.Transform), Hang),
                    (ImageLimits.Fits(c.Size.Width, c.Size.Height) ? 4L * c.Size.Width * c.Size.Height : 0) + 16 * c.Svg.Length + 1 * MiB, "LinuxSvg.Render");
                if (image is null) return;
                Assert.Equal(c.Size, new IntSize(image.Width, image.Height), "rendered size");
                Assert.Equal(image.Width * image.Height * 4, image.Pixels.Length, "pixel bytes");
            }, cases: 100, seed: 0x52313246555a5a06));
    });

    static void CheckImage(RgbaImage image)
    {
        Assert.True(image.Width is > 0 and <= 32768 && image.Height is > 0 and <= 32768, $"size {image.Width}x{image.Height}");
        Assert.Equal((long)image.Width * image.Height * 4, image.Pixels.LongLength, "pixel bytes match the size");
    }

    static void CheckFrames(DecodedImage image)
    {
        Assert.True(image.Frames.Count > 0, "at least one frame");
        foreach (var frame in image.Frames)
        {
            CheckImage(frame.Image);
            Assert.True(frame.Delay >= TimeSpan.Zero, $"delay {frame.Delay}");
        }
    }

    // ---- JPEG

    // A marker segment: marker byte, body (without the length field) and, after SOS, the entropy-coded data up to the next marker.
    sealed record Segment(byte Marker, byte[] Body, byte[] Entropy);

    static List<Segment> Segments(byte[] jpeg)
    {
        var list = new List<Segment>();
        int p = 2;
        while (p + 4 <= jpeg.Length && jpeg[p] == 0xFF)
        {
            byte marker = jpeg[p + 1];
            if (marker == 0xD9) break;
            int len = jpeg[p + 2] << 8 | jpeg[p + 3];
            var body = jpeg[(p + 4)..(p + 2 + len)];
            p += 2 + len;
            int start = p;
            if (marker == 0xDA)
                while (p + 1 < jpeg.Length && !(jpeg[p] == 0xFF && jpeg[p + 1] != 0 && jpeg[p + 1] is not (>= 0xD0 and <= 0xD7))) p++;
            list.Add(new(marker, body, jpeg[start..p]));
        }
        return list;
    }

    static byte[] JpegFile(Gen g, List<Segment> segments, bool edgeLength)
    {
        var b = new List<byte> { 0xFF, 0xD8 };
        int edgeAt = edgeLength ? g.Int(0, Math.Max(0, segments.Count - 1)) : -1;
        for (int i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            int len = i == edgeAt ? Fuzz.Edge(g) & 0xFFFF : s.Body.Length + 2;
            b.AddRange([0xFF, s.Marker, (byte)(len >> 8), (byte)len]);
            b.AddRange(s.Body); b.AddRange(s.Entropy);
        }
        b.AddRange([0xFF, 0xD9]);
        return [.. b];
    }

    static Case JpegCase(Gen g)
    {
        var segments = Segments(g.Bool() ? LinuxImagingTests.Baseline : LinuxImagingTests.Progressive);
        if (g.Chance(0.1)) return new(JpegFile(g, segments, false), true);
        int steps = g.Int(1, 3);
        for (int s = 0; s < steps; s++)
        {
            if (segments.Count == 0) break;
            int i = g.Int(0, segments.Count - 1);
            var seg = segments[i];
            int sof = segments.FindIndex(x => x.Marker is 0xC0 or 0xC1 or 0xC2);
            switch (g.Int(0, 10))
            {
                case 0 when sof >= 0: // declared size: edge values, or huge and around ImageLimits
                {
                    var body = (byte[])segments[sof].Body.Clone();
                    var (w, h) = g.Int(0, 2) switch { 0 => (Fuzz.Edge(g) & 0xFFFF, Fuzz.Edge(g) & 0xFFFF), 1 => (g.Pick(32768, 8192), g.Pick(1024, 4096)), _ => (body[3] << 8 | body[4], Fuzz.Edge(g) & 0xFFFF) };
                    body[1] = (byte)(h >> 8); body[2] = (byte)h; body[3] = (byte)(w >> 8); body[4] = (byte)w;
                    segments[sof] = seg = segments[sof] with { Body = body };
                    break;
                }
                case 1 when sof >= 0: // sampling factors, component ids, quantization table ids, precision, component count
                {
                    var body = (byte[])segments[sof].Body.Clone();
                    body[g.Int(0, body.Length - 1)] = (byte)g.Pick(0, 1, 3, 4, 0x11, 0x22, 0x41, 0x14, 0x44, 0xFF, g.Int(0, 255));
                    segments[sof] = segments[sof] with { Body = body };
                    break;
                }
                case 2: // restart interval
                {
                    int interval = g.Pick(0, 1, 2, 3, 0xFFFF, g.Int(1, 64));
                    segments.Insert(g.Int(0, segments.Count), new(0xDD, [(byte)(interval >> 8), (byte)interval], []));
                    break;
                }
                case 3: for (int k = g.Pick(1, 2, g.Int(1, 40)); k > 0; k--) segments.Insert(g.Int(0, segments.Count), seg); break;
                case 4: segments.RemoveAt(i); break;
                case 5: { int j = g.Int(0, segments.Count - 1); (segments[i], segments[j]) = (segments[j], segments[i]); break; }
                case 6: segments[i] = seg with { Body = Fuzz.Mutate(g, seg.Body) }; break;
                case 7 when seg.Marker == 0xDA || segments.Exists(x => x.Marker == 0xDA): // entropy-coded data
                {
                    int k = seg.Marker == 0xDA ? i : segments.FindIndex(x => x.Marker == 0xDA);
                    var e = segments[k].Entropy;
                    e = g.Int(0, 4) switch
                    {
                        0 => Fuzz.Bytes(g, g.Int(0, 4000)),
                        1 => e[..g.Int(0, e.Length)],
                        2 => Enumerable.Repeat((byte)g.Pick(0, 0x55, 0xAA, g.Int(0, 0xFE)), g.Int(1, 20000)).ToArray(),
                        3 => [.. e, .. Enumerable.Range(0, g.Int(1, 8)).SelectMany(n => new byte[] { 0xFF, (byte)(0xD0 + n % 8) }.Concat(Fuzz.Bytes(g, g.Int(0, 30)))).ToArray()],
                        _ => Fuzz.Mutate(g, e).Select(x => x == 0xFF ? (byte)0xFE : x).ToArray(),
                    };
                    segments[k] = segments[k] with { Entropy = e };
                    break;
                }
                case 8: segments.Insert(g.Int(0, segments.Count), new(0xE1, [.. "Exif\0\0"u8, .. Tiff(g, mutate: g.Chance(0.6))], [])); break;
                case 9: segments.Insert(g.Int(0, segments.Count), new((byte)g.Pick(0xC3, 0xC5, 0xC9, 0xCF, 0xDB, 0xC4, 0xDA, 0xEE, 0xFE, 0x01, 0xD0), Fuzz.Bytes(g, g.Int(0, 80)), [])); break;
                default: segments.RemoveRange(i, segments.Count - i); break;
            }
        }
        var bytes = JpegFile(g, segments, edgeLength: g.Chance(0.1));
        if (g.Chance(0.2)) bytes = [.. bytes.AsSpan(0, 3), .. Fuzz.Mutate(g, bytes[3..])];
        return new(bytes, false);
    }

    // ---- WebP and SVG (native libwebp and librsvg; the properties aim at the managed wrapper around them)

    static byte[] WebPCase(Gen g)
    {
        var seed = g.Bool() ? LinuxImagingTests.StaticWebP : LinuxImagingTests.AnimatedWebP;
        var bytes = (byte[])seed.Clone();
        switch (g.Int(0, 4))
        {
            case 0: break;
            case 1 when bytes.Length > 20: bytes[20] = (byte)g.Pick(0, 2, 8, 10, 0xFF, g.Int(0, 255)); break; // VP8X flags (animation, EXIF)
            case 2: // an EXIF chunk with a damaged or edge-sized TIFF block, and the VP8X EXIF flag
            {
                var tiff = Tiff(g, mutate: g.Chance(0.6));
                var chunk = new byte[8 + tiff.Length + (tiff.Length & 1)];
                "EXIF"u8.CopyTo(chunk);
                BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), g.Chance(0.3) ? (uint)Fuzz.Edge(g) : (uint)tiff.Length);
                tiff.CopyTo(chunk, 8);
                bytes = [.. bytes, .. chunk];
                if (bytes.Length > 20 && bytes.AsSpan(12, 4).SequenceEqual("VP8X"u8)) bytes[20] |= 8;
                break;
            }
            default: bytes = [.. bytes.AsSpan(0, 16), .. Fuzz.Mutate(g, bytes[16..])]; break;
        }
        if (g.Chance(0.2)) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), Fuzz.Edge(g)); // RIFF size
        return bytes;
    }

    readonly record struct SvgInput(byte[] Svg, IntSize Size, TransformationMatrix Transform)
    {
        public override string ToString() => $"{Size} {Transform} {System.Text.Encoding.UTF8.GetString(Svg)}";
    }

    static SvgInput SvgCase(Gen g)
    {
        var svg = LinuxImagingTests.Svg;
        if (g.Chance(0.6)) svg = Fuzz.Mutate(g, svg, maxSteps: 3);
        var size = g.Chance(0.15) ? new IntSize(Fuzz.Edge(g), Fuzz.Edge(g)) : new IntSize(g.Int(1, 48), g.Int(1, 48));
        float Scale() => g.Pick(0f, 1f, -1f, 16f, 1e-6f, 1e6f, float.NaN, float.PositiveInfinity, g.Float(-64, 64));
        var transform = g.Int(0, 2) switch
        {
            0 => TransformationMatrix.Scaling(size.Width, size.Height),
            1 => new TransformationMatrix(Scale(), Scale(), Scale(), Scale(), g.Float(-100, 100), g.Float(-100, 100)),
            _ => TransformationMatrix.Rotation(g.Float(-7, 7)),
        };
        return new(svg, size, transform);
    }
}
