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

internal static unsafe partial class D3D11
{
    [LibraryImport("d3d11.dll")] public static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driverType, nint software, uint flags, int* featureLevels, uint featureLevelCount, uint sdkVersion, DXGI_SWAP_CHAIN_DESC* swapChainDesc, nint* swapChain, nint* device, int* featureLevel, nint* immediateContext);
}
