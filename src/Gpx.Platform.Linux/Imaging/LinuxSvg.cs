using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux.Imaging;

// Render vectors directly onto the caller's pixel grid. Svg.Paint extracts alpha into the
// monochrome atlas and applies the element tint, including its opacity, at paint time.
internal static unsafe class LinuxSvg
{
    [StructLayout(LayoutKind.Sequential)]
    struct Dimensions { public int Width, Height; public double Em, Ex; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rectangle { public double X, Y, Width, Height; }
    [StructLayout(LayoutKind.Sequential)]
    struct Matrix { public double Xx, Yx, Xy, Yy, X0, Y0; }

    sealed class Api(nint lib)
    {
        internal readonly delegate* unmanaged<byte*, nuint, void*, nint> Parse =
            (delegate* unmanaged<byte*, nuint, void*, nint>)NativeLibrary.GetExport(lib, "rsvg_handle_new_from_data");
        internal readonly delegate* unmanaged<nint, Dimensions*, void> Size =
            (delegate* unmanaged<nint, Dimensions*, void>)NativeLibrary.GetExport(lib, "rsvg_handle_get_dimensions");
        internal readonly delegate* unmanaged<nint, nint, Rectangle*, void*, int> Draw =
            (delegate* unmanaged<nint, nint, Rectangle*, void*, int>)NativeLibrary.GetExport(lib, "rsvg_handle_render_document");
        internal readonly delegate* unmanaged<nint, void> Unref =
            (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(lib, "g_object_unref");
        internal readonly delegate* unmanaged<byte*, int, int, int, int, nint> Surface =
            (delegate* unmanaged<byte*, int, int, int, int, nint>)NativeLibrary.GetExport(lib, "cairo_image_surface_create_for_data");
        internal readonly delegate* unmanaged<int, Rectangle*, nint> Recording =
            (delegate* unmanaged<int, Rectangle*, nint>)NativeLibrary.GetExport(lib, "cairo_recording_surface_create");
        internal readonly delegate* unmanaged<nint, nint, double, double, void> Source =
            (delegate* unmanaged<nint, nint, double, double, void>)NativeLibrary.GetExport(lib, "cairo_set_source_surface");
        internal readonly delegate* unmanaged<nint, void> Paint = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(lib, "cairo_paint");
        internal readonly delegate* unmanaged<nint, void> ReleaseSurface =
            (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(lib, "cairo_surface_destroy");
        internal readonly delegate* unmanaged<nint, nint> Context = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(lib, "cairo_create");
        internal readonly delegate* unmanaged<nint, void> ReleaseContext = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(lib, "cairo_destroy");
        internal readonly delegate* unmanaged<nint, Matrix*, void> Transform =
            (delegate* unmanaged<nint, Matrix*, void>)NativeLibrary.GetExport(lib, "cairo_set_matrix");
        internal readonly delegate* unmanaged<nint, void> Flush = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(lib, "cairo_surface_flush");
        internal readonly delegate* unmanaged<nint, int> Status = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(lib, "cairo_status");
    }

    static readonly Lazy<Api?> s_library = new(() => ImagingLibrary.Bind("librsvg-2.so.2", "GPX_RSVG_LIB", lib => new Api(lib)));

    internal static RgbaImage? Render(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix transform)
    {
        if (svg.IsEmpty || !ImageLimits.Fits(size.Width, size.Height) || s_library.Value is not { } api) return null;
        nint handle;
        fixed (byte* input = svg) handle = api.Parse(input, (nuint)svg.Length, null);
        if (handle == 0) return null;
        try
        {
            Dimensions dim;
            api.Size(handle, &dim);
            if (dim.Width <= 0 || dim.Height <= 0) return null;
            var pixels = new byte[size.Width * size.Height * 4];
            var result = new RgbaImage(size.Width, size.Height, pixels);
            if (transform.Inverse() is null) return result;
            fixed (byte* buffer = pixels)
            {
                nint surface = api.Surface(buffer, 0 /* CAIRO_FORMAT_ARGB32 */, size.Width, size.Height, size.Width * 4);
                nint context = api.Context(surface);
                try
                {
                    if (!Draw(api, handle, context, dim, transform)) return null;
                    api.Flush(surface);
                }
                finally { api.ReleaseContext(context); api.ReleaseSurface(surface); }
            }
            // Cairo ARGB32 is a native-endian, premultiplied 0xAARRGGBB word.
            Span<uint> words = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
            for (int i = 0; i < words.Length; i++)
            {
                uint word = words[i], a = word >> 24;
                if (a == 0) continue;
                pixels[i * 4] = Straight(word >> 16, a);
                pixels[i * 4 + 1] = Straight(word >> 8, a);
                pixels[i * 4 + 2] = Straight(word, a);
                pixels[i * 4 + 3] = (byte)a;
            }
            return result;
        }
        finally { api.Unref(handle); }
    }

    static bool Draw(Api api, nint handle, nint context, Dimensions dim, TransformationMatrix transform)
    {
        // librsvg renders intermediate opacity/filter groups in device-aligned coordinates.
        // An external quarter-turn can give such a group zero coverage. Record in an
        // axis-aligned viewport at the requested pixel density, then replay through Cairo.
        var viewport = new Rectangle { Width = dim.Width, Height = dim.Height };
        var extent = new Rectangle
        {
            Width = Math.Max(1, double.Hypot(transform.M11, transform.M21)),
            Height = Math.Max(1, double.Hypot(transform.M12, transform.M22)),
        };
        if (!ImageLimits.Fits((int)Math.Ceiling(extent.Width), (int)Math.Ceiling(extent.Height))) return false;
        var scale = new Matrix { Xx = extent.Width / dim.Width, Yy = extent.Height / dim.Height };
        if (transform.M11 == extent.Width && transform.M22 == extent.Height &&
            transform.M12 == 0 && transform.M21 == 0 && transform.Dx == 0 && transform.Dy == 0)
        {
            api.Transform(context, &scale);
            return api.Draw(handle, context, &viewport, null) != 0 && api.Status(context) == 0;
        }

        nint recording = api.Recording(0x3000 /* CAIRO_CONTENT_COLOR_ALPHA */, &extent);
        try
        {
            nint recorder = api.Context(recording);
            try
            {
                api.Transform(recorder, &scale);
                if (api.Draw(handle, recorder, &viewport, null) == 0 || api.Status(recorder) != 0) return false;
            }
            finally { api.ReleaseContext(recorder); }
            var replay = new Matrix
            {
                Xx = transform.M11 / extent.Width, Yx = transform.M21 / extent.Width,
                Xy = transform.M12 / extent.Height, Yy = transform.M22 / extent.Height,
                X0 = transform.Dx, Y0 = transform.Dy,
            };
            api.Transform(context, &replay);
            api.Source(context, recording, 0, 0);
            api.Paint(context);
            return api.Status(context) == 0;
        }
        finally { api.ReleaseSurface(recording); }
    }

    static byte Straight(uint channel, uint alpha) => (byte)Math.Min(255u, ((channel & 255) * 255 + alpha / 2) / alpha);
}
