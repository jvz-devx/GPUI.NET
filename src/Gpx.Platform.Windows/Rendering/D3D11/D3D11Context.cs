using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Rendering.D3D11Device;

namespace Gpx.Platform.Windows.Rendering;

/// <summary>
/// Ref-counted shared Direct3D 11 device, immediate context, DirectComposition device, compiled pipeline states,
/// and sprite atlas. All hardware D3D11 windows in a process share one instance; WARP test renderers use private
/// unshared instances. Device loss detaches the shared slot and broadcasts to every attached renderer so all windows
/// fall back and recover onto a fresh context.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class D3D11Context
{
    static readonly object s_lock = new();
    static D3D11Context? s_shared;
    static long s_nextGeneration;

    readonly bool _shared;
    readonly object _lossLock = new();
    readonly List<Action<string>> _lossListeners = [];
    readonly object _dcompLock = new();
    nint _device, _context, _context1, _dxgiDevice, _adapter, _dcompDevice;
    bool _clearViewSupported;
    int _refs = 1;
    bool _disposed;
    volatile bool _deviceLost;
    volatile bool _contextStateDirty;
    string? _deviceLostReason;

    internal long Generation { get; }
    internal nint Device => _device;
    internal nint Context => _context;
    internal nint Context1 => _context1;
    internal nint DxgiDevice => _dxgiDevice;
    internal nint Adapter => _adapter;
    internal bool SupportsPartialClear => _context1 != 0 && _clearViewSupported;
    internal RendererInfo Info { get; }
    internal D3D11Pipeline Pipeline { get; }
    internal D3D11Atlas Atlas { get; }
    internal bool DeviceLost => _deviceLost;
    internal string? DeviceLostReason => _deviceLostReason;
    internal int RefCount { get { lock (s_lock) return _refs; } }

    internal static int SharedReferenceCount { get { lock (s_lock) return s_shared?._refs ?? 0; } }

    internal static D3D11Context Acquire(bool warp)
    {
        if (warp) return new D3D11Context(warp: true, shared: false);
        lock (s_lock)
        {
            if (s_shared is { _disposed: false, DeviceLost: false } existing && existing._refs > 0)
            {
                existing._refs++;
                return existing;
            }
            var created = new D3D11Context(warp: false, shared: true);
            s_shared = created;
            return created;
        }
    }

    D3D11Context(bool warp, bool shared)
    {
        Generation = Interlocked.Increment(ref s_nextGeneration);
        _shared = shared;
        try
        {
            int level = 0xb000; // D3D_FEATURE_LEVEL_11_0 only, for shader model 5.
            fixed (nint* device = &_device, context = &_context)
                Check(D3D11CreateDevice(0, warp ? 5 /* WARP */ : 1 /* HARDWARE */, 0, 0, &level, 1, 7 /* D3D11_SDK_VERSION */,
                    device, null, context), warp ? "D3D11CreateDevice (WARP FL11_0)" : "D3D11CreateDevice (hardware FL11_0)");
            QueryContext1();
            Info = InitializeDxgi(warp);
            Pipeline = new D3D11Pipeline(_device, _context, _context1);
            Atlas = new D3D11Atlas(this);
        }
        catch { Destroy(); throw; }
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

    RendererInfo InitializeDxgi(bool warp)
    {
        nint adapter1 = 0;
        try
        {
            fixed (nint* dxgi = &_dxgiDevice, adapter = &_adapter)
            {
                Check(Com.QueryInterface((void*)_device, Iid.IID_IDXGIDevice, (void**)dxgi), "QueryInterface(IDXGIDevice)");
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_dxgiDevice, Vt.IDXGIDevice.GetAdapter))(_dxgiDevice, adapter),
                    "IDXGIDevice.GetAdapter");
            }
            Check(Com.QueryInterface((void*)_adapter, Iid.IID_IDXGIAdapter1, (void**)&adapter1), "QueryInterface(IDXGIAdapter1)");
            DXGI_ADAPTER_DESC1 desc = default;
            Check(((delegate* unmanaged[Stdcall]<nint, DXGI_ADAPTER_DESC1*, int>)Slot(adapter1, Vt.IDXGIAdapter1.GetDesc1))
                (adapter1, &desc), "IDXGIAdapter1.GetDesc1");
            var description = new ReadOnlySpan<char>(desc.Description, 128);
            int end = description.IndexOf('\0');
            string name = (end < 0 ? description : description[..end]).ToString();
            bool software = (desc.Flags & 2 /* DXGI_ADAPTER_FLAG_SOFTWARE */) != 0 || (desc.VendorId == 0x1414 && desc.DeviceId == 0x008c);
            if (software && !warp)
                throw new PlatformNotSupportedException($"D3D11 requires a hardware adapter, got {name}.");

            return new("d3d11", "Dx11", name, DeviceType(software, desc.VendorId), software,
                $"Direct3D 11 FL11_0 ({desc.VendorId:X4}:{desc.DeviceId:X4})");
        }
        finally { D3D11Device.Release(ref adapter1); }
    }

    string DeviceType(bool software, uint vendor)
    {
        if (software) return "Cpu";
        if (vendor == 0x15ad) return "VirtualGpu";
        D3D11_FEATURE_DATA_D3D11_OPTIONS2 options = default;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int, void*, uint, int>)Slot(_device, Vt.ID3D11Device.CheckFeatureSupport))
            (_device, 14 /* D3D11_FEATURE_D3D11_OPTIONS2 */, &options, (uint)sizeof(D3D11_FEATURE_DATA_D3D11_OPTIONS2));
        return hr < 0 ? "Unknown" : options.UnifiedMemoryArchitecture != 0 ? "IntegratedGpu" : "DiscreteGpu";
    }

    internal nint GetOrCreateDCompDevice(nint createDCompFn)
    {
        if (createDCompFn == 0 || _dxgiDevice == 0) return 0;
        lock (_dcompLock)
        {
            if (_dcompDevice != 0) return _dcompDevice;
            Guid iid = Iid.IID_IDCompositionDevice;
            nint dcomp = 0;
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)createDCompFn)(_dxgiDevice, &iid, &dcomp) < 0)
                return 0;
            _dcompDevice = dcomp;
            return _dcompDevice;
        }
    }

    internal nint DCompDevice { get { lock (_dcompLock) return _dcompDevice; } }

    internal void MarkContextStateDirty() => _contextStateDirty = true;

    internal void EnsureContextState()
    {
        if (!_contextStateDirty) return;
        _contextStateDirty = false;
        Pipeline.RestoreContextState();
    }

    internal int CheckDeviceRemoved()
    {
        if (_deviceLost) return unchecked((int)0x887A0005); // DXGI_ERROR_DEVICE_REMOVED
        if (_device == 0) return unchecked((int)0x887A0005);
        return ((delegate* unmanaged[Stdcall]<nint, int>)Slot(_device, Vt.ID3D11Device.GetDeviceRemovedReason))(_device);
    }

    internal void SubscribeLoss(Action<string> listener)
    {
        string? lost = null;
        lock (_lossLock)
        {
            if (_deviceLost) lost = _deviceLostReason ?? "D3D11 device lost";
            else _lossListeners.Add(listener);
        }
        if (lost is not null) listener(lost);
    }

    internal void UnsubscribeLoss(Action<string> listener)
    {
        lock (_lossLock) _lossListeners.Remove(listener);
    }

    internal void MarkDeviceLost(string reason)
    {
        Action<string>[]? notify = null;
        lock (_lossLock)
        {
            if (_deviceLost) return;
            _deviceLost = true;
            _deviceLostReason = reason;
            if (_lossListeners.Count > 0) notify = _lossListeners.ToArray();
        }
        if (_shared)
        {
            lock (s_lock)
                if (ReferenceEquals(s_shared, this)) s_shared = null;
        }
        if (notify is not null)
            foreach (var listener in notify)
                listener(reason);
    }

    internal void SimulateDeviceLossForTest(string reason = "simulated D3D11 device loss") => MarkDeviceLost(reason);

    internal void Release()
    {
        lock (s_lock)
        {
            if (--_refs > 0) return;
            if (_shared && ReferenceEquals(s_shared, this)) s_shared = null;
            _disposed = true;
        }
        Destroy();
    }

    void Destroy()
    {
        Atlas?.Dispose();
        Pipeline?.Dispose();
        D3D11Device.Release(ref _dcompDevice);
        D3D11Device.Release(ref _adapter);
        D3D11Device.Release(ref _dxgiDevice);
        if (_context != 0)
        {
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_context, Vt.ID3D11DeviceContext.ClearState))(_context);
            ((delegate* unmanaged[Stdcall]<nint, void>)Slot(_context, Vt.ID3D11DeviceContext.Flush))(_context);
        }
        D3D11Device.Release(ref _context1);
        D3D11Device.Release(ref _context);
        D3D11Device.Release(ref _device);
    }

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
}
