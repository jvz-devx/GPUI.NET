using Gpx.Platform.Linux.Imaging;

namespace Gpx.Platform.Linux;

public sealed unsafe partial class LinuxPlatform
{
    /// <inheritdoc/>
    internal DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => LinuxImages.Decode(data);

    /// <inheritdoc/>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) =>
        RasterizeSvg(svg, size, TransformationMatrix.Scaling(size.Width, size.Height));

    /// <inheritdoc/>
    internal RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) =>
        LinuxSvg.Render(svg, size, unitToOutput);
}
