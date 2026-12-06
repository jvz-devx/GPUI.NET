using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Images and SVG (PARITY 2.13, agent A). Upstream decodes with the image crate and rasterizes SVG with resvg
// (crates/gpui/src/elements/img.rs, svg_renderer.rs); on the Mac the platform does both with ImageIO and NSImage. Original code.
public sealed unsafe partial class MacPlatform
{
    /// <summary>Decodes PNG, JPEG, GIF/APNG (all frames, with delays), HEIC, TIFF, BMP, WebP… with ImageIO into straight-alpha RGBA.
    /// Null when the data is not an image ImageIO reads.</summary>
    public DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => Decode(data);

    /// <summary>Same as <see cref="DecodeImage"/>, without a platform instance.</summary>
    public static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return null;
        int count;
        nint src;
        fixed (byte* d = data) src = N.gpx_image_open(d, data.Length, &count);
        if (src == 0) return null;
        try
        {
            var frames = new List<ImageFrame>(count);
            for (int i = 0; i < count; i++)
            {
                int w, h; double delay;
                if (N.gpx_image_frame_info(src, i, &w, &h, &delay) == 0 || w <= 0 || h <= 0) continue;
                var px = new byte[checked(w * h * 4)];
                fixed (byte* p = px) if (N.gpx_image_frame_pixels(src, i, p, w, h) == 0) continue;
                frames.Add(new ImageFrame(new RgbaImage(w, h, px), TimeSpan.FromSeconds(Math.Max(0, delay))));
            }
            return frames.Count == 0 ? null : new DecodedImage(frames);
        }
        finally { N.gpx_image_close(src); }
    }

    /// <summary>Rasterizes an SVG document at <paramref name="size"/> pixels (NSImage; the SVG is stretched to the size, so pass a
    /// size with the document's aspect ratio). Null if AppKit cannot read it.</summary>
    public RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) => Svg(svg, size);

    /// <summary>
    /// Rasterizes an SVG through an affine transform (GPUI svg().with_transformation; IPlatform overload added by B, lead decision
    /// option b). unitToOutput maps the unit box the two-argument overload fills to pixels of the returned size x size image. On the Mac
    /// the NSImage vectors are drawn with that transform as the CoreGraphics CTM, so rotated and scaled edges are antialiased at output
    /// resolution (no resampling of a bitmap, unlike the interface's software default). Null if AppKit cannot read the SVG.
    /// </summary>
    public RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) => Svg(svg, size, unitToOutput);

    /// <summary>Same as <see cref="RasterizeSvg(ReadOnlySpan{byte}, IntSize, TransformationMatrix)"/>, without a platform instance.</summary>
    public static RgbaImage? Svg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput)
    {
        if (svg.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        var px = new byte[checked(size.Width * size.Height * 4)];
        float* m = stackalloc float[6] { unitToOutput.M11, unitToOutput.M12, unitToOutput.M21, unitToOutput.M22, unitToOutput.Dx, unitToOutput.Dy };
        fixed (byte* s = svg) fixed (byte* p = px)
            if (N.gpx_svg_rasterize_transformed(s, svg.Length, size.Width, size.Height, m, p) == 0) return null;
        return new RgbaImage(size.Width, size.Height, px);
    }

    /// <summary>Same as <see cref="RasterizeSvg(ReadOnlySpan{byte}, IntSize)"/>, without a platform instance.</summary>
    public static RgbaImage? Svg(ReadOnlySpan<byte> svg, IntSize size)
    {
        if (svg.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        var px = new byte[checked(size.Width * size.Height * 4)];
        fixed (byte* s = svg) fixed (byte* p = px)
            if (N.gpx_svg_rasterize(s, svg.Length, size.Width, size.Height, p) == 0) return null;
        return new RgbaImage(size.Width, size.Height, px);
    }
}

/// <summary>Image encoding for tests and tools (ImageIO).</summary>
public enum ImageFileFormat { /** <summary>PNG.</summary> */ Png, /** <summary>JPEG (quality 1.0).</summary> */ Jpeg, /** <summary>GIF (frames).</summary> */ Gif }

public static unsafe partial class ImageFiles
{
    /// <summary>Writes one or more same-size frames (GIF animates them with <paramref name="delay"/>). False if ImageIO failed.</summary>
    public static bool Write(string path, ImageFileFormat format, IReadOnlyList<RgbaImage> frames, TimeSpan delay = default)
    {
        if (frames.Count == 0) return false;
        int w = frames[0].Width, h = frames[0].Height;
        var all = new byte[checked(w * h * 4 * frames.Count)];
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i].Width != w || frames[i].Height != h) throw new ArgumentException("frames differ in size", nameof(frames));
            frames[i].Pixels.CopyTo(all, i * w * h * 4);
        }
        fixed (char* p = path) fixed (byte* px = all)
            return N.gpx_image_encode(p, path.Length, (int)format, px, frames.Count, w, h, delay.TotalSeconds) != 0;
    }
}
