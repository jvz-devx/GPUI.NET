// IPlatformBackend.DecodeImage: Windows Imaging Component (built-in plus installed codecs), straight-alpha RGBA. GIF frames are
// composited onto the logical screen (offset from /imgdesc, disposal and delay from /grctlext) so every frame is a full picture;
// other multi-frame containers (ICO sizes, TIFF pages) return their largest frame only. Own implementation.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Imaging;

[SupportedOSPlatform("windows")]
internal static unsafe class WicImageDecoder
{
    // Null when WIC has no codec for the data, it is corrupt, or it is over ImageLimits (a frame or GIF canvas past 512 MiB of RGBA or
    // 32768 a side, a GIF past 4,096 frames or 512 MiB of kept frames, a multi-page file past 4,096 pages; the same limits as Linux
    // and macOS). Any thread (initializes COM for the call when needed).
    public static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return null;
        int init = Ole32.CoInitializeEx(null, Ole32.COINIT_MULTITHREADED);
        try { fixed (byte* p = data) return DecodeCore(p, (uint)data.Length); }
        catch (WindowsApiException) { return null; }
        finally { if (init >= 0) Ole32.CoUninitialize(); } // S_OK/S_FALSE: balance our call; RPC_E_CHANGED_MODE: the thread is STA, leave it
    }

    static DecodedImage? DecodeCore(byte* data, uint length)
    {
        Unk* factory = Wic.CreateFactory(), stream = null, decoder = null;
        try
        {
            if (Wic.CreateStream(factory, &stream) < 0 || Wic.InitializeFromMemory(stream, data, length) < 0) return null;
            if (Wic.CreateDecoderFromStream(factory, stream, &decoder) < 0) return null; // no codec for this data
            uint count = 0;
            if (Wic.GetFrameCount(decoder, &count) < 0 || count == 0) return null;
            Guid container; Wic.GetContainerFormat(decoder, &container);
            return container == Wic.GUID_ContainerFormatGif && count > 1 ? DecodeGif(factory, decoder, count) : DecodeLargest(factory, decoder, count);
        }
        finally { Com.Release(decoder); Com.Release(stream); Com.Release(factory); }
    }

    // A multi-page file (TIFF, ICO) keeps one page, its largest. Every page's size is read from its header first, and pixels are
    // decoded only for the largest page that fits ImageLimits, then the next largest if that one fails, so a file of many large
    // pages decodes one page's pixels, not every page's. At most ImageLimits.MaxFrames pages, else null.
    static DecodedImage? DecodeLargest(Unk* factory, Unk* decoder, uint count)
    {
        if (count > ImageLimits.MaxFrames) return null;
        var sizes = new (int W, int H)[count];
        for (uint i = 0; i < count; i++) sizes[i] = PageSize(decoder, i);
        foreach (int i in PageOrder(sizes))
            if (Frame(factory, decoder, (uint)i, out _, out _) is { } page) return new DecodedImage([new ImageFrame(page, TimeSpan.Zero)]);
        return null;
    }

    // The page's size from its frame header, (0, 0) when WIC can't read it. Decodes no pixels.
    static (int W, int H) PageSize(Unk* decoder, uint index)
    {
        Unk* frame = null;
        try
        {
            uint w = 0, h = 0;
            if (Wic.GetFrame(decoder, index, &frame) < 0 || Wic.GetSize(frame, &w, &h) < 0 || w > int.MaxValue || h > int.MaxValue) return (0, 0);
            return ((int)w, (int)h);
        }
        finally { Com.Release(frame); }
    }

    /// <summary>The indexes of the pages to try, largest area first (the first of equal pages first): pages over ImageLimits, or whose
    /// size is unknown (0), are left out.</summary>
    internal static int[] PageOrder((int W, int H)[] sizes) =>
        [.. Enumerable.Range(0, sizes.Length).Where(i => ImageLimits.Fits(sizes[i].W, sizes[i].H))
            .OrderByDescending(i => (long)sizes[i].W * sizes[i].H)]; // OrderByDescending is stable

    static DecodedImage? DecodeGif(Unk* factory, Unk* decoder, uint count)
    {
        Unk* reader = null;
        Wic.GetDecoderQueryReader(decoder, &reader);
        int width = Wic.ReadUInt(reader, "/logscrdesc/Width") ?? 0, height = Wic.ReadUInt(reader, "/logscrdesc/Height") ?? 0;
        Com.Release(reader);
        var frames = new List<ImageFrame>((int)Math.Min(count, ImageLimits.MaxFrames));
        byte[]? canvas = null;
        for (uint i = 0; i < count; i++)
        {
            var img = Frame(factory, decoder, i, out var meta, out bool ok); // drawn onto the canvas, then dropped: the canvas copies are the budget
            if (!ok || img is null) continue;
            if (canvas is null)
            {
                if (width <= 0 || height <= 0) { width = meta.Left + img.Width; height = meta.Top + img.Height; }
                if (!ImageLimits.Fits(width, height)) return null; // the logical screen is the header's, up to 65535 x 65535
                canvas = new byte[width * height * 4];
            }
            if (!ImageLimits.FitsAnimation(canvas.Length, frames.Count + 1L)) return null; // each frame is a copy of the canvas
            byte[]? restore = meta.Disposal == 3 ? (byte[])canvas.Clone() : null;
            Blit(canvas, width, height, img, meta.Left, meta.Top);
            // GIF delays are in 1/100 s; 0 or 1 means "as fast as possible", which browsers and ImageIO treat as 100 ms
            var delay = TimeSpan.FromMilliseconds(meta.Delay <= 1 ? 100 : meta.Delay * 10);
            frames.Add(new ImageFrame(new RgbaImage(width, height, (byte[])canvas.Clone()), delay));
            if (meta.Disposal == 2) Clear(canvas, width, height, meta.Left, meta.Top, img.Width, img.Height);
            else if (restore is not null) canvas = restore;
        }
        return frames.Count == 0 ? null : new DecodedImage(frames);
    }

    record struct GifMeta(int Left, int Top, int Delay, int Disposal);

    // Null when the frame is over ImageLimits (before its pixels are allocated), WIC can't convert it, or its pixels can't be copied.
    static RgbaImage? Frame(Unk* factory, Unk* decoder, uint index, out GifMeta meta, out bool ok)
    {
        meta = default; ok = false;
        Unk* frame = null, converter = null, reader = null;
        try
        {
            if (Wic.GetFrame(decoder, index, &frame) < 0) return null;
            if (Wic.GetFrameQueryReader(frame, &reader) >= 0)
                meta = new GifMeta(Wic.ReadUInt(reader, "/imgdesc/Left") ?? 0, Wic.ReadUInt(reader, "/imgdesc/Top") ?? 0,
                    Wic.ReadUInt(reader, "/grctlext/Delay") ?? 0, Wic.ReadUInt(reader, "/grctlext/Disposal") ?? 0);
            if (Wic.CreateFormatConverter(factory, &converter) < 0) return null;
            var rgba = Wic.GUID_WICPixelFormat32bppRGBA;
            if (Wic.InitializeConverter(converter, frame, &rgba) < 0) return null;
            uint w = 0, h = 0;
            if (Wic.GetSize(converter, &w, &h) < 0 || w > int.MaxValue || h > int.MaxValue || !ImageLimits.Fits((int)w, (int)h)) return null;
            var px = new byte[checked((int)(w * h * 4))];
            fixed (byte* b = px) if (Wic.CopyPixels(converter, w * 4, (uint)px.Length, b) < 0) return null;
            ok = true;
            return new RgbaImage((int)w, (int)h, px);
        }
        finally { Com.Release(reader); Com.Release(converter); Com.Release(frame); }
    }

    // Source-over of a straight-alpha frame, clipped to the canvas.
    static void Blit(byte[] canvas, int cw, int ch, RgbaImage img, int left, int top)
    {
        for (int y = 0; y < img.Height; y++)
        {
            int cy = top + y;
            if (cy < 0 || cy >= ch) continue;
            for (int x = 0; x < img.Width; x++)
            {
                int cx = left + x;
                if (cx < 0 || cx >= cw) continue;
                int s = (y * img.Width + x) * 4, d = (cy * cw + cx) * 4;
                int sa = img.Pixels[s + 3];
                if (sa == 0) continue;
                if (sa == 255) { Buffer.BlockCopy(img.Pixels, s, canvas, d, 4); continue; }
                int da = canvas[d + 3], oa = sa + da * (255 - sa) / 255;
                for (int c = 0; c < 3; c++)
                    canvas[d + c] = (byte)((img.Pixels[s + c] * sa + canvas[d + c] * da * (255 - sa) / 255) / Math.Max(1, oa));
                canvas[d + 3] = (byte)oa;
            }
        }
    }

    static void Clear(byte[] canvas, int cw, int ch, int left, int top, int w, int h)
    {
        for (int y = Math.Max(0, top); y < Math.Min(ch, top + h); y++)
        {
            int x0 = Math.Max(0, left), x1 = Math.Min(cw, left + w);
            if (x1 > x0) Array.Clear(canvas, (y * cw + x0) * 4, (x1 - x0) * 4);
        }
    }
}
