using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Renderer.Wgpu;

/// <summary>One DXGI adapter as the backend choice sees it. <see cref="Outputs"/> is null when DXGI could not say (EnumOutputs
/// failed with something other than DXGI_ERROR_NOT_FOUND, as in session 0).</summary>
internal readonly record struct DxgiAdapter(string Name, uint VendorId, uint DeviceId, bool Software, int? Outputs)
{
    internal const uint MicrosoftVendor = 0x1414, BasicRenderDevice = 0x008C;

    /// <summary>A GPU from a hardware vendor (not WARP, Basic Render/Display or another Microsoft adapter).</summary>
    internal bool Hardware => !Software && VendorId != MicrosoftVendor;

    /// <summary>Microsoft Basic Render/Display or a DXGI software adapter: what drives the screen of a VM without a display GPU.</summary>
    internal bool Basic => Software || (VendorId == MicrosoftVendor && DeviceId == BasicRenderDevice);

    public override string ToString() => $"'{Name}' {VendorId:X4}:{DeviceId:X4}{(Software ? " software" : "")}";
}

/// <summary>The Windows backend choice when GPX_WGPU_BACKEND is not set.</summary>
internal readonly record struct BackendChoice(bool TryVulkan, string Reason);

/// <summary>Windows: D3D12 by default; Vulkan first when the GPU is render-only and the screen belongs to Microsoft's basic display
/// adapter (a VM with a GPU virtual function and no display GPU). There D3D12 presents through a software path: on the R14 VM it
/// cost 67% of a core at 15 fps for an idle animation, against 3-4% with Vulkan on the same GPU. Hybrid laptops, where a hardware
/// GPU owns the screen, keep D3D12.</summary>
internal static class WgpuBackendChoice
{
    /// <summary>The rule, over DXGI's adapter list. Pure; property-tested in Gpx.Wgpu.Tests.</summary>
    internal static BackendChoice Decide(IReadOnlyList<DxgiAdapter> adapters)
    {
        if (adapters.Count == 0) return new(false, "DXGI lists no adapters");
        foreach (var a in adapters)
            if (a.Outputs is null) return new(false, $"DXGI could not list the outputs of {a}");
        var hardware = adapters.Where(a => a.Hardware).ToList();
        if (hardware.Count == 0) return new(false, "no hardware adapter");
        foreach (var a in hardware)
            if (a.Outputs > 0) return new(false, $"hardware adapter {a} owns an output");
        var owners = adapters.Where(a => a.Outputs > 0).ToList();
        // No output anywhere is a headless machine, not the render-only VM (whose screen DXGI lists under Basic Render).
        if (owners.Count == 0) return new(false, "no adapter owns an output");
        foreach (var a in owners)
            if (!a.Basic) return new(false, $"output owned by {a}, not a basic display adapter");
        return new(true, $"render-only GPU {string.Join(", ", hardware)} (outputs on {string.Join(", ", owners)})");
    }

    /// <summary>The backends a new Windows context tries, in order. The rule only puts Vulkan in front of the default chain (D3D12,
    /// then the platform's software renderer when the window cannot be created); it never shortens it. <paramref name="demotion"/>
    /// is why Vulkan already failed at a surface in this process (WgpuContext.VulkanDemotion): then the default chain runs as is.</summary>
    internal static ulong[] Plan(BackendChoice choice, string? demotion) =>
        choice.TryVulkan && demotion is null
            ? [Native.Usage.InstanceBackendVulkan, Native.Usage.InstanceBackendDX12]
            : [Native.Usage.InstanceBackendDX12];

    /// <summary>The backend_reason GPX_DIAG reports for <see cref="Plan"/>, before the attempts add their outcome.</summary>
    internal static string PlanReason(BackendChoice choice, string? demotion) =>
        choice.TryVulkan && demotion is not null ? $"{choice.Reason}; Vulkan failed at a surface earlier ({demotion}), D3D12" : choice.Reason;

    /// <summary>Whether the Vulkan adapter wgpu picked is one of the render-only hardware adapters the rule fired for.</summary>
    internal static bool SameHardware(IReadOnlyList<DxgiAdapter> adapters, uint vendorId, uint deviceId) =>
        adapters.Any(a => a.Hardware && a.VendorId == vendorId && a.DeviceId == deviceId);

    /// <summary>DXGI's adapters with their output counts (IDXGIFactory1::EnumAdapters1, IDXGIAdapter::EnumOutputs).</summary>
    [SupportedOSPlatform("windows")]
    internal static unsafe List<DxgiAdapter> Probe()
    {
        var list = new List<DxgiAdapter>();
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");   // IDXGIFactory1
        nint factory;
        int hr = CreateDXGIFactory1(&iid, &factory);
        if (hr < 0 || factory == 0) throw new InvalidOperationException($"CreateDXGIFactory1 failed (0x{hr:X8})");
        try
        {
            var desc = stackalloc byte[DescSize];
            for (uint i = 0; ; i++)
            {
                nint adapter;
                // IDXGIFactory1::EnumAdapters1 (vtable slot 12); DXGI_ERROR_NOT_FOUND ends the list.
                hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(factory, 12))(factory, i, &adapter);
                if (hr < 0) break;
                try
                {
                    // IDXGIAdapter1::GetDesc1 (slot 10): DXGI_ADAPTER_DESC1.
                    new Span<byte>(desc, DescSize).Clear();
                    if (((delegate* unmanaged[Stdcall]<nint, byte*, int>)Slot(adapter, 10))(adapter, desc) < 0) continue;
                    string name = new string((char*)desc).TrimEnd();
                    uint vendor = *(uint*)(desc + 256), device = *(uint*)(desc + 260), flags = *(uint*)(desc + 304);
                    list.Add(new DxgiAdapter(name, vendor, device, (flags & 2) != 0 /* DXGI_ADAPTER_FLAG_SOFTWARE */, CountOutputs(adapter)));
                }
                finally { Release(adapter); }
            }
        }
        finally { Release(factory); }
        return list;
    }

    const int DescSize = 312;   // DXGI_ADAPTER_DESC1: Description[128] WCHAR, ids at 256..268, memory sizes, LUID, Flags at 304
    const int NotFound = unchecked((int)0x887A0002);   // DXGI_ERROR_NOT_FOUND

    static unsafe int? CountOutputs(nint adapter)
    {
        for (uint o = 0; ; o++)
        {
            nint output;
            // IDXGIAdapter::EnumOutputs (slot 7).
            int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(adapter, 7))(adapter, o, &output);
            if (hr == NotFound) return (int)o;
            if (hr < 0) return null;
            Release(output);
        }
    }

    static unsafe void* Slot(nint obj, int slot) => (*(void***)obj)[slot];

    static unsafe void Release(nint obj)
    {
        if (obj != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(obj, 2))(obj);
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    static extern unsafe int CreateDXGIFactory1(Guid* riid, nint* factory);

    /// <summary>The probe for the backend choice, with its cost; any failure keeps D3D12.</summary>
    [SupportedOSPlatform("windows")]
    internal static (List<DxgiAdapter>? Adapters, BackendChoice Choice, double Ms) ProbeAndDecide()
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var adapters = Probe();
            return (adapters, Decide(adapters), sw.Elapsed.TotalMilliseconds);
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            return (null, new(false, "DXGI probe failed: " + e.Message), sw.Elapsed.TotalMilliseconds);
        }
    }
}
