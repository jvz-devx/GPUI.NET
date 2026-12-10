// IPlatformBackend.RasterizeSvg on Windows: Direct2D's SVG renderer (ID2D1DeviceContext5::CreateSvgDocument / DrawSvgDocument, Windows 10
// 1703+), drawn into a software WIC-bitmap render target and read back as straight-alpha RGBA. GPUI rasterizes with resvg on every
// platform; the native renderer is used here the way the Mac backend uses NSImage. Direct2D supports the static SVG 1.1 subset
// (shapes, paths, gradients, clipping, opacity, CSS style attributes); text, filters, masks and scripting are not drawn.
//
// Sizing matches the Mac backend (NSImage drawInRect, stretched): the root <svg> element gets width/height equal to the viewport,
// preserveAspectRatio="none", and a viewBox taken from its original width/height when it had none, so the drawing fills the
// requested box on both axes. Own implementation.
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Imaging;

[SupportedOSPlatform("windows")]
internal static unsafe class D2DSvgRasterizer
{
    /// <summary>Rasterizes <paramref name="svg"/> stretched to <paramref name="size"/> pixels; null when the XML is not an SVG
    /// document, Direct2D cannot parse it, or this Windows has no ID2D1DeviceContext5. Any thread.</summary>
    public static RgbaImage? Rasterize(ReadOnlySpan<byte> svg, IntSize size)
    {
        if (svg.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        float* identity = stackalloc float[6] { 1, 0, 0, 1, 0, 0 };
        return Render(svg, size, size.Width, size.Height, identity);
    }

    /// <summary>
    /// Rasterizes through <paramref name="unitToOutput"/>, which maps the unit box (the box the two-argument overload fills) to pixels
    /// of the size-sized output: X = M11 u + M12 v + Dx, Y = M21 u + M22 v + Dy. The document is laid out in a viewport as large as
    /// the unit axes become in pixels and drawn with the remaining transform as Direct2D's world transform, so rotated and scaled
    /// edges are antialiased at output resolution. A degenerate (non-invertible) transform yields a transparent image.
    /// </summary>
    public static RgbaImage? Rasterize(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput)
    {
        var m = unitToOutput;
        if (svg.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        if (MathF.Abs(m.M11 * m.M22 - m.M12 * m.M21) < 1e-12f)
            return Parse(svg, 1, 1) is null ? null : new RgbaImage(size.Width, size.Height, new byte[checked(size.Width * size.Height * 4)]);
        float sx = MathF.Max(1, MathF.Sqrt(m.M11 * m.M11 + m.M21 * m.M21)), sy = MathF.Max(1, MathF.Sqrt(m.M12 * m.M12 + m.M22 * m.M22));
        // Direct2D maps (x, y) to (x*_11 + y*_21 + _31, x*_12 + y*_22 + _32); viewport point (x, y) is unit point (x/sx, y/sy).
        float* d2d = stackalloc float[6] { m.M11 / sx, m.M21 / sx, m.M12 / sy, m.M22 / sy, m.Dx, m.Dy };
        return Render(svg, size, sx, sy, d2d);
    }

    /// <summary>The document with its root sized to the viewport and stretched (see the file comment), as UTF-8; null when it is
    /// not well-formed XML with an svg root. DTDs are ignored and never fetched.</summary>
    internal static byte[]? Parse(ReadOnlySpan<byte> svg, float viewportWidth, float viewportHeight)
    {
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true };
            using var reader = XmlReader.Create(new MemoryStream(svg.ToArray(), writable: false), settings);
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { return null; }
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "svg") return null;
        if (root.Attribute("viewBox") is null && Length(root.Attribute("width")?.Value) is float w && Length(root.Attribute("height")?.Value) is float h)
            root.SetAttributeValue("viewBox", FormattableString.Invariant($"0 0 {w} {h}"));
        root.SetAttributeValue("width", viewportWidth.ToString(CultureInfo.InvariantCulture));
        root.SetAttributeValue("height", viewportHeight.ToString(CultureInfo.InvariantCulture));
        root.SetAttributeValue("preserveAspectRatio", "none");
        return Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>An absolute SVG length in user units (unitless or px); null for percentages, other units or junk.</summary>
    static float? Length(string? s)
    {
        if (s is null) return null;
        s = s.Trim();
        if (s.EndsWith("px", StringComparison.Ordinal)) s = s[..^2];
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
    }

    static RgbaImage? Render(ReadOnlySpan<byte> svg, IntSize size, float viewportWidth, float viewportHeight, float* transform)
    {
        var xml = Parse(svg, viewportWidth, viewportHeight);
        if (xml is null) return null;
        int init = Ole32.CoInitializeEx(null, Ole32.COINIT_MULTITHREADED);
        try { return RenderCore(xml, size, viewportWidth, viewportHeight, transform); }
        catch (WindowsApiException) { return null; }
        finally { if (init >= 0) Ole32.CoUninitialize(); }
    }

    static RgbaImage? RenderCore(byte[] xml, IntSize size, float vw, float vh, float* transform)
    {
        Unk* wic = Wic.CreateFactory(), bitmap = null, factory = null, target = null, context = null, stream = null, document = null;
        try
        {
            var pbgra = Wic.GUID_WICPixelFormat32bppPBGRA;
            if (Wic.CreateBitmap(wic, (uint)size.Width, (uint)size.Height, &pbgra, &bitmap) < 0) return null;
            var iid = Iid.IID_ID2D1Factory1;
            if (D2D.D2D1CreateFactory(D2D.D2D1_FACTORY_TYPE_SINGLE_THREADED, &iid, null, (void**)&factory) < 0) return null;
            var props = new D2D1_RENDER_TARGET_PROPERTIES
            {
                type = D2D.D2D1_RENDER_TARGET_TYPE_SOFTWARE,
                pixelFormat = new D2D1_PIXEL_FORMAT { format = D2D.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D.D2D1_ALPHA_MODE_PREMULTIPLIED },
                dpiX = 96, dpiY = 96, // 1 DIP = 1 pixel
            };
            if (D2D.CreateWicBitmapRenderTarget(factory, bitmap, &props, &target) < 0) return null;
            if (Com.QueryInterface(target, Iid.IID_ID2D1DeviceContext5, (void**)&context) < 0) return null; // before Windows 10 1703
            fixed (byte* p = xml)
            {
                if (Wic.CreateStream(wic, &stream) < 0 || Wic.InitializeFromMemory(stream, p, (uint)xml.Length) < 0) return null;
                // IWICStream derives from IStream, which is what CreateSvgDocument reads; it parses the whole stream here
                if (D2D.CreateSvgDocument(context, stream, new D2D_SIZE_F { width = vw, height = vh }, &document) < 0) return null;
            }
            float* clear = stackalloc float[4];
            D2D.BeginDraw(target);
            D2D.Clear(target, clear);
            D2D.SetTransform(target, transform);
            D2D.DrawSvgDocument(context, document);
            if (D2D.EndDraw(target) < 0) return null;
            var px = new byte[checked(size.Width * size.Height * 4)];
            fixed (byte* b = px) if (Wic.CopyPixels(bitmap, (uint)size.Width * 4, (uint)px.Length, b) < 0) return null;
            Unpremultiply(px);
            return new RgbaImage(size.Width, size.Height, px);
        }
        finally
        {
            Com.Release(document); Com.Release(stream); Com.Release(context); Com.Release(target);
            Com.Release(factory); Com.Release(bitmap); Com.Release(wic);
        }
    }

    /// <summary>Premultiplied BGRA to straight RGBA, in place.</summary>
    internal static void Unpremultiply(byte[] px)
    {
        for (int i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a == 0) { px[i] = px[i + 1] = px[i + 2] = 0; continue; }
            byte b = px[i], r = px[i + 2];
            px[i] = (byte)Math.Min(255, (r * 255 + a / 2) / a);
            px[i + 1] = (byte)Math.Min(255, (px[i + 1] * 255 + a / 2) / a);
            px[i + 2] = (byte)Math.Min(255, (b * 255 + a / 2) / a);
        }
    }
}
