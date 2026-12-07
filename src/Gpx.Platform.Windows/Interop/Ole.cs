// OLE drag & drop declarations (IDropTarget callbacks, IDataObject CF_HDROP, WM_DROPFILES fallback).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct POINTL { public int x, y; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct FORMATETC { public ushort cfFormat; public void* ptd; public uint dwAspect; public int lindex; public uint tymed; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct STGMEDIUM { public uint tymed; public nint u; public Unk* pUnkForRelease; }

[StructLayout(LayoutKind.Sequential)]
internal struct DROPFILES { public uint pFiles; public POINT pt; public int fNC, fWide; }

[SupportedOSPlatform("windows")]
internal static unsafe partial class Ole
{
    public const ushort CF_HDROP = 15;
    public const uint DVASPECT_CONTENT = 1, TYMED_HGLOBAL = 1;
    public const uint DROPEFFECT_NONE = 0, DROPEFFECT_COPY = 1;
    public const int RPC_E_CHANGED_MODE = unchecked((int)0x80010106);
    /// <summary>BHID_DataObject (shobjidl.h): IShellItem::BindToHandler → the item's IDataObject (tests).</summary>
    public static readonly Guid BHID_DataObject = new("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4");

    [LibraryImport("ole32.dll")] public static partial int OleInitialize(void* reserved);
    [LibraryImport("ole32.dll")] public static partial void OleUninitialize();
    [LibraryImport("ole32.dll")] public static partial int RegisterDragDrop(nint hwnd, Unk* target);
    [LibraryImport("ole32.dll")] public static partial int RevokeDragDrop(nint hwnd);
    [LibraryImport("ole32.dll")] public static partial void ReleaseStgMedium(STGMEDIUM* medium);
    [LibraryImport("shell32.dll")] public static partial uint DragQueryFileW(nint hdrop, uint index, char* file, uint cch);
    [LibraryImport("shell32.dll")] public static partial int DragQueryPoint(nint hdrop, POINT* pt);
    [LibraryImport("shell32.dll")] public static partial void DragFinish(nint hdrop);
    [LibraryImport("shell32.dll")] public static partial void DragAcceptFiles(nint hwnd, int accept);

    public static readonly Guid CLSID_DragDropHelper = new("4657278a-411b-11d2-839a-00c04fd918d0");

    static void** V(void* p) => *(void***)p;
    // IDropTargetHelper: lets the shell draw the drag image over our window (Explorer's thumbnail + "Copy" badge)
    public static int HelperDragEnter(Unk* h, nint hwnd, Unk* data, POINT* pt, uint effect)
        => ((delegate* unmanaged[Stdcall]<Unk*, nint, Unk*, POINT*, uint, int>)V(h)[Vt.IDropTargetHelper.DragEnter])(h, hwnd, data, pt, effect);
    public static int HelperDragLeave(Unk* h) => ((delegate* unmanaged[Stdcall]<Unk*, int>)V(h)[Vt.IDropTargetHelper.DragLeave])(h);
    public static int HelperDragOver(Unk* h, POINT* pt, uint effect)
        => ((delegate* unmanaged[Stdcall]<Unk*, POINT*, uint, int>)V(h)[Vt.IDropTargetHelper.DragOver])(h, pt, effect);
    public static int HelperDrop(Unk* h, Unk* data, POINT* pt, uint effect)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, POINT*, uint, int>)V(h)[Vt.IDropTargetHelper.Drop])(h, data, pt, effect);
    public static int GetData(Unk* obj, FORMATETC* format, STGMEDIUM* medium)
        => ((delegate* unmanaged[Stdcall]<Unk*, FORMATETC*, STGMEDIUM*, int>)V(obj)[Vt.IDataObject.GetData])(obj, format, medium);
    public static int BindToHandler(Unk* item, void* bindCtx, Guid* bhid, Guid* riid, void** result)
        => ((delegate* unmanaged[Stdcall]<Unk*, void*, Guid*, Guid*, void**, int>)V(item)[Vt.IShellItem.BindToHandler])(item, bindCtx, bhid, riid, result);

    /// <summary>The paths in an HDROP (CF_HDROP / WM_DROPFILES).</summary>
    public static List<string> Paths(nint hdrop)
    {
        uint n = DragQueryFileW(hdrop, 0xFFFFFFFF, null, 0);
        var list = new List<string>((int)n);
        for (uint i = 0; i < n; i++)
        {
            uint len = DragQueryFileW(hdrop, i, null, 0);
            var buf = new char[len + 1];
            fixed (char* b = buf) if (DragQueryFileW(hdrop, i, b, len + 1) > 0) list.Add(new string(b, 0, (int)len));
        }
        return list;
    }

    /// <summary>File paths a data object carries as CF_HDROP; null when it carries none (text, images, virtual items).</summary>
    public static List<string>? FilePaths(Unk* data)
    {
        if (data == null) return null;
        var fmt = new FORMATETC { cfFormat = CF_HDROP, dwAspect = DVASPECT_CONTENT, lindex = -1, tymed = TYMED_HGLOBAL };
        STGMEDIUM m = default;
        if (GetData(data, &fmt, &m) < 0) return null;
        try
        {
            var hdrop = m.u;
            var locked = Kernel32.GlobalLock(hdrop);
            try { return locked == null ? null : Paths(hdrop); }
            finally { if (locked != null) Kernel32.GlobalUnlock(hdrop); }
        }
        finally { ReleaseStgMedium(&m); }
    }
}
