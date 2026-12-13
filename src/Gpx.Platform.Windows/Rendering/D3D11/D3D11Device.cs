using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Rendering;

// One immediate context per renderer. The flip chain is only a destination: Present never
// invalidates the render target, so Capture and repaints see the same frame.
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class D3D11Device : IDisposable
{
    readonly nint _hwnd;
    nint _device, _context, _swapChain;
    D3D11Target _target;

    public nint Device => _device;
    public nint Context => _context;
    public RendererInfo Info { get; }
    public IntSize Size => _target.Size;
    public nint TargetView => _target.View;

    public D3D11Device(nint hwnd, IntSize size, bool warp)
    {
        _hwnd = hwnd;
        try
        {
            int level = 0xb000; // D3D_FEATURE_LEVEL_11_0 only, for shader model 5.
            fixed (nint* device = &_device, context = &_context)
                Check(D3D11CreateDevice(0, warp ? 5 /* WARP */ : 1 /* HARDWARE */, 0, 0, &level, 1, 7 /* D3D11_SDK_VERSION */,
                    device, null, context), warp ? "D3D11CreateDevice (WARP FL11_0)" : "D3D11CreateDevice (hardware FL11_0)");
            size = TargetSize(size);
            Info = InitializeDxgi(size, warp);
            _target = new D3D11Target(_device, size);
        }
        catch { Dispose(); throw; }
    }

    // Use the device's actual adapter and its factory, including on hybrid GPU systems.
    RendererInfo InitializeDxgi(IntSize size, bool warp)
    {
        nint dxgi = 0, adapter = 0, adapter1 = 0;
        try
        {
            Check(Com.QueryInterface((void*)_device, Iid.IID_IDXGIDevice, (void**)&dxgi), "QueryInterface(IDXGIDevice)");
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(dxgi, Vt.IDXGIDevice.GetAdapter))(dxgi, &adapter),
                "IDXGIDevice.GetAdapter");
            Check(Com.QueryInterface((void*)adapter, Iid.IID_IDXGIAdapter1, (void**)&adapter1), "QueryInterface(IDXGIAdapter1)");
            DXGI_ADAPTER_DESC1 desc = default;
            Check(((delegate* unmanaged[Stdcall]<nint, DXGI_ADAPTER_DESC1*, int>)Slot(adapter1, Vt.IDXGIAdapter1.GetDesc1))
                (adapter1, &desc), "IDXGIAdapter1.GetDesc1");
            var description = new ReadOnlySpan<char>(desc.Description, 128);
            int end = description.IndexOf('\0');
            string name = (end < 0 ? description : description[..end]).ToString();
            bool software = (desc.Flags & 2 /* DXGI_ADAPTER_FLAG_SOFTWARE */) != 0 || (desc.VendorId == 0x1414 && desc.DeviceId == 0x008c);
            if (software && !warp)
                throw new PlatformNotSupportedException($"D3D11 requires a hardware adapter, got {name}.");

            if (_hwnd != 0) CreateSwapChain(adapter, size);
            return new("d3d11", "Dx11", name, DeviceType(software, desc.VendorId), software,
                $"Direct3D 11 FL11_0 ({desc.VendorId:X4}:{desc.DeviceId:X4})");
        }
        finally { Release(ref adapter1); Release(ref adapter); Release(ref dxgi); }
    }

    // The same names as wgpu's adapter types. A unified-memory adapter is integrated (D3D11_FEATURE_D3D11_OPTIONS2).
    string DeviceType(bool software, uint vendor)
    {
        if (software) return "Cpu";
        if (vendor == 0x15ad) return "VirtualGpu";
        D3D11_FEATURE_DATA_D3D11_OPTIONS2 options = default;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)Slot(_device, Vt.ID3D11Device.CheckFeatureSupport))
            (_device, 14 /* D3D11_FEATURE_D3D11_OPTIONS2 */, &options, (uint)sizeof(D3D11_FEATURE_DATA_D3D11_OPTIONS2));
        return hr < 0 ? "Unknown" : options.UnifiedMemoryArchitecture != 0 ? "IntegratedGpu" : "DiscreteGpu";
    }

    void CreateSwapChain(nint adapter, IntSize size)
    {
        nint factory = 0;
        try
        {
            Guid iid = Iid.IID_IDXGIFactory2;
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(adapter, Vt.IDXGIAdapter.GetParent))
                (adapter, &iid, &factory), "IDXGIAdapter.GetParent(IDXGIFactory2)");
            var desc = new DXGI_SWAP_CHAIN_DESC1
            {
                Width = (uint)size.Width, Height = (uint)size.Height, Format = D3D11Target.Rgba8, SampleCount = 1,
                BufferUsage = 0x20 /* DXGI_USAGE_RENDER_TARGET_OUTPUT */, BufferCount = 2,
                SwapEffect = 4 /* DXGI_SWAP_EFFECT_FLIP_DISCARD */, AlphaMode = 3 /* DXGI_ALPHA_MODE_IGNORE */,
            };
            fixed (nint* chain = &_swapChain)
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, DXGI_SWAP_CHAIN_DESC1*, nint, nint, nint*, int>)
                    Slot(factory, Vt.IDXGIFactory2.CreateSwapChainForHwnd))(factory, _device, _hwnd, &desc, 0, 0, chain),
                    "IDXGIFactory2.CreateSwapChainForHwnd");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)Slot(factory, Vt.IDXGIFactory2.MakeWindowAssociation))
                (factory, _hwnd, 2 /* DXGI_MWA_NO_ALT_ENTER */), "IDXGIFactory2.MakeWindowAssociation");
        }
        finally { Release(ref factory); }
    }

    // Match the other GPU backends for minimized windows and the FL11_0 Texture2D limit.
    static IntSize TargetSize(IntSize size) => new(Math.Clamp(size.Width, 1, 16384), Math.Clamp(size.Height, 1, 16384));

    public void Resize(IntSize size)
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        size = TargetSize(size);
        if (size == Size) return;

        // Keep the old target usable if either allocation or ResizeBuffers fails.
        var next = new D3D11Target(_device, size);
        try
        {
            if (_swapChain != 0)
                Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)
                    Slot(_swapChain, Vt.IDXGISwapChain.ResizeBuffers))
                    (_swapChain, 0, (uint)size.Width, (uint)size.Height, 0, 0), "IDXGISwapChain.ResizeBuffers");
        }
        catch { next.Dispose(); throw; }
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Slot(_context, Vt.ID3D11DeviceContext.OMSetRenderTargets))
            (_context, 0, null, 0);
        _target.Dispose();
        _target = next;
    }

    public bool Present()
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        if (_swapChain == 0) return false;
        // Flip chains don't normally return DXGI_STATUS_OCCLUDED. Skip known invisible HWNDs.
        if (User32.IsIconic(_hwnd) != 0 || User32.IsWindowVisible(_hwnd) == 0)
        {
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(_device, Vt.ID3D11Device.GetDeviceRemovedReason))(_device),
                "ID3D11Device.GetDeviceRemovedReason");
            return false;
        }

        // Never bind or retain a back buffer: ResizeBuffers requires all references to be gone.
        nint buffer = 0;
        try
        {
            Guid iid = Iid.IID_ID3D11Texture2D;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(_swapChain, Vt.IDXGISwapChain.GetBuffer))
                (_swapChain, 0, &iid, &buffer), "IDXGISwapChain.GetBuffer");
            _target.CopyTo(_context, buffer);
        }
        finally { Release(ref buffer); }
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Slot(_swapChain, Vt.IDXGISwapChain.Present))(_swapChain, 1, 0);
        Check(hr, "IDXGISwapChain.Present");
        return hr != 0x087a0001; // DXGI_STATUS_OCCLUDED
    }

    public RgbaImage Capture()
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        return _target.Capture(_device, _context);
    }

    public void Dispose()
    {
        _target?.Dispose();
        Release(ref _swapChain);
        if (_context != 0)
        {
            // Force deferred destruction before another flip chain can attach to this HWND.
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_context, Vt.ID3D11DeviceContext.ClearState))(_context);
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_context, Vt.ID3D11DeviceContext.Flush))(_context);
        }
        Release(ref _context);
        Release(ref _device);
    }

    internal static nint Slot(nint p, int index) => (nint)Com.V((void*)p)[index];
    internal static void Release(ref nint p) { Com.Release((void*)p); p = 0; }
    internal static void Check(int hr, string operation) => Com.Hr(hr, operation);

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, int* featureLevels,
        uint featureLevelCount, uint sdkVersion, nint* device, int* featureLevel, nint* immediateContext);

    [StructLayout(LayoutKind.Sequential)]
    struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow, LuidHigh, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct D3D11_FEATURE_DATA_D3D11_OPTIONS2
    {
        public int PSSpecifiedStencilRefSupported, TypedUAVLoadAdditionalFormats, ROVsSupported, ConservativeRasterizationTier;
        public int TiledResourcesTier, MapOnDefaultTextures, StandardSwizzle, UnifiedMemoryArchitecture;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DXGI_SWAP_CHAIN_DESC1
    {
        public uint Width, Height, Format, Stereo, SampleCount, SampleQuality;
        public uint BufferUsage, BufferCount, Scaling, SwapEffect, AlphaMode, Flags;
    }
}
