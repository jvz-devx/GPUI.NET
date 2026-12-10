using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

/// <summary>A read-only snapshot of the last rendered frame and its renderer's counters.</summary>
internal readonly record struct FrameStatistics
{
    internal FrameStatistics(FrameStats stats)
    {
        GpuStart = stats.GpuStart;
        GpuEnd = stats.GpuEnd;
        CpuEncodeMs = stats.CpuEncodeMs;
        FramesPresented = stats.FramesPresented;
        FramesRequested = stats.FramesRequested;
        DrawableWidth = stats.DrawableWidth;
        DrawableHeight = stats.DrawableHeight;
    }

    /// <summary>Host-time seconds at the start of the last completed GPU command buffer.</summary>
    public double GpuStart { get; }
    /// <summary>Host-time seconds at the end of the last completed GPU command buffer.</summary>
    public double GpuEnd { get; }
    /// <summary>GPU time of the last completed frame in milliseconds.</summary>
    public double GpuMs => (GpuEnd - GpuStart) * 1000.0;
    /// <summary>CPU milliseconds spent encoding the last frame in the native renderer.</summary>
    public double CpuEncodeMs { get; }
    /// <summary>Frames presented so far.</summary>
    public ulong FramesPresented { get; }
    /// <summary>Display-link frame requests delivered so far.</summary>
    public ulong FramesRequested { get; }
    /// <summary>Drawable width in device pixels.</summary>
    public int DrawableWidth { get; }
    /// <summary>Drawable height in device pixels.</summary>
    public int DrawableHeight { get; }
}
