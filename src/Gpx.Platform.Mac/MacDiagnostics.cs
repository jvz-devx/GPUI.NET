using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

internal sealed record DisplayInfo(float Width, float Height, float Scale, float RefreshHz);

internal sealed record PlatformDiagnostics(
    string Platform, string Renderer, bool MetalAvailable, string MetalDevice, int GpuFamilyApple, bool GpuFamilyMac2,
    bool UnifiedMemory, ulong RecommendedMaxWorkingSetBytes, string ShaderLibrary, int NativeAbiVersion, string OsVersion,
    IReadOnlyList<DisplayInfo> Displays, string? FallbackReason)
{
    public override string ToString() =>
        $"platform        {Platform}\n" +
        $"renderer        {Renderer}{(FallbackReason is null ? "" : " (" + FallbackReason + ")")}\n" +
        $"metal device    {(MetalAvailable ? MetalDevice : "unavailable")}\n" +
        $"gpu family      {(GpuFamilyApple > 0 ? "Apple" + GpuFamilyApple : "-")}{(GpuFamilyMac2 ? " + Mac2" : "")}, unified memory {UnifiedMemory}\n" +
        $"working set     {RecommendedMaxWorkingSetBytes / (1024 * 1024)} MiB recommended max\n" +
        $"shader library  {ShaderLibrary}\n" +
        $"native shim     libgpx_native ABI {NativeAbiVersion}\n" +
        $"macOS           {OsVersion}\n" +
        string.Concat(Displays.Select((d, i) => $"display {i}       {d.Width}x{d.Height} pt @{d.Scale}x, {d.RefreshHz} Hz\n"));

    public string ToJson()
    {
        var displays = string.Join(",", Displays.Select(d => $"{{\"width\":{d.Width},\"height\":{d.Height},\"scale\":{d.Scale},\"refresh_hz\":{d.RefreshHz}}}"));
        return $"{{\"platform\":{JsonText.Quote(Platform)},\"renderer\":{JsonText.Quote(Renderer)},\"metal_available\":{(MetalAvailable ? "true" : "false")}," +
               $"\"metal_device\":{JsonText.Quote(MetalDevice)},\"gpu_family_apple\":{GpuFamilyApple},\"gpu_family_mac2\":{(GpuFamilyMac2 ? "true" : "false")}," +
               $"\"unified_memory\":{(UnifiedMemory ? "true" : "false")},\"recommended_max_working_set\":{RecommendedMaxWorkingSetBytes}," +
               $"\"shader_library\":{JsonText.Quote(ShaderLibrary)},\"native_abi\":{NativeAbiVersion},\"os\":{JsonText.Quote(OsVersion)},\"displays\":[{displays}]," +
               $"\"fallback_reason\":{JsonText.Quote(FallbackReason)}}}";
    }
}

/// <param name="FrameIndex">Process-wide present counter.</param>
/// <param name="CpuMs">CPU time encoding the frame in the shim (copy + encode + present scheduling).</param>
/// <param name="GpuMs">MTLCommandBuffer GPUEndTime − GPUStartTime; null for the CoreGraphics renderer.</param>
/// <param name="CommitUptimeNs">CLOCK_UPTIME_RAW right before commit.</param>
/// <param name="PresentedUptimeNs">CAMetalDrawable presentedTime (same clock), null if not (yet) reported.</param>
/// <param name="IsCapture">The present was a CaptureFrame re-present.</param>
internal readonly record struct FrameTiming(long FrameIndex, double CpuMs, double? GpuMs, ulong CommitUptimeNs, ulong? PresentedUptimeNs, bool IsCapture);

internal static unsafe class MacDiagnostics
{
    internal static long s_pendingDispatch;
    internal static long s_windowHandles;

    internal static void ReportException(Exception e) => CallbackDiagnostics.Report("gpx-mac", "platform callback", e);

    static int s_diagEmitted;

    /// <summary>With GPX_DIAG=1: one GPX_DIAG {json} line on stderr when the first built-in-lane window starts; external renderers print their own.</summary>
    internal static void EmitDiagOnce(RendererInfo info, string? fallbackReason)
    {
        static string Snake(string t) => t switch { "DiscreteGpu" => "discrete_gpu", "IntegratedGpu" => "integrated_gpu", "VirtualGpu" => "virtual_gpu", "Cpu" => "cpu", _ => "unknown" };
        if (Environment.GetEnvironmentVariable("GPX_DIAG") != "1" || Interlocked.Exchange(ref s_diagEmitted, 1) != 0) return;
        var d = Collect(info.Renderer);
        Console.Error.WriteLine("GPX_DIAG {" +
            $"\"renderer\":{JsonText.Quote(info.Renderer)},\"backend\":{JsonText.Quote(info.Backend.ToLowerInvariant())},\"adapter\":{JsonText.Quote(info.Adapter)},\"device\":{JsonText.Quote(info.Adapter)}," +
            $"\"device_type\":{JsonText.Quote(Snake(info.DeviceType))},\"software\":{(info.IsSoftware ? "true" : "false")},\"driver\":{JsonText.Quote(info.Driver)}," +
            $"\"shader_library\":{JsonText.Quote(d.ShaderLibrary)},\"native_lib\":{JsonText.Quote("libgpx_native ABI " + d.NativeAbiVersion)},\"os\":{JsonText.Quote("macOS " + d.OsVersion)}," +
            $"\"headless\":false,\"fallback_reason\":{JsonText.Quote(fallbackReason)}}}");
        Console.Error.Flush();
    }

    /// <summary>Safe to call before or without MacPlatform.</summary>
    public static PlatformDiagnostics Collect(string? rendererInUse = null)
    {
        Callbacks.EnsureInstalled();
        var ctx = MetalContext.Shared;
        GpxSystemInfo si;
        N.gpx_system_info(ctx?.Handle ?? 0, &si);
        var displays = new List<DisplayInfo>();
        for (int i = 0; i < Math.Min(si.DisplayCount, 8); i++)
            displays.Add(new DisplayInfo(si.DisplayW[i], si.DisplayH[i], si.DisplayScale[i], si.DisplayRefreshHz[i]));
        string device = new((char*)si.DeviceName, 0, si.DeviceNameLen);
        string shaders = si.HasMetal == 0 ? "none" : si.ShadersFromSource == 1 ? "runtime-compiled from embedded source (fallback)" : "offline metallib (embedded)";
        string renderer = rendererInUse ?? MacPlatform.Current?.RendererName ?? (ctx is null ? "coregraphics" : "metal");
        return new PlatformDiagnostics("macos-appkit-metal", renderer, si.HasMetal != 0, device, si.GpuFamilyApple, si.GpuFamilyMac == 2,
            si.UnifiedMemory != 0, si.RecommendedMaxWorkingSet, shaders, si.AbiVersion, $"{si.OsMajor}.{si.OsMinor}.{si.OsPatch}",
            displays, MacPlatform.Current?.BuiltInFallbackReason);
    }
}
