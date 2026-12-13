using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Rendering;

// Pure presentation sizing and override parsing (portable tests cover it on every OS).
internal static class D3D11Presentation
{
    internal const int WidthStep = 256, HeightStep = 192, MaxTargetSide = 16384;

    internal static IntSize TargetSize(IntSize size) =>
        new(Math.Clamp(size.Width, 1, MaxTargetSide), Math.Clamp(size.Height, 1, MaxTargetSide));

    internal static bool WantsComposition(string? presentationOverride) =>
        !string.Equals(presentationOverride?.Trim(), "hwnd", StringComparison.OrdinalIgnoreCase);

    // DirectComposition clips the visual at the HWND bounds instead of stretching it. Allocate exact
    // client size at startup; on resize grow in 256x192 steps and shrink only past two spare steps.
    internal static IntSize ChooseBufferSize(IntSize currentBuffer, IntSize requested, bool composition)
    {
        requested = TargetSize(requested);
        if (!composition || currentBuffer.Width <= 0 || currentBuffer.Height <= 0) return requested;
        int spareW = currentBuffer.Width - requested.Width;
        int spareH = currentBuffer.Height - requested.Height;
        if (spareW is >= 0 and <= 2 * WidthStep && spareH is >= 0 and <= 2 * HeightStep)
            return currentBuffer;
        return new(RoundUp(requested.Width, WidthStep), RoundUp(requested.Height, HeightStep));
    }

    static int RoundUp(int value, int step) =>
        (int)Math.Min(MaxTargetSide, ((long)value + step - 1) / step * step);
}

