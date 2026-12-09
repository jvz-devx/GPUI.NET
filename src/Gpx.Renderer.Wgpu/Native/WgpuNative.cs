// Hand-written, AOT-safe binding for the subset of the wgpu-native C ABI that Gpx uses.
// Mirrors include/webgpu/{webgpu.h,wgpu.h} of the wgpu-native v29.0.1.1 release (pinned and fetched by native/wgpu/fetch.sh).
// Every struct here is blittable and laid out like its C counterpart; tests/Gpx.Wgpu.Tests checks size and every field offset
// against a clang-compiled probe of the same headers (native/wgpu/abi_probe.c). No marshalling stubs, no delegates, no reflection.
// Platform-neutral: the library name "wgpu_native" resolves to libwgpu_native.dylib (macOS, JIT), wgpu_native.dll (Windows),
// libwgpu_native.so (Linux), or to the statically linked libwgpu_native.a under Native AOT (DirectPInvoke).
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Gpx.Renderer.Wgpu.Native;

// ------------------------------------------------------------------------------------------------ basic types
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUStringView
{
    public byte* Data;
    public nuint Length;
    /// <summary>WGPU_STRLEN: "null-terminated or null".</summary>
    public static readonly nuint Strlen = nuint.MaxValue;
    public static WGPUStringView Null => new() { Data = null, Length = Strlen };
    public static WGPUStringView From(byte* utf8, int length) => new() { Data = utf8, Length = (nuint)length };
    public override string ToString()
    {
        if (Data == null) return "";
        if (Length == Strlen) return Marshal.PtrToStringUTF8((nint)Data) ?? "";
        return System.Text.Encoding.UTF8.GetString(Data, checked((int)Length));
    }
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUChainedStruct
{
    public WGPUChainedStruct* Next;
    public uint SType;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUFuture { public ulong Id; }

internal static class SType
{
    public const uint ShaderSourceWGSL = 0x00000002;
    public const uint SurfaceSourceMetalLayer = 0x00000004;
    public const uint SurfaceSourceWindowsHWND = 0x00000005;
    public const uint SurfaceSourceXlibWindow = 0x00000006;
    public const uint SurfaceSourceWaylandSurface = 0x00000007;
    public const uint InstanceExtras = 0x00030004;          // wgpu.h WGPUNativeSType
    public const uint SurfaceConfigurationExtras = 0x00030008;
}

internal enum WGPUBackendType : uint { Undefined = 0, Null = 1, WebGPU = 2, D3D11 = 3, D3D12 = 4, Metal = 5, Vulkan = 6, OpenGL = 7, OpenGLES = 8 }
internal enum WGPUAdapterType : uint { DiscreteGPU = 1, IntegratedGPU = 2, CPU = 3, Unknown = 4 }
internal enum WGPUCallbackMode : uint { WaitAnyOnly = 1, AllowProcessEvents = 2, AllowSpontaneous = 3 }
internal enum WGPURequestAdapterStatus : uint { Success = 1, CallbackCancelled = 2, Unavailable = 3, Error = 4 }
internal enum WGPURequestDeviceStatus : uint { Success = 1, CallbackCancelled = 2, Error = 3 }
internal enum WGPUMapAsyncStatus : uint { Success = 1, CallbackCancelled = 2, Error = 3, Aborted = 4 }
/// <summary>WGPUFeatureName subset used by Gpx (webgpu.h).</summary>
internal enum WGPUFeatureName : uint { TimestampQuery = 0x00000009 }
internal enum WGPUQueryType : uint { Occlusion = 1, Timestamp = 2 }
internal enum WGPUQueueWorkDoneStatus : uint { Success = 1, CallbackCancelled = 2, Error = 3 }
internal enum WGPUSurfaceGetCurrentTextureStatus : uint { SuccessOptimal = 1, SuccessSuboptimal = 2, Timeout = 3, Outdated = 4, Lost = 5, Error = 6, Occluded = 0x00030001 }
internal enum WGPUCompositeAlphaMode : uint { Auto = 0, Opaque = 1, Premultiplied = 2, Unpremultiplied = 3, Inherit = 4 }
internal enum WGPUPresentMode : uint { Undefined = 0, Fifo = 1, FifoRelaxed = 2, Immediate = 3, Mailbox = 4 }
internal enum WGPULoadOp : uint { Undefined = 0, Load = 1, Clear = 2 }
internal enum WGPUStoreOp : uint { Undefined = 0, Store = 1, Discard = 2 }
internal enum WGPUFeatureLevel : uint { Undefined = 0, Compatibility = 1, Core = 2 }
internal enum WGPUPowerPreference : uint { Undefined = 0, LowPower = 1, HighPerformance = 2 }
internal enum WGPUErrorType : uint { NoError = 1, Validation = 2, OutOfMemory = 3, Internal = 4, Unknown = 5 }
internal enum WGPUTextureDimension : uint { Undefined = 0, D1 = 1, D2 = 2, D3 = 3 }
internal enum WGPUTextureViewDimension : uint { Undefined = 0, D1 = 1, D2 = 2, D2Array = 3, Cube = 4, CubeArray = 5, D3 = 6 }
internal enum WGPUTextureAspect : uint { Undefined = 0, All = 1, StencilOnly = 2, DepthOnly = 3 }
internal enum WGPUAddressMode : uint { Undefined = 0, ClampToEdge = 1, Repeat = 2, MirrorRepeat = 3 }
internal enum WGPUFilterMode : uint { Undefined = 0, Nearest = 1, Linear = 2 }
internal enum WGPUMipmapFilterMode : uint { Undefined = 0, Nearest = 1, Linear = 2 }
internal enum WGPUBlendFactor : uint { Undefined = 0, Zero = 1, One = 2, Src = 3, OneMinusSrc = 4, SrcAlpha = 5, OneMinusSrcAlpha = 6, Dst = 7, OneMinusDst = 8, DstAlpha = 9, OneMinusDstAlpha = 10 }
internal enum WGPUBlendOperation : uint { Undefined = 0, Add = 1, Subtract = 2, ReverseSubtract = 3, Min = 4, Max = 5 }
internal enum WGPUPrimitiveTopology : uint { Undefined = 0, PointList = 1, LineList = 2, LineStrip = 3, TriangleList = 4, TriangleStrip = 5 }
internal enum WGPUIndexFormat : uint { Undefined = 0, Uint16 = 1, Uint32 = 2 }
internal enum WGPUFrontFace : uint { Undefined = 0, CCW = 1, CW = 2 }
internal enum WGPUCullMode : uint { Undefined = 0, None = 1, Front = 2, Back = 3 }
internal enum WGPUBufferBindingType : uint { BindingNotUsed = 0, Undefined = 1, Uniform = 2, Storage = 3, ReadOnlyStorage = 4 }
internal enum WGPUSamplerBindingType : uint { BindingNotUsed = 0, Undefined = 1, Filtering = 2, NonFiltering = 3, Comparison = 4 }
internal enum WGPUTextureSampleType : uint { BindingNotUsed = 0, Undefined = 1, Float = 2, UnfilterableFloat = 3, Depth = 4, Sint = 5, Uint = 6 }
internal enum WGPUStorageTextureAccess : uint { BindingNotUsed = 0, Undefined = 1 }
internal enum WGPUCompareFunction : uint { Undefined = 0 }
internal enum WGPUStatus : uint { Success = 1, Error = 2 }
internal enum WGPULogLevel : uint { Off = 0, Error = 1, Warn = 2, Info = 3, Debug = 4, Trace = 5 }
internal enum WGPUErrorFilter : uint { Validation = 1, OutOfMemory = 2, Internal = 3 }
internal enum WGPUPopErrorScopeStatus : uint { Success = 1, CallbackCancelled = 2, Error = 3 }

internal enum WGPUTextureFormat : uint
{
    Undefined = 0x00, R8Unorm = 0x01, R16Float = 0x09, RGBA8Unorm = 0x16, RGBA8UnormSrgb = 0x17, BGRA8Unorm = 0x1B, BGRA8UnormSrgb = 0x1C,
    RGB10A2Unorm = 0x1F, RGBA16Float = 0x28,
}

/// <summary>WGPUFlags values (uint64_t in this header version).</summary>
internal static class Usage
{
    public const ulong BufferMapRead = 0x1, BufferMapWrite = 0x2, BufferCopySrc = 0x4, BufferCopyDst = 0x8, BufferIndex = 0x10,
        BufferVertex = 0x20, BufferUniform = 0x40, BufferStorage = 0x80, BufferQueryResolve = 0x200;
    public const ulong TextureCopySrc = 0x1, TextureCopyDst = 0x2, TextureBinding = 0x4, TextureStorageBinding = 0x8, TextureRenderAttachment = 0x10;
    public const ulong ShaderVertex = 0x1, ShaderFragment = 0x2;
    public const ulong ColorWriteAll = 0xF;
    public const ulong MapRead = 0x1;
    public const ulong InstanceBackendAll = 0, InstanceBackendVulkan = 1 << 0, InstanceBackendGL = 1 << 1, InstanceBackendMetal = 1 << 2, InstanceBackendDX12 = 1 << 3;
    public const ulong InstanceFlagDefault = 1 << 24, InstanceFlagValidation = 1 << 1, InstanceFlagDebug = 1 << 0;
}

internal static class Sentinel
{
    public const uint MipLevelCountUndefined = uint.MaxValue;
    public const uint ArrayLayerCountUndefined = uint.MaxValue;
    public const uint DepthSliceUndefined = uint.MaxValue;
    public const uint CopyStrideUndefined = uint.MaxValue;
    public const ulong WholeSize = ulong.MaxValue;
}

// ------------------------------------------------------------------------------------------------ instance / adapter / device
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUInstanceDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public nuint RequiredFeatureCount;
    public uint* RequiredFeatures;
    public void* RequiredLimits;
}

/// <summary>wgpu.h WGPUNativeDisplayHandle: enum + union { xlib{void*,int}, xcb{void*,int}, wayland{void*} }.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct WGPUNativeDisplayHandle
{
    public uint Type;
    public nint Data0;
    public nint Data1;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUInstanceExtras
{
    public WGPUChainedStruct Chain;
    public ulong Backends;
    public ulong Flags;
    public uint Dx12ShaderCompiler;
    public uint Gles3MinorVersion;
    public uint GlFenceBehaviour;
    public WGPUStringView DxcPath;
    public uint DxcMaxShaderModel;
    public uint Dx12PresentationSystem;
    public byte* BudgetForDeviceCreation;
    public byte* BudgetForDeviceLoss;
    public WGPUNativeDisplayHandle DisplayHandle;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPURequestAdapterOptions
{
    public WGPUChainedStruct* NextInChain;
    public WGPUFeatureLevel FeatureLevel;
    public WGPUPowerPreference PowerPreference;
    public uint ForceFallbackAdapter;
    public WGPUBackendType BackendType;
    public nint CompatibleSurface;
}

/// <summary>Shared shape of every WGPU*CallbackInfo with a mode field (RequestAdapter/RequestDevice/BufferMap/DeviceLost/QueueWorkDone/PopErrorScope).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUCallbackInfo
{
    public WGPUChainedStruct* NextInChain;
    public WGPUCallbackMode Mode;
    public void* Callback;
    public void* Userdata1;
    public void* Userdata2;
}

/// <summary>WGPUUncapturedErrorCallbackInfo (no mode field).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUUncapturedErrorCallbackInfo
{
    public WGPUChainedStruct* NextInChain;
    public void* Callback;
    public void* Userdata1;
    public void* Userdata2;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUAdapterInfo
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Vendor;
    public WGPUStringView Architecture;
    public WGPUStringView Device;
    public WGPUStringView Description;
    public WGPUBackendType BackendType;
    public WGPUAdapterType AdapterType;
    public uint VendorID;
    public uint DeviceID;
    public uint SubgroupMinSize;
    public uint SubgroupMaxSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPULimits
{
    public WGPUChainedStruct* NextInChain;
    public uint MaxTextureDimension1D, MaxTextureDimension2D, MaxTextureDimension3D, MaxTextureArrayLayers, MaxBindGroups,
        MaxBindGroupsPlusVertexBuffers, MaxBindingsPerBindGroup, MaxDynamicUniformBuffersPerPipelineLayout,
        MaxDynamicStorageBuffersPerPipelineLayout, MaxSampledTexturesPerShaderStage, MaxSamplersPerShaderStage,
        MaxStorageBuffersPerShaderStage, MaxStorageTexturesPerShaderStage, MaxUniformBuffersPerShaderStage;
    public ulong MaxUniformBufferBindingSize, MaxStorageBufferBindingSize;
    public uint MinUniformBufferOffsetAlignment, MinStorageBufferOffsetAlignment, MaxVertexBuffers;
    public ulong MaxBufferSize;
    public uint MaxVertexAttributes, MaxVertexBufferArrayStride, MaxInterStageShaderVariables, MaxColorAttachments,
        MaxColorAttachmentBytesPerSample, MaxComputeWorkgroupStorageSize, MaxComputeInvocationsPerWorkgroup,
        MaxComputeWorkgroupSizeX, MaxComputeWorkgroupSizeY, MaxComputeWorkgroupSizeZ, MaxComputeWorkgroupsPerDimension, MaxImmediateSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUQueueDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUDeviceDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public nuint RequiredFeatureCount;
    public uint* RequiredFeatures;
    public WGPULimits* RequiredLimits;
    public WGPUQueueDescriptor DefaultQueue;
    public WGPUCallbackInfo DeviceLostCallbackInfo;
    public WGPUUncapturedErrorCallbackInfo UncapturedErrorCallbackInfo;
}

// ------------------------------------------------------------------------------------------------ surface
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceSourceMetalLayer { public WGPUChainedStruct Chain; public nint Layer; }
[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceSourceWindowsHWND { public WGPUChainedStruct Chain; public nint Hinstance; public nint Hwnd; }
[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceSourceXlibWindow { public WGPUChainedStruct Chain; public nint Display; public ulong Window; }
[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceSourceWaylandSurface { public WGPUChainedStruct Chain; public nint Display; public nint Surface; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceCapabilities
{
    public WGPUChainedStruct* NextInChain;
    public ulong Usages;
    public nuint FormatCount;
    public WGPUTextureFormat* Formats;
    public nuint PresentModeCount;
    public WGPUPresentMode* PresentModes;
    public nuint AlphaModeCount;
    public WGPUCompositeAlphaMode* AlphaModes;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceConfiguration
{
    public WGPUChainedStruct* NextInChain;
    public nint Device;
    public WGPUTextureFormat Format;
    public ulong Usage;
    public uint Width;
    public uint Height;
    public nuint ViewFormatCount;
    public WGPUTextureFormat* ViewFormats;
    public WGPUCompositeAlphaMode AlphaMode;
    public WGPUPresentMode PresentMode;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUSurfaceConfigurationExtras { public WGPUChainedStruct Chain; public uint DesiredMaximumFrameLatency; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSurfaceTexture
{
    public WGPUChainedStruct* NextInChain;
    public nint Texture;
    public WGPUSurfaceGetCurrentTextureStatus Status;
}

// ------------------------------------------------------------------------------------------------ resources
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUBufferDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public ulong Usage;
    public ulong Size;
    public uint MappedAtCreation;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUExtent3D { public uint Width, Height, DepthOrArrayLayers; }
[StructLayout(LayoutKind.Sequential)]
internal struct WGPUOrigin3D { public uint X, Y, Z; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUTextureDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public ulong Usage;
    public WGPUTextureDimension Dimension;
    public WGPUExtent3D Size;
    public WGPUTextureFormat Format;
    public uint MipLevelCount;
    public uint SampleCount;
    public nuint ViewFormatCount;
    public WGPUTextureFormat* ViewFormats;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUTextureViewDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public WGPUTextureFormat Format;
    public WGPUTextureViewDimension Dimension;
    public uint BaseMipLevel;
    public uint MipLevelCount;
    public uint BaseArrayLayer;
    public uint ArrayLayerCount;
    public WGPUTextureAspect Aspect;
    public ulong Usage;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSamplerDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public WGPUAddressMode AddressModeU, AddressModeV, AddressModeW;
    public WGPUFilterMode MagFilter, MinFilter;
    public WGPUMipmapFilterMode MipmapFilter;
    public float LodMinClamp, LodMaxClamp;
    public WGPUCompareFunction Compare;
    public ushort MaxAnisotropy;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUShaderModuleDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUShaderSourceWGSL { public WGPUChainedStruct Chain; public WGPUStringView Code; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUBufferBindingLayout { public WGPUChainedStruct* NextInChain; public WGPUBufferBindingType Type; public uint HasDynamicOffset; public ulong MinBindingSize; }
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUSamplerBindingLayout { public WGPUChainedStruct* NextInChain; public WGPUSamplerBindingType Type; }
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUTextureBindingLayout { public WGPUChainedStruct* NextInChain; public WGPUTextureSampleType SampleType; public WGPUTextureViewDimension ViewDimension; public uint Multisampled; }
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUStorageTextureBindingLayout { public WGPUChainedStruct* NextInChain; public WGPUStorageTextureAccess Access; public WGPUTextureFormat Format; public WGPUTextureViewDimension ViewDimension; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUBindGroupLayoutEntry
{
    public WGPUChainedStruct* NextInChain;
    public uint Binding;
    public ulong Visibility;
    public uint BindingArraySize;
    public WGPUBufferBindingLayout Buffer;
    public WGPUSamplerBindingLayout Sampler;
    public WGPUTextureBindingLayout Texture;
    public WGPUStorageTextureBindingLayout StorageTexture;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUBindGroupLayoutDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public nuint EntryCount;
    public WGPUBindGroupLayoutEntry* Entries;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUPipelineLayoutDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public nuint BindGroupLayoutCount;
    public nint* BindGroupLayouts;
    public uint ImmediateSize;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUBindGroupEntry
{
    public WGPUChainedStruct* NextInChain;
    public uint Binding;
    public nint Buffer;
    public ulong Offset;
    public ulong Size;
    public nint Sampler;
    public nint TextureView;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUBindGroupDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public nint Layout;
    public nuint EntryCount;
    public WGPUBindGroupEntry* Entries;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUVertexState
{
    public WGPUChainedStruct* NextInChain;
    public nint Module;
    public WGPUStringView EntryPoint;
    public nuint ConstantCount;
    public void* Constants;
    public nuint BufferCount;
    public void* Buffers;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUPrimitiveState
{
    public WGPUChainedStruct* NextInChain;
    public WGPUPrimitiveTopology Topology;
    public WGPUIndexFormat StripIndexFormat;
    public WGPUFrontFace FrontFace;
    public WGPUCullMode CullMode;
    public uint UnclippedDepth;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUMultisampleState
{
    public WGPUChainedStruct* NextInChain;
    public uint Count;
    public uint Mask;
    public uint AlphaToCoverageEnabled;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUBlendComponent { public WGPUBlendOperation Operation; public WGPUBlendFactor SrcFactor; public WGPUBlendFactor DstFactor; }
[StructLayout(LayoutKind.Sequential)]
internal struct WGPUBlendState { public WGPUBlendComponent Color; public WGPUBlendComponent Alpha; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUColorTargetState
{
    public WGPUChainedStruct* NextInChain;
    public WGPUTextureFormat Format;
    public WGPUBlendState* Blend;
    public ulong WriteMask;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUFragmentState
{
    public WGPUChainedStruct* NextInChain;
    public nint Module;
    public WGPUStringView EntryPoint;
    public nuint ConstantCount;
    public void* Constants;
    public nuint TargetCount;
    public WGPUColorTargetState* Targets;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPURenderPipelineDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public nint Layout;
    public WGPUVertexState Vertex;
    public WGPUPrimitiveState Primitive;
    public void* DepthStencil;
    public WGPUMultisampleState Multisample;
    public WGPUFragmentState* Fragment;
}

// ------------------------------------------------------------------------------------------------ commands
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUCommandEncoderDescriptor { public WGPUChainedStruct* NextInChain; public WGPUStringView Label; }
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUCommandBufferDescriptor { public WGPUChainedStruct* NextInChain; public WGPUStringView Label; }

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUColor { public double R, G, B, A; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPURenderPassColorAttachment
{
    public WGPUChainedStruct* NextInChain;
    public nint View;
    public uint DepthSlice;
    public nint ResolveTarget;
    public WGPULoadOp LoadOp;
    public WGPUStoreOp StoreOp;
    public WGPUColor ClearValue;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPURenderPassDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public nuint ColorAttachmentCount;
    public WGPURenderPassColorAttachment* ColorAttachments;
    public void* DepthStencilAttachment;
    public nint OcclusionQuerySet;
    public void* TimestampWrites;
}

/// <summary>WGPUPassTimestampWrites: GPU timestamps written at the start and end of a render pass (TIMESTAMP_QUERY).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUPassTimestampWrites
{
    public WGPUChainedStruct* NextInChain;
    public nint QuerySet;
    public uint BeginningOfPassWriteIndex;
    public uint EndOfPassWriteIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WGPUQuerySetDescriptor
{
    public WGPUChainedStruct* NextInChain;
    public WGPUStringView Label;
    public WGPUQueryType Type;
    public uint Count;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUTexelCopyTextureInfo
{
    public nint Texture;
    public uint MipLevel;
    public WGPUOrigin3D Origin;
    public WGPUTextureAspect Aspect;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUTexelCopyBufferLayout { public ulong Offset; public uint BytesPerRow; public uint RowsPerImage; }

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUTexelCopyBufferInfo { public WGPUTexelCopyBufferLayout Layout; public nint Buffer; }

// ------------------------------------------------------------------------------------------------ wgpu.h diagnostics
[StructLayout(LayoutKind.Sequential)]
internal struct WGPURegistryReport { public nuint NumAllocated, NumKeptFromUser, NumReleasedFromUser, ElementSize; }

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUHubReport
{
    public WGPURegistryReport Adapters, Devices, Queues, PipelineLayouts, ShaderModules, BindGroupLayouts, BindGroups, CommandBuffers,
        RenderBundles, RenderPipelines, ComputePipelines, PipelineCaches, QuerySets, Buffers, Textures, TextureViews, Samplers;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WGPUGlobalReport { public WGPURegistryReport Surfaces; public WGPUHubReport Hub; }

// ------------------------------------------------------------------------------------------------ functions
internal static unsafe partial class Wgpu
{
    public const string Lib = "wgpu_native";

    [LibraryImport(Lib)] public static partial nint wgpuCreateInstance(WGPUInstanceDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial WGPUFuture wgpuInstanceRequestAdapter(nint instance, WGPURequestAdapterOptions* options, WGPUCallbackInfo callbackInfo);
    [LibraryImport(Lib)] public static partial void wgpuInstanceProcessEvents(nint instance);
    [LibraryImport(Lib)] public static partial nint wgpuInstanceCreateSurface(nint instance, WGPUSurfaceDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuInstanceRelease(nint instance);

    [LibraryImport(Lib)] public static partial WGPUStatus wgpuAdapterGetInfo(nint adapter, WGPUAdapterInfo* info);
    [LibraryImport(Lib)] public static partial void wgpuAdapterInfoFreeMembers(WGPUAdapterInfo info);
    [LibraryImport(Lib)] public static partial WGPUStatus wgpuAdapterGetLimits(nint adapter, WGPULimits* limits);
    [LibraryImport(Lib)] public static partial WGPUFuture wgpuAdapterRequestDevice(nint adapter, WGPUDeviceDescriptor* descriptor, WGPUCallbackInfo callbackInfo);
    [LibraryImport(Lib)] public static partial void wgpuAdapterRelease(nint adapter);
    [LibraryImport(Lib)] public static partial uint wgpuAdapterHasFeature(nint adapter, WGPUFeatureName feature);
    [LibraryImport(Lib)] public static partial uint wgpuDeviceHasFeature(nint device, WGPUFeatureName feature);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateQuerySet(nint device, WGPUQuerySetDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuQuerySetDestroy(nint querySet);
    [LibraryImport(Lib)] public static partial void wgpuQuerySetRelease(nint querySet);
    [LibraryImport(Lib)] public static partial void wgpuCommandEncoderResolveQuerySet(nint encoder, nint querySet, uint firstQuery, uint queryCount, nint destination, ulong destinationOffset);
    [LibraryImport(Lib)] public static partial WGPUFuture wgpuQueueOnSubmittedWorkDone(nint queue, WGPUCallbackInfo callbackInfo);
    [LibraryImport(Lib)] public static partial void wgpuCommandEncoderCopyBufferToBuffer(nint encoder, nint source, ulong sourceOffset, nint destination, ulong destinationOffset, ulong size);

    [LibraryImport(Lib)] public static partial nint wgpuDeviceGetQueue(nint device);
    [LibraryImport(Lib)] public static partial WGPUStatus wgpuDeviceGetLimits(nint device, WGPULimits* limits);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateShaderModule(nint device, WGPUShaderModuleDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateBindGroupLayout(nint device, WGPUBindGroupLayoutDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreatePipelineLayout(nint device, WGPUPipelineLayoutDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateRenderPipeline(nint device, WGPURenderPipelineDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateBuffer(nint device, WGPUBufferDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateTexture(nint device, WGPUTextureDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateSampler(nint device, WGPUSamplerDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateBindGroup(nint device, WGPUBindGroupDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateCommandEncoder(nint device, WGPUCommandEncoderDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuDevicePushErrorScope(nint device, WGPUErrorFilter filter);
    [LibraryImport(Lib)] public static partial WGPUFuture wgpuDevicePopErrorScope(nint device, WGPUCallbackInfo callbackInfo);
    [LibraryImport(Lib)] public static partial void wgpuDeviceDestroy(nint device);
    [LibraryImport(Lib)] public static partial void wgpuDeviceRelease(nint device);

    [LibraryImport(Lib)] public static partial nint wgpuTextureCreateView(nint texture, WGPUTextureViewDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuTextureDestroy(nint texture);
    [LibraryImport(Lib)] public static partial void wgpuTextureRelease(nint texture);
    [LibraryImport(Lib)] public static partial uint wgpuTextureGetWidth(nint texture);
    [LibraryImport(Lib)] public static partial uint wgpuTextureGetHeight(nint texture);
    [LibraryImport(Lib)] public static partial void wgpuTextureViewRelease(nint view);
    [LibraryImport(Lib)] public static partial void wgpuSamplerRelease(nint sampler);
    [LibraryImport(Lib)] public static partial void wgpuShaderModuleRelease(nint module);
    [LibraryImport(Lib)] public static partial void wgpuBindGroupLayoutRelease(nint layout);
    [LibraryImport(Lib)] public static partial void wgpuBindGroupRelease(nint group);
    [LibraryImport(Lib)] public static partial void wgpuPipelineLayoutRelease(nint layout);
    [LibraryImport(Lib)] public static partial void wgpuRenderPipelineRelease(nint pipeline);

    [LibraryImport(Lib)] public static partial void wgpuQueueWriteBuffer(nint queue, nint buffer, ulong bufferOffset, void* data, nuint size);
    [LibraryImport(Lib)] public static partial void wgpuQueueWriteTexture(nint queue, WGPUTexelCopyTextureInfo* destination, void* data, nuint dataSize, WGPUTexelCopyBufferLayout* dataLayout, WGPUExtent3D* writeSize);
    [LibraryImport(Lib)] public static partial void wgpuQueueSubmit(nint queue, nuint commandCount, nint* commands);
    [LibraryImport(Lib)] public static partial void wgpuQueueRelease(nint queue);

    [LibraryImport(Lib)] public static partial nint wgpuCommandEncoderBeginRenderPass(nint encoder, WGPURenderPassDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuCommandEncoderCopyTextureToBuffer(nint encoder, WGPUTexelCopyTextureInfo* source, WGPUTexelCopyBufferInfo* destination, WGPUExtent3D* copySize);
    [LibraryImport(Lib)] public static partial void wgpuCommandEncoderCopyTextureToTexture(nint encoder, WGPUTexelCopyTextureInfo* source, WGPUTexelCopyTextureInfo* destination, WGPUExtent3D* copySize);
    [LibraryImport(Lib)] public static partial nint wgpuCommandEncoderFinish(nint encoder, WGPUCommandBufferDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuCommandEncoderRelease(nint encoder);
    [LibraryImport(Lib)] public static partial void wgpuCommandBufferRelease(nint commandBuffer);

    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderSetPipeline(nint pass, nint pipeline);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderSetBindGroup(nint pass, uint groupIndex, nint group, nuint dynamicOffsetCount, uint* dynamicOffsets);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderSetScissorRect(nint pass, uint x, uint y, uint width, uint height);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderDraw(nint pass, uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderEnd(nint pass);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderRelease(nint pass);

    [LibraryImport(Lib)] public static partial WGPUFuture wgpuBufferMapAsync(nint buffer, ulong mode, nuint offset, nuint size, WGPUCallbackInfo callbackInfo);
    [LibraryImport(Lib)] public static partial void* wgpuBufferGetConstMappedRange(nint buffer, nuint offset, nuint size);
    [LibraryImport(Lib)] public static partial void wgpuBufferUnmap(nint buffer);
    [LibraryImport(Lib)] public static partial void wgpuBufferDestroy(nint buffer);
    [LibraryImport(Lib)] public static partial void wgpuBufferRelease(nint buffer);

    [LibraryImport(Lib)] public static partial void wgpuSurfaceConfigure(nint surface, WGPUSurfaceConfiguration* config);
    [LibraryImport(Lib)] public static partial WGPUStatus wgpuSurfaceGetCapabilities(nint surface, nint adapter, WGPUSurfaceCapabilities* capabilities);
    [LibraryImport(Lib)] public static partial void wgpuSurfaceCapabilitiesFreeMembers(WGPUSurfaceCapabilities capabilities);
    [LibraryImport(Lib)] public static partial void wgpuSurfaceGetCurrentTexture(nint surface, WGPUSurfaceTexture* surfaceTexture);
    [LibraryImport(Lib)] public static partial WGPUStatus wgpuSurfacePresent(nint surface);
    [LibraryImport(Lib)] public static partial void wgpuSurfaceUnconfigure(nint surface);
    [LibraryImport(Lib)] public static partial void wgpuSurfaceRelease(nint surface);

    // wgpu.h (wgpu-native extensions)
    [LibraryImport(Lib)] public static partial uint wgpuDevicePoll(nint device, uint wait, ulong* submissionIndex);
    [LibraryImport(Lib)] public static partial void wgpuGenerateReport(nint instance, WGPUGlobalReport* report);
    [LibraryImport(Lib)] public static partial void wgpuSetLogCallback(void* callback, void* userdata);
    [LibraryImport(Lib)] public static partial void wgpuSetLogLevel(WGPULogLevel level);
    [LibraryImport(Lib)] public static partial uint wgpuGetVersion();
    /// <summary>Nanoseconds per timestamp tick for this queue (wgpu.h).</summary>
    [LibraryImport(Lib)] public static partial float wgpuQueueGetTimestampPeriod(nint queue);
}
