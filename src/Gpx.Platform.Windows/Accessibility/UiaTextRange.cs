// UI Automation TextPattern for TextInput nodes (Narrator: caret, selection, character/word/line reading). The accessibility tree
// carries a text field's value but no selection, so WindowsAccessibility snapshots the focused field's text and selection from the
// window's IPlatformInputHandler on the UI thread after every frame (RefreshText); providers read that snapshot from any thread.
// Ranges are hand-built COM objects ([vtable][GCHandle][refcount], AOT-safe) over UTF-16 offsets. Units: Character = grapheme
// cluster, Word = run of letters/digits (or one punctuation mark) plus trailing spaces, Line/Paragraph = '\n'-separated, Format/
// Page/Document = the whole text. Own implementation of the documented ITextProvider/ITextRangeProvider contracts.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.UiaIds;

namespace Gpx.Platform.Windows.Accessibility;

/// <summary>A UIA text range over one TextInput element: [Start, End) in UTF-16 code units of its current text.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class UiaTextRange
{
    public readonly UiaElement Element;
    public int Start, End;

    public UiaTextRange(UiaElement element, int start, int end) { Element = element; Start = start; End = end; }

    string Text => Element.TextContent();

    void Clamp()
    {
        int len = Text.Length;
        Start = Math.Clamp(Start, 0, len);
        End = Math.Clamp(End, Start, len);
    }

    // ---- unit boundaries ------------------------------------------------------------------------------------------------------
    internal static List<int> Boundaries(string text, int unit)
    {
        var b = new List<int> { 0 };
        switch (unit)
        {
            case TextUnit_Character:
                foreach (int i in StringInfo.ParseCombiningCharacters(text)) if (i > 0) b.Add(i);
                break;
            case TextUnit_Word:
                for (int i = 1; i < text.Length; i++)
                {
                    char c = text[i], p = text[i - 1];
                    if (char.IsWhiteSpace(c)) continue;
                    if (char.IsWhiteSpace(p) || IsWordChar(c) != IsWordChar(p) || !IsWordChar(c)) b.Add(i);
                }
                break;
            case TextUnit_Line:
            case TextUnit_Paragraph:
                for (int i = 0; i < text.Length; i++) if (text[i] == '\n' && i + 1 < text.Length) b.Add(i + 1);
                break;
        }
        if (text.Length > 0) b.Add(text.Length);
        return b;
    }

    static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

    static int Floor(List<int> b, int pos) { int r = 0; foreach (int x in b) if (x <= pos) r = x; else break; return r; }
    static int Next(List<int> b, int pos) { foreach (int x in b) if (x > pos) return x; return -1; }
    static int Prev(List<int> b, int pos) { int r = -1; foreach (int x in b) if (x < pos) r = x; else break; return r; }

    /// <summary>Moves pos over up to |count| boundaries (not past maxPos); returns how many it moved.</summary>
    static int Step(List<int> b, ref int pos, int count, int maxPos)
    {
        int moved = 0;
        while (moved < Math.Abs(count))
        {
            int n = count > 0 ? Next(b, pos) : Prev(b, pos);
            if (n < 0 || n > maxPos) break;
            pos = n;
            moved++;
        }
        return count > 0 ? moved : -moved;
    }

    // ---- ITextRangeProvider logic ---------------------------------------------------------------------------------------------
    public void ExpandToEnclosingUnit(int unit)
    {
        lock (this)
        {
            Clamp();
            var text = Text;
            if (unit >= TextUnit_Page || unit == TextUnit_Format) { Start = 0; End = text.Length; return; }
            var b = Boundaries(text, unit);
            Start = Floor(b, Start);
            int n = Next(b, Start);
            End = n < 0 ? text.Length : n;
        }
    }

    public int Move(int unit, int count)
    {
        lock (this)
        {
            Clamp();
            if (count == 0) return 0;
            var text = Text;
            var b = Boundaries(text, unit is TextUnit_Format or TextUnit_Page ? TextUnit_Document : unit);
            if (Start == End)
            {
                int pos = Start;
                int moved = Step(b, ref pos, count, text.Length);
                Start = End = pos;
                return moved;
            }
            int s = Floor(b, Start);
            // a non-degenerate range cannot start at the end of the text (no unit starts there)
            int last = b.Count >= 2 ? b[^2] : 0;
            int m = Step(b, ref s, count, last);
            Start = s;
            int e = Next(b, s);
            End = e < 0 ? text.Length : e;
            return m;
        }
    }

    public int MoveEndpointByUnit(int endpoint, int unit, int count)
    {
        lock (this)
        {
            Clamp();
            var text = Text;
            var b = Boundaries(text, unit is TextUnit_Format or TextUnit_Page ? TextUnit_Document : unit);
            int pos = endpoint == TextPatternRangeEndpoint_Start ? Start : End;
            int moved = Step(b, ref pos, count, text.Length);
            SetEndpoint(endpoint, pos);
            return moved;
        }
    }

    public void SetEndpoint(int endpoint, int pos)
    {
        if (endpoint == TextPatternRangeEndpoint_Start) { Start = pos; if (End < Start) End = Start; }
        else { End = pos; if (Start > End) Start = End; }
    }

    public int Endpoint(int endpoint) { lock (this) return endpoint == TextPatternRangeEndpoint_Start ? Start : End; }

    public string GetText(int maxLength)
    {
        lock (this)
        {
            Clamp();
            var s = Text[Start..End];
            return maxLength >= 0 && s.Length > maxLength ? s[..maxLength] : s;
        }
    }

    public UiaTextRange? FindText(string needle, bool backward, bool ignoreCase)
    {
        lock (this)
        {
            Clamp();
            var hay = Text[Start..End];
            var cmp = ignoreCase ? StringComparison.CurrentCultureIgnoreCase : StringComparison.CurrentCulture;
            int i = backward ? hay.LastIndexOf(needle, cmp) : hay.IndexOf(needle, cmp);
            return i < 0 || needle.Length == 0 ? null : new UiaTextRange(Element, Start + i, Start + i + needle.Length);
        }
    }

    // ---- COM object ---------------------------------------------------------------------------------------------------------
    // Same boundary rule as UiaCom: pointer checks and out-parameter writes happen inside the guard, nothing managed escapes.
    const int HandleSlot = 1, RefSlot = 2, Slots = 3, VtableSlots = 21;
    internal const int InterfaceIndex = 15;
    static readonly List<UiaEntryPoint> s_entries = [];
    static readonly void** s_vtbl = BuildVtable();

    /// <summary>Every slot of the ITextRangeProvider vtable with the method behind it.</summary>
    internal static IReadOnlyList<UiaEntryPoint> EntryPoints => s_entries;
    internal static void** Vtable => s_vtbl;
    internal static int VtableSize => VtableSlots;

    /// <summary>A new COM range object with reference count 1 (the caller's).</summary>
    public static void* Create(UiaTextRange r)
    {
        var o = (nint*)NativeMemory.AllocZeroed(Slots, (nuint)sizeof(nint));
        o[0] = (nint)s_vtbl;
        o[HandleSlot] = GCHandle.ToIntPtr(GCHandle.Alloc(r));
        o[RefSlot] = 1;
        return o;
    }

    /// <summary>The managed range behind one of our COM range objects, or null for anything else.</summary>
    public static UiaTextRange? From(void* p)
    {
        if (p == null || *(void***)p != s_vtbl) return null;
        var h = ((nint*)p)[HandleSlot];
        return h == 0 ? null : GCHandle.FromIntPtr(h).Target as UiaTextRange;
    }

    /// <summary>A SAFEARRAY (VT_UNKNOWN) of new range objects; the array owns them.</summary>
    public static nint Array(IReadOnlyList<UiaTextRange> ranges)
    {
        nint sa = OleAut32.SafeArrayCreateVector(VARIANT.VT_UNKNOWN, 0, (uint)ranges.Count);
        if (sa == 0) return 0;
        for (int i = 0; i < ranges.Count; i++)
        {
            void* p = Create(ranges[i]);
            int index = i;
            OleAut32.SafeArrayPutElement(sa, &index, p); // the array AddRefs
            Com.Release(p);
        }
        return sa;
    }

    static void Set(void** vtbl, int slot, void* fn, string method)
    {
        vtbl[slot] = fn;
        s_entries.Add(new UiaEntryPoint("ITextRangeProvider", InterfaceIndex, slot, method, typeof(UiaTextRange)));
    }

    static void** BuildVtable()
    {
        var v = (void**)NativeMemory.AllocZeroed(VtableSlots, (nuint)sizeof(void*));
        Set(v, 0, (delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterface, nameof(QueryInterface));
        Set(v, 1, (delegate* unmanaged<void*, uint>)&AddRef, nameof(AddRef));
        Set(v, 2, (delegate* unmanaged<void*, uint>)&Release, nameof(Release));
        Set(v, Vt.ITextRangeProvider.Clone, (delegate* unmanaged<void*, void**, int>)&CloneMethod, nameof(CloneMethod));
        Set(v, Vt.ITextRangeProvider.Compare, (delegate* unmanaged<void*, void*, int*, int>)&CompareMethod, nameof(CompareMethod));
        Set(v, Vt.ITextRangeProvider.CompareEndpoints, (delegate* unmanaged<void*, int, void*, int, int*, int>)&CompareEndpointsMethod, nameof(CompareEndpointsMethod));
        Set(v, Vt.ITextRangeProvider.ExpandToEnclosingUnit, (delegate* unmanaged<void*, int, int>)&ExpandMethod, nameof(ExpandMethod));
        Set(v, Vt.ITextRangeProvider.FindAttribute, (delegate* unmanaged<void*, int, VARIANT, int, void**, int>)&FindAttributeMethod, nameof(FindAttributeMethod));
        Set(v, Vt.ITextRangeProvider.FindText, (delegate* unmanaged<void*, nint, int, int, void**, int>)&FindTextMethod, nameof(FindTextMethod));
        Set(v, Vt.ITextRangeProvider.GetAttributeValue, (delegate* unmanaged<void*, int, VARIANT*, int>)&GetAttributeValueMethod, nameof(GetAttributeValueMethod));
        Set(v, Vt.ITextRangeProvider.GetBoundingRectangles, (delegate* unmanaged<void*, nint*, int>)&GetBoundingRectanglesMethod, nameof(GetBoundingRectanglesMethod));
        Set(v, Vt.ITextRangeProvider.GetEnclosingElement, (delegate* unmanaged<void*, void**, int>)&GetEnclosingElementMethod, nameof(GetEnclosingElementMethod));
        Set(v, Vt.ITextRangeProvider.GetText, (delegate* unmanaged<void*, int, nint*, int>)&GetTextMethod, nameof(GetTextMethod));
        Set(v, Vt.ITextRangeProvider.Move, (delegate* unmanaged<void*, int, int, int*, int>)&MoveMethod, nameof(MoveMethod));
        Set(v, Vt.ITextRangeProvider.MoveEndpointByUnit, (delegate* unmanaged<void*, int, int, int, int*, int>)&MoveEndpointByUnitMethod, nameof(MoveEndpointByUnitMethod));
        Set(v, Vt.ITextRangeProvider.MoveEndpointByRange, (delegate* unmanaged<void*, int, void*, int, int>)&MoveEndpointByRangeMethod, nameof(MoveEndpointByRangeMethod));
        Set(v, Vt.ITextRangeProvider.Select, (delegate* unmanaged<void*, int>)&SelectMethod, nameof(SelectMethod));
        Set(v, Vt.ITextRangeProvider.AddToSelection, (delegate* unmanaged<void*, int>)&AddToSelectionMethod, nameof(AddToSelectionMethod));
        Set(v, Vt.ITextRangeProvider.RemoveFromSelection, (delegate* unmanaged<void*, int>)&RemoveFromSelectionMethod, nameof(RemoveFromSelectionMethod));
        Set(v, Vt.ITextRangeProvider.ScrollIntoView, (delegate* unmanaged<void*, int, int>)&ScrollIntoViewMethod, nameof(ScrollIntoViewMethod));
        Set(v, Vt.ITextRangeProvider.GetChildren, (delegate* unmanaged<void*, nint*, int>)&GetChildrenMethod, nameof(GetChildrenMethod));
        return v;
    }

    /// <summary>A method without out-parameter: range's element gone → UIA_E_ELEMENTNOTAVAILABLE; exception → recorded HRESULT.</summary>
    static int Call(void* self, string entry, Func<UiaTextRange, int> body)
    {
        UiaTextRange? r = null;
        try
        {
            if (self == null) return UiaBoundary.Reject(entry);
            r = From(self);
            if (r is null || !r.Element.Alive) return UIA_E_ELEMENTNOTAVAILABLE;
            return body(r);
        }
        catch (Exception ex) { return UiaBoundary.Fault(entry, ex, r is { Element.Alive: false }); }
    }

    /// <summary>A method with one out-parameter (see UiaCom.Out): null → E_INVALIDARG; reset to empty on failure. Never writes
    /// from a catch handler; after a fault the out value is reset only when the first write through it succeeded.</summary>
    static int Out<T>(void* self, T* ret, T empty, string entry, Func<UiaTextRange, int> body) where T : unmanaged
    {
        UiaTextRange? r = null;
        bool retWritable = false;
        int hr;
        try
        {
            if (ret == null) return UiaBoundary.Reject(entry);
            *ret = empty;
            retWritable = true;
            if (self == null) return UiaBoundary.Reject(entry);
            r = From(self);
            if (r is null || !r.Element.Alive) return UIA_E_ELEMENTNOTAVAILABLE;
            hr = body(r);
            if (hr < 0) *ret = empty;
            return hr;
        }
        catch (Exception ex) { hr = UiaBoundary.Fault(entry, ex, r is { Element.Alive: false }); }
        if (retWritable) try { *ret = empty; } catch (Exception) { } // only a pointer that was written once (UiaCom boundary rule)
        return hr;
    }

    [UnmanagedCallersOnly]
    static int QueryInterface(void* self, Guid* iid, void** ppv)
    {
        bool ppvWritable = false;
        int hr;
        try
        {
            if (ppv == null) return UiaBoundary.Reject(nameof(QueryInterface), UiaBoundary.E_POINTER);
            *ppv = null;
            ppvWritable = true;
            if (self == null || iid == null) return UiaBoundary.Reject(nameof(QueryInterface));
            var g = *iid;
            if (g != Iid.IID_IUnknown && g != Iid.IID_ITextRangeProvider) return UiaCom.E_NOINTERFACE;
            Interlocked.Increment(ref *(long*)((nint*)self + RefSlot));
            *ppv = self;
            return UiaCom.S_OK;
        }
        catch (Exception ex) { hr = UiaBoundary.Fault("ITextRangeProvider." + nameof(QueryInterface), ex, elementGone: false); }
        if (ppvWritable) try { *ppv = null; } catch (Exception) { } // only a pointer that was written once (UiaCom boundary rule)
        return hr;
    }

    [UnmanagedCallersOnly]
    static uint AddRef(void* self)
    {
        try { return self == null ? 0 : (uint)Interlocked.Increment(ref *(long*)((nint*)self + RefSlot)); }
        catch (Exception ex) { UiaBoundary.Fault("ITextRangeProvider." + nameof(AddRef), ex, elementGone: false); return 0; }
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
        catch (Exception ex) { UiaBoundary.Fault("ITextRangeProvider." + nameof(Release), ex, elementGone: false); return 0; }
    }

    [UnmanagedCallersOnly]
    static int CloneMethod(void* self, void** ret) =>
        Out(self, (nint*)ret, 0, nameof(CloneMethod), r => { lock (r) *ret = Create(new UiaTextRange(r.Element, r.Start, r.End)); return UiaCom.S_OK; });

    [UnmanagedCallersOnly]
    static int CompareMethod(void* self, void* other, int* ret) => Out(self, ret, 0, nameof(CompareMethod), r =>
    {
        var o = From(other);
        if (o is null) return UiaCom.E_INVALIDARG;
        *ret = ReferenceEquals(o.Element, r.Element) && o.Endpoint(0) == r.Endpoint(0) && o.Endpoint(1) == r.Endpoint(1) ? 1 : 0;
        return UiaCom.S_OK;
    });

    [UnmanagedCallersOnly]
    static int CompareEndpointsMethod(void* self, int endpoint, void* target, int targetEndpoint, int* ret) => Out(self, ret, 0, nameof(CompareEndpointsMethod), r =>
    {
        var o = From(target);
        if (o is null || !ReferenceEquals(o.Element, r.Element)) return UiaCom.E_INVALIDARG;
        *ret = Math.Sign(r.Endpoint(endpoint) - o.Endpoint(targetEndpoint));
        return UiaCom.S_OK;
    });

    [UnmanagedCallersOnly] static int ExpandMethod(void* self, int unit) => Call(self, nameof(ExpandMethod), r => { r.ExpandToEnclosingUnit(unit); return UiaCom.S_OK; });

    // No text attributes vary inside a Gpx text field, so FindAttribute never finds a sub-range (null result, S_OK).
    [UnmanagedCallersOnly]
    static int FindAttributeMethod(void* self, int attribute, VARIANT value, int backward, void** ret) => Out(self, (nint*)ret, 0, nameof(FindAttributeMethod), _ => UiaCom.S_OK);

    [UnmanagedCallersOnly]
    static int FindTextMethod(void* self, nint text, int backward, int ignoreCase, void** ret) => Out(self, (nint*)ret, 0, nameof(FindTextMethod), r =>
    {
        var found = r.FindText(OleAut32.FromBstr(text) ?? "", backward != 0, ignoreCase != 0);
        if (found is not null) *ret = Create(found);
        return UiaCom.S_OK;
    });

    [UnmanagedCallersOnly]
    static int GetAttributeValueMethod(void* self, int attribute, VARIANT* ret) => Out(self, ret, default, nameof(GetAttributeValueMethod), r =>
    {
        if (attribute == UIA_IsReadOnlyAttributeId) { ret->vt = VARIANT.VT_BOOL; ret->boolVal = (short)(r.Element.TextReadOnly() ? -1 : 0); return UiaCom.S_OK; }
        void* notSupported = null;
        int hr = UiaCore.UiaGetReservedNotSupportedValue(&notSupported);
        if (hr < 0) return hr;
        ret->vt = VARIANT.VT_UNKNOWN; ret->ptr = (nint)notSupported; // a static UIA sentinel, not reference counted
        return UiaCom.S_OK;
    });

    [UnmanagedCallersOnly]
    static int GetBoundingRectanglesMethod(void* self, nint* ret) => Out(self, ret, 0, nameof(GetBoundingRectanglesMethod), r =>
    {
        int s, e;
        lock (r) { r.Clamp(); s = r.Start; e = r.End; }
        var rects = r.Element.TextBounds(s, e);
        nint sa = OleAut32.SafeArrayCreateVector(VARIANT.VT_R8, 0, (uint)(rects.Count * 4));
        if (sa == 0) return unchecked((int)0x8007000E);
        int k = 0;
        foreach (var rc in rects) { Put(sa, k++, rc.left); Put(sa, k++, rc.top); Put(sa, k++, rc.width); Put(sa, k++, rc.height); }
        *ret = sa;
        return UiaCom.S_OK;
    });

    static void Put(nint sa, int index, double value) => OleAut32.SafeArrayPutElement(sa, &index, &value);

    [UnmanagedCallersOnly]
    static int GetEnclosingElementMethod(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(GetEnclosingElementMethod), r => { *ret = r.Element.Ref(UiaCom.Simple); return UiaCom.S_OK; });

    [UnmanagedCallersOnly]
    static int GetTextMethod(void* self, int maxLength, nint* ret) => Out(self, ret, 0, nameof(GetTextMethod), r => { *ret = OleAut32.Bstr(r.GetText(maxLength)); return UiaCom.S_OK; });

    [UnmanagedCallersOnly]
    static int MoveMethod(void* self, int unit, int count, int* ret) => Out(self, ret, 0, nameof(MoveMethod), r => { *ret = r.Move(unit, count); return UiaCom.S_OK; });

    [UnmanagedCallersOnly]
    static int MoveEndpointByUnitMethod(void* self, int endpoint, int unit, int count, int* ret) =>
        Out(self, ret, 0, nameof(MoveEndpointByUnitMethod), r => { *ret = r.MoveEndpointByUnit(endpoint, unit, count); return UiaCom.S_OK; });

    [UnmanagedCallersOnly]
    static int MoveEndpointByRangeMethod(void* self, int endpoint, void* target, int targetEndpoint) => Call(self, nameof(MoveEndpointByRangeMethod), r =>
    {
        var o = From(target);
        if (o is null || !ReferenceEquals(o.Element, r.Element)) return UiaCom.E_INVALIDARG;
        int pos = o.Endpoint(targetEndpoint);
        lock (r) r.SetEndpoint(endpoint, pos);
        return UiaCom.S_OK;
    });

    // Gpx's input handler contract has no "set selection" call, so selecting from an assistive technology is not supported.
    [UnmanagedCallersOnly] static int SelectMethod(void* self) => Call(self, nameof(SelectMethod), _ => UIA_E_NOTSUPPORTED);
    [UnmanagedCallersOnly] static int AddToSelectionMethod(void* self) => Call(self, nameof(AddToSelectionMethod), _ => UIA_E_NOTSUPPORTED);
    [UnmanagedCallersOnly] static int RemoveFromSelectionMethod(void* self) => Call(self, nameof(RemoveFromSelectionMethod), _ => UIA_E_NOTSUPPORTED);

    [UnmanagedCallersOnly] static int ScrollIntoViewMethod(void* self, int alignToTop) => Call(self, nameof(ScrollIntoViewMethod), _ => UiaCom.S_OK);

    [UnmanagedCallersOnly]
    static int GetChildrenMethod(void* self, nint* ret) =>
        Out(self, ret, 0, nameof(GetChildrenMethod), _ => { *ret = OleAut32.SafeArrayCreateVector(VARIANT.VT_UNKNOWN, 0, 0); return UiaCom.S_OK; });
}
