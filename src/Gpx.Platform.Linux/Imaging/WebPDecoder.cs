using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux.Imaging;

internal static unsafe class WebPDecoder
{
    [StructLayout(LayoutKind.Sequential)]
    struct WebPData { public byte* Bytes; public nuint Length; }

    [StructLayout(LayoutKind.Sequential)]
    struct AnimationInfo
    {
        public uint Width, Height, LoopCount, Background, FrameCount;
        public fixed uint Reserved[4];
    }

    sealed class Decoder(nint library)
    {
        internal readonly delegate* unmanaged<byte*, nuint, int*, int*, int> Info =
            (delegate* unmanaged<byte*, nuint, int*, int*, int>)NativeLibrary.GetExport(library, "WebPGetInfo");
        internal readonly delegate* unmanaged<byte*, nuint, byte*, nuint, int, byte*> Read =
            (delegate* unmanaged<byte*, nuint, byte*, nuint, int, byte*>)NativeLibrary.GetExport(library, "WebPDecodeRGBAInto");
    }

    sealed class Animation(nint library)
    {
        internal readonly delegate* unmanaged<WebPData*, void*, int, nint> Open =
            (delegate* unmanaged<WebPData*, void*, int, nint>)NativeLibrary.GetExport(library, "WebPAnimDecoderNewInternal");
        internal readonly delegate* unmanaged<nint, AnimationInfo*, int> Info =
            (delegate* unmanaged<nint, AnimationInfo*, int>)NativeLibrary.GetExport(library, "WebPAnimDecoderGetInfo");
        internal readonly delegate* unmanaged<nint, byte**, int*, int> Next =
            (delegate* unmanaged<nint, byte**, int*, int>)NativeLibrary.GetExport(library, "WebPAnimDecoderGetNext");
        internal readonly delegate* unmanaged<nint, void> Close =
            (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(library, "WebPAnimDecoderDelete");
    }

    static readonly Lazy<Decoder?> s_decoder = new(() => ImagingLibrary.Bind("libwebp.so.7", "GPX_WEBP_LIB", lib => new Decoder(lib)));
    static readonly Lazy<Animation?> s_animation = new(() => ImagingLibrary.Bind("libwebpdemux.so.2", "GPX_WEBPDEMUX_LIB", lib => new Animation(lib)));

    internal static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (s_decoder.Value is not { } decoder) return null;
        fixed (byte* bytes = data)
        {
            int w, h;
            if (decoder.Info(bytes, (nuint)data.Length, &w, &h) == 0 || !ImageLimits.Fits(w, h)) return null;
            int length = w * h * 4;
            if (data.Length > 20 && data.Slice(12, 4).SequenceEqual("VP8X"u8) && (data[20] & 2) != 0)
            {
                if (s_animation.Value is not { } anim) return null;
                var source = new WebPData { Bytes = bytes, Length = (nuint)data.Length };
                nint handle = anim.Open(&source, null, 0x0107); // demux ABI 1, default straight RGBA
                if (handle == 0) return null;
                try
                {
                    AnimationInfo info;
                    if (anim.Info(handle, &info) == 0 || info.Width != w || info.Height != h ||
                        info.FrameCount == 0 || !ImageLimits.FitsAnimation(length, info.FrameCount)) return null;
                    var frames = new List<ImageFrame>();
                    int previous = 0;
                    for (int i = 0; i < info.FrameCount; i++)
                    {
                        byte* canvas;
                        int timestamp;
                        if (anim.Next(handle, &canvas, &timestamp) == 0 || canvas == null || timestamp < previous) return null;
                        var frame = new RgbaImage(w, h, new ReadOnlySpan<byte>(canvas, length).ToArray());
                        frames.Add(new ImageFrame(frame, TimeSpan.FromMilliseconds(timestamp - previous)));
                        previous = timestamp;
                    }
                    return new DecodedImage(frames);
                }
                finally { anim.Close(handle); }
            }

            var rgba = new byte[length];
            fixed (byte* output = rgba)
                if (decoder.Read(bytes, (nuint)data.Length, output, (nuint)length, w * 4) == null) return null;
            var image = new RgbaImage(w, h, rgba);
            if (data.Length > 20 && data.Slice(12, 4).SequenceEqual("VP8X"u8) && (data[20] & 8) != 0)
                image = ImageOrientation.Apply(image, Orientation(data[12..]));
            return new DecodedImage([new ImageFrame(image, TimeSpan.Zero)]);
        }
    }

    static int Orientation(ReadOnlySpan<byte> chunks)
    {
        while (chunks.Length >= 8)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(chunks[4..]);
            long padded = (long)size + (size & 1);
            if (padded > chunks.Length - 8) break;
            if (chunks[..4].SequenceEqual("EXIF"u8)) return ImageOrientation.Read(chunks.Slice(8, (int)size));
            chunks = chunks[(8 + (int)padded)..];
        }
        return 1;
    }
}
