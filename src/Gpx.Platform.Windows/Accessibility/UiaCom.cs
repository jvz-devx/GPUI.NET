// Hand-built COM objects for UI Automation providers (AOT-safe: native-memory vtables of [UnmanagedCallersOnly] functions, no
// ComWrappers, no reflection). One object per UIA element exposes up to fifteen interfaces as tear-off slots:
//   slot k = [vtable of interface k][pointer to the object base]     (k = Simple, Fragment, Root, Invoke, Toggle, Value, RangeValue,
//   ExpandCollapse, SelectionItem, Selection, Grid, GridItem, Text, Table, TableItem)
//   then [GCHandle to the managed UiaElement][reference count]
// so every interface pointer finds the shared base in its second word. Reference counting is real (UIA clients hold
// references across calls); the managed element stays reachable through the GCHandle until the count reaches zero.
//
// Boundary rule (UiaBoundary): no managed exception may leave an entry point. Every pointer argument is checked and every
// out-parameter is written inside the guard's try block; out-parameters are reset to empty when the call fails (COM rule);
// a removed element answers UIA_E_ELEMENTNOTAVAILABLE from every method except IUnknown and get_ProviderOptions.
// A pointer is never written from a catch handler, and after a fault only when an earlier write through it succeeded: a non-null
// but invalid out-pointer faults on its first write, and a second fault raised inside the catch handler is not caught under Native
// AOT (it leaves the [UnmanagedCallersOnly] method and kills the process with 0xC0000409; lane W3, a Windows test VM run 20261206T095952Z).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.UiaIds;

namespace Gpx.Platform.Windows.Accessibility;

[SupportedOSPlatform("windows")]
internal static unsafe class UiaCom
{
    public const int Simple = 0, Fragment = 1, Root = 2, Invoke = 3, Toggle = 4, Value = 5, RangeValue = 6, ExpandCollapse = 7, SelectionItem = 8,
        Selection = 9, Grid = 10, GridItem = 11, Text = 12, Table = 13, TableItem = 14;
    const int Interfaces = 15, HandleSlot = 30, RefSlot = 31, Slots = 32;
    internal const int S_OK = 0, E_NOINTERFACE = unchecked((int)0x80004002), E_FAIL = unchecked((int)0x80004005), E_INVALIDARG = unchecked((int)0x80070057);

    internal static readonly string[] InterfaceNames =
    [
        "IRawElementProviderSimple", "IRawElementProviderFragment", "IRawElementProviderFragmentRoot", "IInvokeProvider", "IToggleProvider",
        "IValueProvider", "IRangeValueProvider", "IExpandCollapseProvider", "ISelectionItemProvider", "ISelectionProvider", "IGridProvider",
        "IGridItemProvider", "ITextProvider", "ITableProvider", "ITableItemProvider",
    ];

    // Filled while the vtables are built (must be initialized before s_vtables: static initializers run in textual order).
    static readonly List<UiaEntryPoint> s_entries = [];
    static readonly int[] s_sizes = new int[Interfaces];
    static readonly void**[] s_vtables = [BuildSimple(), BuildFragment(), BuildRoot(), BuildInvoke(), BuildToggle(), BuildValue(), BuildRangeValue(), BuildExpandCollapse(), BuildSelectionItem(),
        BuildSelection(), BuildGrid(), BuildGridItem(), BuildText(), BuildTable(), BuildTableItem()];

    /// <summary>Every slot of every provider vtable with the method behind it (tests prove each one is guarded).</summary>
    internal static IReadOnlyList<UiaEntryPoint> EntryPoints => s_entries;
    /// <summary>The vtable of interface k and its slot count.</summary>
    internal static void** Vtable(int k) => s_vtables[k];
    internal static int VtableSize(int k) => s_sizes[k];

    /// <summary>Allocates an object for the element with reference count 1 (the caller's).</summary>
    public static nint* Create(UiaElement e)
    {
        var o = (nint*)NativeMemory.AllocZeroed(Slots, (nuint)sizeof(nint));
        for (int i = 0; i < Interfaces; i++) { o[i * 2] = (nint)s_vtables[i]; o[i * 2 + 1] = (nint)o; }
        o[HandleSlot] = GCHandle.ToIntPtr(GCHandle.Alloc(e));
        o[RefSlot] = 1;
        return o;
    }

