// OLE drop target for one window (GPUI gpui_windows window.rs WindowsDragDropHandler: IDropTarget registered with
// RegisterDragDrop, CF_HDROP paths → FileDropEvent Entered/Pending/Submit/Exited). Own implementation: a hand-built COM object
// (native-memory vtable of [UnmanagedCallersOnly] functions, AOT-safe) that forwards to the WindowsWindow.
//   object = [vtable][GCHandle → WindowsWindow][reference count]
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Input;

[SupportedOSPlatform("windows")]
internal static unsafe class DropTarget
{
    const int HandleSlot = 1, RefSlot = 2;
    const int S_OK = 0, E_NOINTERFACE = unchecked((int)0x80004002), E_UNEXPECTED = unchecked((int)0x8000FFFF);
    static readonly void** s_vtbl = Build();

    /// <summary>New drop target for the window, reference count 1 (the window's).</summary>
    public static Unk* Create(WindowsWindow w)
    {
        var o = (nint*)NativeMemory.AllocZeroed(3, (nuint)sizeof(nint));
        o[0] = (nint)s_vtbl;
        o[HandleSlot] = GCHandle.ToIntPtr(GCHandle.Alloc(w));
        o[RefSlot] = 1;
        return (Unk*)o;
    }

    static void** Build()
    {
        var vtbl = (void**)NativeMemory.AllocZeroed(7, (nuint)sizeof(void*));
        vtbl[0] = (delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterface;
        vtbl[1] = (delegate* unmanaged<void*, uint>)&AddRef;
        vtbl[2] = (delegate* unmanaged<void*, uint>)&Release;
        vtbl[Vt.IDropTarget.DragEnter] = (delegate* unmanaged<void*, Unk*, uint, POINTL, uint*, int>)&DragEnter;
        vtbl[Vt.IDropTarget.DragOver] = (delegate* unmanaged<void*, uint, POINTL, uint*, int>)&DragOver;
        vtbl[Vt.IDropTarget.DragLeave] = (delegate* unmanaged<void*, int>)&DragLeave;
        vtbl[Vt.IDropTarget.Drop] = (delegate* unmanaged<void*, Unk*, uint, POINTL, uint*, int>)&Drop;
        return vtbl;
    }

    static WindowsWindow? Window(void* self)
    {
        var h = ((nint*)self)[HandleSlot];
        return h == 0 ? null : GCHandle.FromIntPtr(h).Target as WindowsWindow;
    }

    // Every entry point catches its own exceptions (a managed exception leaving an [UnmanagedCallersOnly] method kills the process),
    // and like the UIA guards (Accessibility/UiaCom.cs) never writes through a pointer from a catch handler: an out-pointer is reset
    // after a fault only when an earlier write through it succeeded (lane W3).
    const int E_POINTER = unchecked((int)0x80004003), E_INVALIDARG = unchecked((int)0x80070057);

    [UnmanagedCallersOnly]
    static int QueryInterface(void* self, Guid* iid, void** result)
    {
        bool writable = false;
        try
        {
            if (result == null) return E_POINTER;
            *result = null;
            writable = true;
            if (self == null || iid == null) return E_INVALIDARG;
            if (*iid == Iid.IID_IUnknown || *iid == Iid.IID_IDropTarget) { Interlocked.Increment(ref *(long*)((nint*)self + RefSlot)); *result = self; return S_OK; }
            return E_NOINTERFACE;
        }
        catch (Exception) { }
        if (writable) try { *result = null; } catch (Exception) { }
        return E_UNEXPECTED;
    }

    [UnmanagedCallersOnly]
    static uint AddRef(void* self)
    {
        try { return self == null ? 0 : (uint)Interlocked.Increment(ref *(long*)((nint*)self + RefSlot)); }
        catch (Exception) { return 0; }
    }

    [UnmanagedCallersOnly]
    static uint Release(void* self)
    {
        try
        {
            if (self == null) return 0;
            var o = (nint*)self;
            long n = Interlocked.Decrement(ref *(long*)(o + RefSlot));
            if (n == 0)
            {
                var h = o[HandleSlot];
                o[HandleSlot] = 0;
                if (h != 0) GCHandle.FromIntPtr(h).Free();
                NativeMemory.Free(o);
            }
            return (uint)Math.Max(n, 0);
        }
        catch (Exception) { return 0; }
    }

    /// <summary>Runs one IDropTarget call: effect starts as DROPEFFECT_NONE, gets the body's answer on success, and goes back to
    /// DROPEFFECT_NONE after an exception only if it was writable (never written from the catch handler).</summary>
    internal static int Guard(void* self, uint* effect, Func<WindowsWindow?, uint> body)
    {
        bool writable = false;
        try
        {
            if (effect != null) { *effect = Ole.DROPEFFECT_NONE; writable = true; }
            uint e = body(self == null ? null : Window(self));
            if (effect != null) *effect = e;
            return S_OK;
        }
        catch (Exception) { }
        if (writable) try { *effect = Ole.DROPEFFECT_NONE; } catch (Exception) { }
        return E_UNEXPECTED;
    }

    [UnmanagedCallersOnly]
    static int DragEnter(void* self, Unk* data, uint keys, POINTL pt, uint* effect) =>
        Guard(self, effect, w => w is null ? Ole.DROPEFFECT_NONE : w.OsDragEnter(data, Ole.FilePaths(data), pt.x, pt.y));

    [UnmanagedCallersOnly]
    static int DragOver(void* self, uint keys, POINTL pt, uint* effect) =>
        Guard(self, effect, w => w?.OsDragOver(pt.x, pt.y) ?? Ole.DROPEFFECT_NONE);

    [UnmanagedCallersOnly]
    static int DragLeave(void* self) => Guard(self, null, w => { w?.OsDragLeave(); return 0; });

    [UnmanagedCallersOnly]
    static int Drop(void* self, Unk* data, uint keys, POINTL pt, uint* effect) =>
        Guard(self, effect, w => w?.OsDrop(data, pt.x, pt.y) ?? Ole.DROPEFFECT_NONE);
}
