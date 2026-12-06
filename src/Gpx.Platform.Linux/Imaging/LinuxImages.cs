using System.Runtime.InteropServices;

namespace Gpx.Platform.Linux.Imaging;

internal static class LinuxImages
{
    internal static DecodedImage? Decode(ReadOnlySpan<byte> data)
    {
        if (GifDecoder.IsGif(data)) return GifDecoder.Decode(data);
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8))
            return WebPDecoder.Decode(data);
        var image = PngDecoder.IsPng(data) ? PngDecoder.Decode(data) : JpegDecoder.Decode(data);
        return image is null ? null : new DecodedImage([new ImageFrame(image, TimeSpan.Zero)]);
    }
}

// dlopen/dlsym search the dependency tree of the selected library. Keep successful handles
// for the lifetime of the process; reject incomplete installations before calling native code.
internal static class ImagingLibrary
{
    internal static T? Bind<T>(string soname, string setting, Func<nint, T> bind) where T : class
    {
        string? path = Environment.GetEnvironmentVariable(setting);
        if (!NativeLibrary.TryLoad(string.IsNullOrEmpty(path) ? soname : path, out nint library)) return null;
        try { return bind(library); }
        catch (EntryPointNotFoundException) { NativeLibrary.Free(library); return null; }
    }
}
