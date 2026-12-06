namespace Gpx.Platform.Linux;

internal static class X11WindowIcon
{
    // Xlib takes one native long for each format-32 CARDINAL, including on LP64.
    internal static nuint[]? Encode(RgbaImage? image)
    {
        if (image is not { Width: > 0, Height: > 0, Pixels: { } pixels }) return null;
        long count = (long)image.Width * image.Height;
        if (pixels.Length % 4 != 0 || count != pixels.Length / 4) return null;

        var words = new nuint[(int)count + 2];
        words[0] = (uint)image.Width;
        words[1] = (uint)image.Height;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            words[2 + i / 4] = ((uint)pixels[i + 3] << 24) | ((uint)pixels[i] << 16)
                | ((uint)pixels[i + 1] << 8) | pixels[i + 2];
        }
        return words;
    }
}
