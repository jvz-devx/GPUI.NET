using Gpx.Platform.Linux.Imaging;

namespace Gpx.Platform.Linux;

public sealed unsafe partial class LinuxPlatform
{
    /// <inheritdoc/>
    public DecodedImage? DecodeImage(ReadOnlySpan<byte> data) => LinuxImages.Decode(data);

    /// <inheritdoc/>
    public RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size) =>
        RasterizeSvg(svg, size, TransformationMatrix.Scaling(size.Width, size.Height));

    /// <inheritdoc/>
    public RgbaImage? RasterizeSvg(ReadOnlySpan<byte> svg, IntSize size, TransformationMatrix unitToOutput) =>
        LinuxSvg.Render(svg, size, unitToOutput);
}
