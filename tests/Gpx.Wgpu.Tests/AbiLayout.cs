// ABI table checked against native/wgpu/abi_probe.c output. Same struct/field list as the probe.
// Offsets are computed with pointer arithmetic on a default instance (AOT-safe, no reflection).
using System.Runtime.CompilerServices;
using Gpx.Renderer.Wgpu.Native;

namespace Gpx.Wgpu.Tests;

static unsafe class AbiLayout
{
    public static Dictionary<string, long> Managed()
    {
        var d = new Dictionary<string, long>();
        { WGPUStringView v = default; byte* b = (byte*)&v; d["WGPUStringView size"] = Unsafe.SizeOf<WGPUStringView>();
          d["WGPUStringView.data"] = (byte*)&v.Data - b;
          d["WGPUStringView.length"] = (byte*)&v.Length - b;
        }
        { WGPUChainedStruct v = default; byte* b = (byte*)&v; d["WGPUChainedStruct size"] = Unsafe.SizeOf<WGPUChainedStruct>();
          d["WGPUChainedStruct.next"] = (byte*)&v.Next - b;
          d["WGPUChainedStruct.sType"] = (byte*)&v.SType - b;
        }
        { WGPUFuture v = default; byte* b = (byte*)&v; d["WGPUFuture size"] = Unsafe.SizeOf<WGPUFuture>();
          d["WGPUFuture.id"] = (byte*)&v.Id - b;
        }
        { WGPUInstanceDescriptor v = default; byte* b = (byte*)&v; d["WGPUInstanceDescriptor size"] = Unsafe.SizeOf<WGPUInstanceDescriptor>();
          d["WGPUInstanceDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUInstanceDescriptor.requiredFeatureCount"] = (byte*)&v.RequiredFeatureCount - b;
          d["WGPUInstanceDescriptor.requiredFeatures"] = (byte*)&v.RequiredFeatures - b;
          d["WGPUInstanceDescriptor.requiredLimits"] = (byte*)&v.RequiredLimits - b;
        }
        { WGPUNativeDisplayHandle v = default; byte* b = (byte*)&v; d["WGPUNativeDisplayHandle size"] = Unsafe.SizeOf<WGPUNativeDisplayHandle>();
          d["WGPUNativeDisplayHandle.type"] = (byte*)&v.Type - b;
          d["WGPUNativeDisplayHandle.data"] = (byte*)&v.Data0 - b;
        }
        { WGPUInstanceExtras v = default; byte* b = (byte*)&v; d["WGPUInstanceExtras size"] = Unsafe.SizeOf<WGPUInstanceExtras>();
          d["WGPUInstanceExtras.chain"] = (byte*)&v.Chain - b;
          d["WGPUInstanceExtras.backends"] = (byte*)&v.Backends - b;
          d["WGPUInstanceExtras.flags"] = (byte*)&v.Flags - b;
          d["WGPUInstanceExtras.dx12ShaderCompiler"] = (byte*)&v.Dx12ShaderCompiler - b;
          d["WGPUInstanceExtras.gles3MinorVersion"] = (byte*)&v.Gles3MinorVersion - b;
          d["WGPUInstanceExtras.glFenceBehaviour"] = (byte*)&v.GlFenceBehaviour - b;
          d["WGPUInstanceExtras.dxcPath"] = (byte*)&v.DxcPath - b;
          d["WGPUInstanceExtras.dxcMaxShaderModel"] = (byte*)&v.DxcMaxShaderModel - b;
          d["WGPUInstanceExtras.dx12PresentationSystem"] = (byte*)&v.Dx12PresentationSystem - b;
          d["WGPUInstanceExtras.budgetForDeviceCreation"] = (byte*)&v.BudgetForDeviceCreation - b;
          d["WGPUInstanceExtras.budgetForDeviceLoss"] = (byte*)&v.BudgetForDeviceLoss - b;
          d["WGPUInstanceExtras.displayHandle"] = (byte*)&v.DisplayHandle - b;
        }
        { WGPURequestAdapterOptions v = default; byte* b = (byte*)&v; d["WGPURequestAdapterOptions size"] = Unsafe.SizeOf<WGPURequestAdapterOptions>();
          d["WGPURequestAdapterOptions.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPURequestAdapterOptions.featureLevel"] = (byte*)&v.FeatureLevel - b;
          d["WGPURequestAdapterOptions.powerPreference"] = (byte*)&v.PowerPreference - b;
          d["WGPURequestAdapterOptions.forceFallbackAdapter"] = (byte*)&v.ForceFallbackAdapter - b;
          d["WGPURequestAdapterOptions.backendType"] = (byte*)&v.BackendType - b;
          d["WGPURequestAdapterOptions.compatibleSurface"] = (byte*)&v.CompatibleSurface - b;
        }
        { WGPUCallbackInfo v = default; byte* b = (byte*)&v; d["WGPURequestAdapterCallbackInfo size"] = Unsafe.SizeOf<WGPUCallbackInfo>();
          d["WGPURequestAdapterCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPURequestAdapterCallbackInfo.mode"] = (byte*)&v.Mode - b;
          d["WGPURequestAdapterCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPURequestAdapterCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPURequestAdapterCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUCallbackInfo v = default; byte* b = (byte*)&v; d["WGPURequestDeviceCallbackInfo size"] = Unsafe.SizeOf<WGPUCallbackInfo>();
          d["WGPURequestDeviceCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPURequestDeviceCallbackInfo.mode"] = (byte*)&v.Mode - b;
          d["WGPURequestDeviceCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPURequestDeviceCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPURequestDeviceCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUCallbackInfo v = default; byte* b = (byte*)&v; d["WGPUBufferMapCallbackInfo size"] = Unsafe.SizeOf<WGPUCallbackInfo>();
          d["WGPUBufferMapCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBufferMapCallbackInfo.mode"] = (byte*)&v.Mode - b;
          d["WGPUBufferMapCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPUBufferMapCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPUBufferMapCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUCallbackInfo v = default; byte* b = (byte*)&v; d["WGPUDeviceLostCallbackInfo size"] = Unsafe.SizeOf<WGPUCallbackInfo>();
          d["WGPUDeviceLostCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUDeviceLostCallbackInfo.mode"] = (byte*)&v.Mode - b;
          d["WGPUDeviceLostCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPUDeviceLostCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPUDeviceLostCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUCallbackInfo v = default; byte* b = (byte*)&v; d["WGPUQueueWorkDoneCallbackInfo size"] = Unsafe.SizeOf<WGPUCallbackInfo>();
          d["WGPUQueueWorkDoneCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUQueueWorkDoneCallbackInfo.mode"] = (byte*)&v.Mode - b;
          d["WGPUQueueWorkDoneCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPUQueueWorkDoneCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPUQueueWorkDoneCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUCallbackInfo v = default; byte* b = (byte*)&v; d["WGPUPopErrorScopeCallbackInfo size"] = Unsafe.SizeOf<WGPUCallbackInfo>();
          d["WGPUPopErrorScopeCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUPopErrorScopeCallbackInfo.mode"] = (byte*)&v.Mode - b;
          d["WGPUPopErrorScopeCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPUPopErrorScopeCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPUPopErrorScopeCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUUncapturedErrorCallbackInfo v = default; byte* b = (byte*)&v; d["WGPUUncapturedErrorCallbackInfo size"] = Unsafe.SizeOf<WGPUUncapturedErrorCallbackInfo>();
          d["WGPUUncapturedErrorCallbackInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUUncapturedErrorCallbackInfo.callback"] = (byte*)&v.Callback - b;
          d["WGPUUncapturedErrorCallbackInfo.userdata1"] = (byte*)&v.Userdata1 - b;
          d["WGPUUncapturedErrorCallbackInfo.userdata2"] = (byte*)&v.Userdata2 - b;
        }
        { WGPUAdapterInfo v = default; byte* b = (byte*)&v; d["WGPUAdapterInfo size"] = Unsafe.SizeOf<WGPUAdapterInfo>();
          d["WGPUAdapterInfo.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUAdapterInfo.vendor"] = (byte*)&v.Vendor - b;
          d["WGPUAdapterInfo.architecture"] = (byte*)&v.Architecture - b;
          d["WGPUAdapterInfo.device"] = (byte*)&v.Device - b;
          d["WGPUAdapterInfo.description"] = (byte*)&v.Description - b;
          d["WGPUAdapterInfo.backendType"] = (byte*)&v.BackendType - b;
          d["WGPUAdapterInfo.adapterType"] = (byte*)&v.AdapterType - b;
          d["WGPUAdapterInfo.vendorID"] = (byte*)&v.VendorID - b;
          d["WGPUAdapterInfo.deviceID"] = (byte*)&v.DeviceID - b;
          d["WGPUAdapterInfo.subgroupMinSize"] = (byte*)&v.SubgroupMinSize - b;
          d["WGPUAdapterInfo.subgroupMaxSize"] = (byte*)&v.SubgroupMaxSize - b;
        }
        { WGPULimits v = default; byte* b = (byte*)&v; d["WGPULimits size"] = Unsafe.SizeOf<WGPULimits>();
          d["WGPULimits.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPULimits.maxTextureDimension1D"] = (byte*)&v.MaxTextureDimension1D - b;
          d["WGPULimits.maxTextureDimension2D"] = (byte*)&v.MaxTextureDimension2D - b;
          d["WGPULimits.maxBindGroups"] = (byte*)&v.MaxBindGroups - b;
          d["WGPULimits.maxUniformBuffersPerShaderStage"] = (byte*)&v.MaxUniformBuffersPerShaderStage - b;
          d["WGPULimits.maxUniformBufferBindingSize"] = (byte*)&v.MaxUniformBufferBindingSize - b;
          d["WGPULimits.maxStorageBufferBindingSize"] = (byte*)&v.MaxStorageBufferBindingSize - b;
          d["WGPULimits.minUniformBufferOffsetAlignment"] = (byte*)&v.MinUniformBufferOffsetAlignment - b;
          d["WGPULimits.maxVertexBuffers"] = (byte*)&v.MaxVertexBuffers - b;
          d["WGPULimits.maxBufferSize"] = (byte*)&v.MaxBufferSize - b;
          d["WGPULimits.maxVertexAttributes"] = (byte*)&v.MaxVertexAttributes - b;
          d["WGPULimits.maxComputeWorkgroupsPerDimension"] = (byte*)&v.MaxComputeWorkgroupsPerDimension - b;
          d["WGPULimits.maxImmediateSize"] = (byte*)&v.MaxImmediateSize - b;
        }
        { WGPUNativeLimits v = default; byte* b = (byte*)&v; d["WGPUNativeLimits size"] = Unsafe.SizeOf<WGPUNativeLimits>();
          d["WGPUNativeLimits.chain"] = (byte*)&v.Chain - b;
          d["WGPUNativeLimits.maxNonSamplerBindings"] = (byte*)&v.MaxNonSamplerBindings - b;
          d["WGPUNativeLimits.maxBindingArrayElementsPerShaderStage"] = (byte*)&v.MaxBindingArrayElementsPerShaderStage - b;
          d["WGPUNativeLimits.maxBindingArraySamplerElementsPerShaderStage"] = (byte*)&v.MaxBindingArraySamplerElementsPerShaderStage - b;
          d["WGPUNativeLimits.maxMultiviewViewCount"] = (byte*)&v.MaxMultiviewViewCount - b;
        }
        { WGPUQueueDescriptor v = default; byte* b = (byte*)&v; d["WGPUQueueDescriptor size"] = Unsafe.SizeOf<WGPUQueueDescriptor>();
          d["WGPUQueueDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUQueueDescriptor.label"] = (byte*)&v.Label - b;
        }
        { WGPUDeviceExtras v = default; byte* b = (byte*)&v; d["WGPUDeviceExtras size"] = Unsafe.SizeOf<WGPUDeviceExtras>();
          d["WGPUDeviceExtras.chain"] = (byte*)&v.Chain - b;
          d["WGPUDeviceExtras.tracePath"] = (byte*)&v.TracePath - b;
          d["WGPUDeviceExtras.memoryHints"] = (byte*)&v.MemoryHints - b;
          d["WGPUDeviceExtras.suballocatedDeviceMemoryBlockSizeStart"] = (byte*)&v.SuballocatedDeviceMemoryBlockSizeStart - b;
          d["WGPUDeviceExtras.suballocatedDeviceMemoryBlockSizeEnd"] = (byte*)&v.SuballocatedDeviceMemoryBlockSizeEnd - b;
        }
        { WGPUDeviceDescriptor v = default; byte* b = (byte*)&v; d["WGPUDeviceDescriptor size"] = Unsafe.SizeOf<WGPUDeviceDescriptor>();
          d["WGPUDeviceDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUDeviceDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUDeviceDescriptor.requiredFeatureCount"] = (byte*)&v.RequiredFeatureCount - b;
          d["WGPUDeviceDescriptor.requiredFeatures"] = (byte*)&v.RequiredFeatures - b;
          d["WGPUDeviceDescriptor.requiredLimits"] = (byte*)&v.RequiredLimits - b;
          d["WGPUDeviceDescriptor.defaultQueue"] = (byte*)&v.DefaultQueue - b;
          d["WGPUDeviceDescriptor.deviceLostCallbackInfo"] = (byte*)&v.DeviceLostCallbackInfo - b;
          d["WGPUDeviceDescriptor.uncapturedErrorCallbackInfo"] = (byte*)&v.UncapturedErrorCallbackInfo - b;
        }
        { WGPUSurfaceDescriptor v = default; byte* b = (byte*)&v; d["WGPUSurfaceDescriptor size"] = Unsafe.SizeOf<WGPUSurfaceDescriptor>();
          d["WGPUSurfaceDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUSurfaceDescriptor.label"] = (byte*)&v.Label - b;
        }
        { WGPUSurfaceSourceMetalLayer v = default; byte* b = (byte*)&v; d["WGPUSurfaceSourceMetalLayer size"] = Unsafe.SizeOf<WGPUSurfaceSourceMetalLayer>();
          d["WGPUSurfaceSourceMetalLayer.chain"] = (byte*)&v.Chain - b;
          d["WGPUSurfaceSourceMetalLayer.layer"] = (byte*)&v.Layer - b;
        }
        { WGPUSurfaceSourceWindowsHWND v = default; byte* b = (byte*)&v; d["WGPUSurfaceSourceWindowsHWND size"] = Unsafe.SizeOf<WGPUSurfaceSourceWindowsHWND>();
          d["WGPUSurfaceSourceWindowsHWND.chain"] = (byte*)&v.Chain - b;
          d["WGPUSurfaceSourceWindowsHWND.hinstance"] = (byte*)&v.Hinstance - b;
          d["WGPUSurfaceSourceWindowsHWND.hwnd"] = (byte*)&v.Hwnd - b;
        }
        { WGPUSurfaceSourceXlibWindow v = default; byte* b = (byte*)&v; d["WGPUSurfaceSourceXlibWindow size"] = Unsafe.SizeOf<WGPUSurfaceSourceXlibWindow>();
          d["WGPUSurfaceSourceXlibWindow.chain"] = (byte*)&v.Chain - b;
          d["WGPUSurfaceSourceXlibWindow.display"] = (byte*)&v.Display - b;
          d["WGPUSurfaceSourceXlibWindow.window"] = (byte*)&v.Window - b;
        }
        { WGPUSurfaceSourceWaylandSurface v = default; byte* b = (byte*)&v; d["WGPUSurfaceSourceWaylandSurface size"] = Unsafe.SizeOf<WGPUSurfaceSourceWaylandSurface>();
          d["WGPUSurfaceSourceWaylandSurface.chain"] = (byte*)&v.Chain - b;
          d["WGPUSurfaceSourceWaylandSurface.display"] = (byte*)&v.Display - b;
          d["WGPUSurfaceSourceWaylandSurface.surface"] = (byte*)&v.Surface - b;
        }
        { WGPUSurfaceCapabilities v = default; byte* b = (byte*)&v; d["WGPUSurfaceCapabilities size"] = Unsafe.SizeOf<WGPUSurfaceCapabilities>();
          d["WGPUSurfaceCapabilities.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUSurfaceCapabilities.usages"] = (byte*)&v.Usages - b;
          d["WGPUSurfaceCapabilities.formatCount"] = (byte*)&v.FormatCount - b;
          d["WGPUSurfaceCapabilities.formats"] = (byte*)&v.Formats - b;
          d["WGPUSurfaceCapabilities.presentModeCount"] = (byte*)&v.PresentModeCount - b;
          d["WGPUSurfaceCapabilities.presentModes"] = (byte*)&v.PresentModes - b;
          d["WGPUSurfaceCapabilities.alphaModeCount"] = (byte*)&v.AlphaModeCount - b;
          d["WGPUSurfaceCapabilities.alphaModes"] = (byte*)&v.AlphaModes - b;
        }
        { WGPUSurfaceConfiguration v = default; byte* b = (byte*)&v; d["WGPUSurfaceConfiguration size"] = Unsafe.SizeOf<WGPUSurfaceConfiguration>();
          d["WGPUSurfaceConfiguration.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUSurfaceConfiguration.device"] = (byte*)&v.Device - b;
          d["WGPUSurfaceConfiguration.format"] = (byte*)&v.Format - b;
          d["WGPUSurfaceConfiguration.usage"] = (byte*)&v.Usage - b;
          d["WGPUSurfaceConfiguration.width"] = (byte*)&v.Width - b;
          d["WGPUSurfaceConfiguration.height"] = (byte*)&v.Height - b;
          d["WGPUSurfaceConfiguration.viewFormatCount"] = (byte*)&v.ViewFormatCount - b;
          d["WGPUSurfaceConfiguration.viewFormats"] = (byte*)&v.ViewFormats - b;
          d["WGPUSurfaceConfiguration.alphaMode"] = (byte*)&v.AlphaMode - b;
          d["WGPUSurfaceConfiguration.presentMode"] = (byte*)&v.PresentMode - b;
        }
        { WGPUSurfaceConfigurationExtras v = default; byte* b = (byte*)&v; d["WGPUSurfaceConfigurationExtras size"] = Unsafe.SizeOf<WGPUSurfaceConfigurationExtras>();
          d["WGPUSurfaceConfigurationExtras.chain"] = (byte*)&v.Chain - b;
          d["WGPUSurfaceConfigurationExtras.desiredMaximumFrameLatency"] = (byte*)&v.DesiredMaximumFrameLatency - b;
        }
        { WGPUSurfaceTexture v = default; byte* b = (byte*)&v; d["WGPUSurfaceTexture size"] = Unsafe.SizeOf<WGPUSurfaceTexture>();
          d["WGPUSurfaceTexture.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUSurfaceTexture.texture"] = (byte*)&v.Texture - b;
          d["WGPUSurfaceTexture.status"] = (byte*)&v.Status - b;
        }
        { WGPUBufferDescriptor v = default; byte* b = (byte*)&v; d["WGPUBufferDescriptor size"] = Unsafe.SizeOf<WGPUBufferDescriptor>();
          d["WGPUBufferDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBufferDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUBufferDescriptor.usage"] = (byte*)&v.Usage - b;
          d["WGPUBufferDescriptor.size"] = (byte*)&v.Size - b;
          d["WGPUBufferDescriptor.mappedAtCreation"] = (byte*)&v.MappedAtCreation - b;
        }
        { WGPUExtent3D v = default; byte* b = (byte*)&v; d["WGPUExtent3D size"] = Unsafe.SizeOf<WGPUExtent3D>();
          d["WGPUExtent3D.width"] = (byte*)&v.Width - b;
          d["WGPUExtent3D.height"] = (byte*)&v.Height - b;
          d["WGPUExtent3D.depthOrArrayLayers"] = (byte*)&v.DepthOrArrayLayers - b;
        }
        { WGPUOrigin3D v = default; byte* b = (byte*)&v; d["WGPUOrigin3D size"] = Unsafe.SizeOf<WGPUOrigin3D>();
          d["WGPUOrigin3D.x"] = (byte*)&v.X - b;
          d["WGPUOrigin3D.y"] = (byte*)&v.Y - b;
          d["WGPUOrigin3D.z"] = (byte*)&v.Z - b;
        }
        { WGPUTextureDescriptor v = default; byte* b = (byte*)&v; d["WGPUTextureDescriptor size"] = Unsafe.SizeOf<WGPUTextureDescriptor>();
          d["WGPUTextureDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUTextureDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUTextureDescriptor.usage"] = (byte*)&v.Usage - b;
          d["WGPUTextureDescriptor.dimension"] = (byte*)&v.Dimension - b;
          d["WGPUTextureDescriptor.size"] = (byte*)&v.Size - b;
          d["WGPUTextureDescriptor.format"] = (byte*)&v.Format - b;
          d["WGPUTextureDescriptor.mipLevelCount"] = (byte*)&v.MipLevelCount - b;
          d["WGPUTextureDescriptor.sampleCount"] = (byte*)&v.SampleCount - b;
          d["WGPUTextureDescriptor.viewFormatCount"] = (byte*)&v.ViewFormatCount - b;
          d["WGPUTextureDescriptor.viewFormats"] = (byte*)&v.ViewFormats - b;
        }
        { WGPUTextureViewDescriptor v = default; byte* b = (byte*)&v; d["WGPUTextureViewDescriptor size"] = Unsafe.SizeOf<WGPUTextureViewDescriptor>();
          d["WGPUTextureViewDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUTextureViewDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUTextureViewDescriptor.format"] = (byte*)&v.Format - b;
          d["WGPUTextureViewDescriptor.dimension"] = (byte*)&v.Dimension - b;
          d["WGPUTextureViewDescriptor.baseMipLevel"] = (byte*)&v.BaseMipLevel - b;
          d["WGPUTextureViewDescriptor.mipLevelCount"] = (byte*)&v.MipLevelCount - b;
          d["WGPUTextureViewDescriptor.baseArrayLayer"] = (byte*)&v.BaseArrayLayer - b;
          d["WGPUTextureViewDescriptor.arrayLayerCount"] = (byte*)&v.ArrayLayerCount - b;
          d["WGPUTextureViewDescriptor.aspect"] = (byte*)&v.Aspect - b;
          d["WGPUTextureViewDescriptor.usage"] = (byte*)&v.Usage - b;
        }
        { WGPUSamplerDescriptor v = default; byte* b = (byte*)&v; d["WGPUSamplerDescriptor size"] = Unsafe.SizeOf<WGPUSamplerDescriptor>();
          d["WGPUSamplerDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUSamplerDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUSamplerDescriptor.addressModeU"] = (byte*)&v.AddressModeU - b;
          d["WGPUSamplerDescriptor.addressModeV"] = (byte*)&v.AddressModeV - b;
          d["WGPUSamplerDescriptor.addressModeW"] = (byte*)&v.AddressModeW - b;
          d["WGPUSamplerDescriptor.magFilter"] = (byte*)&v.MagFilter - b;
          d["WGPUSamplerDescriptor.minFilter"] = (byte*)&v.MinFilter - b;
          d["WGPUSamplerDescriptor.mipmapFilter"] = (byte*)&v.MipmapFilter - b;
          d["WGPUSamplerDescriptor.lodMinClamp"] = (byte*)&v.LodMinClamp - b;
          d["WGPUSamplerDescriptor.lodMaxClamp"] = (byte*)&v.LodMaxClamp - b;
          d["WGPUSamplerDescriptor.compare"] = (byte*)&v.Compare - b;
          d["WGPUSamplerDescriptor.maxAnisotropy"] = (byte*)&v.MaxAnisotropy - b;
        }
        { WGPUShaderModuleDescriptor v = default; byte* b = (byte*)&v; d["WGPUShaderModuleDescriptor size"] = Unsafe.SizeOf<WGPUShaderModuleDescriptor>();
          d["WGPUShaderModuleDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUShaderModuleDescriptor.label"] = (byte*)&v.Label - b;
        }
        { WGPUShaderSourceWGSL v = default; byte* b = (byte*)&v; d["WGPUShaderSourceWGSL size"] = Unsafe.SizeOf<WGPUShaderSourceWGSL>();
          d["WGPUShaderSourceWGSL.chain"] = (byte*)&v.Chain - b;
          d["WGPUShaderSourceWGSL.code"] = (byte*)&v.Code - b;
        }
        { WGPUBufferBindingLayout v = default; byte* b = (byte*)&v; d["WGPUBufferBindingLayout size"] = Unsafe.SizeOf<WGPUBufferBindingLayout>();
          d["WGPUBufferBindingLayout.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBufferBindingLayout.type"] = (byte*)&v.Type - b;
          d["WGPUBufferBindingLayout.hasDynamicOffset"] = (byte*)&v.HasDynamicOffset - b;
          d["WGPUBufferBindingLayout.minBindingSize"] = (byte*)&v.MinBindingSize - b;
        }
        { WGPUSamplerBindingLayout v = default; byte* b = (byte*)&v; d["WGPUSamplerBindingLayout size"] = Unsafe.SizeOf<WGPUSamplerBindingLayout>();
          d["WGPUSamplerBindingLayout.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUSamplerBindingLayout.type"] = (byte*)&v.Type - b;
        }
        { WGPUTextureBindingLayout v = default; byte* b = (byte*)&v; d["WGPUTextureBindingLayout size"] = Unsafe.SizeOf<WGPUTextureBindingLayout>();
          d["WGPUTextureBindingLayout.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUTextureBindingLayout.sampleType"] = (byte*)&v.SampleType - b;
          d["WGPUTextureBindingLayout.viewDimension"] = (byte*)&v.ViewDimension - b;
          d["WGPUTextureBindingLayout.multisampled"] = (byte*)&v.Multisampled - b;
        }
        { WGPUStorageTextureBindingLayout v = default; byte* b = (byte*)&v; d["WGPUStorageTextureBindingLayout size"] = Unsafe.SizeOf<WGPUStorageTextureBindingLayout>();
          d["WGPUStorageTextureBindingLayout.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUStorageTextureBindingLayout.access"] = (byte*)&v.Access - b;
          d["WGPUStorageTextureBindingLayout.format"] = (byte*)&v.Format - b;
          d["WGPUStorageTextureBindingLayout.viewDimension"] = (byte*)&v.ViewDimension - b;
        }
        { WGPUBindGroupLayoutEntry v = default; byte* b = (byte*)&v; d["WGPUBindGroupLayoutEntry size"] = Unsafe.SizeOf<WGPUBindGroupLayoutEntry>();
          d["WGPUBindGroupLayoutEntry.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBindGroupLayoutEntry.binding"] = (byte*)&v.Binding - b;
          d["WGPUBindGroupLayoutEntry.visibility"] = (byte*)&v.Visibility - b;
          d["WGPUBindGroupLayoutEntry.bindingArraySize"] = (byte*)&v.BindingArraySize - b;
          d["WGPUBindGroupLayoutEntry.buffer"] = (byte*)&v.Buffer - b;
          d["WGPUBindGroupLayoutEntry.sampler"] = (byte*)&v.Sampler - b;
          d["WGPUBindGroupLayoutEntry.texture"] = (byte*)&v.Texture - b;
          d["WGPUBindGroupLayoutEntry.storageTexture"] = (byte*)&v.StorageTexture - b;
        }
        { WGPUBindGroupLayoutDescriptor v = default; byte* b = (byte*)&v; d["WGPUBindGroupLayoutDescriptor size"] = Unsafe.SizeOf<WGPUBindGroupLayoutDescriptor>();
          d["WGPUBindGroupLayoutDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBindGroupLayoutDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUBindGroupLayoutDescriptor.entryCount"] = (byte*)&v.EntryCount - b;
          d["WGPUBindGroupLayoutDescriptor.entries"] = (byte*)&v.Entries - b;
        }
        { WGPUPipelineLayoutDescriptor v = default; byte* b = (byte*)&v; d["WGPUPipelineLayoutDescriptor size"] = Unsafe.SizeOf<WGPUPipelineLayoutDescriptor>();
          d["WGPUPipelineLayoutDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUPipelineLayoutDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUPipelineLayoutDescriptor.bindGroupLayoutCount"] = (byte*)&v.BindGroupLayoutCount - b;
          d["WGPUPipelineLayoutDescriptor.bindGroupLayouts"] = (byte*)&v.BindGroupLayouts - b;
          d["WGPUPipelineLayoutDescriptor.immediateSize"] = (byte*)&v.ImmediateSize - b;
        }
        { WGPUBindGroupEntry v = default; byte* b = (byte*)&v; d["WGPUBindGroupEntry size"] = Unsafe.SizeOf<WGPUBindGroupEntry>();
          d["WGPUBindGroupEntry.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBindGroupEntry.binding"] = (byte*)&v.Binding - b;
          d["WGPUBindGroupEntry.buffer"] = (byte*)&v.Buffer - b;
          d["WGPUBindGroupEntry.offset"] = (byte*)&v.Offset - b;
          d["WGPUBindGroupEntry.size"] = (byte*)&v.Size - b;
          d["WGPUBindGroupEntry.sampler"] = (byte*)&v.Sampler - b;
          d["WGPUBindGroupEntry.textureView"] = (byte*)&v.TextureView - b;
        }
        { WGPUBindGroupDescriptor v = default; byte* b = (byte*)&v; d["WGPUBindGroupDescriptor size"] = Unsafe.SizeOf<WGPUBindGroupDescriptor>();
          d["WGPUBindGroupDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUBindGroupDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUBindGroupDescriptor.layout"] = (byte*)&v.Layout - b;
          d["WGPUBindGroupDescriptor.entryCount"] = (byte*)&v.EntryCount - b;
          d["WGPUBindGroupDescriptor.entries"] = (byte*)&v.Entries - b;
        }
        { WGPUVertexState v = default; byte* b = (byte*)&v; d["WGPUVertexState size"] = Unsafe.SizeOf<WGPUVertexState>();
          d["WGPUVertexState.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUVertexState.module"] = (byte*)&v.Module - b;
          d["WGPUVertexState.entryPoint"] = (byte*)&v.EntryPoint - b;
          d["WGPUVertexState.constantCount"] = (byte*)&v.ConstantCount - b;
          d["WGPUVertexState.constants"] = (byte*)&v.Constants - b;
          d["WGPUVertexState.bufferCount"] = (byte*)&v.BufferCount - b;
          d["WGPUVertexState.buffers"] = (byte*)&v.Buffers - b;
        }
        { WGPUPrimitiveState v = default; byte* b = (byte*)&v; d["WGPUPrimitiveState size"] = Unsafe.SizeOf<WGPUPrimitiveState>();
          d["WGPUPrimitiveState.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUPrimitiveState.topology"] = (byte*)&v.Topology - b;
          d["WGPUPrimitiveState.stripIndexFormat"] = (byte*)&v.StripIndexFormat - b;
          d["WGPUPrimitiveState.frontFace"] = (byte*)&v.FrontFace - b;
          d["WGPUPrimitiveState.cullMode"] = (byte*)&v.CullMode - b;
          d["WGPUPrimitiveState.unclippedDepth"] = (byte*)&v.UnclippedDepth - b;
        }
        { WGPUMultisampleState v = default; byte* b = (byte*)&v; d["WGPUMultisampleState size"] = Unsafe.SizeOf<WGPUMultisampleState>();
          d["WGPUMultisampleState.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUMultisampleState.count"] = (byte*)&v.Count - b;
          d["WGPUMultisampleState.mask"] = (byte*)&v.Mask - b;
          d["WGPUMultisampleState.alphaToCoverageEnabled"] = (byte*)&v.AlphaToCoverageEnabled - b;
        }
        { WGPUBlendComponent v = default; byte* b = (byte*)&v; d["WGPUBlendComponent size"] = Unsafe.SizeOf<WGPUBlendComponent>();
          d["WGPUBlendComponent.operation"] = (byte*)&v.Operation - b;
          d["WGPUBlendComponent.srcFactor"] = (byte*)&v.SrcFactor - b;
          d["WGPUBlendComponent.dstFactor"] = (byte*)&v.DstFactor - b;
        }
        { WGPUBlendState v = default; byte* b = (byte*)&v; d["WGPUBlendState size"] = Unsafe.SizeOf<WGPUBlendState>();
          d["WGPUBlendState.color"] = (byte*)&v.Color - b;
          d["WGPUBlendState.alpha"] = (byte*)&v.Alpha - b;
        }
        { WGPUColorTargetState v = default; byte* b = (byte*)&v; d["WGPUColorTargetState size"] = Unsafe.SizeOf<WGPUColorTargetState>();
          d["WGPUColorTargetState.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUColorTargetState.format"] = (byte*)&v.Format - b;
          d["WGPUColorTargetState.blend"] = (byte*)&v.Blend - b;
          d["WGPUColorTargetState.writeMask"] = (byte*)&v.WriteMask - b;
        }
        { WGPUFragmentState v = default; byte* b = (byte*)&v; d["WGPUFragmentState size"] = Unsafe.SizeOf<WGPUFragmentState>();
          d["WGPUFragmentState.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUFragmentState.module"] = (byte*)&v.Module - b;
          d["WGPUFragmentState.entryPoint"] = (byte*)&v.EntryPoint - b;
          d["WGPUFragmentState.constantCount"] = (byte*)&v.ConstantCount - b;
          d["WGPUFragmentState.constants"] = (byte*)&v.Constants - b;
          d["WGPUFragmentState.targetCount"] = (byte*)&v.TargetCount - b;
          d["WGPUFragmentState.targets"] = (byte*)&v.Targets - b;
        }
        { WGPURenderPipelineDescriptor v = default; byte* b = (byte*)&v; d["WGPURenderPipelineDescriptor size"] = Unsafe.SizeOf<WGPURenderPipelineDescriptor>();
          d["WGPURenderPipelineDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPURenderPipelineDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPURenderPipelineDescriptor.layout"] = (byte*)&v.Layout - b;
          d["WGPURenderPipelineDescriptor.vertex"] = (byte*)&v.Vertex - b;
          d["WGPURenderPipelineDescriptor.primitive"] = (byte*)&v.Primitive - b;
          d["WGPURenderPipelineDescriptor.depthStencil"] = (byte*)&v.DepthStencil - b;
          d["WGPURenderPipelineDescriptor.multisample"] = (byte*)&v.Multisample - b;
          d["WGPURenderPipelineDescriptor.fragment"] = (byte*)&v.Fragment - b;
        }
        { WGPUCommandEncoderDescriptor v = default; byte* b = (byte*)&v; d["WGPUCommandEncoderDescriptor size"] = Unsafe.SizeOf<WGPUCommandEncoderDescriptor>();
          d["WGPUCommandEncoderDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUCommandEncoderDescriptor.label"] = (byte*)&v.Label - b;
        }
        { WGPUCommandBufferDescriptor v = default; byte* b = (byte*)&v; d["WGPUCommandBufferDescriptor size"] = Unsafe.SizeOf<WGPUCommandBufferDescriptor>();
          d["WGPUCommandBufferDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUCommandBufferDescriptor.label"] = (byte*)&v.Label - b;
        }
        { WGPUColor v = default; byte* b = (byte*)&v; d["WGPUColor size"] = Unsafe.SizeOf<WGPUColor>();
          d["WGPUColor.r"] = (byte*)&v.R - b;
          d["WGPUColor.g"] = (byte*)&v.G - b;
          d["WGPUColor.b"] = (byte*)&v.B - b;
          d["WGPUColor.a"] = (byte*)&v.A - b;
        }
        { WGPURenderPassColorAttachment v = default; byte* b = (byte*)&v; d["WGPURenderPassColorAttachment size"] = Unsafe.SizeOf<WGPURenderPassColorAttachment>();
          d["WGPURenderPassColorAttachment.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPURenderPassColorAttachment.view"] = (byte*)&v.View - b;
          d["WGPURenderPassColorAttachment.depthSlice"] = (byte*)&v.DepthSlice - b;
          d["WGPURenderPassColorAttachment.resolveTarget"] = (byte*)&v.ResolveTarget - b;
          d["WGPURenderPassColorAttachment.loadOp"] = (byte*)&v.LoadOp - b;
          d["WGPURenderPassColorAttachment.storeOp"] = (byte*)&v.StoreOp - b;
          d["WGPURenderPassColorAttachment.clearValue"] = (byte*)&v.ClearValue - b;
        }
        { WGPUPassTimestampWrites v = default; byte* b = (byte*)&v; d["WGPUPassTimestampWrites size"] = Unsafe.SizeOf<WGPUPassTimestampWrites>();
          d["WGPUPassTimestampWrites.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUPassTimestampWrites.querySet"] = (byte*)&v.QuerySet - b;
          d["WGPUPassTimestampWrites.beginningOfPassWriteIndex"] = (byte*)&v.BeginningOfPassWriteIndex - b;
          d["WGPUPassTimestampWrites.endOfPassWriteIndex"] = (byte*)&v.EndOfPassWriteIndex - b;
        }
        { WGPUQuerySetDescriptor v = default; byte* b = (byte*)&v; d["WGPUQuerySetDescriptor size"] = Unsafe.SizeOf<WGPUQuerySetDescriptor>();
          d["WGPUQuerySetDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPUQuerySetDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPUQuerySetDescriptor.type"] = (byte*)&v.Type - b;
          d["WGPUQuerySetDescriptor.count"] = (byte*)&v.Count - b;
        }
        { WGPURenderPassDescriptor v = default; byte* b = (byte*)&v; d["WGPURenderPassDescriptor size"] = Unsafe.SizeOf<WGPURenderPassDescriptor>();
          d["WGPURenderPassDescriptor.nextInChain"] = (byte*)&v.NextInChain - b;
          d["WGPURenderPassDescriptor.label"] = (byte*)&v.Label - b;
          d["WGPURenderPassDescriptor.colorAttachmentCount"] = (byte*)&v.ColorAttachmentCount - b;
          d["WGPURenderPassDescriptor.colorAttachments"] = (byte*)&v.ColorAttachments - b;
          d["WGPURenderPassDescriptor.depthStencilAttachment"] = (byte*)&v.DepthStencilAttachment - b;
          d["WGPURenderPassDescriptor.occlusionQuerySet"] = (byte*)&v.OcclusionQuerySet - b;
          d["WGPURenderPassDescriptor.timestampWrites"] = (byte*)&v.TimestampWrites - b;
        }
        { WGPUTexelCopyTextureInfo v = default; byte* b = (byte*)&v; d["WGPUTexelCopyTextureInfo size"] = Unsafe.SizeOf<WGPUTexelCopyTextureInfo>();
          d["WGPUTexelCopyTextureInfo.texture"] = (byte*)&v.Texture - b;
          d["WGPUTexelCopyTextureInfo.mipLevel"] = (byte*)&v.MipLevel - b;
          d["WGPUTexelCopyTextureInfo.origin"] = (byte*)&v.Origin - b;
          d["WGPUTexelCopyTextureInfo.aspect"] = (byte*)&v.Aspect - b;
        }
        { WGPUTexelCopyBufferLayout v = default; byte* b = (byte*)&v; d["WGPUTexelCopyBufferLayout size"] = Unsafe.SizeOf<WGPUTexelCopyBufferLayout>();
          d["WGPUTexelCopyBufferLayout.offset"] = (byte*)&v.Offset - b;
          d["WGPUTexelCopyBufferLayout.bytesPerRow"] = (byte*)&v.BytesPerRow - b;
          d["WGPUTexelCopyBufferLayout.rowsPerImage"] = (byte*)&v.RowsPerImage - b;
        }
        { WGPUTexelCopyBufferInfo v = default; byte* b = (byte*)&v; d["WGPUTexelCopyBufferInfo size"] = Unsafe.SizeOf<WGPUTexelCopyBufferInfo>();
          d["WGPUTexelCopyBufferInfo.layout"] = (byte*)&v.Layout - b;
          d["WGPUTexelCopyBufferInfo.buffer"] = (byte*)&v.Buffer - b;
        }
        { WGPURegistryReport v = default; byte* b = (byte*)&v; d["WGPURegistryReport size"] = Unsafe.SizeOf<WGPURegistryReport>();
          d["WGPURegistryReport.numAllocated"] = (byte*)&v.NumAllocated - b;
          d["WGPURegistryReport.numKeptFromUser"] = (byte*)&v.NumKeptFromUser - b;
          d["WGPURegistryReport.numReleasedFromUser"] = (byte*)&v.NumReleasedFromUser - b;
          d["WGPURegistryReport.elementSize"] = (byte*)&v.ElementSize - b;
        }
        { WGPUHubReport v = default; byte* b = (byte*)&v; d["WGPUHubReport size"] = Unsafe.SizeOf<WGPUHubReport>();
          d["WGPUHubReport.adapters"] = (byte*)&v.Adapters - b;
          d["WGPUHubReport.devices"] = (byte*)&v.Devices - b;
          d["WGPUHubReport.buffers"] = (byte*)&v.Buffers - b;
          d["WGPUHubReport.textures"] = (byte*)&v.Textures - b;
          d["WGPUHubReport.textureViews"] = (byte*)&v.TextureViews - b;
          d["WGPUHubReport.samplers"] = (byte*)&v.Samplers - b;
        }
        { WGPUGlobalReport v = default; byte* b = (byte*)&v; d["WGPUGlobalReport size"] = Unsafe.SizeOf<WGPUGlobalReport>();
          d["WGPUGlobalReport.surfaces"] = (byte*)&v.Surfaces - b;
          d["WGPUGlobalReport.hub"] = (byte*)&v.Hub - b;
        }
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
