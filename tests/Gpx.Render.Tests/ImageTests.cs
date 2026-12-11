using System.Text;
using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>PARITY 2.13 (A part): ImageIO decode (PNG/JPEG/GIF frames), NSImage SVG rasterization, and decoded images drawn as
/// PolychromeSprites from AtlasKey.ForImage tiles on the Metal and CoreGraphics lanes.</summary>
static class ImageTests
{
    // 8x8: TL red, TR blue, BL green, BR white at alpha 128 (4x4 blocks).
    static RgbaImage Blocks()
    {
        var px = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                (byte r, byte g, byte b, byte a) c = (x < 4, y < 4) switch
                {
                    (true, true) => (255, 0, 0, 255), (false, true) => (0, 0, 255, 255),
                    (true, false) => (0, 255, 0, 255), _ => (255, 255, 255, 128),
                };
                int i = (y * 8 + x) * 4; px[i] = c.r; px[i + 1] = c.g; px[i + 2] = c.b; px[i + 3] = c.a;
            }
        return new RgbaImage(8, 8, px);
    }

    // A PNG whose IHDR declares w x h RGBA and whose IDAT holds one empty row: ImageIO reports the size from the header.
    static byte[] PngHeader(int w, int h)
    {
        var file = new List<byte>([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string type, byte[] body)
        {
            byte[] head = [(byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. Encoding.ASCII.GetBytes(type)];
            uint crc = 0xFFFFFFFF;
            foreach (byte b in head.AsSpan(4).ToArray().Concat(body))
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
            crc = ~crc;
            file.AddRange([.. head, .. body, (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
        }
        Chunk("IHDR", [(byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, 6, 0, 0, 0]);
        Chunk("IDAT", [0x78, 0x9C, 0x63, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01]);
        Chunk("IEND", []);
        return [.. file];
    }

    static string Tmp(string name)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "image-test-files");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    public static void Register(TestRegistry t) => t.Group("image", t =>
    {
        t.Test("PNG round trip keeps straight alpha", () =>
        {
            var src = Blocks();
            Assert.True(ImageFiles.Write(Tmp("blocks.png"), ImageFileFormat.Png, [src]), "encode");
            var d = WindowTests.P.DecodeImage(File.ReadAllBytes(Tmp("blocks.png"))) ?? throw new AssertionException("decode");
            Assert.Equal(1, d.Frames.Count); Assert.Equal(TimeSpan.Zero, d.Frames[0].Delay);
            var img = d.First;
            Assert.True(img.Width == 8 && img.Height == 8, $"{img.Width}x{img.Height}");
            H.Color(img, 1, 1, 255, 0, 0, tol: 0, what: "TL");
            H.Color(img, 6, 1, 0, 0, 255, tol: 0, what: "TR");
            var br = H.Px(img, 6, 6);
            Assert.True(Math.Abs(br.A - 128) <= 1 && br.R >= 253 && br.G >= 253 && br.B >= 253, $"BR straight alpha {br}");
        });

        t.Test("JPEG decodes; garbage and empty input return null", () =>
        {
            var solid = new RgbaImage(16, 16, Enumerable.Range(0, 256).SelectMany(_ => new byte[] { 200, 40, 40, 255 }).ToArray());
            Assert.True(ImageFiles.Write(Tmp("solid.jpg"), ImageFileFormat.Jpeg, [solid]), "encode jpeg");
            var d = WindowTests.P.DecodeImage(File.ReadAllBytes(Tmp("solid.jpg"))) ?? throw new AssertionException("decode jpeg");
            H.Color(d.First, 8, 8, 200, 40, 40, tol: 6, what: "jpeg color");
            Assert.True(WindowTests.P.DecodeImage(Encoding.UTF8.GetBytes("definitely not an image")) is null, "garbage");
            Assert.True(WindowTests.P.DecodeImage([]) is null, "empty");
            IPlatformBackend ip = WindowTests.P;
            Assert.True(ip.DecodeImage(File.ReadAllBytes(Tmp("solid.jpg"))) is { Frames.Count: 1 }, "IPlatform.DecodeImage");
        });

        t.Test("GIF animation: all frames with their delays", () =>
        {
            RgbaImage Solid(byte r, byte g, byte b) => new(4, 4, Enumerable.Range(0, 16).SelectMany(_ => new byte[] { r, g, b, 255 }).ToArray());
            Assert.True(ImageFiles.Write(Tmp("anim.gif"), ImageFileFormat.Gif, [Solid(255, 0, 0), Solid(0, 255, 0), Solid(0, 0, 255)], TimeSpan.FromMilliseconds(120)), "encode gif");
            var d = WindowTests.P.DecodeImage(File.ReadAllBytes(Tmp("anim.gif"))) ?? throw new AssertionException("decode gif");
            Assert.Equal(3, d.Frames.Count);
            H.Color(d.Frames[0].Image, 1, 1, 255, 0, 0, tol: 2, what: "frame 0");
            H.Color(d.Frames[1].Image, 1, 1, 0, 255, 0, tol: 2, what: "frame 1");
            H.Color(d.Frames[2].Image, 1, 1, 0, 0, 255, tol: 2, what: "frame 2");
            Assert.True(d.Frames.All(f => Math.Abs(f.Delay.TotalMilliseconds - 120) <= 10), string.Join(",", d.Frames.Select(f => f.Delay.TotalMilliseconds)));
        });

        t.Test("SVG rasterized by NSImage at the requested size", () =>
        {
            var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"10\" viewBox=\"0 0 20 10\">" +
                "<rect width=\"10\" height=\"10\" fill=\"#ff0000\"/><circle cx=\"15\" cy=\"5\" r=\"5\" fill=\"#0000ff\"/></svg>");
            var img = ((IPlatformBackend)WindowTests.P).RasterizeSvg(svg, new IntSize(40, 20)) ?? throw new AssertionException("rasterize");
            Assert.True(img.Width == 40 && img.Height == 20, "size");
            H.Dump(img, "svg", "nsimage");
            H.Color(img, 5, 10, 255, 0, 0, tol: 2, what: "rect red");
            H.Color(img, 30, 10, 0, 0, 255, tol: 2, what: "circle blue");
            Assert.True(H.Px(img, 39, 0).A == 0, "outside the circle is transparent");
            Assert.True(WindowTests.P.RasterizeSvg(Encoding.UTF8.GetBytes("<not-svg"), new IntSize(8, 8)) is null, "unreadable SVG → null");
        });

        // R13-REVIEW5 finding 1: the Mac decoder allocated w * h * 4 for any header ImageIO reported (an int product, so past 2 GB it
        // threw), and RasterizeSvg any size. Both now refuse past ImageLimits (512 MiB of RGBA a frame, 32768 a side) before allocating.
        t.Test("a PNG header or SVG size just past 512 MiB of RGBA or 32768 a side gives null without allocating the image", () =>
        {
            var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"4\" height=\"4\"/>");
            foreach (var (w, h) in new[] { (32768, 4097), (16384, 8193), (11586, 11586), (32769, 1), (1, 32769), (65536, 65536) })
            {
                var png = PngHeader(w, h);
                long before = GC.GetAllocatedBytesForCurrentThread();
                Assert.True(WindowTests.P.DecodeImage(png) is null, $"PNG {w}x{h}");
                Assert.True(WindowTests.P.RasterizeSvg(svg, new IntSize(w, h)) is null, $"SVG {w}x{h}");
                Assert.True(WindowTests.P.RasterizeSvg(svg, new IntSize(w, h), TransformationMatrix.Scaling(w, h)) is null, $"SVG {w}x{h} transformed");
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.True(allocated < 16L << 20, $"{w}x{h}: {allocated} bytes allocated");
            }
        });

        // A2: IPlatformBackend.RasterizeSvg(svg, size, unitToOutput) on the Mac draws the vectors through the transform (CTM), not a resample.
        // Test SVG 40x20: left half red, right half blue, green 8x8 marker in the top-left corner (detects flips).
        var tsvg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"20\" viewBox=\"0 0 40 20\">" +
            "<rect width=\"20\" height=\"20\" fill=\"#ff0000\"/><rect x=\"20\" width=\"20\" height=\"20\" fill=\"#0000ff\"/>" +
            "<rect width=\"8\" height=\"8\" fill=\"#00ff00\"/></svg>");
        IPlatformBackend ip = WindowTests.P;
        // Mean alpha error against an 8x reference (rendered at 8x the size through the same transform, itself supersampled, then
        // box-filtered down 8x8): how close an image is to the exact coverage of the transformed shapes.
        static double AlphaError(RgbaImage img, RgbaImage reference8x)
        {
            double sum = 0;
            for (int y = 0; y < img.Height; y++)
                for (int x = 0; x < img.Width; x++)
                {
                    int a = 0;
                    for (int j = 0; j < 8; j++) for (int i = 0; i < 8; i++) a += H.Px(reference8x, x * 8 + i, y * 8 + j).A;
                    sum += Math.Abs(H.Px(img, x, y).A - a / 64.0);
                }
            return sum / (img.Width * img.Height);
        }

        t.Test("SVG transform: unit box scaled to the output equals the plain rasterization", () =>
        {
            var plain = ip.RasterizeSvg(tsvg, new IntSize(40, 20))!;
            var tr = ip.RasterizeSvg(tsvg, new IntSize(40, 20), TransformationMatrix.Scaling(40, 20)) ?? throw new AssertionException("rasterize");
            var (mean, over) = H.Diff(plain, tr, 4);
            Assert.True(mean < 0.5 && over == 0, $"mean {mean:F3}, over {over:P1}");
            Assert.True(WindowTests.P.RasterizeSvg(Encoding.UTF8.GetBytes("<not-svg"), new IntSize(8, 8), TransformationMatrix.Scaling(8, 8)) is null, "unreadable → null");
        });

        t.Test("SVG transform: translate moves the drawing inside a larger tile", () =>
        {
            var img = ip.RasterizeSvg(tsvg, new IntSize(50, 30), TransformationMatrix.Scaling(40, 20).Then(TransformationMatrix.Translation(6, 7)))!;
            H.Dump(img, "svg-translate", "nsimage");
            H.Color(img, 6 + 2, 7 + 2, 0, 255, 0, what: "green marker at the moved top-left");
            H.Color(img, 6 + 12, 7 + 15, 255, 0, 0, what: "red left half");
            H.Color(img, 6 + 30, 7 + 10, 0, 0, 255, what: "blue right half");
            Assert.True(H.Px(img, 3, 3).A == 0 && H.Px(img, 48, 28).A == 0 && H.Px(img, 6 + 40, 10).A == 0, "outside the moved box is clear");
            Assert.True(H.Px(img, 6, 7 + 10).A == 255 && H.Px(img, 5, 7 + 10).A == 0, "integer translation keeps edges pixel-exact");
        });

        t.Test("SVG transform: 3x scale stays vector-sharp (no upscaled bitmap)", () =>
        {
            var m = TransformationMatrix.Scaling(120, 60);
            var img = ip.RasterizeSvg(tsvg, new IntSize(120, 60), m)!;
            H.Dump(img, "svg-scale3", "nsimage");
            H.Color(img, 20, 20, 0, 255, 0, what: "marker 24x24 px");
            H.Color(img, 25, 30, 255, 0, 0, what: "red"); H.Color(img, 90, 30, 0, 0, 255, what: "blue");
            // Marker edge at x = 24: the vector path gives a hard edge (pixel 23 green, 24 red).
            H.Color(img, 23, 5, 0, 255, 0, what: "marker inside"); H.Color(img, 24, 5, 255, 0, 0, what: "marker edge is hard");
            // Same geometry as B's software default (it renders at the scaled size, then resamples) at a non-integer scale: 2.5x.
            var m2 = TransformationMatrix.Scaling(100, 50).Then(TransformationMatrix.Translation(0.5f, 0.5f));
            var vec = ip.RasterizeSvg(tsvg, new IntSize(101, 51), m2)!;
            var soft = SvgTransformRaster.Rasterize(ip, tsvg, new IntSize(101, 51), m2)!;
            var (mean, _) = H.Diff(vec, soft, 32);
            Assert.True(mean < 6, $"same geometry as the software default (mean diff {mean:F2})");
        });

        t.Test("SVG transform: 90° rotation turns clockwise (marker top-left → top-right), 45° grows the tile", () =>
        {
            // Rotate the 40x20 box 90° clockwise around its center, then place it in a 20x40 tile.
            var m = TransformationMatrix.Scaling(40, 20).Then(TransformationMatrix.Translation(-20, -10))
                .Then(TransformationMatrix.Rotation(MathF.PI / 2)).Then(TransformationMatrix.Translation(10, 20));
            var img = ip.RasterizeSvg(tsvg, new IntSize(20, 40), m)!;
            H.Dump(img, "svg-rot90", "nsimage");
            H.Color(img, 17, 2, 0, 255, 0, tol: 3, what: "marker now top-right");
            H.Color(img, 5, 12, 255, 0, 0, tol: 3, what: "red (left half) now on top");
            H.Color(img, 10, 30, 0, 0, 255, tol: 3, what: "blue (right half) now at the bottom");
            Assert.True(H.Px(img, 2, 2).A == 255 && H.Px(img, 2, 2).G < 5, "top-left is red, not the marker (no mirror)");

            // 45°: the axis-aligned box of the rotated 80x40 rectangle (what core's PaintTransformedSvg asks for).
            var m45 = TransformationMatrix.Scaling(80, 40).Then(TransformationMatrix.Translation(-40, -20))
                .Then(TransformationMatrix.Rotation(MathF.PI / 4));
            var (ox, oy, size) = m45.UnitSquarePixelBounds();
            Assert.True(size.Width >= 84 && size.Height >= 84, "tile grows for rotated bounds: " + size);
            var place = m45.Then(TransformationMatrix.Translation(-ox, -oy));
            var r45 = ip.RasterizeSvg(tsvg, size, place)!;
            H.Dump(r45, "svg-rot45", "nsimage");
            Assert.True(H.Px(r45, size.Width / 2, size.Height / 2).A == 255, "center covered");
            Assert.True(H.Px(r45, 1, 1).A == 0 && H.Px(r45, size.Width - 2, size.Height - 2).A == 0, "tile corners stay clear");
            var soft = SvgTransformRaster.Rasterize(ip, tsvg, size, place)!;
            var (mean, _) = H.Diff(r45, soft, 32);
            var ref8 = ip.RasterizeSvg(tsvg, new IntSize(size.Width * 8, size.Height * 8), place.Then(TransformationMatrix.Scaling(8, 8)))!;
            double ev = AlphaError(r45, ref8), es = AlphaError(soft, ref8);
            Assert.True(mean < 8, $"same geometry as the software default (mean diff {mean:F2})");
            Assert.True(ev < es, $"closer to the exact coverage than the resampled default: alpha error {ev:F3} vs {es:F3}");
            Console.WriteLine($"svg 45°: mean alpha error vs 8x reference: vector {ev:F3}, software resample {es:F3}; vector vs software mean diff {mean:F2}");
        });

        t.Test("decoded image drawn from an AtlasKey.ForImage tile (metal and coregraphics)", () =>
        {
            var img = Blocks();
            int builds = 0;
            AtlasTile? Tile(ulong id) => H.Renderer.Atlas.GetOrInsertWith(AtlasKey.ForImage(id), () => { builds++; return (new IntSize(img.Width, img.Height), img.ToPremultipliedBgra()); });
            var tile = Tile(0xA11CE) ?? throw new AssertionException("tile");
            Assert.Equal(AtlasTextureKind.Polychrome, tile.TextureId.Kind);
            Assert.True(Tile(0xA11CE) == tile && builds == 1, "same ImageId → cached tile, build ran once");
            Assert.True(Tile(0xA11CF) != tile && builds == 2, "other ImageId → own tile");
            Assert.True(AtlasKey.ForImage(1) != new AtlasKey(AtlasTextureKind.Polychrome, default), "image keys never collide with glyph keys");
            var s = H.NewScene(48, 48, new Rgba(0, 0, 0, 0));
            s.Insert(new PolychromeSprite { Bounds = new Bounds(4, 4, 40, 40), ContentMask = H.Everything, Opacity = 1, Tile = tile });
            foreach (var (lane, px) in new[] { ("metal", H.Metal(s, "image-sprite")), ("coregraphics", H.Cg(s, "image-sprite")) })
            {
                H.Color(px, 12, 12, 255, 0, 0, tol: 3, what: lane + " TL red");
                H.Color(px, 36, 12, 0, 0, 255, tol: 3, what: lane + " TR blue");
                H.Color(px, 12, 36, 0, 255, 0, tol: 3, what: lane + " BL green");
                var br = H.Px(px, 36, 36);
                Assert.True(Math.Abs(br.A - 128) <= 3 && br.R >= 250, $"{lane} BR half-transparent white {br}");
                Assert.True(H.Px(px, 2, 2).A == 0, lane + " outside clear");
            }
        });
    });
}
