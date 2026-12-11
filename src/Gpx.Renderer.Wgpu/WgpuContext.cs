using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Gpx.Renderer.Wgpu.Native;
using static Gpx.Renderer.Wgpu.Native.Wgpu;

namespace Gpx.Renderer.Wgpu;

/// <summary>Shared wgpu objects. New renderers share a context until its device is lost; the last <see cref="Release"/> tears it down.</summary>
internal sealed unsafe class WgpuContext
{
    /// <summary>The wgpu-native release this binding was written and ABI-checked against (native/wgpu/fetch.sh).</summary>
    public const string PinnedVersion = "29.0.1.1";

    static WgpuContext? s_shared;
    static readonly object s_lock = new();
    static readonly ConcurrentDictionary<nint, WgpuContext> s_deviceLossContexts = new();
    static nint s_nextDeviceLossToken;
    static readonly ConcurrentQueue<string> s_errors = new();
    static bool s_logInstalled;
    int _refs = 1;
    volatile bool _deviceLost;
    readonly nint _deviceLossToken;
    readonly Action? _pollOverride;
    readonly Action? _releaseOverride;
    readonly Action<WGPUCallbackInfo>? _mapOverride;

    internal WgpuContext(Action poll, Action release, Action<WGPUCallbackInfo>? map = null)
    {
        Info = new RendererInfo("wgpu", "None", "", "Unknown", true, "");
        _pollOverride = poll;
        _releaseOverride = release;
        _mapOverride = map;
    }

    internal void MapRead(nint buffer, nuint size, WGPUCallbackInfo callback)
    {
        if (_mapOverride is { } map) map(callback);
        else wgpuBufferMapAsync(buffer, Usage.MapRead, 0, size, callback);
    }

    // Owned by the context; do not release.
    public nint Instance { get; private set; }
    public nint Adapter { get; private set; }
    public nint Device { get; private set; }
    /// <summary>The device's single WGPUQueue. Submissions from any thread are ordered on it.</summary>
    public nint Queue { get; private set; }
    public RendererInfo Info { get; }
    internal WGPULimits Limits { get; }
    public uint MaxTextureDimension2D => Limits.MaxTextureDimension2D;
    public double StartupMs { get; }
    /// <summary>Opt-in: only with GPX_WGPU_TIMESTAMPS=1 and an adapter that offers TIMESTAMP_QUERY.</summary>
    public bool TimestampsSupported { get; private set; }
    public string? TimestampsUnavailableReason { get; private set; }
    public double TimestampPeriodNs { get; private set; }
    /// <summary>Set when the device reported loss; renderers stop drawing.</summary>
    public bool DeviceLost => _deviceLost;
    /// <summary>Test hook: behave as if the device was lost (draws and uploads become no-ops) without destroying it.</summary>
    internal void SimulateDeviceLost() => _deviceLost = true;

    internal nint ShaderModule { get; private set; }
    internal nint Sampler { get; private set; }
    internal nint AtlasLayout { get; private set; }                // group 1: texture + sampler
    internal nint PathTextureLayout { get; private set; }          // group 1 of the path composite: 4x MSAA R16Float coverage (binding 2)
    internal nint CoverageLayout { get; private set; }             // group 0 of the path coverage pass: uniform + paths (7) + path vertices (9)
    nint _coveragePipelineLayout, _coveragePipeline;
    internal const uint PathSamples = 4;
    internal const int KindCount = 8;                              // PrimitiveKind values incl. Surface, Path, InsetShadow
    /// <summary>True when this renderer has a pipeline for the kind; others are skipped and reported once (WgpuRenderer.Encode).</summary>
    internal static bool Draws(int kind) => kind is >= 0 and < KindCount;
    readonly nint[] _kindLayouts = new nint[KindCount];                     // group 0 per PrimitiveKind: uniform + storage(binding kind+1)
    readonly nint[] _pipelineLayouts = new nint[KindCount];
    readonly Dictionary<WGPUTextureFormat, nint[]> _pipelines = new();
    readonly Dictionary<WGPUTextureFormat, nint> _replacePipelines = new();

    /// <summary>Validation/internal errors reported by wgpu since the last <see cref="DrainErrors"/> (uncaptured error callback).</summary>
    public static string[] DrainErrors() { var l = new List<string>(); while (s_errors.TryDequeue(out var e)) l.Add(e); return [.. l]; }

    public static bool IsLibraryAvailable
    {
        get
        {
            try { return wgpuGetVersion() != 0; }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
            catch (BadImageFormatException) { return false; }
        }
    }

    public static string LibraryVersion
    {
        get { uint v = wgpuGetVersion(); return $"{v >> 24}.{(v >> 16) & 0xFF}.{(v >> 8) & 0xFF}.{v & 0xFF}"; }
    }

    /// <summary>Number of live references to <see cref="Current"/>. Detached contexts are not counted.</summary>
    internal static int References { get { lock (s_lock) return s_shared?._refs ?? 0; } }
    /// <summary>The current shared context, if any (no reference taken).</summary>
    internal static WgpuContext? Current { get { lock (s_lock) return s_shared; } }

    /// <summary>Takes a reference on the shared context, replacing it after device loss. Pair with <see cref="Release"/>.</summary>
    internal static WgpuContext Acquire() => Acquire(static () => new WgpuContext());