// One immediate context per renderer. The flip chain is only a destination: Present never
// invalidates the render target, so Capture and repaints see the same frame.
// On desktop windows, prefer a DirectComposition visual so live resizes clip instead of stretching;
// fall back to an HWND flip chain when DirectComposition is unavailable or disabled.
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class D3D11Device : IDisposable
{
    static readonly Lazy<nint> s_dcompCreateDevice = new(LoadDCompCreateDevice);

    readonly nint _hwnd;
    nint _device, _context, _context1, _swapChain, _swapChain1;
    nint _dcompDevice, _dcompTarget, _dcompVisual;
    bool _clearViewSupported;
    int _fullCopiesRemaining = 2;
    bool _needsFullPresent = true;
    IntBounds? _prevPresentedDirty;
    D3D11Target _target;
    IntSize _size;

    public nint Device => _device;
    public nint Context => _context;
    public nint Context1 => _context1;
    public bool SupportsPartialClear => _context1 != 0 && _clearViewSupported;
    public RendererInfo Info { get; }
    public IntSize Size => _size;
    public IntSize BufferSize => _target.Size;
    public nint TargetView => _target.View;
    public bool UsesComposition => _dcompTarget != 0;
    internal int SwapChainResizes { get; private set; }
    internal long PartialPresents { get; private set; }
    internal long FullPresents { get; private set; }
    internal bool CaptureSwapChainForTest { get; set; }
    internal RgbaImage? LastSwapChainCaptureForTest { get; private set; }

    public D3D11Device(nint hwnd, IntSize size, bool warp)
    {
        _hwnd = hwnd;
        try
        {
            int level = 0xb000; // D3D_FEATURE_LEVEL_11_0 only, for shader model 5.
            fixed (nint* device = &_device, context = &_context)
                Check(D3D11CreateDevice(0, warp ? 5 /* WARP */ : 1 /* HARDWARE */, 0, 0, &level, 1, 7 /* D3D11_SDK_VERSION */,
                    device, null, context), warp ? "D3D11CreateDevice (WARP FL11_0)" : "D3D11CreateDevice (hardware FL11_0)");
            QueryContext1();
            _size = D3D11Presentation.TargetSize(size);
            Info = InitializeDxgi(_size, warp);
            _target = new D3D11Target(_device, _size);
        }
        catch { Dispose(); throw; }
    }

    void QueryContext1()
    {
        nint ctx1 = 0;
        if (Com.QueryInterface((void*)_context, Iid.IID_ID3D11DeviceContext1, (void**)&ctx1) < 0) return;
        _context1 = ctx1;
        D3D11_FEATURE_DATA_D3D11_OPTIONS options = default;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)Slot(_device, Vt.ID3D11Device.CheckFeatureSupport))
            (_device, 5 /* D3D11_FEATURE_D3D11_OPTIONS */, &options, (uint)sizeof(D3D11_FEATURE_DATA_D3D11_OPTIONS));
        _clearViewSupported = hr >= 0 && options.ClearView != 0;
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

            if (_hwnd != 0) CreateSwapChain(dxgi, adapter, size);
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

    static nint LoadDCompCreateDevice()
    {
        string system = Environment.SystemDirectory;
        if (!Path.IsPathFullyQualified(system) || !NativeLibrary.TryLoad(Path.Combine(system, "dcomp.dll"), out var lib))
            return 0;
        return NativeLibrary.TryGetExport(lib, "DCompositionCreateDevice", out var fn) ? fn : 0;
    }

    void CreateSwapChain(nint dxgiDevice, nint adapter, IntSize size)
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
                SwapEffect = 3 /* DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL */, AlphaMode = 3 /* DXGI_ALPHA_MODE_IGNORE */,
            };
            if (D3D11Presentation.WantsComposition(Environment.GetEnvironmentVariable("GPX_D3D11_PRESENTATION"))
                && TryCreateCompositionSwapChain(dxgiDevice, factory, &desc))
            {
                QuerySwapChain1();
                InvalidateSwapChainHistory();
                return;
            }

            fixed (nint* chain = &_swapChain)
                Check(((delegate* unmanaged[Stdcall]<nint, nint, nint, DXGI_SWAP_CHAIN_DESC1*, nint, nint, nint*, int>)
                    Slot(factory, Vt.IDXGIFactory2.CreateSwapChainForHwnd))(factory, _device, _hwnd, &desc, 0, 0, chain),
                    "IDXGIFactory2.CreateSwapChainForHwnd");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, int>)Slot(factory, Vt.IDXGIFactory2.MakeWindowAssociation))
                (factory, _hwnd, 2 /* DXGI_MWA_NO_ALT_ENTER */), "IDXGIFactory2.MakeWindowAssociation");
            QuerySwapChain1();
            InvalidateSwapChainHistory();
        }
        finally { Release(ref factory); }
    }

    void QuerySwapChain1()
    {
        nint chain1 = 0;
        if (_swapChain != 0 && Com.QueryInterface((void*)_swapChain, Iid.IID_IDXGISwapChain1, (void**)&chain1) >= 0)
            _swapChain1 = chain1;
    }

    internal void InvalidateSwapChainHistory()
    {
        _fullCopiesRemaining = 2;
        _needsFullPresent = true;
        _prevPresentedDirty = null;
    }

    bool TryCreateCompositionSwapChain(nint dxgiDevice, nint factory, DXGI_SWAP_CHAIN_DESC1* desc)
    {
        nint createDComp = s_dcompCreateDevice.Value;
        if (createDComp == 0) return false;
        try
        {
            Guid iid = Iid.IID_IDCompositionDevice;
            fixed (nint* dcomp = &_dcompDevice)
                if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)createDComp)(dxgiDevice, &iid, dcomp) < 0)
                    return false;
            fixed (nint* chain = &_swapChain)
                if (((delegate* unmanaged[Stdcall]<nint, nint, DXGI_SWAP_CHAIN_DESC1*, nint, nint*, int>)
                    Slot(factory, Vt.IDXGIFactory2.CreateSwapChainForComposition))(factory, _device, desc, 0, chain) < 0)
                    { ReleaseComposition(); Release(ref _swapChain); return false; }
            fixed (nint* target = &_dcompTarget)
                if (((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)
                    Slot(_dcompDevice, Vt.IDCompositionDevice.CreateTargetForHwnd))(_dcompDevice, _hwnd, 0, target) < 0)
                    { ReleaseComposition(); Release(ref _swapChain); return false; }
            fixed (nint* visual = &_dcompVisual)
                if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)
                    Slot(_dcompDevice, Vt.IDCompositionDevice.CreateVisual))(_dcompDevice, visual) < 0)
                    { ReleaseComposition(); Release(ref _swapChain); return false; }
            if (((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_dcompVisual, Vt.IDCompositionVisual.SetContent))(_dcompVisual, _swapChain) < 0
                || ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_dcompTarget, Vt.IDCompositionTarget.SetRoot))(_dcompTarget, _dcompVisual) < 0
                || ((delegate* unmanaged[Stdcall]<nint, int>)Slot(_dcompDevice, Vt.IDCompositionDevice.Commit))(_dcompDevice) < 0)
            {
                ReleaseComposition();
                Release(ref _swapChain);
                return false;
            }
            return true;
        }
        catch
        {
            ReleaseComposition();
            Release(ref _swapChain);
            return false;
        }
    }

    public void Resize(IntSize size)
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        size = D3D11Presentation.TargetSize(size);
        if (size == _size) return;

        var nextBuffer = D3D11Presentation.ChooseBufferSize(_target.Size, size, UsesComposition);
        if (nextBuffer != _target.Size)
        {
            // Keep the old target usable if either allocation or ResizeBuffers fails.
            var next = new D3D11Target(_device, nextBuffer);
            try
            {
                if (_swapChain != 0)
                {
                    Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, uint, uint, int>)
                        Slot(_swapChain, Vt.IDXGISwapChain.ResizeBuffers))
                        (_swapChain, 0, (uint)nextBuffer.Width, (uint)nextBuffer.Height, 0, 0), "IDXGISwapChain.ResizeBuffers");
                    SwapChainResizes++;
                    InvalidateSwapChainHistory();
                }
            }
            catch { next.Dispose(); throw; }
            ((delegate* unmanaged[Stdcall]<nint, uint, nint*, nint, void>)Slot(_context, Vt.ID3D11DeviceContext.OMSetRenderTargets))
                (_context, 0, null, 0);
            _target.Dispose();
            _target = next;
        }
        _size = size;
    }

    public bool Present(IntBounds? dirty = null)
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        if (_swapChain == 0) return false;
        // Flip chains don't normally return DXGI_STATUS_OCCLUDED. Skip known invisible HWNDs.
        if (User32.IsIconic(_hwnd) != 0 || User32.IsWindowVisible(_hwnd) == 0)
        {
            InvalidateSwapChainHistory();
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(_device, Vt.ID3D11Device.GetDeviceRemovedReason))(_device),
                "ID3D11Device.GetDeviceRemovedReason");
            return false;
        }

        // With FLIP_SEQUENTIAL and BufferCount=2, buffer 0 holds frame N-2. Priming both buffers on
        // full frames and copying (prevDirty union curDirty) on partial frames keeps buffer 0 exact
        // while letting Present1 report only curDirty to DWM.
        bool canPresentPartial = _swapChain1 != 0 && !_needsFullPresent && dirty.HasValue;
        if (!dirty.HasValue) _fullCopiesRemaining = 2;

        // Never bind or retain a back buffer: ResizeBuffers requires all references to be gone.
        nint buffer = 0;
        try
        {
            Guid iid = Iid.IID_ID3D11Texture2D;
            Check(((delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint*, int>)Slot(_swapChain, Vt.IDXGISwapChain.GetBuffer))
                (_swapChain, 0, &iid, &buffer), "IDXGISwapChain.GetBuffer");
            if (_fullCopiesRemaining > 0 || !dirty.HasValue)
            {
                _target.CopyTo(_context, buffer);
                if (_fullCopiesRemaining > 0) _fullCopiesRemaining--;
            }
            else
            {
                var cur = dirty.Value;
                bool hasPrev = _prevPresentedDirty is { Width: > 0, Height: > 0 };
                bool hasCur = cur.Width > 0 && cur.Height > 0;
                if (hasPrev && hasCur)
                {
                    var prev = _prevPresentedDirty!.Value;
                    int ul = Math.Min(prev.X, cur.X), ut = Math.Min(prev.Y, cur.Y);
                    int ur = Math.Max(prev.X + prev.Width, cur.X + cur.Width), ub = Math.Max(prev.Y + prev.Height, cur.Y + cur.Height);
                    long unionArea = (long)(ur - ul) * (ub - ut);
                    long sumArea = (long)prev.Width * prev.Height + (long)cur.Width * cur.Height;
                    if (unionArea <= sumArea * 2)
                        _target.CopyRegionTo(_context, buffer, new(ul, ut, ur - ul, ub - ut));
                    else
                    {
                        _target.CopyRegionTo(_context, buffer, prev);
                        _target.CopyRegionTo(_context, buffer, cur);
                    }
                }
                else if (hasPrev) _target.CopyRegionTo(_context, buffer, _prevPresentedDirty!.Value);
                else if (hasCur) _target.CopyRegionTo(_context, buffer, cur);
            }
            if (CaptureSwapChainForTest)
                LastSwapChainCaptureForTest = D3D11Target.ReadbackTexture(_device, _context, buffer, _target.Size);
        }
        finally { Release(ref buffer); }

        int hr;
        if (canPresentPartial)
        {
            var cur = dirty!.Value;
            RECT r = cur.Width > 0 && cur.Height > 0
                ? new RECT { left = cur.X, top = cur.Y, right = cur.X + cur.Width, bottom = cur.Y + cur.Height }
                : new RECT { left = 0, top = 0, right = 1, bottom = 1 };
            var pp = new DXGI_PRESENT_PARAMETERS { DirtyRectsCount = 1, pDirtyRects = &r };
            hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, DXGI_PRESENT_PARAMETERS*, int>)
                Slot(_swapChain1, Vt.IDXGISwapChain1.Present1))(_swapChain1, 1, 0, &pp);
            Check(hr, "IDXGISwapChain1.Present1");
            if (hr == 0x087a0001) { InvalidateSwapChainHistory(); return false; }
            _prevPresentedDirty = cur.Width > 0 && cur.Height > 0 ? cur : null;
            PartialPresents++;
            return true;
        }

        if (_swapChain1 != 0)
        {
            var pp = new DXGI_PRESENT_PARAMETERS();
            hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, DXGI_PRESENT_PARAMETERS*, int>)
                Slot(_swapChain1, Vt.IDXGISwapChain1.Present1))(_swapChain1, 1, 0, &pp);
            Check(hr, "IDXGISwapChain1.Present1");
        }
        else
        {
            hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Slot(_swapChain, Vt.IDXGISwapChain.Present))(_swapChain, 1, 0);
            Check(hr, "IDXGISwapChain.Present");
        }
        if (hr == 0x087a0001) { InvalidateSwapChainHistory(); return false; }
        _needsFullPresent = false;
        _prevPresentedDirty = dirty is { Width: > 0, Height: > 0 } d ? d : null;
        FullPresents++;
        return true;
    }

    public RgbaImage Capture()
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        return _target.Capture(_device, _context, _size);
    }

    internal IntSize SwapChainDescSizeForTest()
    {
        ObjectDisposedException.ThrowIf(_device == 0, this);
        if (_swapChain == 0) return default;
        nint chain1 = 0;
        try
        {
            Check(Com.QueryInterface((void*)_swapChain, Iid.IID_IDXGISwapChain1, (void**)&chain1), "QueryInterface(IDXGISwapChain1)");
            DXGI_SWAP_CHAIN_DESC1 desc = default;
            Check(((delegate* unmanaged[Stdcall]<nint, DXGI_SWAP_CHAIN_DESC1*, int>)Slot(chain1, Vt.IDXGISwapChain1.GetDesc1))
                (chain1, &desc), "IDXGISwapChain1.GetDesc1");
            return new((int)desc.Width, (int)desc.Height);
        }
        finally { Release(ref chain1); }
    }

    void ReleaseComposition()
    {
        if (_dcompVisual != 0)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_dcompVisual, Vt.IDCompositionVisual.SetContent))(_dcompVisual, 0);
        if (_dcompTarget != 0)
            _ = ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_dcompTarget, Vt.IDCompositionTarget.SetRoot))(_dcompTarget, 0);
        if (_dcompDevice != 0)
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(_dcompDevice, Vt.IDCompositionDevice.Commit))(_dcompDevice);
        Release(ref _dcompVisual);
        Release(ref _dcompTarget);
        Release(ref _dcompDevice);
    }

    public void Dispose()
    {
        _target?.Dispose();
        ReleaseComposition();
        Release(ref _swapChain1);
        Release(ref _swapChain);
        if (_context != 0)
        {
            // Force deferred destruction before another flip chain can attach to this HWND.
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_context, Vt.ID3D11DeviceContext.ClearState))(_context);
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_context, Vt.ID3D11DeviceContext.Flush))(_context);
        }
        Release(ref _context1);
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
