// D3D11/DXGI imports for the swap-chain preflight (Rendering/SwapChainPreflight.cs).
using System.Runtime.InteropServices;

namespace Gpx.Platform.Windows.Interop;

// 72 bytes on 64-bit Windows, OutputWindow at offset 48.
[StructLayout(LayoutKind.Sequential)]
internal struct DXGI_SWAP_CHAIN_DESC
{
    // DXGI_MODE_DESC BufferDesc
    public uint Width, Height, RefreshNumerator, RefreshDenominator, Format, ScanlineOrdering, Scaling;
    // DXGI_SAMPLE_DESC SampleDesc
    public uint SampleCount, SampleQuality;
    public uint BufferUsage, BufferCount; public nint OutputWindow; public int Windowed; public uint SwapEffect, Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DXGI_PRESENT_PARAMETERS
{
    public uint DirtyRectsCount;
    public RECT* pDirtyRects;
    public RECT* pScrollRect;
    public POINT* pScrollOffset;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3D11_FEATURE_DATA_D3D11_OPTIONS
{
    public int OutputMergerLogicOp, UAVOnlyRenderingForcedSampleCount, DiscardAPIsSeenByDriver, FlagsForUpdateAndCopySeenByDriver;
    public int ClearView, CopyWithOverlap, ConstantBufferPartialUpdate, ConstantBufferOffsetting;
    public int MapNoOverwriteOnDynamicConstantBuffer, MapNoOverwriteOnDynamicBufferSRV, MultisampleRTVWithForcedSampleCountOne;
    public int SAD4ShaderInstructions, ExtendedDoublesShaderInstructions, ExtendedResourceSharing;
}

internal static unsafe partial class D3D11
{
    [LibraryImport("d3d11.dll")] public static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driverType, nint software, uint flags, int* featureLevels, uint featureLevelCount, uint sdkVersion, DXGI_SWAP_CHAIN_DESC* swapChainDesc, nint* swapChain, nint* device, int* featureLevel, nint* immediateContext);
}
