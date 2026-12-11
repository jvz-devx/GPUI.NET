// Size limits every image decoder checks before it allocates from a header: the Linux managed decoders, the Windows WIC path and
// the headless PNG decoder. A file that one backend refuses for its size is refused by the others too. Original code.
namespace Gpx;

/// <summary>Largest image a decoder accepts: 32,768 pixels per side and 32M pixels (128 MB of RGBA) per frame; an animation holds
/// at most 4,096 frames and 256 MB of full-frame RGBA. A damaged or hostile header must not make a decoder allocate gigabytes.</summary>
internal static class ImageLimits
{
    /// <summary>Largest width or height.</summary>
    public const int MaxSide = 32768;
    /// <summary>Largest width × height of one frame.</summary>
    public const long MaxPixels = 32L * 1024 * 1024;
    /// <summary>Most frames of one animation.</summary>
    public const int MaxFrames = 4096;
    /// <summary>Most bytes of RGBA frames one animation decodes to.</summary>
    public const long MaxAnimationBytes = 256L * 1024 * 1024;

    /// <summary>Whether a frame of this size is within the limits (positive, each side and the area capped).</summary>
    internal static bool Fits(int width, int height) =>
        width is > 0 and <= MaxSide && height is > 0 and <= MaxSide && (long)width * height <= MaxPixels;

    /// <summary>Whether an animation of this many frames of frameBytes each is within the limits.</summary>
    internal static bool FitsAnimation(int frameBytes, long frames) =>
        frames <= MaxFrames && frames * frameBytes <= MaxAnimationBytes;
}
