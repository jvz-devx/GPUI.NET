using Gpx.Headless;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Imaging;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>
/// Image decoding (WIC), SVG rasterization (Direct2D) and the cursor table (PARITY 2.13 / 2.5). The fixtures are tiny hand-made
/// files whose pixels were checked with macOS ImageIO when they were made; the portable tests check the fixtures and the
/// OS-independent parts (SVG preprocessing, unpremultiply, cursor ids), the Windows tests run the real codecs and Direct2D.
/// </summary>
#pragma warning disable CA1416 // the Windows-only bodies run only on Windows; the portable ones call pure managed helpers
static class ImagingTests
{
    // 3x2 RGBA PNG. Row 0: opaque red, half-transparent green (a=128), opaque blue. Row 1: transparent, opaque white, black a=64.
    static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAYAAACddGYaAAAAJUlEQVR4AQEaAOX/AP8AAP8A/wCAAAD//wAAAAAA/////wAAAECC4Am44N4rjAAAAABJRU5ErkJggg==");
    static readonly byte[][] PngPixels = [[255, 0, 0, 255], [0, 255, 0, 128], [0, 0, 255, 255], [0, 0, 0, 0], [255, 255, 255, 255], [0, 0, 0, 64]];
    // 2x2 GIF, two frames. Frame 1 (delay 10 cs): red, green / blue, transparent. Frame 2 (delay 20 cs): one white pixel at (1,1).
    static readonly byte[] Gif = Convert.FromBase64String("R0lGODlhAgACAPEAAP8AAAD/AAAA/////yH/C05FVFNDQVBFMi4wAwEAAAAh+QQFCgADACwAAAAAAgACAAACBARDcQUAIfkEBBQAAAAsAQABAAEAAQAAAgJcAQA7");
    // Left half red, right half blue, in a 10x10 user space.
    static readonly byte[] HalvesSvg = System.Text.Encoding.UTF8.GetBytes(
        "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><rect x='0' y='0' width='5' height='10' fill='#ff0000'/>" +
        "<rect x='5' y='0' width='5' height='10' fill='#0000ff'/></svg>");

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (WIC / Direct2D)");
    }

    static byte[] Px(RgbaImage img, int x, int y) => img.Pixels.AsSpan((y * img.Width + x) * 4, 4).ToArray();
    static string S(byte[] p) => "[" + string.Join(",", p) + "]";
    static void Near(byte[] expected, byte[] actual, int tolerance, string what)
    {
        for (int i = 0; i < 4; i++)
            if (Math.Abs(expected[i] - actual[i]) > tolerance) Assert.Fail($"{what}: expected {S(expected)} got {S(actual)}");
    }

    public static void Register(TestRegistry t)
    {
        t.Test("imaging/fixture: the PNG fixture decodes (managed HeadlessPng) to the documented straight-alpha pixels", () =>
        {
            var img = Assert.NotNull(HeadlessPng.Decode(Png)).Frames[0].Image;
            Assert.Equal(3, img.Width); Assert.Equal(2, img.Height);
            for (int i = 0; i < 6; i++) Assert.Equal(S(PngPixels[i]), S(Px(img, i % 3, i / 3)));
        });

        t.Test("svg/preprocess: root stretched to the viewport, viewBox from width/height, non-SVG and DTDs handled", () =>
        {
            string P(string s, float w = 40, float h = 20)
            {
                var b = D2DSvgRasterizer.Parse(System.Text.Encoding.UTF8.GetBytes(s), w, h);
                return b is null ? "null" : System.Text.Encoding.UTF8.GetString(b);
            }
            var a = P(System.Text.Encoding.UTF8.GetString(HalvesSvg));
            Assert.True(a.Contains("viewBox=\"0 0 10 10\"") && a.Contains("width=\"40\"") && a.Contains("height=\"20\"") && a.Contains("preserveAspectRatio=\"none\""), a);
            var kept = P("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='1em'><path d='M0 0h24v24z'/></svg>", 16, 16);
            Assert.True(kept.Contains("viewBox=\"0 0 24 24\"") && kept.Contains("width=\"16\"") && kept.Contains("<path"), kept);
            Assert.True(P("<svg xmlns='http://www.w3.org/2000/svg' width='12px' height='6'/>").Contains("viewBox=\"0 0 12 6\""), "px unit");
            Assert.Equal("null", P("<html/>"));
            Assert.Equal("null", P("not xml"));
            var dtd = P("<?xml version='1.0'?><!DOCTYPE svg PUBLIC '-//W3C//DTD SVG 1.1//EN' 'http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd'>" +
                "<svg xmlns='http://www.w3.org/2000/svg' width='2' height='2'/>");
            Assert.True(dtd.StartsWith("<svg", StringComparison.Ordinal) && !dtd.Contains("DOCTYPE"), dtd);
        });

        t.Test("svg/unpremultiply: premultiplied BGRA becomes straight RGBA; zero alpha clears colour", () =>
        {
            byte[] px = [0, 0, 128, 128, 255, 0, 0, 255, 9, 9, 9, 0, 32, 64, 0, 64];
            D2DSvgRasterizer.Unpremultiply(px);
            Assert.Equal("[255,0,0,128,0,0,255,255,0,0,0,0,0,255,128,64]", S(px));
        });

        t.Test("cursor/style table: new PARITY 2.5 styles use the upstream Windows cursor ids", () =>
        {
            Assert.Equal(User32.IDC_CROSS, WindowsPlatform.CursorId(CursorStyle.Crosshair));
            foreach (var s in new[] { CursorStyle.ResizeLeft, CursorStyle.ResizeRight, CursorStyle.ResizeColumn, CursorStyle.ResizeLeftRight })
                Assert.Equal(User32.IDC_SIZEWE, WindowsPlatform.CursorId(s));
            foreach (var s in new[] { CursorStyle.ResizeUp, CursorStyle.ResizeDown, CursorStyle.ResizeRow, CursorStyle.ResizeUpDown })
                Assert.Equal(User32.IDC_SIZENS, WindowsPlatform.CursorId(s));
            Assert.Equal(User32.IDC_SIZENWSE, WindowsPlatform.CursorId(CursorStyle.ResizeUpLeftDownRight));
            Assert.Equal(User32.IDC_SIZENESW, WindowsPlatform.CursorId(CursorStyle.ResizeUpRightDownLeft));
            Assert.Equal(User32.IDC_IBEAM, WindowsPlatform.CursorId(CursorStyle.IBeamCursorForVerticalLayout));
            Assert.Equal(User32.IDC_HAND, WindowsPlatform.CursorId(CursorStyle.DragLink));
            Assert.Equal(User32.IDC_ARROW, WindowsPlatform.CursorId(CursorStyle.DragCopy));
            Assert.Equal(User32.IDC_ARROW, WindowsPlatform.CursorId(CursorStyle.ContextualMenu));
        });

        W(t, "cursor/load: every CursorStyle loads a system cursor (non-null HCURSOR)", () =>
        {
            foreach (var s in Enum.GetValues<CursorStyle>())
                Assert.True(User32.LoadCursorW(0, WindowsPlatform.CursorId(s)) != 0, $"{s} -> IDC {WindowsPlatform.CursorId(s)}");
        });

        W(t, "imaging/WIC PNG: exact straight-alpha RGBA pixels, one frame, matches the managed decoder", () =>
        {
            var d = Assert.NotNull(Shared.Platform.DecodeImage(Png));
            Assert.Equal(1, d.Frames.Count);
            var img = d.Frames[0].Image;
            Assert.Equal(3, img.Width); Assert.Equal(2, img.Height);
            for (int i = 0; i < 6; i++)
            {
                var p = Px(img, i % 3, i / 3);
                if (PngPixels[i][3] == 0) Assert.Equal(0, (int)p[3]); // fully transparent: colour is irrelevant
                else Assert.Equal(S(PngPixels[i]), S(p));
            }
        });

        W(t, "imaging/WIC GIF: two full composited frames with 100 ms and 200 ms delays", () =>
        {
            var d = Assert.NotNull(Shared.Platform.DecodeImage(Gif));
            Assert.Equal(2, d.Frames.Count);
            Assert.Equal(TimeSpan.FromMilliseconds(100), d.Frames[0].Delay);
            Assert.Equal(TimeSpan.FromMilliseconds(200), d.Frames[1].Delay);
            foreach (var f in d.Frames) { Assert.Equal(2, f.Image.Width); Assert.Equal(2, f.Image.Height); }
            var a = d.Frames[0].Image; var b = d.Frames[1].Image;
            Assert.Equal("[255,0,0,255]", S(Px(a, 0, 0))); Assert.Equal("[0,255,0,255]", S(Px(a, 1, 0)));
            Assert.Equal("[0,0,255,255]", S(Px(a, 0, 1))); Assert.Equal(0, (int)Px(a, 1, 1)[3]);
            // frame 2 draws only (1,1); the rest of the picture carries over from frame 1 (disposal: none)
            Assert.Equal("[255,0,0,255]", S(Px(b, 0, 0))); Assert.Equal("[0,0,255,255]", S(Px(b, 0, 1)));
            Assert.Equal("[255,255,255,255]", S(Px(b, 1, 1)));
        });

        W(t, "imaging/WIC rejects: empty and garbage data give null", () =>
        {
            Assert.Null(Shared.Platform.DecodeImage([]));
            Assert.Null(Shared.Platform.DecodeImage("definitely not an image"u8));
        });

        W(t, "svg/D2D: the SVG is stretched to a non-square size; halves keep their colours, edges opaque", () =>
        {
            var img = Shared.Platform.RasterizeSvg(HalvesSvg, new IntSize(40, 20));
            if (img is null) Assert.Fail("null: this Windows has no ID2D1DeviceContext5 (needs 10 1703+) or Direct2D rejected the SVG");
            Assert.Equal(40, img!.Width); Assert.Equal(20, img.Height);
            Near([255, 0, 0, 255], Px(img, 2, 10), 0, "left");
            Near([255, 0, 0, 255], Px(img, 18, 1), 0, "left, just inside the stretched half");
            Near([0, 0, 255, 255], Px(img, 22, 18), 0, "right");
            Near([0, 0, 255, 255], Px(img, 39, 0), 0, "right corner");
            Assert.Null(Shared.Platform.RasterizeSvg("<html/>"u8, new IntSize(8, 8)));
            Assert.Null(Shared.Platform.RasterizeSvg(HalvesSvg, new IntSize(0, 8)));
        });

        W(t, "svg/D2D transformed: a transpose moves the red left half to the top; degenerate transform is transparent", () =>
        {
            // X = 20 v, Y = 20 u: the unit box's left half (u < 0.5) lands in the top half of a 20x20 image
            var img = Assert.NotNull(Shared.Platform.RasterizeSvg(HalvesSvg, new IntSize(20, 20), new TransformationMatrix(0, 20, 20, 0, 0, 0)));
            Near([255, 0, 0, 255], Px(img, 10, 4), 0, "top");
            Near([0, 0, 255, 255], Px(img, 10, 15), 0, "bottom");
            // half-size, offset: only the 10x10 box at (5,5) is painted
            var small = Assert.NotNull(Shared.Platform.RasterizeSvg(HalvesSvg, new IntSize(20, 20), new TransformationMatrix(10, 0, 0, 10, 5, 5)));
            Assert.Equal(0, (int)Px(small, 2, 2)[3]);
            Near([255, 0, 0, 255], Px(small, 7, 10), 0, "scaled left");
            Near([0, 0, 255, 255], Px(small, 12, 10), 0, "scaled right");
            var none = Assert.NotNull(Shared.Platform.RasterizeSvg(HalvesSvg, new IntSize(4, 4), new TransformationMatrix(0, 0, 0, 0, 1, 1)));
            Assert.True(none.Pixels.All(b => b == 0), "transparent");
        });
    }
}
