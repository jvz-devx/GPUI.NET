// AOT-safe COM plumbing: raw vtable calls through unmanaged function pointers. No ComWrappers/RCWs are needed because the
// backend consumes Microsoft COM objects (DirectWrite, shell dialogs, OLE) and implements a few callback interfaces (IDWriteTextRenderer,
// IDropTarget, the UI Automation providers) whose vtables are built by hand from [UnmanagedCallersOnly] methods.
// Vtable slot numbers live in Vtbl.cs and are checked against Microsoft's Win32 metadata by scripts/windows/abi-check.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Gpx.Platform.Windows.Interop;

/// <summary>A failed Windows API call (HRESULT or Win32 error).</summary>
internal sealed class WindowsApiException(string operation, int hresult)
    : Exception($"{operation} failed: HRESULT 0x{hresult:X8}")
{
    /// <summary>Name of the API call that failed, e.g. "CreateWindowExW".</summary>
    public string Operation { get; } = operation;
    /// <summary>The HRESULT, or for plain Win32 calls the GetLastError code (e.g. 1410 ERROR_CLASS_ALREADY_EXISTS).</summary>
    public int HResult32 { get; } = hresult;
}

internal static unsafe class Com
{
    public static void** V(void* p) => *(void***)p;

    public static void Hr(int hr, string op) { if (hr < 0) throw new WindowsApiException(op, hr); }

    public static uint AddRef(void* p) => p == null ? 0 : ((delegate* unmanaged[Stdcall]<void*, uint>)V(p)[1])(p);

    public static uint Release(void* p) => p == null ? 0 : ((delegate* unmanaged[Stdcall]<void*, uint>)V(p)[2])(p);

    public static int QueryInterface(void* p, in Guid iid, void** result)
    {
        fixed (Guid* g = &iid) return ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)V(p)[0])(p, g, result);
    }

    /// <summary>Releases *pp and sets it to null.</summary>
    public static void Clear<T>(ref T* p) where T : unmanaged
    {
        if (p != null) { Release(p); p = null; }
    }
}

/// <summary>Opaque COM interface pointee; all interface pointers are typed as Unk* to keep signatures readable.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Unk { public nint Vtbl; }