    internal static WgpuContext Acquire(Func<WgpuContext> create)
    {
        lock (s_lock)
        {
            if (s_shared is { DeviceLost: false } shared)
            {
                shared._refs++;
                return shared;
            }
            s_shared = null;
            var context = create();
            if (context.DeviceLost)
            {
                context.Release();
                throw new InvalidOperationException("the wgpu device was lost during context creation");
            }
            return s_shared = context;
        }
    }

    internal WgpuContext Retain()
    {
        lock (s_lock)
        {
            ObjectDisposedException.ThrowIf(_refs == 0, this);
            if (DeviceLost) throw new InvalidOperationException("the wgpu device was lost");
            _refs++;
            return this;
        }
    }

    /// <summary>Drops a reference; the last one destroys every wgpu object of the context.</summary>
    internal void Release()
    {
        lock (s_lock)
        {
            if (_refs == 0 || --_refs > 0) return;
            if (ReferenceEquals(s_shared, this)) s_shared = null;
            Teardown();
        }
    }

    WgpuContext()
    {
        var sw = Stopwatch.StartNew();
        InstallLogging();
        string libVersion = LibraryVersion;
        if (libVersion != PinnedVersion)
            Console.Error.WriteLine($"[gpx] wgpu: loaded wgpu-native {libVersion}, binding was validated against {PinnedVersion}");

        // Backend choice: GPX_WGPU_BACKEND=metal|vulkan|dx12|gl|all, else the platform's primary API.
        ulong backends = (Environment.GetEnvironmentVariable("GPX_WGPU_BACKEND") ?? "").Trim().ToLowerInvariant() switch
        {
            "metal" => Usage.InstanceBackendMetal,
            "vulkan" => Usage.InstanceBackendVulkan,
            "dx12" or "d3d12" => Usage.InstanceBackendDX12,
            "gl" or "gles" or "opengl" => Usage.InstanceBackendGL,
            "all" => Usage.InstanceBackendAll,
            _ => OperatingSystem.IsMacOS() ? Usage.InstanceBackendMetal
               : OperatingSystem.IsWindows() ? Usage.InstanceBackendDX12
               : Usage.InstanceBackendVulkan,
        };
        bool validation = Environment.GetEnvironmentVariable("GPX_WGPU_VALIDATION") == "1";
        var extras = new WGPUInstanceExtras
        {
            Chain = new WGPUChainedStruct { SType = SType.InstanceExtras },
            Backends = backends,
            Flags = validation ? Usage.InstanceFlagValidation | Usage.InstanceFlagDebug : Usage.InstanceFlagDefault,
            DxcPath = WGPUStringView.Null,
        };
        var idesc = new WGPUInstanceDescriptor { NextInChain = &extras.Chain };
        Instance = wgpuCreateInstance(&idesc);
        if (Instance == 0) throw new InvalidOperationException("wgpuCreateInstance failed");
        try
        {
            Adapter = RequestAdapter(Instance, Environment.GetEnvironmentVariable("GPX_WGPU_FALLBACK") == "1");
            WGPUAdapterInfo ai = default;
            if (wgpuAdapterGetInfo(Adapter, &ai) != WGPUStatus.Success) throw new InvalidOperationException("wgpuAdapterGetInfo failed");
            string device = ai.Device.ToString(), description = ai.Description.ToString(), vendor = ai.Vendor.ToString();
            var backend = ai.BackendType; var type = ai.AdapterType;
            wgpuAdapterInfoFreeMembers(ai);

            WGPULimits limits = default;
            if (wgpuAdapterGetLimits(Adapter, &limits) != WGPUStatus.Success) throw new InvalidOperationException("wgpuAdapterGetLimits failed");
            limits.NextInChain = null;
            // GPU frame timing is opt-in: each renderer then keeps a query set, readback buffers and a polling thread, and every
            // frame writes, resolves and copies timestamps.
            bool adapterTs = wgpuAdapterHasFeature(Adapter, WGPUFeatureName.TimestampQuery) != 0;
            string? tsSetting = Environment.GetEnvironmentVariable("GPX_WGPU_TIMESTAMPS");
            bool tsDisabled = tsSetting != "1";
            _deviceLossToken = ++s_nextDeviceLossToken;
            s_deviceLossContexts[_deviceLossToken] = this;
            Device = RequestDevice(Instance, Adapter, &limits, adapterTs && !tsDisabled, _deviceLossToken);
            Queue = wgpuDeviceGetQueue(Device);
            if (tsDisabled) TimestampsUnavailableReason = tsSetting == "0" ? "disabled by GPX_WGPU_TIMESTAMPS=0" : "off by default (set GPX_WGPU_TIMESTAMPS=1)";
            else if (!adapterTs) TimestampsUnavailableReason = $"adapter '{(device.Length > 0 ? device : vendor)}' ({BackendName(backend)}) does not support TIMESTAMP_QUERY";
            else if (wgpuDeviceHasFeature(Device, WGPUFeatureName.TimestampQuery) == 0) TimestampsUnavailableReason = "device created without TIMESTAMP_QUERY";
            else
            {
                TimestampPeriodNs = wgpuQueueGetTimestampPeriod(Queue);
                if (TimestampPeriodNs > 0) TimestampsSupported = true;
                else TimestampsUnavailableReason = $"queue timestamp period is {TimestampPeriodNs}";
            }
            WGPULimits granted = default;
            wgpuDeviceGetLimits(Device, &granted);
            Limits = granted;

            bool software = type == WGPUAdapterType.CPU
                || device.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase)        // Mesa lavapipe (Vulkan) / llvmpipe (GL)
                || device.Contains("lavapipe", StringComparison.OrdinalIgnoreCase)
                || device.Contains("SwiftShader", StringComparison.OrdinalIgnoreCase)
                || device.Contains("Basic Render Driver", StringComparison.OrdinalIgnoreCase)   // WARP
                || device.Contains("softpipe", StringComparison.OrdinalIgnoreCase);
            Info = new RendererInfo("wgpu", BackendName(backend), device.Length > 0 ? device : vendor, DeviceTypeName(type, software), software,
                $"wgpu-native {libVersion}" + (description.Length > 0 ? $" ({description})" : ""));
            CreateSharedObjects();
        }
        catch
        {
            Teardown();
            throw;
        }
        StartupMs = sw.Elapsed.TotalMilliseconds;
        if (Environment.GetEnvironmentVariable("GPX_QUIET") != "1")
            Console.Error.WriteLine($"[gpx] renderer: {Info} — context ready in {StartupMs:F1} ms");
        if (Environment.GetEnvironmentVariable("GPX_DIAG") == "1")
            Console.Error.WriteLine("GPX_DIAG {\"renderer\":\"wgpu\",\"backend\":" + JsonText.Quote(Info.Backend.ToLowerInvariant()) + ",\"adapter\":" + JsonText.Quote(Info.Adapter)
                + ",\"device_type\":" + JsonText.Quote(SnakeType(Info.DeviceType)) + ",\"software\":" + (Info.IsSoftware ? "true" : "false")
                + ",\"driver\":" + JsonText.Quote(Info.Driver) + ",\"wgpu_version\":" + JsonText.Quote(libVersion) + ",\"startup_ms\":" + StartupMs.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                + ",\"gpu_timestamps\":" + (TimestampsSupported ? "true" : "false")
                + (TimestampsSupported ? ",\"timestamp_period_ns\":" + TimestampPeriodNs.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : ",\"gpu_timestamps_reason\":" + JsonText.Quote(TimestampsUnavailableReason ?? "unknown"))
                + ",\"presented_ns\":\"unavailable: wgpu-native has no presentation-time callback\"}");
    }

    static string SnakeType(string t) => t switch { "DiscreteGpu" => "discrete_gpu", "IntegratedGpu" => "integrated_gpu", "VirtualGpu" => "virtual_gpu", "Cpu" => "cpu", _ => "unknown" };

    static string BackendName(WGPUBackendType b) => b switch
    {
        WGPUBackendType.Metal => "Metal",
        WGPUBackendType.Vulkan => "Vulkan",
        WGPUBackendType.D3D12 => "Dx12",
        WGPUBackendType.D3D11 => "Dx11",
        WGPUBackendType.OpenGL or WGPUBackendType.OpenGLES => "Gl",
        WGPUBackendType.Null => "None",
        _ => "Unknown",
    };

    static string DeviceTypeName(WGPUAdapterType t, bool software) => software ? "Cpu" : t switch
    {
        WGPUAdapterType.DiscreteGPU => "DiscreteGpu",
        WGPUAdapterType.IntegratedGPU => "IntegratedGpu",
        WGPUAdapterType.CPU => "Cpu",
        _ => "Unknown",
    };

    // Async request plumbing: callbacks run on this thread inside wgpuInstanceProcessEvents (AllowProcessEvents mode) and write
    // into a stack-allocated result; userdata1 points at it. Exceptions never cross the native boundary.
    [StructLayout(LayoutKind.Sequential)]
    struct RequestResult { public nint Handle; public uint Status; public int Done; public fixed byte Message[512]; public int MessageLength; }

    static void CopyMessage(RequestResult* r, WGPUStringView m)
    {
        int n = 0;
        if (m.Data != null)
        {
            int len = m.Length == WGPUStringView.Strlen ? (int)Math.Min(511, (long)strlen(m.Data)) : (int)Math.Min(511ul, (ulong)m.Length);
            for (; n < len; n++) r->Message[n] = m.Data[n];
        }
        r->MessageLength = n;
        static nuint strlen(byte* p) { nuint i = 0; while (p[i] != 0) i++; return i; }
    }

    static string MessageOf(RequestResult* r) => Encoding.UTF8.GetString(r->Message, r->MessageLength);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnAdapter(WGPURequestAdapterStatus status, nint adapter, WGPUStringView message, void* ud1, void* ud2)
    {
        var r = (RequestResult*)ud1;
        r->Handle = adapter; r->Status = (uint)status; CopyMessage(r, message); r->Done = 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnDevice(WGPURequestDeviceStatus status, nint device, WGPUStringView message, void* ud1, void* ud2)
    {
        var r = (RequestResult*)ud1;
        r->Handle = device; r->Status = (uint)status; CopyMessage(r, message); r->Done = 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnUncapturedError(nint* device, WGPUErrorType type, WGPUStringView message, void* ud1, void* ud2)
    {
        try
        {
            var text = $"{type}: {message}";
            s_errors.Enqueue(text);
            while (s_errors.Count > 64) s_errors.TryDequeue(out _);
            Console.Error.WriteLine($"[gpx] wgpu error: {text}");
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnDeviceLost(nint* device, uint reason, WGPUStringView message, void* ud1, void* ud2)
    {
        try
        {
            // reason 2 = Destroyed (our own teardown), 3 = CallbackCancelled: not an error.
            if (reason is 2 or 3) return;
            if (s_deviceLossContexts.TryGetValue((nint)ud1, out var context)) context._deviceLost = true;
            Console.Error.WriteLine($"[gpx] wgpu device lost (reason {reason}): {message}");
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnLog(WGPULogLevel level, WGPUStringView message, void* userdata)
    {
        try { Console.Error.WriteLine($"[wgpu {level}] {message}"); } catch { }
    }

    static void InstallLogging()
    {
        if (s_logInstalled) return;
        s_logInstalled = true;
        var level = (Environment.GetEnvironmentVariable("GPX_WGPU_LOG") ?? "").Trim().ToLowerInvariant() switch
        {
            "off" => WGPULogLevel.Off, "info" => WGPULogLevel.Info, "debug" => WGPULogLevel.Debug, "trace" => WGPULogLevel.Trace,
            "warn" => WGPULogLevel.Warn, _ => WGPULogLevel.Error,
        };
        wgpuSetLogCallback((delegate* unmanaged[Cdecl]<WGPULogLevel, WGPUStringView, void*, void>)&OnLog, null);
        wgpuSetLogLevel(level);
    }

    static nint RequestAdapter(nint instance, bool forceFallback)
    {
        RequestResult r = default;
        var opts = new WGPURequestAdapterOptions
        {
            FeatureLevel = WGPUFeatureLevel.Core,
            PowerPreference = WGPUPowerPreference.HighPerformance,
            ForceFallbackAdapter = forceFallback ? 1u : 0u,
        };
        var cb = new WGPUCallbackInfo
        {
            Mode = WGPUCallbackMode.AllowProcessEvents,
            Callback = (delegate* unmanaged[Cdecl]<WGPURequestAdapterStatus, nint, WGPUStringView, void*, void*, void>)&OnAdapter,
            Userdata1 = &r,
        };
        wgpuInstanceRequestAdapter(instance, &opts, cb);
        Pump(instance, 0, &r.Done);
        if (r.Done == 0) throw new TimeoutException("wgpu adapter request did not complete");
        if (r.Status != (uint)WGPURequestAdapterStatus.Success || r.Handle == 0)
            throw new InvalidOperationException($"no wgpu adapter ({(WGPURequestAdapterStatus)r.Status}): {MessageOf(&r)}");
        return r.Handle;
    }

    static nint RequestDevice(nint instance, nint adapter, WGPULimits* limits, bool timestamps, nint deviceLossToken)
    {
        RequestResult r = default;
        var label = "gpx"u8;
        uint feature = (uint)WGPUFeatureName.TimestampQuery;
        fixed (byte* l = label)
        {
            var desc = new WGPUDeviceDescriptor
            {
                Label = WGPUStringView.From(l, label.Length),
                RequiredFeatureCount = timestamps ? 1u : 0u,
                RequiredFeatures = timestamps ? &feature : null,
                RequiredLimits = limits,
                DefaultQueue = new WGPUQueueDescriptor { Label = WGPUStringView.Null },
                DeviceLostCallbackInfo = new WGPUCallbackInfo
                {
                    Mode = WGPUCallbackMode.AllowSpontaneous,
                    Callback = (delegate* unmanaged[Cdecl]<nint*, uint, WGPUStringView, void*, void*, void>)&OnDeviceLost,
                    Userdata1 = (void*)deviceLossToken,
                },
                UncapturedErrorCallbackInfo = new WGPUUncapturedErrorCallbackInfo
                {
                    Callback = (delegate* unmanaged[Cdecl]<nint*, WGPUErrorType, WGPUStringView, void*, void*, void>)&OnUncapturedError,
                },
            };
            var cb = new WGPUCallbackInfo
            {
                Mode = WGPUCallbackMode.AllowProcessEvents,
                Callback = (delegate* unmanaged[Cdecl]<WGPURequestDeviceStatus, nint, WGPUStringView, void*, void*, void>)&OnDevice,
                Userdata1 = &r,
            };
            wgpuAdapterRequestDevice(adapter, &desc, cb);
        }
        Pump(instance, 0, &r.Done);
        if (r.Done == 0) throw new TimeoutException("wgpu device request did not complete");
        if (r.Status != (uint)WGPURequestDeviceStatus.Success || r.Handle == 0)
            throw new InvalidOperationException($"wgpu device request failed ({(WGPURequestDeviceStatus)r.Status}): {MessageOf(&r)}");
        return r.Handle;
    }

    /// <summary>Processes wgpu events (and polls the device) until *done != 0 or ~5 s pass.</summary>
    internal static void Pump(nint instance, nint device, int* done)
    {
        var sw = Stopwatch.StartNew();
        while (Volatile.Read(ref *done) == 0 && sw.ElapsedMilliseconds < 5000)
        {
            if (device != 0) wgpuDevicePoll(device, 1, null);
            if (instance != 0) wgpuInstanceProcessEvents(instance);
            if (Volatile.Read(ref *done) == 0 && device == 0) Thread.Sleep(0);
        }
    }

    static string LoadShaderSource()
    {
        using var s = typeof(WgpuContext).Assembly.GetManifestResourceStream("Gpx.Renderer.Wgpu.gpx.wgsl")
            ?? throw new InvalidOperationException("embedded gpx.wgsl missing");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    void CreateSharedObjects()
    {
        // Compile errors surface through the uncaptured-error callback.
        var src = Encoding.UTF8.GetBytes(LoadShaderSource());
        fixed (byte* code = src)
        {
            var wgsl = new WGPUShaderSourceWGSL { Chain = new WGPUChainedStruct { SType = SType.ShaderSourceWGSL }, Code = WGPUStringView.From(code, src.Length) };
            var md = new WGPUShaderModuleDescriptor { NextInChain = &wgsl.Chain, Label = WGPUStringView.Null };
            ShaderModule = wgpuDeviceCreateShaderModule(Device, &md);
        }
        if (ShaderModule == 0) throw new InvalidOperationException("WGSL shader module creation failed");

        var sd = new WGPUSamplerDescriptor
        {
            Label = WGPUStringView.Null,
            AddressModeU = WGPUAddressMode.ClampToEdge, AddressModeV = WGPUAddressMode.ClampToEdge, AddressModeW = WGPUAddressMode.ClampToEdge,
            MagFilter = WGPUFilterMode.Linear, MinFilter = WGPUFilterMode.Linear, MipmapFilter = WGPUMipmapFilterMode.Nearest,
            LodMinClamp = 0, LodMaxClamp = 32, MaxAnisotropy = 1,
        };
        Sampler = wgpuDeviceCreateSampler(Device, &sd);

        // group 1: atlas texture + sampler (fragment stage).
        var atlasEntries = stackalloc WGPUBindGroupLayoutEntry[2];
        atlasEntries[0] = new WGPUBindGroupLayoutEntry
        {
            Binding = 0, Visibility = Usage.ShaderFragment,
            Texture = new WGPUTextureBindingLayout { SampleType = WGPUTextureSampleType.Float, ViewDimension = WGPUTextureViewDimension.D2 },
        };
        atlasEntries[1] = new WGPUBindGroupLayoutEntry
        {
            Binding = 1, Visibility = Usage.ShaderFragment,
            Sampler = new WGPUSamplerBindingLayout { Type = WGPUSamplerBindingType.Filtering },
        };
        var ad = new WGPUBindGroupLayoutDescriptor { Label = WGPUStringView.Null, EntryCount = 2, Entries = atlasEntries };
        AtlasLayout = wgpuDeviceCreateBindGroupLayout(Device, &ad);

        // Paths: group 1 of the composite pipeline = the multisampled coverage texture (textureLoad per sample, no sampler).
        var pathTex = new WGPUBindGroupLayoutEntry
        {
            Binding = 2, Visibility = Usage.ShaderFragment,
            Texture = new WGPUTextureBindingLayout { SampleType = WGPUTextureSampleType.UnfilterableFloat, ViewDimension = WGPUTextureViewDimension.D2, Multisampled = 1 },
        };
        var ptd = new WGPUBindGroupLayoutDescriptor { Label = WGPUStringView.Null, EntryCount = 1, Entries = &pathTex };
        PathTextureLayout = wgpuDeviceCreateBindGroupLayout(Device, &ptd);
        var cov = stackalloc WGPUBindGroupLayoutEntry[3];
        cov[0] = new WGPUBindGroupLayoutEntry
        {
            Binding = 0, Visibility = Usage.ShaderVertex | Usage.ShaderFragment,
            Buffer = new WGPUBufferBindingLayout { Type = WGPUBufferBindingType.Uniform, MinBindingSize = 16 },
        };
        cov[1] = new WGPUBindGroupLayoutEntry { Binding = 7, Visibility = Usage.ShaderVertex, Buffer = new WGPUBufferBindingLayout { Type = WGPUBufferBindingType.ReadOnlyStorage } };
        cov[2] = new WGPUBindGroupLayoutEntry { Binding = 9, Visibility = Usage.ShaderVertex, Buffer = new WGPUBufferBindingLayout { Type = WGPUBufferBindingType.ReadOnlyStorage } };
        var cld = new WGPUBindGroupLayoutDescriptor { Label = WGPUStringView.Null, EntryCount = 3, Entries = cov };
        CoverageLayout = wgpuDeviceCreateBindGroupLayout(Device, &cld);
        var covLayout = CoverageLayout;
        var cpl = new WGPUPipelineLayoutDescriptor { Label = WGPUStringView.Null, BindGroupLayoutCount = 1, BindGroupLayouts = &covLayout };
        _coveragePipelineLayout = wgpuDeviceCreatePipelineLayout(Device, &cpl);

        var entries = stackalloc WGPUBindGroupLayoutEntry[2];
        var layouts = stackalloc nint[2];
        for (int k = 0; k < KindCount; k++)
        {
            entries[0] = new WGPUBindGroupLayoutEntry
            {
                Binding = 0, Visibility = Usage.ShaderVertex | Usage.ShaderFragment,
                Buffer = new WGPUBufferBindingLayout { Type = WGPUBufferBindingType.Uniform, MinBindingSize = 16 },
            };
            entries[1] = new WGPUBindGroupLayoutEntry
            {
                Binding = (uint)(k + 1), Visibility = Usage.ShaderVertex | Usage.ShaderFragment,
                Buffer = new WGPUBufferBindingLayout { Type = WGPUBufferBindingType.ReadOnlyStorage },
            };
            var d = new WGPUBindGroupLayoutDescriptor { Label = WGPUStringView.Null, EntryCount = 2, Entries = entries };
            _kindLayouts[k] = wgpuDeviceCreateBindGroupLayout(Device, &d);
            bool sprite = k is (int)PrimitiveKind.MonochromeSprite or (int)PrimitiveKind.PolychromeSprite or (int)PrimitiveKind.Surface;
            bool path = k == (int)PrimitiveKind.Path;
            layouts[0] = _kindLayouts[k]; layouts[1] = path ? PathTextureLayout : AtlasLayout;
            var pld = new WGPUPipelineLayoutDescriptor { Label = WGPUStringView.Null, BindGroupLayoutCount = sprite || path ? 2u : 1u, BindGroupLayouts = layouts };
            _pipelineLayouts[k] = wgpuDeviceCreatePipelineLayout(Device, &pld);
        }
        EnsureBlit();
    }

    internal nint KindLayout(PrimitiveKind kind) => _kindLayouts[(int)kind];

    /// <summary>The render pipelines (indexed by PrimitiveKind) for a color target format, created on first use.</summary>
    internal nint[] Pipelines(WGPUTextureFormat format) => Pipelines(format, wgpuDeviceCreateRenderPipeline, wgpuRenderPipelineRelease);

    internal delegate nint CreatePipeline(nint device, WGPURenderPipelineDescriptor* descriptor);

    internal nint[] Pipelines(WGPUTextureFormat format, CreatePipeline create, Action<nint> release)
    {
        lock (_pipelines)
        {
            if (_pipelines.TryGetValue(format, out var p)) return p;
            p = new nint[KindCount];
            try
            {
                FillPipelines(p, format, create);
                _pipelines.Add(format, p);
                return p;
            }
            catch
            {
                foreach (var pipeline in p)
                    if (pipeline != 0) release(pipeline);
                throw;
            }
        }
    }

    void FillPipelines(nint[] pipelines, WGPUTextureFormat format, CreatePipeline create)
    {
        ReadOnlySpan<string> names = ["shadow", "quad", "underline", "mono", "poly", "surface", "path", "inset_shadow"];
        for (int kind = 0; kind < KindCount; kind++)
        {
            if (!Draws(kind)) continue;
            var vs = Encoding.UTF8.GetBytes("vs_" + names[kind]);
            var fs = Encoding.UTF8.GetBytes("fs_" + names[kind]);
            fixed (byte* vertex = vs) fixed (byte* fragment = fs)
            {
                // Premultiplied-alpha "over": src * 1 + dst * (1 - src.a), for color and alpha.
                var blend = new WGPUBlendState
                {
                    Color = new WGPUBlendComponent { Operation = WGPUBlendOperation.Add, SrcFactor = WGPUBlendFactor.One, DstFactor = WGPUBlendFactor.OneMinusSrcAlpha },
                    Alpha = new WGPUBlendComponent { Operation = WGPUBlendOperation.Add, SrcFactor = WGPUBlendFactor.One, DstFactor = WGPUBlendFactor.OneMinusSrcAlpha },
                };
                var target = new WGPUColorTargetState { Format = format, Blend = &blend, WriteMask = Usage.ColorWriteAll };
                var frag = new WGPUFragmentState
                {
                    Module = ShaderModule, EntryPoint = WGPUStringView.From(fragment, fs.Length), TargetCount = 1, Targets = &target,
                };
                var descriptor = new WGPURenderPipelineDescriptor
                {
                    Label = WGPUStringView.Null,
                    Layout = _pipelineLayouts[kind],
                    Vertex = new WGPUVertexState { Module = ShaderModule, EntryPoint = WGPUStringView.From(vertex, vs.Length) },
                    Primitive = new WGPUPrimitiveState
                    {
                        Topology = WGPUPrimitiveTopology.TriangleStrip, StripIndexFormat = WGPUIndexFormat.Undefined,
                        FrontFace = WGPUFrontFace.CCW, CullMode = WGPUCullMode.None,
                    },
                    Multisample = new WGPUMultisampleState { Count = 1, Mask = uint.MaxValue },
                    Fragment = &frag,
                };
                pipelines[kind] = create(Device, &descriptor);
                if (pipelines[kind] == 0) throw new InvalidOperationException($"wgpu render pipeline '{names[kind]}' creation failed");
            }
        }
    }

    /// <summary>The quad pipeline without blending (it writes the quad's color, alpha included), created on first use per format.
    /// A partial redraw clears its damage rectangle with it (WgpuRenderer.Damage.cs).</summary>
    internal nint ReplaceQuadPipeline(WGPUTextureFormat format)
    {
        lock (_pipelines)
        {
            if (_replacePipelines.TryGetValue(format, out var cached)) return cached;
            var vs = "vs_quad"u8; var fs = "fs_quad"u8;
            nint pipeline;
            fixed (byte* v = vs) fixed (byte* f = fs)
            {
                var target = new WGPUColorTargetState { Format = format, Blend = null, WriteMask = Usage.ColorWriteAll };
                var frag = new WGPUFragmentState { Module = ShaderModule, EntryPoint = WGPUStringView.From(f, fs.Length), TargetCount = 1, Targets = &target };
                var d = new WGPURenderPipelineDescriptor
                {
                    Label = WGPUStringView.Null,
                    Layout = _pipelineLayouts[(int)PrimitiveKind.Quad],
                    Vertex = new WGPUVertexState { Module = ShaderModule, EntryPoint = WGPUStringView.From(v, vs.Length) },
                    Primitive = new WGPUPrimitiveState
                    {
                        Topology = WGPUPrimitiveTopology.TriangleStrip, StripIndexFormat = WGPUIndexFormat.Undefined,
                        FrontFace = WGPUFrontFace.CCW, CullMode = WGPUCullMode.None,
                    },
                    Multisample = new WGPUMultisampleState { Count = 1, Mask = uint.MaxValue },
                    Fragment = &frag,
                };
                pipeline = wgpuDeviceCreateRenderPipeline(Device, &d);
            }
            if (pipeline == 0) throw new InvalidOperationException("wgpu render pipeline 'quad (replace)' creation failed");
            _replacePipelines.Add(format, pipeline);
            return pipeline;
        }
    }

    // Copies a texture of the target's size into the target, texel for texel (a swapchain image need not allow COPY_DST).
    const string BlitShader = """
        @group(0) @binding(0) var source: texture_2d<f32>;
        @vertex fn vs_blit(@builtin(vertex_index) vid: u32) -> @builtin(position) vec4<f32> {
            let c = vec2<f32>(f32((vid << 1u) & 2u), f32(vid & 2u));
            return vec4<f32>(c.x * 2.0 - 1.0, 1.0 - c.y * 2.0, 0.0, 1.0);
        }
        @fragment fn fs_blit(@builtin(position) p: vec4<f32>) -> @location(0) vec4<f32> {
            return textureLoad(source, vec2<i32>(floor(p.xy)), 0);
        }
        """;
    nint _blitModule, _blitLayout, _blitPipelineLayout;
    readonly Dictionary<WGPUTextureFormat, nint> _blitPipelines = new();

    /// <summary>Group 0 of the blit pipeline: the source texture (unfilterable reads with textureLoad).</summary>
    internal nint BlitLayout { get { lock (_pipelines) { EnsureBlit(); return _blitLayout; } } }

    void EnsureBlit()
    {
        if (_blitModule != 0) return;
        var src = Encoding.UTF8.GetBytes(BlitShader);
        fixed (byte* code = src)
        {
            var wgsl = new WGPUShaderSourceWGSL { Chain = new WGPUChainedStruct { SType = SType.ShaderSourceWGSL }, Code = WGPUStringView.From(code, src.Length) };
            var md = new WGPUShaderModuleDescriptor { NextInChain = &wgsl.Chain, Label = WGPUStringView.Null };
            _blitModule = wgpuDeviceCreateShaderModule(Device, &md);
        }
        if (_blitModule == 0) throw new InvalidOperationException("WGSL blit shader module creation failed");
        var entry = new WGPUBindGroupLayoutEntry
        {
            Binding = 0, Visibility = Usage.ShaderFragment,
            Texture = new WGPUTextureBindingLayout { SampleType = WGPUTextureSampleType.UnfilterableFloat, ViewDimension = WGPUTextureViewDimension.D2 },
        };
        var ld = new WGPUBindGroupLayoutDescriptor { Label = WGPUStringView.Null, EntryCount = 1, Entries = &entry };
        _blitLayout = wgpuDeviceCreateBindGroupLayout(Device, &ld);
        var layout = _blitLayout;
        var pld = new WGPUPipelineLayoutDescriptor { Label = WGPUStringView.Null, BindGroupLayoutCount = 1, BindGroupLayouts = &layout };
        _blitPipelineLayout = wgpuDeviceCreatePipelineLayout(Device, &pld);
    }

    /// <summary>The blit pipeline for a target format (no blending), created on first use.</summary>
    internal nint BlitPipeline(WGPUTextureFormat format)
    {
        lock (_pipelines)
        {
            if (_blitPipelines.TryGetValue(format, out var cached)) return cached;
            EnsureBlit();
            var vs = "vs_blit"u8; var fs = "fs_blit"u8;
            nint pipeline;
            fixed (byte* v = vs) fixed (byte* f = fs)
            {
                var target = new WGPUColorTargetState { Format = format, Blend = null, WriteMask = Usage.ColorWriteAll };
                var frag = new WGPUFragmentState { Module = _blitModule, EntryPoint = WGPUStringView.From(f, fs.Length), TargetCount = 1, Targets = &target };
                var d = new WGPURenderPipelineDescriptor
                {
                    Label = WGPUStringView.Null,
                    Layout = _blitPipelineLayout,
                    Vertex = new WGPUVertexState { Module = _blitModule, EntryPoint = WGPUStringView.From(v, vs.Length) },
                    Primitive = new WGPUPrimitiveState
                    {
                        Topology = WGPUPrimitiveTopology.TriangleList, StripIndexFormat = WGPUIndexFormat.Undefined,
                        FrontFace = WGPUFrontFace.CCW, CullMode = WGPUCullMode.None,
                    },
                    Multisample = new WGPUMultisampleState { Count = 1, Mask = uint.MaxValue },
                    Fragment = &frag,
                };
                pipeline = wgpuDeviceCreateRenderPipeline(Device, &d);
            }
            if (pipeline == 0) throw new InvalidOperationException("wgpu render pipeline 'blit' creation failed");
            _blitPipelines.Add(format, pipeline);
            return pipeline;
        }
    }

    /// <summary>The path coverage pipeline (4x MSAA R16Float, additive winding), created on first use.</summary>
    internal nint CoveragePipeline()
    {
        lock (_pipelines)
        {
            if (_coveragePipeline != 0) return _coveragePipeline;
            var vs = "vs_path_cov"u8; var fs = "fs_path_cov"u8;
            fixed (byte* v = vs) fixed (byte* f = fs)
            {
                var blend = new WGPUBlendState
                {
                    Color = new WGPUBlendComponent { Operation = WGPUBlendOperation.Add, SrcFactor = WGPUBlendFactor.One, DstFactor = WGPUBlendFactor.One },
                    Alpha = new WGPUBlendComponent { Operation = WGPUBlendOperation.Add, SrcFactor = WGPUBlendFactor.One, DstFactor = WGPUBlendFactor.One },
                };
                var target = new WGPUColorTargetState { Format = WGPUTextureFormat.R16Float, Blend = &blend, WriteMask = Usage.ColorWriteAll };
                var frag = new WGPUFragmentState { Module = ShaderModule, EntryPoint = WGPUStringView.From(f, fs.Length), TargetCount = 1, Targets = &target };
                var d = new WGPURenderPipelineDescriptor
                {
                    Label = WGPUStringView.Null,
                    Layout = _coveragePipelineLayout,
                    Vertex = new WGPUVertexState { Module = ShaderModule, EntryPoint = WGPUStringView.From(v, vs.Length) },
                    Primitive = new WGPUPrimitiveState
                    {
                        Topology = WGPUPrimitiveTopology.TriangleList, StripIndexFormat = WGPUIndexFormat.Undefined,
                        FrontFace = WGPUFrontFace.CCW, CullMode = WGPUCullMode.None,
                    },
                    Multisample = new WGPUMultisampleState { Count = PathSamples, Mask = uint.MaxValue },
                    Fragment = &frag,
                };
                _coveragePipeline = wgpuDeviceCreateRenderPipeline(Device, &d);
                if (_coveragePipeline == 0) throw new InvalidOperationException("wgpu path coverage pipeline creation failed");
            }
            return _coveragePipeline;
        }
    }

    public void WaitIdle() => PollWait();

    /// <summary>wgpuDevicePoll(wait) unless the device was reported lost: wgpu-native panics (aborts the process) when the poll returns
    /// an error, which a lost device can produce. Waiting for a lost device is pointless anyway.</summary>
    internal void PollWait()
    {
        if (_pollOverride is { } poll) poll();
        else if (Device != 0 && !DeviceLost) wgpuDevicePoll(Device, 1, null);
    }

    internal void ProcessPendingEvents()
    {
        if (Device != 0 && !DeviceLost) wgpuDevicePoll(Device, 0, null);
        if (Instance != 0) wgpuInstanceProcessEvents(Instance);
    }

    /// <summary>wgpu's internal object registry counts (wgpu.h wgpuGenerateReport), for leak tests.</summary>
    internal WGPUGlobalReport Report()
    {
        WGPUGlobalReport r = default;
        if (Instance != 0) wgpuGenerateReport(Instance, &r);
        return r;
    }

    void Teardown()
    {
        if (_releaseOverride is { } release) { release(); return; }
        try { ReleaseNativeObjects(); }
        finally
        {
            if (_deviceLossToken != 0) s_deviceLossContexts.TryRemove(_deviceLossToken, out _);
        }
    }

    void ReleaseNativeObjects()
    {
        PollWait();
        foreach (var p in _pipelines.Values) foreach (var h in p) if (h != 0) wgpuRenderPipelineRelease(h);
        _pipelines.Clear();
        foreach (var h in _replacePipelines.Values) wgpuRenderPipelineRelease(h);
        _replacePipelines.Clear();
        foreach (var h in _blitPipelines.Values) wgpuRenderPipelineRelease(h);
        _blitPipelines.Clear();
        if (_blitPipelineLayout != 0) { wgpuPipelineLayoutRelease(_blitPipelineLayout); _blitPipelineLayout = 0; }
        if (_blitLayout != 0) { wgpuBindGroupLayoutRelease(_blitLayout); _blitLayout = 0; }
        if (_blitModule != 0) { wgpuShaderModuleRelease(_blitModule); _blitModule = 0; }
        for (int k = 0; k < KindCount; k++)
        {
            if (_pipelineLayouts[k] != 0) { wgpuPipelineLayoutRelease(_pipelineLayouts[k]); _pipelineLayouts[k] = 0; }
            if (_kindLayouts[k] != 0) { wgpuBindGroupLayoutRelease(_kindLayouts[k]); _kindLayouts[k] = 0; }
        }
        if (_coveragePipeline != 0) { wgpuRenderPipelineRelease(_coveragePipeline); _coveragePipeline = 0; }
        if (_coveragePipelineLayout != 0) { wgpuPipelineLayoutRelease(_coveragePipelineLayout); _coveragePipelineLayout = 0; }
        if (CoverageLayout != 0) { wgpuBindGroupLayoutRelease(CoverageLayout); CoverageLayout = 0; }
        if (PathTextureLayout != 0) { wgpuBindGroupLayoutRelease(PathTextureLayout); PathTextureLayout = 0; }
        if (AtlasLayout != 0) { wgpuBindGroupLayoutRelease(AtlasLayout); AtlasLayout = 0; }
        if (Sampler != 0) { wgpuSamplerRelease(Sampler); Sampler = 0; }
        if (ShaderModule != 0) { wgpuShaderModuleRelease(ShaderModule); ShaderModule = 0; }
        if (Queue != 0) { wgpuQueueRelease(Queue); Queue = 0; }
        if (Device != 0) { wgpuDeviceDestroy(Device); wgpuDeviceRelease(Device); Device = 0; }
        if (Adapter != 0) { wgpuAdapterRelease(Adapter); Adapter = 0; }
        if (Instance != 0) { wgpuInstanceRelease(Instance); Instance = 0; }
    }
}
