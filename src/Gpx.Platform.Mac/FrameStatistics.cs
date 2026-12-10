using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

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

    /// <summary>Host-time seconds.</summary>
    public double GpuStart { get; }
    public double GpuEnd { get; }
    public double GpuMs => (GpuEnd - GpuStart) * 1000.0;
    public double CpuEncodeMs { get; }
    public ulong FramesPresented { get; }
    public ulong FramesRequested { get; }
    /// <summary>Device pixels.</summary>
    public int DrawableWidth { get; }
    public int DrawableHeight { get; }
}
