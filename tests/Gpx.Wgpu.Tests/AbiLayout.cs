using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Gpx.Wgpu.Tests;

static unsafe class AbiLayout
{
    [StructLayout(LayoutKind.Sequential)]
    struct Aligned<T> where T : unmanaged
    {
        public byte Prefix;
        public T Value;
    }

    public static Dictionary<string, long> Managed()
    {
        var d = new Dictionary<string, long>();

        // The binding passes blittable structures directly. Keep each closed T visible to
        // Native AOT and compare its fields against the independent list in abi_probe.c.
        void Layout<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] T>(string? name = null)
            where T : unmanaged
        {
            name ??= typeof(T).Name;
            Assert.Equal(sizeof(T), Marshal.SizeOf<T>(), $"{name} must be blittable");
            Aligned<T> aligned = default;
            d.Add(name + " size", sizeof(T));
            d.Add(name + " align", (byte*)&aligned.Value - (byte*)&aligned);
            foreach (var field in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                // Marshal.OffsetOf only describes the raw binding for blittable fields.
                if (field.FieldType == typeof(bool) || field.FieldType == typeof(char) || field.IsDefined(typeof(MarshalAsAttribute), false))
                    throw new InvalidOperationException($"{name}.{field.Name} must have an explicit, blittable representation");
                string key = char.ToLowerInvariant(field.Name[0]) + field.Name[1..];
                if (typeof(T) == typeof(WGPUNativeDisplayHandle))
                {
                    // C's data union spans both pointer-sized slots. Only its start has a C name.
                    if (field.Name == nameof(WGPUNativeDisplayHandle.Data1)) continue;
                    if (field.Name == nameof(WGPUNativeDisplayHandle.Data0)) key = "data";
                }
                d.Add($"{name}.{key}", Marshal.OffsetOf<T>(field.Name));
            }
        }

        Layout<WGPUStringView>();
        Layout<WGPUChainedStruct>();
        Layout<WGPUFuture>();
        Layout<WGPUInstanceDescriptor>();
        Layout<WGPUNativeDisplayHandle>();
        Layout<WGPUInstanceExtras>();
        Layout<WGPURequestAdapterOptions>();
        Layout<WGPUCallbackInfo>("WGPURequestAdapterCallbackInfo");
        Layout<WGPUCallbackInfo>("WGPURequestDeviceCallbackInfo");
        Layout<WGPUCallbackInfo>("WGPUBufferMapCallbackInfo");
        Layout<WGPUCallbackInfo>("WGPUDeviceLostCallbackInfo");
        Layout<WGPUCallbackInfo>("WGPUQueueWorkDoneCallbackInfo");
        Layout<WGPUCallbackInfo>("WGPUPopErrorScopeCallbackInfo");
        Layout<WGPUUncapturedErrorCallbackInfo>();
        Layout<WGPUAdapterInfo>();
        Layout<WGPULimits>();
        Layout<WGPUNativeLimits>();
        Layout<WGPUQueueDescriptor>();
        Layout<WGPUDeviceExtras>();
        Layout<WGPUDeviceDescriptor>();
        Layout<WGPUSurfaceDescriptor>();
        Layout<WGPUSurfaceSourceMetalLayer>();
        Layout<WGPUSurfaceSourceWindowsHWND>();
        Layout<WGPUSurfaceSourceXlibWindow>();
        Layout<WGPUSurfaceSourceWaylandSurface>();
        Layout<WGPUSurfaceCapabilities>();
        Layout<WGPUSurfaceConfiguration>();
        Layout<WGPUSurfaceConfigurationExtras>();
        Layout<WGPUSurfaceTexture>();
        Layout<WGPUBufferDescriptor>();
        Layout<WGPUExtent3D>();
        Layout<WGPUOrigin3D>();
        Layout<WGPUTextureDescriptor>();
        Layout<WGPUTextureViewDescriptor>();
        Layout<WGPUSamplerDescriptor>();
        Layout<WGPUShaderModuleDescriptor>();
        Layout<WGPUShaderSourceWGSL>();
        Layout<WGPUBufferBindingLayout>();
        Layout<WGPUSamplerBindingLayout>();
        Layout<WGPUTextureBindingLayout>();
        Layout<WGPUStorageTextureBindingLayout>();
        Layout<WGPUBindGroupLayoutEntry>();
        Layout<WGPUBindGroupLayoutDescriptor>();
        Layout<WGPUPipelineLayoutDescriptor>();
        Layout<WGPUBindGroupEntry>();
        Layout<WGPUBindGroupDescriptor>();
        Layout<WGPUVertexState>();
        Layout<WGPUPrimitiveState>();
        Layout<WGPUMultisampleState>();
        Layout<WGPUBlendComponent>();
        Layout<WGPUBlendState>();
        Layout<WGPUColorTargetState>();
        Layout<WGPUFragmentState>();
        Layout<WGPURenderPipelineDescriptor>();
        Layout<WGPUCommandEncoderDescriptor>();
        Layout<WGPUCommandBufferDescriptor>();
        Layout<WGPUColor>();
        Layout<WGPURenderPassColorAttachment>();
        Layout<WGPUPassTimestampWrites>();
        Layout<WGPUQuerySetDescriptor>();
        Layout<WGPURenderPassDescriptor>();
        Layout<WGPUTexelCopyTextureInfo>();
        Layout<WGPUTexelCopyBufferLayout>();
        Layout<WGPUTexelCopyBufferInfo>();
        Layout<WGPURegistryReport>();
        Layout<WGPUHubReport>();
        Layout<WGPUGlobalReport>();

        d["enum WGPUTextureFormat_BGRA8Unorm"] = (long)WGPUTextureFormat.BGRA8Unorm;
        d["enum WGPUTextureFormat_RGBA8Unorm"] = (long)WGPUTextureFormat.RGBA8Unorm;
        d["enum WGPUTextureFormat_R8Unorm"] = (long)WGPUTextureFormat.R8Unorm;
        d["enum WGPUTextureFormat_R16Float"] = (long)WGPUTextureFormat.R16Float;
        d["enum WGPUSType_DeviceExtras"] = SType.DeviceExtras;
        d["enum WGPUMemoryHints_MemoryUsage"] = (uint)WGPUMemoryHints.MemoryUsage;
        d["enum WGPUSType_InstanceExtras"] = SType.InstanceExtras;
        d["enum WGPUSType_SurfaceSourceMetalLayer"] = SType.SurfaceSourceMetalLayer;
        d["enum WGPUSurfaceGetCurrentTextureStatus_Occluded"] = (long)WGPUSurfaceGetCurrentTextureStatus.Occluded;
        d["enum WGPUFeatureName_TimestampQuery"] = (long)WGPUFeatureName.TimestampQuery;
        d["enum WGPUQueryType_Timestamp"] = (long)WGPUQueryType.Timestamp;
        d["enum WGPUQueueWorkDoneStatus_Success"] = (long)WGPUQueueWorkDoneStatus.Success;
        d["enum WGPUBufferUsage_QueryResolve"] = (long)Usage.BufferQueryResolve;
        d["enum sizeof_WGPUFlags"] = sizeof(ulong);
        d["enum sizeof_WGPUBool"] = sizeof(uint);
        return d;
    }
}
