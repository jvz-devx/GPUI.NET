# Offline step 2. Run on Windows after d3d11-shaders.sh. The result is a packed
# resource in PrimitiveKind order, followed by the path coverage shader pair.
param([Parameter(Mandatory)][string]$InputDir, [Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class GpxShaderCompiler {
    [DllImport("d3dcompiler_47.dll", ExactSpelling=true)]
    static extern int D3DCompile(byte[] source, UIntPtr length, string name, IntPtr defines, IntPtr include,
        string entry, string profile, uint flags, uint flags2, out IntPtr code, out IntPtr diagnostics);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobPointer(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate UIntPtr BlobSize(IntPtr self);
    static byte[] Bytes(IntPtr blob) {
        IntPtr table = Marshal.ReadIntPtr(blob);
        var addr = (BlobPointer)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 3 * IntPtr.Size), typeof(BlobPointer));
        var size = (BlobSize)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, 4 * IntPtr.Size), typeof(BlobSize));
        byte[] bytes = new byte[checked((int)size(blob).ToUInt64())];
        Marshal.Copy(addr(blob), bytes, 0, bytes.Length);
        return bytes;
    }
    public static byte[] Compile(byte[] source, string profile) {
        IntPtr code, diagnostic;
        int hr = D3DCompile(source, (UIntPtr)source.Length, null, IntPtr.Zero, IntPtr.Zero,
            "main", profile, 0, 0, out code, out diagnostic);
        try {
            if (hr < 0) throw new Exception(diagnostic == IntPtr.Zero ? "D3DCompile failed" :
                System.Text.Encoding.UTF8.GetString(Bytes(diagnostic)));
            return Bytes(code);
        } finally {
            if (code != IntPtr.Zero) Marshal.Release(code);
            if (diagnostic != IntPtr.Zero) Marshal.Release(diagnostic);
        }
    }
}
'@
$inputPath = (Resolve-Path $InputDir).Path
$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)
try {
    $sha = [Security.Cryptography.SHA256]::Create()
    $writer.Write($sha.ComputeHash([IO.File]::ReadAllBytes((Join-Path $inputPath 'gpx.wgsl'))))
    foreach ($kind in 'shadow','quad','underline','mono','poly','surface','path','inset_shadow','path_cov') {
        foreach ($stage in 'vs','fs') {
            $source = [IO.File]::ReadAllBytes((Join-Path $inputPath "${stage}_$kind.hlsl"))
            $target = if ($stage -eq 'vs') { 'vs_5_0' } else { 'ps_5_0' }
            $code = [GpxShaderCompiler]::Compile($source, $target)
            $writer.Write([int]$code.Length)
            $writer.Write([byte[]]$code)
        }
    }
    [IO.File]::WriteAllBytes($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputFile), $stream.ToArray())
} finally {
    $writer.Dispose()
    $stream.Dispose()
}
