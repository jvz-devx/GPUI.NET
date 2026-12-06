// A minimal IDWriteTextRenderer COM object built by hand (vtable of [UnmanagedCallersOnly] functions in native memory), so
// IDWriteTextLayout.Draw hands us its shaped, fallback-resolved, bidi-ordered glyph runs. No ComWrappers, no reflection:
// AOT-safe. The object is a process-wide singleton with a static lifetime (AddRef/Release are no-ops by design).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;

namespace Gpx.Platform.Windows.Text;

/// <summary>Receives glyph runs from IDWriteTextLayout.Draw (the drawing context is a GCHandle to this object).</summary>
internal interface IGlyphRunSink
{
    unsafe void OnGlyphRun(float baselineX, float baselineY, DWRITE_GLYPH_RUN* run, DWRITE_GLYPH_RUN_DESCRIPTION* desc);
}

[SupportedOSPlatform("windows")]
internal static unsafe class TextRendererShim
{
    const int E_NOINTERFACE = unchecked((int)0x80004002), E_FAIL = unchecked((int)0x80004005), E_POINTER = unchecked((int)0x80004003);
    static Unk* s_instance;
    static readonly object s_lock = new();

    /// <summary>The singleton IDWriteTextRenderer*.</summary>
    public static Unk* Instance
    {
        get
        {
            lock (s_lock)
            {
                if (s_instance != null) return s_instance;
                var vtbl = (void**)NativeMemory.AllocZeroed(10, (nuint)sizeof(void*));
                vtbl[0] = (delegate* unmanaged<Unk*, Guid*, void**, int>)&QueryInterface;
                vtbl[1] = (delegate* unmanaged<Unk*, uint>)&AddRef;
                vtbl[2] = (delegate* unmanaged<Unk*, uint>)&Release;
                vtbl[Vt.IDWritePixelSnapping.IsPixelSnappingDisabled] = (delegate* unmanaged<Unk*, void*, int*, int>)&IsPixelSnappingDisabled;
                vtbl[Vt.IDWritePixelSnapping.GetCurrentTransform] = (delegate* unmanaged<Unk*, void*, DWRITE_MATRIX*, int>)&GetCurrentTransform;
                vtbl[Vt.IDWritePixelSnapping.GetPixelsPerDip] = (delegate* unmanaged<Unk*, void*, float*, int>)&GetPixelsPerDip;
                vtbl[Vt.IDWriteTextRenderer.DrawGlyphRun] = (delegate* unmanaged<Unk*, void*, float, float, uint, DWRITE_GLYPH_RUN*, DWRITE_GLYPH_RUN_DESCRIPTION*, Unk*, int>)&DrawGlyphRun;
                vtbl[Vt.IDWriteTextRenderer.DrawUnderline] = (delegate* unmanaged<Unk*, void*, float, float, void*, Unk*, int>)&DrawDecoration;
                vtbl[Vt.IDWriteTextRenderer.DrawStrikethrough] = (delegate* unmanaged<Unk*, void*, float, float, void*, Unk*, int>)&DrawDecoration;
                vtbl[Vt.IDWriteTextRenderer.DrawInlineObject] = (delegate* unmanaged<Unk*, void*, float, float, Unk*, int, int, Unk*, int>)&DrawInlineObject;
                var obj = (Unk*)NativeMemory.AllocZeroed((nuint)sizeof(Unk));
                obj->Vtbl = (nint)vtbl;
                s_instance = obj;
                return obj;
            }
        }
    }

    // DirectWrite passes valid pointers; the checks below only keep a misbehaving caller from faulting inside an
    // [UnmanagedCallersOnly] method (no pointer is ever written from a catch handler: see Accessibility/UiaCom.cs).
    [UnmanagedCallersOnly]
    static int QueryInterface(Unk* self, Guid* iid, void** ppv)
    {
        if (ppv == null) return E_POINTER;
        if (iid == null) { *ppv = null; return E_POINTER; }
        if (*iid == Iid.IID_IUnknown || *iid == Iid.IID_IDWritePixelSnapping || *iid == Iid.IID_IDWriteTextRenderer) { *ppv = self; return 0; }
        *ppv = null;
        return E_NOINTERFACE;
    }

    [UnmanagedCallersOnly] static uint AddRef(Unk* self) => 1;
    [UnmanagedCallersOnly] static uint Release(Unk* self) => 1;

    [UnmanagedCallersOnly]
    static int IsPixelSnappingDisabled(Unk* self, void* ctx, int* disabled) { if (disabled == null) return E_POINTER; *disabled = 1; return 0; }

    [UnmanagedCallersOnly]
    static int GetCurrentTransform(Unk* self, void* ctx, DWRITE_MATRIX* m) { if (m == null) return E_POINTER; *m = new DWRITE_MATRIX { m11 = 1, m22 = 1 }; return 0; }

    [UnmanagedCallersOnly]
    static int GetPixelsPerDip(Unk* self, void* ctx, float* ppd) { if (ppd == null) return E_POINTER; *ppd = 1; return 0; }

    [UnmanagedCallersOnly]
    static int DrawGlyphRun(Unk* self, void* ctx, float x, float y, uint measuringMode, DWRITE_GLYPH_RUN* run, DWRITE_GLYPH_RUN_DESCRIPTION* desc, Unk* effect)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)ctx).Target is IGlyphRunSink sink) sink.OnGlyphRun(x, y, run, desc);
            return 0;
        }
        catch { return E_FAIL; } // the sink records the exception; never let it cross into DirectWrite
    }

    [UnmanagedCallersOnly] static int DrawDecoration(Unk* self, void* ctx, float x, float y, void* decoration, Unk* effect) => 0;
    [UnmanagedCallersOnly] static int DrawInlineObject(Unk* self, void* ctx, float x, float y, Unk* obj, int sideways, int rtl, Unk* effect) => 0;
}
