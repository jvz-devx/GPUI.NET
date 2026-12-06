using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Gpx.Renderer.Wgpu;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

// wgpu.h WGPUGlobalReport in the pinned wgpu-native ABI. Check every registry, including surfaces.
static partial class WgpuRegistryCounts
{
    static readonly string[] Names = [
        "surfaces", "adapters", "devices", "queues", "pipelineLayouts", "shaderModules", "bindGroupLayouts", "bindGroups",
        "commandBuffers", "renderBundles", "renderPipelines", "computePipelines", "pipelineCaches", "querySets", "buffers",
        "textures", "textureViews", "samplers"
    ];

    [StructLayout(LayoutKind.Sequential)]
    struct Registry { public nuint NumAllocated, NumKeptFromUser, NumReleasedFromUser, ElementSize; }

    [InlineArray(18)]
    struct Report { Registry _first; }

    [LibraryImport("wgpu_native")]
    private static unsafe partial void wgpuGenerateReport(nint instance, Report* report);

    internal static unsafe nuint[] Read(WgpuContext context)
    {
        Assert.Equal(WgpuContext.PinnedVersion, WgpuContext.LibraryVersion, "wgpuGenerateReport ABI");
        context.WaitIdle();
        Report report = default;
        wgpuGenerateReport(context.Instance, &report);
        var counts = new nuint[Names.Length];
        for (int i = 0; i < counts.Length; i++) counts[i] = report[i].NumAllocated;
        return counts;
    }

    internal static void IncludeCachedPipelines(WgpuContext context, nuint[] baseline)
    {
        int pipelines = Array.IndexOf(Names, "renderPipelines");
        baseline[pipelines] = Read(context)[pipelines];
    }

    internal static void AssertRestored(nuint[] before, nuint[] after)
    {
        for (int i = 0; i < Names.Length; i++)
            Assert.Equal(before[i], after[i], "wgpu registry after HWND disposal: " + Names[i]);
    }
}
