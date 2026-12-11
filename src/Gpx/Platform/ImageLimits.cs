// Size limits every image decoder checks before it allocates from a header: the Linux managed decoders, the Windows WIC path, the
// macOS ImageIO path and the headless PNG decoder. A file that one backend refuses for its size is refused by the others too.
// Original code.
namespace Gpx;

/// <summary>Largest image a decoder accepts: 32,768 pixels per side and 512 MiB of RGBA per frame, the allocation cap upstream
/// decodes under (the image crate's default <c>Limits::max_alloc</c>), so a 48 MP photo (195 MB) or a 20000 × 4000 panorama
/// decodes. An animation keeps at most 4,096 frames and 512 MiB of full-frame RGBA. A damaged or hostile header must not make a
/// decoder allocate gigabytes.</summary>
internal static class ImageLimits
{
    /// <summary>Largest width or height.</summary>
    public const int MaxSide = 32768;
    /// <summary>Most bytes of one decoded RGBA frame (width × height × 4).</summary>
    public const long MaxFrameBytes = 512L * 1024 * 1024;
    /// <summary>Most frames of one animation.</summary>
    public const int MaxFrames = 4096;
    /// <summary>Most bytes of RGBA frames one animation keeps (as one frame may: a one-frame animation of any size that fits
    /// decodes).</summary>
    public const long MaxAnimationBytes = MaxFrameBytes;

    /// <summary>Whether a frame of this size is within the limits (positive, each side and the RGBA bytes capped).</summary>
    internal static bool Fits(int width, int height) =>
        width is > 0 and <= MaxSide && height is > 0 and <= MaxSide && 4L * width * height <= MaxFrameBytes;

    /// <summary>Whether an animation of this many frames of frameBytes each is within the limits.</summary>
    internal static bool FitsAnimation(int frameBytes, long frames) =>
        frames <= MaxFrames && frames * frameBytes <= MaxAnimationBytes;
}