    public static void* Iface(nint* o, int k) => o + k * 2;
    static nint* Base(void* iface) => (nint*)((nint*)iface)[1];
    static UiaElement? Elem(void* iface)
    {
        var h = Base(iface)[HandleSlot];
        return h == 0 ? null : GCHandle.FromIntPtr(h).Target as UiaElement;
    }

    /// <summary>Current reference count of an object (tests).</summary>
    internal static long RefCount(nint* o) => Interlocked.Read(ref *(long*)(o + RefSlot));

    public static uint AddRef(nint* o) => (uint)Interlocked.Increment(ref *(long*)(o + RefSlot));
    public static uint Release(nint* o)
    {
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

    static void** NewVtable(int k, int count)
    {
        var vtbl = (void**)NativeMemory.AllocZeroed((nuint)count, (nuint)sizeof(void*));
        s_sizes[k] = count;
        Set(vtbl, k, 0, (delegate* unmanaged<void*, Guid*, void**, int>)&QueryInterface, nameof(QueryInterface));
        Set(vtbl, k, 1, (delegate* unmanaged<void*, uint>)&AddRefThunk, nameof(AddRefThunk));
        Set(vtbl, k, 2, (delegate* unmanaged<void*, uint>)&ReleaseThunk, nameof(ReleaseThunk));
        return vtbl;
    }

    static void Set(void** vtbl, int k, int slot, void* fn, string method)
    {
        vtbl[slot] = fn;
        s_entries.Add(new UiaEntryPoint(InterfaceNames[k], k, slot, method, typeof(UiaCom)));
    }

    static void** BuildSimple()
    {
        var v = NewVtable(Simple, 7);
        Set(v, Simple, Vt.IRawElementProviderSimple.get_ProviderOptions, (delegate* unmanaged<void*, int*, int>)&GetProviderOptions, nameof(GetProviderOptions));
        Set(v, Simple, Vt.IRawElementProviderSimple.GetPatternProvider, (delegate* unmanaged<void*, int, void**, int>)&GetPatternProvider, nameof(GetPatternProvider));
        Set(v, Simple, Vt.IRawElementProviderSimple.GetPropertyValue, (delegate* unmanaged<void*, int, VARIANT*, int>)&GetPropertyValue, nameof(GetPropertyValue));
        Set(v, Simple, Vt.IRawElementProviderSimple.get_HostRawElementProvider, (delegate* unmanaged<void*, void**, int>)&GetHostRawElementProvider, nameof(GetHostRawElementProvider));
        return v;
    }

    static void** BuildFragment()
    {
        var v = NewVtable(Fragment, 9);
        Set(v, Fragment, Vt.IRawElementProviderFragment.Navigate, (delegate* unmanaged<void*, int, void**, int>)&Navigate, nameof(Navigate));
        Set(v, Fragment, Vt.IRawElementProviderFragment.GetRuntimeId, (delegate* unmanaged<void*, nint*, int>)&GetRuntimeId, nameof(GetRuntimeId));
        Set(v, Fragment, Vt.IRawElementProviderFragment.get_BoundingRectangle, (delegate* unmanaged<void*, UiaRect*, int>)&GetBoundingRectangle, nameof(GetBoundingRectangle));
        Set(v, Fragment, Vt.IRawElementProviderFragment.GetEmbeddedFragmentRoots, (delegate* unmanaged<void*, nint*, int>)&GetEmbeddedFragmentRoots, nameof(GetEmbeddedFragmentRoots));
        Set(v, Fragment, Vt.IRawElementProviderFragment.SetFocus, (delegate* unmanaged<void*, int>)&SetFocus, nameof(SetFocus));
        Set(v, Fragment, Vt.IRawElementProviderFragment.get_FragmentRoot, (delegate* unmanaged<void*, void**, int>)&GetFragmentRoot, nameof(GetFragmentRoot));
        return v;
    }

    static void** BuildRoot()
    {
        var v = NewVtable(Root, 5);
        Set(v, Root, Vt.IRawElementProviderFragmentRoot.ElementProviderFromPoint, (delegate* unmanaged<void*, double, double, void**, int>)&ElementProviderFromPoint, nameof(ElementProviderFromPoint));
        Set(v, Root, Vt.IRawElementProviderFragmentRoot.GetFocus, (delegate* unmanaged<void*, void**, int>)&GetFocus, nameof(GetFocus));
        return v;
    }

    static void** BuildInvoke()
    {
        var v = NewVtable(Invoke, 4);
        Set(v, Invoke, Vt.IInvokeProvider.Invoke, (delegate* unmanaged<void*, int>)&InvokeMethod, nameof(InvokeMethod));
        return v;
    }

    static void** BuildToggle()
    {
        var v = NewVtable(Toggle, 5);
        Set(v, Toggle, Vt.IToggleProvider.Toggle, (delegate* unmanaged<void*, int>)&ToggleMethod, nameof(ToggleMethod));
        Set(v, Toggle, Vt.IToggleProvider.get_ToggleState, (delegate* unmanaged<void*, int*, int>)&GetToggleState, nameof(GetToggleState));
        return v;
    }

    static void** BuildValue()
    {
        var v = NewVtable(Value, 6);
        Set(v, Value, Vt.IValueProvider.SetValue, (delegate* unmanaged<void*, char*, int>)&SetValue, nameof(SetValue));
        Set(v, Value, Vt.IValueProvider.get_Value, (delegate* unmanaged<void*, nint*, int>)&GetValue, nameof(GetValue));
        Set(v, Value, Vt.IValueProvider.get_IsReadOnly, (delegate* unmanaged<void*, int*, int>)&GetIsReadOnly, nameof(GetIsReadOnly));
        return v;
    }

    static void** BuildRangeValue()
    {
        var v = NewVtable(RangeValue, 10);
        Set(v, RangeValue, Vt.IRangeValueProvider.SetValue, (delegate* unmanaged<void*, double, int>)&RangeSetValue, nameof(RangeSetValue));
        Set(v, RangeValue, Vt.IRangeValueProvider.get_Value, (delegate* unmanaged<void*, double*, int>)&RangeGetValue, nameof(RangeGetValue));
        Set(v, RangeValue, Vt.IRangeValueProvider.get_IsReadOnly, (delegate* unmanaged<void*, int*, int>)&RangeGetIsReadOnly, nameof(RangeGetIsReadOnly));
        Set(v, RangeValue, Vt.IRangeValueProvider.get_Maximum, (delegate* unmanaged<void*, double*, int>)&RangeGetMaximum, nameof(RangeGetMaximum));
        Set(v, RangeValue, Vt.IRangeValueProvider.get_Minimum, (delegate* unmanaged<void*, double*, int>)&RangeGetMinimum, nameof(RangeGetMinimum));
        Set(v, RangeValue, Vt.IRangeValueProvider.get_LargeChange, (delegate* unmanaged<void*, double*, int>)&RangeGetLargeChange, nameof(RangeGetLargeChange));
        Set(v, RangeValue, Vt.IRangeValueProvider.get_SmallChange, (delegate* unmanaged<void*, double*, int>)&RangeGetSmallChange, nameof(RangeGetSmallChange));
        return v;
    }

    static void** BuildExpandCollapse()
    {
        var v = NewVtable(ExpandCollapse, 6);
        Set(v, ExpandCollapse, Vt.IExpandCollapseProvider.Expand, (delegate* unmanaged<void*, int>)&ExpandMethod, nameof(ExpandMethod));
        Set(v, ExpandCollapse, Vt.IExpandCollapseProvider.Collapse, (delegate* unmanaged<void*, int>)&CollapseMethod, nameof(CollapseMethod));
        Set(v, ExpandCollapse, Vt.IExpandCollapseProvider.get_ExpandCollapseState, (delegate* unmanaged<void*, int*, int>)&GetExpandCollapseState, nameof(GetExpandCollapseState));
        return v;
    }

    static void** BuildSelectionItem()
    {
        var v = NewVtable(SelectionItem, 8);
        Set(v, SelectionItem, Vt.ISelectionItemProvider.Select, (delegate* unmanaged<void*, int>)&SelectMethod, nameof(SelectMethod));
        Set(v, SelectionItem, Vt.ISelectionItemProvider.AddToSelection, (delegate* unmanaged<void*, int>)&AddToSelectionMethod, nameof(AddToSelectionMethod));
        Set(v, SelectionItem, Vt.ISelectionItemProvider.RemoveFromSelection, (delegate* unmanaged<void*, int>)&RemoveFromSelectionMethod, nameof(RemoveFromSelectionMethod));
        Set(v, SelectionItem, Vt.ISelectionItemProvider.get_IsSelected, (delegate* unmanaged<void*, int*, int>)&GetIsSelected, nameof(GetIsSelected));
        Set(v, SelectionItem, Vt.ISelectionItemProvider.get_SelectionContainer, (delegate* unmanaged<void*, void**, int>)&GetSelectionContainer, nameof(GetSelectionContainer));
        return v;
    }

    static void** BuildSelection()
    {
        var v = NewVtable(Selection, 6);
        Set(v, Selection, Vt.ISelectionProvider.GetSelection, (delegate* unmanaged<void*, nint*, int>)&GetSelection, nameof(GetSelection));
        Set(v, Selection, Vt.ISelectionProvider.get_CanSelectMultiple, (delegate* unmanaged<void*, int*, int>)&GetCanSelectMultiple, nameof(GetCanSelectMultiple));
        Set(v, Selection, Vt.ISelectionProvider.get_IsSelectionRequired, (delegate* unmanaged<void*, int*, int>)&GetIsSelectionRequired, nameof(GetIsSelectionRequired));
        return v;
    }

    static void** BuildGrid()
    {
        var v = NewVtable(Grid, 6);
        Set(v, Grid, Vt.IGridProvider.GetItem, (delegate* unmanaged<void*, int, int, void**, int>)&GridGetItem, nameof(GridGetItem));
        Set(v, Grid, Vt.IGridProvider.get_RowCount, (delegate* unmanaged<void*, int*, int>)&GridGetRowCount, nameof(GridGetRowCount));
        Set(v, Grid, Vt.IGridProvider.get_ColumnCount, (delegate* unmanaged<void*, int*, int>)&GridGetColumnCount, nameof(GridGetColumnCount));
        return v;
    }

    static void** BuildGridItem()
    {
        var v = NewVtable(GridItem, 8);
        Set(v, GridItem, Vt.IGridItemProvider.get_Row, (delegate* unmanaged<void*, int*, int>)&GridItemGetRow, nameof(GridItemGetRow));
        Set(v, GridItem, Vt.IGridItemProvider.get_Column, (delegate* unmanaged<void*, int*, int>)&GridItemGetColumn, nameof(GridItemGetColumn));
        Set(v, GridItem, Vt.IGridItemProvider.get_RowSpan, (delegate* unmanaged<void*, int*, int>)&GridItemGetRowSpan, nameof(GridItemGetRowSpan));
        Set(v, GridItem, Vt.IGridItemProvider.get_ColumnSpan, (delegate* unmanaged<void*, int*, int>)&GridItemGetColumnSpan, nameof(GridItemGetColumnSpan));
        Set(v, GridItem, Vt.IGridItemProvider.get_ContainingGrid, (delegate* unmanaged<void*, void**, int>)&GridItemGetContainingGrid, nameof(GridItemGetContainingGrid));
        return v;
    }

    static void** BuildText()
    {
        var v = NewVtable(Text, 9);
        Set(v, Text, Vt.ITextProvider.GetSelection, (delegate* unmanaged<void*, nint*, int>)&TextGetSelection, nameof(TextGetSelection));
        Set(v, Text, Vt.ITextProvider.GetVisibleRanges, (delegate* unmanaged<void*, nint*, int>)&TextGetVisibleRanges, nameof(TextGetVisibleRanges));
        Set(v, Text, Vt.ITextProvider.RangeFromChild, (delegate* unmanaged<void*, void*, void**, int>)&TextRangeFromChild, nameof(TextRangeFromChild));
        Set(v, Text, Vt.ITextProvider.RangeFromPoint, (delegate* unmanaged<void*, UiaPoint, void**, int>)&TextRangeFromPoint, nameof(TextRangeFromPoint));
        Set(v, Text, Vt.ITextProvider.get_DocumentRange, (delegate* unmanaged<void*, void**, int>)&TextGetDocumentRange, nameof(TextGetDocumentRange));
        Set(v, Text, Vt.ITextProvider.get_SupportedTextSelection, (delegate* unmanaged<void*, int*, int>)&TextGetSupportedTextSelection, nameof(TextGetSupportedTextSelection));
        return v;
    }

    static void** BuildTable()
    {
        var v = NewVtable(Table, 6);
        Set(v, Table, Vt.ITableProvider.GetRowHeaders, (delegate* unmanaged<void*, nint*, int>)&TableGetRowHeaders, nameof(TableGetRowHeaders));
        Set(v, Table, Vt.ITableProvider.GetColumnHeaders, (delegate* unmanaged<void*, nint*, int>)&TableGetColumnHeaders, nameof(TableGetColumnHeaders));
        Set(v, Table, Vt.ITableProvider.get_RowOrColumnMajor, (delegate* unmanaged<void*, int*, int>)&TableGetRowOrColumnMajor, nameof(TableGetRowOrColumnMajor));
        return v;
    }

    static void** BuildTableItem()
    {
        var v = NewVtable(TableItem, 5);
        Set(v, TableItem, Vt.ITableItemProvider.GetRowHeaderItems, (delegate* unmanaged<void*, nint*, int>)&TableItemGetRowHeaderItems, nameof(TableItemGetRowHeaderItems));
        Set(v, TableItem, Vt.ITableItemProvider.GetColumnHeaderItems, (delegate* unmanaged<void*, nint*, int>)&TableItemGetColumnHeaderItems, nameof(TableItemGetColumnHeaderItems));
        return v;
    }

    // ---- IUnknown ------------------------------------------------------------------------------------------------------------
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
            var e = Elem(self);
            var g = *iid;
            int k = -1;
            if (g == Iid.IID_IUnknown || g == Iid.IID_IRawElementProviderSimple) k = Simple;
            else if (g == Iid.IID_IRawElementProviderFragment) k = Fragment;
            else if (g == Iid.IID_IRawElementProviderFragmentRoot && e is { IsRoot: true }) k = Root;
            else if (e is not null && g == Iid.IID_IInvokeProvider && e.Supports(UIA_InvokePatternId)) k = Invoke;
            else if (e is not null && g == Iid.IID_IToggleProvider && e.Supports(UIA_TogglePatternId)) k = Toggle;
            else if (e is not null && g == Iid.IID_IValueProvider && e.Supports(UIA_ValuePatternId)) k = Value;
            else if (e is not null && g == Iid.IID_IRangeValueProvider && e.Supports(UIA_RangeValuePatternId)) k = RangeValue;
            else if (e is not null && g == Iid.IID_IExpandCollapseProvider && e.Supports(UIA_ExpandCollapsePatternId)) k = ExpandCollapse;
            else if (e is not null && g == Iid.IID_ISelectionItemProvider && e.Supports(UIA_SelectionItemPatternId)) k = SelectionItem;
            else if (e is not null && g == Iid.IID_ISelectionProvider && e.Supports(UIA_SelectionPatternId)) k = Selection;
            else if (e is not null && g == Iid.IID_IGridProvider && e.Supports(UIA_GridPatternId)) k = Grid;
            else if (e is not null && g == Iid.IID_IGridItemProvider && e.Supports(UIA_GridItemPatternId)) k = GridItem;
            else if (e is not null && g == Iid.IID_ITextProvider && e.Supports(UIA_TextPatternId)) k = Text;
            else if (e is not null && g == Iid.IID_ITableProvider && e.Supports(UIA_TablePatternId)) k = Table;
            else if (e is not null && g == Iid.IID_ITableItemProvider && e.Supports(UIA_TableItemPatternId)) k = TableItem;
            if (k < 0) return E_NOINTERFACE;
            var b = Base(self);
            AddRef(b);
            *ppv = Iface(b, k);
            return S_OK;
        }
        catch (Exception ex) { hr = UiaBoundary.Fault(nameof(QueryInterface), ex, elementGone: false); }
        // After a fault: reset ppv only if the first write through it succeeded (see the boundary rule above), outside the handler.
        if (ppvWritable) try { *ppv = null; } catch (Exception) { }
        return hr;
    }

    [UnmanagedCallersOnly]
    static uint AddRefThunk(void* self)
    {
        try { return self == null ? 0 : AddRef(Base(self)); }
        catch (Exception ex) { UiaBoundary.Fault(nameof(AddRefThunk), ex, elementGone: false); return 0; }
    }

    [UnmanagedCallersOnly]
    static uint ReleaseThunk(void* self)
    {
        try { return self == null ? 0 : Release(Base(self)); }
        catch (Exception ex) { UiaBoundary.Fault(nameof(ReleaseThunk), ex, elementGone: false); return 0; }
    }

    // ---- the guards ----------------------------------------------------------------------------------------------------------
    /// <summary>A method without out-parameter: element gone → UIA_E_ELEMENTNOTAVAILABLE; exception → recorded failure HRESULT.</summary>
    static int Call(void* self, string entry, Func<UiaElement, int> body)
    {
        UiaElement? e = null;
        try
        {
            if (self == null) return UiaBoundary.Reject(entry);
            e = Elem(self);
            if (e is null || !e.Alive) return UIA_E_ELEMENTNOTAVAILABLE;
            return body(e);
        }
        catch (Exception ex) { return UiaBoundary.Fault(entry, ex, e is { Alive: false }); }
    }

    /// <summary>A method with one out-parameter: null → E_INVALIDARG before any provider code runs; the out value starts as
    /// &lt;paramref name="empty"/&gt; and is reset to it when the call fails. All pointer writes happen inside a try block, never in
    /// a catch handler; after a fault the out value is reset only when the first write through it succeeded.</summary>
    static int Out<T>(void* self, T* ret, T empty, string entry, Func<UiaElement, int> body, bool requireAlive = true) where T : unmanaged
    {
        UiaElement? e = null;
        bool retWritable = false;
        int hr;
        try
        {
            if (ret == null) return UiaBoundary.Reject(entry);
            *ret = empty;
            retWritable = true;
            if (self == null) return UiaBoundary.Reject(entry);
            e = Elem(self);
            if (e is null || requireAlive && !e.Alive) return UIA_E_ELEMENTNOTAVAILABLE;
            hr = body(e);
            if (hr < 0) *ret = empty;
            return hr;
        }
        catch (Exception ex) { hr = UiaBoundary.Fault(entry, ex, e is { Alive: false }); }
        // Outside the handler, and only through a pointer that was written once: an invalid ret faulted on that first write and
        // is never touched again (a second fault inside the catch handler is fatal under Native AOT).
        if (retWritable) try { *ret = empty; } catch (Exception) { }
        return hr;
    }

    // ---- IRawElementProviderSimple -------------------------------------------------------------------------------------------
    // get_ProviderOptions is a constant UIA may ask even of a disconnected provider; everything else needs a live element.
    [UnmanagedCallersOnly]
    static int GetProviderOptions(void* self, int* ret) =>
        Out(self, ret, 0, nameof(GetProviderOptions), _ => { *ret = ProviderOptions_ServerSideProvider; return S_OK; }, requireAlive: false);

    [UnmanagedCallersOnly]
    static int GetPatternProvider(void* self, int patternId, void** ret) => Out(self, (nint*)ret, 0, nameof(GetPatternProvider), e => e.GetPatternProvider(patternId, ret));

    [UnmanagedCallersOnly]
    static int GetPropertyValue(void* self, int propertyId, VARIANT* ret) => Out(self, ret, default, nameof(GetPropertyValue), e => e.GetPropertyValue(propertyId, ret));

    [UnmanagedCallersOnly]
    static int GetHostRawElementProvider(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(GetHostRawElementProvider), e => e.GetHostRawElementProvider(ret));

    // ---- IRawElementProviderFragment -----------------------------------------------------------------------------------------
    [UnmanagedCallersOnly]
    static int Navigate(void* self, int direction, void** ret) => Out(self, (nint*)ret, 0, nameof(Navigate), e => e.Navigate(direction, ret));

    [UnmanagedCallersOnly]
    static int GetRuntimeId(void* self, nint* ret) => Out(self, ret, 0, nameof(GetRuntimeId), e => e.GetRuntimeId(ret));

    [UnmanagedCallersOnly]
    static int GetBoundingRectangle(void* self, UiaRect* ret) => Out(self, ret, default, nameof(GetBoundingRectangle), e => e.GetBoundingRectangle(ret));

    [UnmanagedCallersOnly]
    static int GetEmbeddedFragmentRoots(void* self, nint* ret) => Out(self, ret, 0, nameof(GetEmbeddedFragmentRoots), _ => S_OK);

    [UnmanagedCallersOnly]
    static int SetFocus(void* self) => Call(self, nameof(SetFocus), e => e.SetFocus());

    [UnmanagedCallersOnly]
    static int GetFragmentRoot(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(GetFragmentRoot), e => e.GetFragmentRoot(ret));

    // ---- IRawElementProviderFragmentRoot -------------------------------------------------------------------------------------
    [UnmanagedCallersOnly]
    static int ElementProviderFromPoint(void* self, double x, double y, void** ret) => Out(self, (nint*)ret, 0, nameof(ElementProviderFromPoint), e => e.ElementProviderFromPoint(x, y, ret));

    [UnmanagedCallersOnly]
    static int GetFocus(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(GetFocus), e => e.GetFocus(ret));

    // ---- patterns ------------------------------------------------------------------------------------------------------------
    [UnmanagedCallersOnly] static int InvokeMethod(void* self) => Call(self, nameof(InvokeMethod), e => e.Invoke());
    [UnmanagedCallersOnly] static int ToggleMethod(void* self) => Call(self, nameof(ToggleMethod), e => e.Toggle());
    [UnmanagedCallersOnly] static int GetToggleState(void* self, int* ret) => Out(self, ret, ToggleState_Off, nameof(GetToggleState), e => e.GetToggleState(ret));

    // SetValue's argument is an input string: null means "" (the documented LPCWSTR may be empty).
    [UnmanagedCallersOnly]
    static int SetValue(void* self, char* value) => Call(self, nameof(SetValue), e => e.SetValue(value == null ? "" : new string(value)));

    [UnmanagedCallersOnly] static int GetValue(void* self, nint* ret) => Out(self, ret, 0, nameof(GetValue), e => e.GetValue(ret));
    [UnmanagedCallersOnly] static int GetIsReadOnly(void* self, int* ret) => Out(self, ret, 1, nameof(GetIsReadOnly), e => e.GetIsReadOnly(ret));

    // IRangeValueProvider
    [UnmanagedCallersOnly] static int RangeSetValue(void* self, double value) => Call(self, nameof(RangeSetValue), e => e.RangeSetValue(value));
    [UnmanagedCallersOnly] static int RangeGetValue(void* self, double* ret) => Out(self, ret, 0, nameof(RangeGetValue), e => e.RangeGet(0, ret));
    [UnmanagedCallersOnly] static int RangeGetMaximum(void* self, double* ret) => Out(self, ret, 0, nameof(RangeGetMaximum), e => e.RangeGet(1, ret));
    [UnmanagedCallersOnly] static int RangeGetMinimum(void* self, double* ret) => Out(self, ret, 0, nameof(RangeGetMinimum), e => e.RangeGet(2, ret));
    [UnmanagedCallersOnly] static int RangeGetLargeChange(void* self, double* ret) => Out(self, ret, 0, nameof(RangeGetLargeChange), e => e.RangeGet(3, ret));
    [UnmanagedCallersOnly] static int RangeGetSmallChange(void* self, double* ret) => Out(self, ret, 0, nameof(RangeGetSmallChange), e => e.RangeGet(4, ret));
    [UnmanagedCallersOnly] static int RangeGetIsReadOnly(void* self, int* ret) => Out(self, ret, 1, nameof(RangeGetIsReadOnly), e => e.RangeGetIsReadOnly(ret));

    // IExpandCollapseProvider
    [UnmanagedCallersOnly] static int ExpandMethod(void* self) => Call(self, nameof(ExpandMethod), e => e.ExpandCollapse(true));
    [UnmanagedCallersOnly] static int CollapseMethod(void* self) => Call(self, nameof(CollapseMethod), e => e.ExpandCollapse(false));
    [UnmanagedCallersOnly] static int GetExpandCollapseState(void* self, int* ret) => Out(self, ret, ExpandCollapseState_Collapsed, nameof(GetExpandCollapseState), e => e.GetExpandCollapseState(ret));

    // ISelectionItemProvider
    [UnmanagedCallersOnly] static int SelectMethod(void* self) => Call(self, nameof(SelectMethod), e => e.Select());
    [UnmanagedCallersOnly] static int AddToSelectionMethod(void* self) => Call(self, nameof(AddToSelectionMethod), e => e.Select());
    [UnmanagedCallersOnly] static int RemoveFromSelectionMethod(void* self) => Call(self, nameof(RemoveFromSelectionMethod), e => e.RemoveFromSelection());
    [UnmanagedCallersOnly] static int GetIsSelected(void* self, int* ret) => Out(self, ret, 0, nameof(GetIsSelected), e => e.GetIsSelected(ret));
    [UnmanagedCallersOnly] static int GetSelectionContainer(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(GetSelectionContainer), e => e.GetSelectionContainer(ret));

    // ISelectionProvider
    [UnmanagedCallersOnly] static int GetSelection(void* self, nint* ret) => Out(self, ret, 0, nameof(GetSelection), e => e.GetSelection(ret));
    [UnmanagedCallersOnly] static int GetCanSelectMultiple(void* self, int* ret) => Out(self, ret, 0, nameof(GetCanSelectMultiple), e => e.GetCanSelectMultiple(ret));
    [UnmanagedCallersOnly] static int GetIsSelectionRequired(void* self, int* ret) => Out(self, ret, 0, nameof(GetIsSelectionRequired), e => e.GetIsSelectionRequired(ret));

    // IGridProvider
    [UnmanagedCallersOnly] static int GridGetItem(void* self, int row, int column, void** ret) => Out(self, (nint*)ret, 0, nameof(GridGetItem), e => e.GridGetItem(row, column, ret));
    [UnmanagedCallersOnly] static int GridGetRowCount(void* self, int* ret) => Out(self, ret, 0, nameof(GridGetRowCount), e => e.GridGetCount(rows: true, ret));
    [UnmanagedCallersOnly] static int GridGetColumnCount(void* self, int* ret) => Out(self, ret, 0, nameof(GridGetColumnCount), e => e.GridGetCount(rows: false, ret));

    // IGridItemProvider (cells never span: the tree has no span attributes)
    [UnmanagedCallersOnly] static int GridItemGetRow(void* self, int* ret) => Out(self, ret, 0, nameof(GridItemGetRow), e => e.GridItemGet(0, ret));
    [UnmanagedCallersOnly] static int GridItemGetColumn(void* self, int* ret) => Out(self, ret, 0, nameof(GridItemGetColumn), e => e.GridItemGet(1, ret));
    [UnmanagedCallersOnly] static int GridItemGetRowSpan(void* self, int* ret) => Out(self, ret, 1, nameof(GridItemGetRowSpan), _ => S_OK);
    [UnmanagedCallersOnly] static int GridItemGetColumnSpan(void* self, int* ret) => Out(self, ret, 1, nameof(GridItemGetColumnSpan), _ => S_OK);
    [UnmanagedCallersOnly] static int GridItemGetContainingGrid(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(GridItemGetContainingGrid), e => e.GridItemGetContainingGrid(ret));

    // ITextProvider
    [UnmanagedCallersOnly] static int TextGetSelection(void* self, nint* ret) => Out(self, ret, 0, nameof(TextGetSelection), e => e.TextGetSelection(ret));
    [UnmanagedCallersOnly] static int TextGetVisibleRanges(void* self, nint* ret) => Out(self, ret, 0, nameof(TextGetVisibleRanges), e => e.TextGetVisibleRanges(ret));
    [UnmanagedCallersOnly] static int TextRangeFromChild(void* self, void* child, void** ret) => Out(self, (nint*)ret, 0, nameof(TextRangeFromChild), _ => E_INVALIDARG); // no embedded objects
    [UnmanagedCallersOnly] static int TextRangeFromPoint(void* self, UiaPoint point, void** ret) => Out(self, (nint*)ret, 0, nameof(TextRangeFromPoint), e => e.TextRangeFromPoint(point, ret));
    [UnmanagedCallersOnly] static int TextGetDocumentRange(void* self, void** ret) => Out(self, (nint*)ret, 0, nameof(TextGetDocumentRange), e => e.TextGetDocumentRange(ret));
    [UnmanagedCallersOnly] static int TextGetSupportedTextSelection(void* self, int* ret) => Out(self, ret, SupportedTextSelection_Single, nameof(TextGetSupportedTextSelection), _ => S_OK);

    // ITableProvider / ITableItemProvider (column headers only: the tree has no row-header role)
    [UnmanagedCallersOnly] static int TableGetRowHeaders(void* self, nint* ret) => Out(self, ret, 0, nameof(TableGetRowHeaders), e => e.ElementArray([], ret));
    [UnmanagedCallersOnly] static int TableGetColumnHeaders(void* self, nint* ret) => Out(self, ret, 0, nameof(TableGetColumnHeaders), e => e.TableColumnHeaders(ret));
    [UnmanagedCallersOnly] static int TableGetRowOrColumnMajor(void* self, int* ret) => Out(self, ret, RowOrColumnMajor_RowMajor, nameof(TableGetRowOrColumnMajor), _ => S_OK);
    [UnmanagedCallersOnly] static int TableItemGetRowHeaderItems(void* self, nint* ret) => Out(self, ret, 0, nameof(TableItemGetRowHeaderItems), e => e.ElementArray([], ret));
    [UnmanagedCallersOnly] static int TableItemGetColumnHeaderItems(void* self, nint* ret) => Out(self, ret, 0, nameof(TableItemGetColumnHeaderItems), e => e.TableItemColumnHeaders(ret));
}
