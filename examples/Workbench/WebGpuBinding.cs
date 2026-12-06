using System.Runtime.InteropServices;

namespace WorkbenchExample.WebGpu;

// The small part of the webgpu.h C ABI (wgpu-native v29, the version native/wgpu/fetch.sh pins) that the GPU surface mode needs.
// Gpx.Renderer.Wgpu keeps its own binding internal and hands producers plain handles (WgpuSurfaceTarget.Device/Queue/TextureView,
// WgpuTextureFormat as the webgpu.h value), so an app brings its own declarations. Layouts follow webgpu.h field by field.
// Same library name as the renderer: under JIT the copied libwgpu_native.dylib, under Native AOT the statically linked
// libwgpu_native.a (the renderer's build targets add DirectPInvoke "wgpu_native" for the whole app). Handles are shared.

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct StringView
{
    public byte* Data;
    public nuint Length;
    public static StringView Null => new() { Data = null, Length = nuint.MaxValue };   // WGPU_STRLEN
    public static StringView From(byte* utf8, int length) => new() { Data = utf8, Length = (nuint)length };
}

[StructLayout(LayoutKind.Sequential)] internal unsafe struct ChainedStruct { public ChainedStruct* Next; public uint SType; }
[StructLayout(LayoutKind.Sequential)] internal struct ShaderSourceWgsl { public ChainedStruct Chain; public StringView Code; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct ShaderModuleDescriptor { public ChainedStruct* NextInChain; public StringView Label; }

[StructLayout(LayoutKind.Sequential)] internal unsafe struct BufferBindingLayout { public void* NextInChain; public uint Type; public uint HasDynamicOffset; public ulong MinBindingSize; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct SamplerBindingLayout { public void* NextInChain; public uint Type; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct TextureBindingLayout { public void* NextInChain; public uint SampleType; public uint ViewDimension; public uint Multisampled; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct StorageTextureBindingLayout { public void* NextInChain; public uint Access; public uint Format; public uint ViewDimension; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BindGroupLayoutEntry
{
    public void* NextInChain;
    public uint Binding;
    public ulong Visibility;
    public uint BindingArraySize;
    public BufferBindingLayout Buffer;
    public SamplerBindingLayout Sampler;
    public TextureBindingLayout Texture;
    public StorageTextureBindingLayout StorageTexture;
}

[StructLayout(LayoutKind.Sequential)] internal unsafe struct BindGroupLayoutDescriptor { public void* NextInChain; public StringView Label; public nuint EntryCount; public BindGroupLayoutEntry* Entries; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct PipelineLayoutDescriptor { public void* NextInChain; public StringView Label; public nuint BindGroupLayoutCount; public nint* BindGroupLayouts; public uint ImmediateSize; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct BindGroupEntry { public void* NextInChain; public uint Binding; public nint Buffer; public ulong Offset; public ulong Size; public nint Sampler; public nint TextureView; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct BindGroupDescriptor { public void* NextInChain; public StringView Label; public nint Layout; public nuint EntryCount; public BindGroupEntry* Entries; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct BufferDescriptor { public void* NextInChain; public StringView Label; public ulong Usage; public ulong Size; public uint MappedAtCreation; }

[StructLayout(LayoutKind.Sequential)] internal unsafe struct VertexState { public void* NextInChain; public nint Module; public StringView EntryPoint; public nuint ConstantCount; public void* Constants; public nuint BufferCount; public void* Buffers; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct PrimitiveState { public void* NextInChain; public uint Topology; public uint StripIndexFormat; public uint FrontFace; public uint CullMode; public uint UnclippedDepth; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct MultisampleState { public void* NextInChain; public uint Count; public uint Mask; public uint AlphaToCoverageEnabled; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct ColorTargetState { public void* NextInChain; public uint Format; public void* Blend; public ulong WriteMask; }
[StructLayout(LayoutKind.Sequential)] internal unsafe struct FragmentState { public void* NextInChain; public nint Module; public StringView EntryPoint; public nuint ConstantCount; public void* Constants; public nuint TargetCount; public ColorTargetState* Targets; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RenderPipelineDescriptor
{
    public void* NextInChain;
    public StringView Label;
    public nint Layout;
    public VertexState Vertex;
    public PrimitiveState Primitive;
    public void* DepthStencil;
    public MultisampleState Multisample;
    public FragmentState* Fragment;
}

[StructLayout(LayoutKind.Sequential)] internal struct Color { public double R, G, B, A; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RenderPassColorAttachment
{
    public void* NextInChain;
    public nint View;
    public uint DepthSlice;
    public nint ResolveTarget;
    public uint LoadOp;
    public uint StoreOp;
    public Color ClearValue;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RenderPassDescriptor
{
    public void* NextInChain;
    public StringView Label;
    public nuint ColorAttachmentCount;
    public RenderPassColorAttachment* ColorAttachments;
    public void* DepthStencilAttachment;
    public nint OcclusionQuerySet;
    public void* TimestampWrites;
}

/// <summary>webgpu.h enum and flag values used here.</summary>
internal static class C
{
    public const uint STypeShaderSourceWgsl = 0x2;
    public const uint BufferBindingUniform = 2;
    public const uint TopologyTriangleList = 4, IndexFormatUndefined = 0, FrontFaceCcw = 1, CullNone = 1;
    public const uint LoadOpClear = 2, StoreOpStore = 1;
    public const uint DepthSliceUndefined = uint.MaxValue;
    public const ulong BufferUsageCopyDst = 0x8, BufferUsageUniform = 0x40;
    public const ulong ShaderStageFragment = 0x2;
    public const ulong ColorWriteAll = 0xF;
}

internal static unsafe partial class Api
{
    const string Lib = "wgpu_native";
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateShaderModule(nint device, ShaderModuleDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateBindGroupLayout(nint device, BindGroupLayoutDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreatePipelineLayout(nint device, PipelineLayoutDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateRenderPipeline(nint device, RenderPipelineDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateBuffer(nint device, BufferDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateBindGroup(nint device, BindGroupDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuDeviceCreateCommandEncoder(nint device, void* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuQueueWriteBuffer(nint queue, nint buffer, ulong bufferOffset, void* data, nuint size);
    [LibraryImport(Lib)] public static partial void wgpuQueueSubmit(nint queue, nuint commandCount, nint* commands);
    [LibraryImport(Lib)] public static partial nint wgpuCommandEncoderBeginRenderPass(nint encoder, RenderPassDescriptor* descriptor);
    [LibraryImport(Lib)] public static partial nint wgpuCommandEncoderFinish(nint encoder, void* descriptor);
    [LibraryImport(Lib)] public static partial void wgpuCommandEncoderRelease(nint encoder);
    [LibraryImport(Lib)] public static partial void wgpuCommandBufferRelease(nint commandBuffer);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderSetPipeline(nint pass, nint pipeline);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderSetBindGroup(nint pass, uint groupIndex, nint group, nuint dynamicOffsetCount, uint* dynamicOffsets);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderDraw(nint pass, uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderEnd(nint pass);
    [LibraryImport(Lib)] public static partial void wgpuRenderPassEncoderRelease(nint pass);
    [LibraryImport(Lib)] public static partial void wgpuShaderModuleRelease(nint module);
    [LibraryImport(Lib)] public static partial void wgpuBindGroupLayoutRelease(nint layout);
    [LibraryImport(Lib)] public static partial void wgpuBindGroupRelease(nint group);
    [LibraryImport(Lib)] public static partial void wgpuPipelineLayoutRelease(nint layout);
    [LibraryImport(Lib)] public static partial void wgpuRenderPipelineRelease(nint pipeline);
    [LibraryImport(Lib)] public static partial void wgpuBufferRelease(nint buffer);
}
