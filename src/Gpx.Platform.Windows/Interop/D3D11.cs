// D3D11/DXGI imports for the swap-chain preflight (lane W2, Rendering/SwapChainPreflight.cs). Checked by scripts/windows/abi-check
// (struct size against Windows.Win32.winmd, LibraryImport parameter count).
using System.Runtime.InteropServices;

namespace Gpx.Platform.Windows.Interop;

/// <summary>DXGI_SWAP_CHAIN_DESC (dxgi.h): 72 bytes on 64-bit Windows, OutputWindow at offset 48.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DXGI_SWAP_CHAIN_DESC
{
    // DXGI_MODE_DESC BufferDesc
    public uint Width, Height, RefreshNumerator, RefreshDenominator, Format, ScanlineOrdering, Scaling;
    // DXGI_SAMPLE_DESC SampleDesc
    public uint SampleCount, SampleQuality;
    public uint BufferUsage, BufferCount;
    public nint OutputWindow;
    public int Windowed;
    public uint SwapEffect, Flags;
}

internal static unsafe partial class D3D11
{
    [LibraryImport("d3d11.dll")] public static partial int D3D11CreateDeviceAndSwapChain(nint adapter, int driverType, nint software, uint flags, int* featureLevels, uint featureLevelCount, uint sdkVersion, DXGI_SWAP_CHAIN_DESC* swapChainDesc, nint* swapChain, nint* device, int* featureLevel, nint* immediateContext);
}
