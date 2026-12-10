using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Upstream uses the image crate and resvg; on the Mac the platform uses ImageIO and NSImage. Original code.
public sealed unsafe partial class MacPlatform
{
    /// <summary>Straight-alpha RGBA; all frames with delays.</summary>
    internal DecodedImage? DecodeImage(ReadOnlySpan<byte> data)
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

    /// <summary>The SVG is stretched to the size, so pass a size with the document's aspect ratio.</summary>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size)
    {
        if (svg.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        var px = new byte[checked(size.Width * size.Height * 4)];
        fixed (byte* s = svg) fixed (byte* p = px)
            if (N.gpx_svg_rasterize(s, svg.Length, size.Width, size.Height, p) == 0) return null;
        return new RgbaImage(size.Width, size.Height, px);
    }

    /// <summary>The transform is the CoreGraphics CTM, so rotated and scaled edges are antialiased at output resolution (no bitmap
    /// resampling).</summary>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput)
    {
        if (svg.IsEmpty || size.Width <= 0 || size.Height <= 0) return null;
        var px = new byte[checked(size.Width * size.Height * 4)];
        float* m = stackalloc float[6] { unitToOutput.M11, unitToOutput.M12, unitToOutput.M21, unitToOutput.M22, unitToOutput.Dx, unitToOutput.Dy };
        fixed (byte* s = svg) fixed (byte* p = px)
            if (N.gpx_svg_rasterize_transformed(s, svg.Length, size.Width, size.Height, m, p) == 0) return null;
        return new RgbaImage(size.Width, size.Height, px);
    }
}

internal enum ImageFileFormat { /** <summary>PNG.</summary> */ Png, /** <summary>JPEG (quality 1.0).</summary> */ Jpeg, /** <summary>GIF (frames).</summary> */ Gif }

internal static unsafe partial class ImageFiles
{
    /// <summary>Same-size frames; GIF animates them with <paramref name="delay"/>.</summary>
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
