using System.Reflection;
using System.Runtime.InteropServices;
using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Accessibility;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>A button that can be removed from the tree by a re-render (UIA node lifecycle tests, lane W1).</summary>
sealed class RemovableForm : IRender<RemovableForm>
{
    public bool ShowExtra = true;

    public IIntoElement Render(Window window, Context<RemovableForm> cx) =>
        Ui.Div().Id("removable").Flex().FlexCol().Gap2().P4().SizeFull().Bg(Rgba.White)
            .Child(Ui.Div().Id("keep").Role(AccessibilityRole.Button).AriaLabel("Keep").W(120).H(24).Bg(new Rgba(0.8f, 0.85f, 1, 1))
                .OnClick(cx.Listener<ClickEvent>((_, _, _, _) => { })))
            .Child(ShowExtra
                ? Ui.Div().Id("extra").Role(AccessibilityRole.Button).AriaLabel("Extra").W(120).H(24).Bg(new Rgba(0.9f, 0.8f, 0.8f, 1))
                    .OnClick(cx.Listener<ClickEvent>((_, _, _, _) => { }))
                : Ui.Div().Id("gap").W(120).H(24))
            // Lane W3: a secure (password) field; its text never reaches the platform layer (core exports ValueLength only).
            .Child(Ui.Div().Id("pw").Role(AccessibilityRole.TextInput).AriaLabel("Password").AriaValue("hunter2😀").AriaSecure().W(120).H(24)
                .Bg(new Rgba(0.95f, 0.95f, 0.95f, 1)));
}

/// <summary>
/// Lane W1: the UI Automation COM boundary (UiaCom, UiaTextRange) and the provider lifecycle.
/// "boundary/*" tests are portable: they build the real provider objects and call every vtable slot through its function pointer,
/// exactly as UIAutomationCore would, so they also run on macOS/Linux (no UIA, no window: elements without a live tree).
/// "lifecycle/*" and "regression/*" need Windows (a real HWND, UIAutomationCore). In-process calls only: no Narrator, no screen reader.
/// </summary>
#pragma warning disable CA1416 // the boundary tests never call into Windows APIs on other OSes (any P/Invoke that is reached fails inside the guard)
static unsafe class AccessibilityBoundaryTests
{
    const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (UI Automation)");
    }

    /// <summary>Every [UnmanagedCallersOnly] method of the bridge (reflection over the two COM classes).</summary>
    static List<MethodInfo> UnmanagedEntryMethods() =>
        [.. typeof(UiaCom).GetMethods(All).Concat(typeof(UiaTextRange).GetMethods(All)).Where(m => m.IsDefined(typeof(UnmanagedCallersOnlyAttribute), false))];

    static MethodInfo MethodOf(UiaEntryPoint e, List<MethodInfo> methods) =>
        methods.FirstOrDefault(m => m.DeclaringType == e.Owner && m.Name == e.Method)
        ?? throw new AssertionException($"{e.Interface} slot {e.Slot}: {e.Owner.Name}.{e.Method} is not an [UnmanagedCallersOnly] method");

    /// <summary>Argument shape after "self": p pointer/nint, i int, d double, V VARIANT by value, P UiaPoint by value.</summary>
    static string Shape(MethodInfo m) => new string(m.GetParameters().Skip(1).Select(p => p.ParameterType switch
    {
        var t when t.IsPointer || t == typeof(nint) => 'p',
        var t when t == typeof(int) => 'i',
        var t when t == typeof(double) => 'd',
        var t when t == typeof(VARIANT) => 'V',
        var t when t == typeof(UiaPoint) => 'P',
        _ => '?',
    }).ToArray());

    /// <summary>True when the last parameter is an out-pointer (SetValue's char* is an input string).</summary>
    static bool HasOut(MethodInfo m) => Shape(m).EndsWith('p') && m.Name != "SetValue" && m.Name != "QueryInterface";

    static Type OutElement(MethodInfo m) => m.GetParameters()[^1].ParameterType.GetElementType()!;

    static readonly HashSet<string> s_shapes = ["", "p", "pp", "ip", "iip", "ddp", "d", "i", "Pp", "ipip", "iVip", "piip", "iiip", "ipi"];

    /// <summary>Calls vtable slot fn with benign arguments (ints 0, input pointers null) and outp as the out-parameter.</summary>
    static int Call(void* fn, void* self, MethodInfo m, void* outp)
    {
        switch (Shape(m))
        {
            case "": return m.ReturnType == typeof(uint) ? (int)((delegate* unmanaged<void*, uint>)fn)(self) : ((delegate* unmanaged<void*, int>)fn)(self);
            case "p": return ((delegate* unmanaged<void*, void*, int>)fn)(self, outp);
            case "pp":
                if (m.Name == "QueryInterface") { var g = Iid.IID_IUnknown; return ((delegate* unmanaged<void*, Guid*, void*, int>)fn)(self, &g, outp); }
                return ((delegate* unmanaged<void*, void*, void*, int>)fn)(self, null, outp);
            case "ip": return ((delegate* unmanaged<void*, int, void*, int>)fn)(self, 0, outp);
            case "iip": return ((delegate* unmanaged<void*, int, int, void*, int>)fn)(self, 0, 0, outp);
            case "ddp": return ((delegate* unmanaged<void*, double, double, void*, int>)fn)(self, 0, 0, outp);
            case "d": return ((delegate* unmanaged<void*, double, int>)fn)(self, 0);
            case "i": return ((delegate* unmanaged<void*, int, int>)fn)(self, 0);
            case "Pp": return ((delegate* unmanaged<void*, UiaPoint, void*, int>)fn)(self, default, outp);
            case "ipip": return ((delegate* unmanaged<void*, int, void*, int, void*, int>)fn)(self, 0, null, 0, outp);
            case "iVip": return ((delegate* unmanaged<void*, int, VARIANT, int, void*, int>)fn)(self, 0, default, 0, outp);
            case "piip": return ((delegate* unmanaged<void*, nint, int, int, void*, int>)fn)(self, 0, 0, 0, outp);
            case "iiip": return ((delegate* unmanaged<void*, int, int, int, void*, int>)fn)(self, 0, 0, 0, outp);
            case "ipi": return ((delegate* unmanaged<void*, int, void*, int, int>)fn)(self, 0, null, 0);
            default: throw new AssertionException($"no invoker for {m.Name} shape '{Shape(m)}'");
        }
    }

    /// <summary>The interface pointer an entry is called on: a provider interface of a UiaCom object, or a text range object.</summary>
    static void* Self(UiaEntryPoint e, nint* obj, void* range) => e.InterfaceIndex == UiaTextRange.InterfaceIndex ? range : UiaCom.Iface(obj, e.InterfaceIndex);
    /// <summary>The function pointer in the entry's vtable slot.</summary>
    static void* Fn(UiaEntryPoint e) => (e.InterfaceIndex == UiaTextRange.InterfaceIndex ? UiaTextRange.Vtable : UiaCom.Vtable(e.InterfaceIndex))[e.Slot];

    const uint Sentinel = 0xCDCDCDCD;
    static bool OutIsEmpty(Type elem, byte* buf) =>
        elem.IsPointer || elem == typeof(nint) ? *(nint*)buf == 0
        : elem == typeof(VARIANT) ? ((VARIANT*)buf)->vt == 0 && ((VARIANT*)buf)->ptr == 0
        : *(uint*)buf != Sentinel; // written to the method's documented default

    static string Hr(int hr) => $"0x{hr:X8}";

    public static void Register(TestRegistry t)
    {
        t.Group("boundary", t =>
        {
            t.Test("every [UnmanagedCallersOnly] method of the UIA bridge sits in a provider vtable slot, and every slot is a listed entry point", () =>
            {
                var methods = UnmanagedEntryMethods();
                Assert.True(methods.Count > 0, "reflection found no [UnmanagedCallersOnly] methods (metadata trimmed?)");
                var entries = UiaBoundary.EntryPoints;
                for (int k = 0; k <= UiaTextRange.InterfaceIndex; k++)
                {
                    int size = k == UiaTextRange.InterfaceIndex ? UiaTextRange.VtableSize : UiaCom.VtableSize(k);
                    void** vt = k == UiaTextRange.InterfaceIndex ? UiaTextRange.Vtable : UiaCom.Vtable(k);
                    var slots = entries.Where(e => e.InterfaceIndex == k).Select(e => e.Slot).OrderBy(s => s).ToList();
                    Assert.SequenceEqual(Enumerable.Range(0, size), slots, $"interface {k}: every slot listed exactly once");
                    for (int s = 0; s < size; s++) Assert.True(vt[s] != null, $"interface {k} slot {s} is filled");
                }
                var listed = entries.Select(e => (e.Owner, e.Method)).Distinct().ToHashSet();
                var declared = methods.Select(m => (m.DeclaringType!, m.Name)).ToHashSet();
                Assert.Equal("", string.Join(", ", declared.Except(listed).Select(x => x.Item2)), "[UnmanagedCallersOnly] methods missing from every vtable");
                Assert.Equal("", string.Join(", ", listed.Except(declared).Select(x => x.Item2)), "vtable entries without an [UnmanagedCallersOnly] method");
                // one function pointer per method, one method per function pointer
                var byMethod = entries.GroupBy(e => (e.Owner, e.Method)).ToDictionary(g => g.Key, g => g.Select(e => (nint)Fn(e)).Distinct().ToList());
                foreach (var (key, fns) in byMethod) Assert.Equal(1, fns.Count, $"{key.Method} has one entry point");
                Assert.Equal(byMethod.Count, byMethod.Values.Select(f => f[0]).Distinct().Count(), "distinct methods have distinct entry points");
                foreach (var e in entries) Assert.True(s_shapes.Contains(Shape(MethodOf(e, methods))), $"{e.Method}: shape '{Shape(MethodOf(e, methods))}' has an invoker");
                Console.WriteLine($"   {entries.Count} vtable slots over {UiaTextRange.InterfaceIndex + 1} interfaces, {declared.Count} [UnmanagedCallersOnly] methods");
            });

            t.Test("removed (disconnected) elements answer UIA_E_ELEMENTNOTAVAILABLE from every provider method and reset its out-parameter", () =>
            {
                var methods = UnmanagedEntryMethods();
                long faults = UiaBoundary.Faults, rejected = UiaBoundary.Rejected;
                var dead = new UiaElement(null!, "gone", 7) { Alive = false };
                nint* obj = UiaCom.Create(dead);
                void* range = UiaTextRange.Create(new UiaTextRange(dead, 0, 0));
                byte* buf = (byte*)NativeMemory.AllocZeroed(64);
                int checkedSlots = 0;
                try
                {
                    foreach (var e in UiaBoundary.EntryPoints.Where(e => e.Slot >= 3))
                    {
                        var m = MethodOf(e, methods);
                        void* self = Self(e, obj, range), fn = Fn(e);
                        new Span<byte>(buf, 64).Fill(0xCD);
                        int hr = Call(fn, self, m, buf);
                        int expected = e.Method == "GetProviderOptions" ? UiaCom.S_OK : UiaIds.UIA_E_ELEMENTNOTAVAILABLE;
                        Assert.Equal(Hr(expected), Hr(hr), $"{e.Interface}.{e.Method} on a removed element");
                        if (HasOut(m) && hr < 0) Assert.True(OutIsEmpty(OutElement(m), buf), $"{e.Method}: out-parameter reset on failure");
                        checkedSlots++;
                    }
                    Assert.Equal(UiaIds.ProviderOptions_ServerSideProvider, Probe(obj, UiaCom.Simple, Vt.IRawElementProviderSimple.get_ProviderOptions, buf));
                    // COM identity still holds for a removed element; pattern interfaces are gone.
                    void* p = null;
                    var frag = Iid.IID_IRawElementProviderFragment; var invoke = Iid.IID_IInvokeProvider;
                    var qi = (delegate* unmanaged<void*, Guid*, void**, int>)UiaCom.Vtable(UiaCom.Simple)[0];
                    Assert.Equal(UiaCom.S_OK, qi(UiaCom.Iface(obj, UiaCom.Simple), &frag, &p), "QI(Fragment) on a removed element");
                    Assert.True(p == UiaCom.Iface(obj, UiaCom.Fragment), "same object");
                    Assert.Equal(2L, UiaCom.RefCount(obj), "QI took a reference");
                    UiaCom.Release(obj);
                    Assert.Equal(UiaCom.E_NOINTERFACE, qi(UiaCom.Iface(obj, UiaCom.Simple), &invoke, &p), "no Invoke pattern on a removed element");
                    Assert.True(p == null, "QI failure nulls ppv");
                    Assert.Equal(0L, UiaBoundary.Faults - faults, "a removed element is not a fault");
                    Assert.Equal(0L, UiaBoundary.Rejected - rejected, "nothing rejected");
                    Console.WriteLine($"   {checkedSlots} provider and text-range methods answered UIA_E_ELEMENTNOTAVAILABLE (get_ProviderOptions: S_OK)");
                }
                finally
                {
                    NativeMemory.Free(buf);
                    UiaCom.Release(obj);
                    ((delegate* unmanaged<void*, uint>)UiaTextRange.Vtable[2])(range);
                }
            });

            t.Test("null out-pointers and null interface pointers are rejected with E_INVALIDARG (QueryInterface ppv: E_POINTER) before provider code runs", () =>
            {
                var methods = UnmanagedEntryMethods();
                long faults = UiaBoundary.Faults, rejected = UiaBoundary.Rejected;
                var orphan = new UiaElement(null!, "orphan", 9); // alive, but without a tree: any provider code that ran would throw
                nint* obj = UiaCom.Create(orphan);
                void* range = UiaTextRange.Create(new UiaTextRange(orphan, 0, 0));
                byte* buf = (byte*)NativeMemory.AllocZeroed(64);
                int nullOut = 0, nullSelf = 0;
                try
                {
                    foreach (var e in UiaBoundary.EntryPoints)
                    {
                        var m = MethodOf(e, methods);
                        void* self = Self(e, obj, range), fn = Fn(e);
                        if (HasOut(m))
                        {
                            Assert.Equal(Hr(UiaCom.E_INVALIDARG), Hr(Call(fn, self, m, null)), $"{e.Interface}.{e.Method}(ret = null)");
                            nullOut++;
                        }
                        if (e.Slot == 1 || e.Slot == 2) Assert.Equal(0, Call(fn, null, m, null), $"{e.Method}(null) returns 0");
                        else if (e.Slot >= 3 || e.Method == "QueryInterface")
                        {
                            Assert.Equal(Hr(UiaCom.E_INVALIDARG), Hr(Call(fn, null, m, buf)), $"{e.Interface}.{e.Method}(self = null)");
                            nullSelf++;
                        }
                    }
                    var iid = Iid.IID_IUnknown;
                    var qi = (delegate* unmanaged<void*, Guid*, void**, int>)UiaCom.Vtable(UiaCom.Simple)[0];
                    Assert.Equal(Hr(UiaBoundary.E_POINTER), Hr(qi(UiaCom.Iface(obj, UiaCom.Simple), &iid, null)), "QI(ppv = null)");
                    void* p = (void*)1;
                    Assert.Equal(Hr(UiaCom.E_INVALIDARG), Hr(qi(UiaCom.Iface(obj, UiaCom.Simple), null, &p)), "QI(iid = null)");
                    Assert.True(p == null, "ppv cleared");
                    Assert.Equal(0L, UiaBoundary.Faults - faults, "rejections never reach provider code");
                    Assert.True(UiaBoundary.Rejected - rejected >= nullOut + nullSelf, $"every rejection is counted ({UiaBoundary.Rejected - rejected})");
                    Console.WriteLine($"   {nullOut} out-parameters and {nullSelf} entry points checked with null; rejected={UiaBoundary.Rejected - rejected}");
                }
                finally { NativeMemory.Free(buf); UiaCom.Release(obj); ((delegate* unmanaged<void*, uint>)UiaTextRange.Vtable[2])(range); }
            });

            t.Test("a provider method that throws returns a failure HRESULT, resets its out-parameter and is recorded; no exception leaves the vtable call", () =>
            {
                var methods = UnmanagedEntryMethods();
                long faults = UiaBoundary.Faults;
                var orphan = new UiaElement(null!, "orphan", 11); // alive, no owner: tree lookups throw NullReferenceException inside the guard
                nint* obj = UiaCom.Create(orphan);
                void* range = UiaTextRange.Create(new UiaTextRange(orphan, 0, 0));
                byte* buf = (byte*)NativeMemory.AllocZeroed(64);
                int calls = 0, failed = 0, efail = 0;
                var outcomes = new List<string>();
                try
                {
                    foreach (var e in UiaBoundary.EntryPoints.Where(e => e.Slot >= 3))
                    {
                        var m = MethodOf(e, methods);
                        void* self = Self(e, obj, range), fn = Fn(e);
                        new Span<byte>(buf, 64).Fill(0xCD);
                        int hr = Call(fn, self, m, buf); // an escaping exception would fail this test (JIT) or kill the process (AOT)
                        calls++;
                        Assert.True(hr == UiaCom.S_OK || hr < 0, $"{e.Method}: S_OK or a failure HRESULT, got {Hr(hr)}");
                        if (hr < 0)
                        {
                            failed++;
                            if (hr == UiaCom.E_FAIL) efail++;
                            if (HasOut(m)) Assert.True(OutIsEmpty(OutElement(m), buf), $"{e.Method}: out-parameter reset after {Hr(hr)}");
                        }
                        outcomes.Add($"{e.Method}={(hr == 0 ? "ok" : Hr(hr))}");
                    }
                    // QueryInterface for a pattern consults the (missing) tree: guarded too.
                    var invoke = Iid.IID_IInvokeProvider;
                    void* p = (void*)1;
                    int qhr = ((delegate* unmanaged<void*, Guid*, void**, int>)UiaCom.Vtable(UiaCom.Simple)[0])(UiaCom.Iface(obj, UiaCom.Simple), &invoke, &p);
                    Assert.Equal(Hr(UiaCom.E_FAIL), Hr(qhr), "QI(Invoke) with a throwing Supports()");
                    Assert.True(p == null, "QI failure nulls ppv");
                    long recorded = UiaBoundary.Faults - faults;
                    Assert.True(efail >= 20, $"most provider methods reached the throwing tree lookup ({efail} E_FAIL)");
                    Assert.True(recorded >= efail + 1, $"every E_FAIL is a recorded fault (faults {recorded}, E_FAIL {efail} + QI)");
                    Assert.True(UiaBoundary.Recent.Any(r => r.StartsWith("fault GetPropertyValue: NullReferenceException", StringComparison.Ordinal)), "fault log names the entry point and exception");
                    Console.WriteLine($"   {calls} calls: {failed} failed ({efail} E_FAIL), {recorded} faults recorded; e.g. {string.Join(" ", outcomes.Take(6))}");
                }
                finally { NativeMemory.Free(buf); UiaCom.Release(obj); ((delegate* unmanaged<void*, uint>)UiaTextRange.Vtable[2])(range); }
            });

            t.Test("an invalid non-null out-pointer faults on its first write: failure HRESULT, one recorded fault per call, never written again from the handler (lane W3: AOT 0xC0000409)", () =>
            {
                // The a Windows test VM Native AOT crash: the catch handler wrote through ret again after the write through ret was what faulted; that
                // second fault inside the handler left the [UnmanagedCallersOnly] method. Null-page address: a NullReferenceException on
                // every OS (Windows: < 64 KiB, the a Windows test VM value 10007; elsewhere 0x10, inside the first page).
                var methods = UnmanagedEntryMethods();
                var bogus = (void*)(OperatingSystem.IsWindows() ? 10007 : 0x10);
                var orphan = new UiaElement(null!, "orphan", 13);
                nint* obj = UiaCom.Create(orphan);
                void* range = UiaTextRange.Create(new UiaTextRange(orphan, 0, 0));
                int calls = 0;
                try
                {
                    foreach (var e in UiaBoundary.EntryPoints.Where(e => e.Method == "QueryInterface" || e.Slot >= 3))
                    {
                        var m = MethodOf(e, methods);
                        if (e.Method != "QueryInterface" && !HasOut(m)) continue;
                        long before = UiaBoundary.Faults;
                        int hr = Call(Fn(e), Self(e, obj, range), m, bogus); // the process dying here is the failure (AOT)
                        Assert.Equal(Hr(UiaCom.E_FAIL), Hr(hr), $"{e.Interface}.{e.Method}(ret = {(nint)bogus})");
                        Assert.Equal(1L, UiaBoundary.Faults - before, $"{e.Interface}.{e.Method}: exactly one recorded fault");
                        Assert.True(UiaBoundary.Recent[^1].Contains("NullReferenceException"), UiaBoundary.Recent[^1]);
                        calls++;
                    }
                    Assert.True(calls >= 60, $"every out-parameter entry point was called ({calls})");
                    Console.WriteLine($"   {calls} entry points called with out-pointer {(nint)bogus}: E_FAIL, one fault each, process alive");
                }
                finally { UiaCom.Release(obj); ((delegate* unmanaged<void*, uint>)UiaTextRange.Vtable[2])(range); }
            });

            t.Test("IDropTarget guard: an invalid effect pointer gives E_UNEXPECTED without a second write; a throwing body resets a valid effect to DROPEFFECT_NONE", () =>
            {
                var bogus = (uint*)(OperatingSystem.IsWindows() ? 10007 : 0x10);
                int bodyRuns = 0;
                Assert.Equal(Hr(unchecked((int)0x8000FFFF)), Hr(Gpx.Platform.Windows.Input.DropTarget.Guard(null, bogus, _ => { bodyRuns++; return 1; })), "bogus effect");
                Assert.Equal(0, bodyRuns, "the body never runs when the effect pointer faults");
                uint effect = 7;
                Assert.Equal(Hr(unchecked((int)0x8000FFFF)), Hr(Gpx.Platform.Windows.Input.DropTarget.Guard(null, &effect, _ => throw new InvalidOperationException("drop handler"))), "throwing body");
                Assert.Equal(0u, effect, "effect reset to DROPEFFECT_NONE");
                Assert.Equal(0, Gpx.Platform.Windows.Input.DropTarget.Guard(null, &effect, w => w is null ? 5u : 0u), "S_OK");
                Assert.Equal(5u, effect, "the body's effect");
                Assert.Equal(0, Gpx.Platform.Windows.Input.DropTarget.Guard(null, null, _ => 3u), "null effect (DragLeave)");
            });

            t.Test("secure (password) nodes: UIA value is one U+2022 per grapheme (ValueLength), never the text; other nodes expose their value", () =>
            {
                AccessibilityNode Node(string? value, bool secure, int? length) => new(0, -1, "f", null, AccessibilityRole.TextInput, "Password", null, value,
                    null, null, null, null, null, false, null, null, null, null, null, null, null, null, null, null, null, new Bounds(0, 0, 10, 10), false, AccessibilityActions.None)
                    { IsSecure = secure, ValueLength = length };
                Assert.Equal("\u2022\u2022\u2022\u2022\u2022\u2022\u2022", UiaElement.ExposedValue(Node(null, true, 7)));
                Assert.Equal("", UiaElement.ExposedValue(Node(null, true, null)));
                Assert.Equal("", UiaElement.ExposedValue(Node(null, true, -1)));
                Assert.Equal("hunter2", UiaElement.ExposedValue(Node("hunter2", false, null)));
                Assert.Equal("", UiaElement.ExposedValue(Node(null, false, null)));
                // even a (malformed) secure node that still carries a value never exposes it
                Assert.Equal("\u2022\u2022", UiaElement.ExposedValue(Node("ab", true, 2)));
            });

            t.Test("HRESULT policy: element gone → UIA_E_ELEMENTNOTAVAILABLE, ArgumentException → E_INVALIDARG, out of memory → E_OUTOFMEMORY, anything else → E_FAIL", () =>
            {
                Assert.Equal(UiaIds.UIA_E_ELEMENTNOTAVAILABLE, UiaBoundary.HResultFor(new NullReferenceException(), elementGone: true));
                Assert.Equal(UiaBoundary.E_INVALIDARG, UiaBoundary.HResultFor(new ArgumentOutOfRangeException("x"), elementGone: false));
                Assert.Equal(UiaBoundary.E_OUTOFMEMORY, UiaBoundary.HResultFor(new OutOfMemoryException(), elementGone: false));
                Assert.Equal(UiaBoundary.E_FAIL, UiaBoundary.HResultFor(new NullReferenceException(), elementGone: false));
                Assert.Equal(UiaBoundary.E_FAIL, UiaBoundary.HResultFor(new DllNotFoundException(), elementGone: false));
            });
        });

        t.Group("regression", t =>
        {
            W(t, "a Windows test VM crash: an IRawElementProviderSimple slot called on a Fragment pointer reaches GetRuntimeId with a bogus out-pointer; it now fails with E_FAIL instead of killing the process", () =>
            {
                // RESULTS-WINDOWS.md bug 2: the Grid/Table test called vtable slot 4 (Simple::GetPatternProvider) on the Fragment pointer
                // Navigate returns; slot 4 of IRawElementProviderFragment is GetRuntimeId, which got ret = (nint*)UIA_GridItemPatternId and
                // wrote through it outside any try block (NullReferenceException out of an [UnmanagedCallersOnly] method).
                using var f = new LifecycleHost();
                long faults = UiaBoundary.Faults;
                void* frag = f.A11y.Element(f.NodeId("Keep")).Ref(UiaCom.Fragment);
                void* unused = null;
                int hr = ((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(frag)[Vt.IRawElementProviderSimple.GetPatternProvider])(frag, UiaIds.UIA_GridItemPatternId, &unused);
                Assert.Equal(Hr(UiaCom.E_FAIL), Hr(hr), "the fault became E_FAIL");
                Assert.Equal(1L, UiaBoundary.Faults - faults, "one recorded fault");
                Assert.True(UiaBoundary.Recent[^1].StartsWith("fault GetRuntimeId: NullReferenceException", StringComparison.Ordinal), UiaBoundary.Recent[^1]);
                Com.Release(frag);
            });
        });

        t.Group("secure", t =>
        {
            W(t, "a secure TextInput: UIA_IsPasswordPropertyId TRUE; Value pattern, ValueValue property and TextPattern give U+2022 bullets, never the text", () =>
            {
                using var f = new LifecycleHost();
                long faults = UiaBoundary.Faults;
                var node = f.A11y.Tree.Nodes.First(n => n.Label == "Password");
                Assert.True(node.IsSecure && node.Value is null && node.ValueLength == 8, $"core exported a secure node without its value ({node.ValueLength})");
                var el = f.A11y.Element(node.Id);
                void* simple = el.Ref(UiaCom.Simple);
                string bullets = new('\u2022', 8);
                try
                {
                    VARIANT v = default;
                    Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(simple)[Vt.IRawElementProviderSimple.GetPropertyValue])(simple, UiaIds.UIA_IsPasswordPropertyId, &v), "IsPassword");
                    Assert.True(v.vt == VARIANT.VT_BOOL && v.boolVal == -1, $"IsPassword VT_BOOL TRUE (vt {v.vt}, {v.boolVal})");
                    Assert.Equal(bullets, PropString(simple, UiaIds.UIA_ValueValuePropertyId), "ValueValue");
                    Assert.Equal(UiaIds.UIA_EditControlTypeId, PropInt(simple, UiaIds.UIA_ControlTypePropertyId), "still an Edit control");

                    void* vp = null;
                    Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simple)[Vt.IRawElementProviderSimple.GetPatternProvider])(simple, UiaIds.UIA_ValuePatternId, &vp), "GetPatternProvider(Value)");
                    Assert.True(vp != null, "Value pattern");
                    nint b = 0;
                    Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(vp)[Vt.IValueProvider.get_Value])(vp, &b), "get_Value");
                    var value = OleAut32.FromBstr(b); OleAut32.SysFreeString(b);
                    Assert.Equal(bullets, value, "ValuePattern.Value");
                    Com.Release(vp);

                    void* tp = null;
                    Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simple)[Vt.IRawElementProviderSimple.GetPatternProvider])(simple, UiaIds.UIA_TextPatternId, &tp), "GetPatternProvider(Text)");
                    Assert.True(tp != null, "TextPattern");
                    void* doc = null;
                    Com.Hr(((delegate* unmanaged[Stdcall]<void*, void**, int>)V(tp)[Vt.ITextProvider.get_DocumentRange])(tp, &doc), "DocumentRange");
                    nint tb = 0;
                    Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, nint*, int>)V(doc)[Vt.ITextRangeProvider.GetText])(doc, -1, &tb), "GetText");
                    var text = OleAut32.FromBstr(tb) ?? ""; OleAut32.SysFreeString(tb);
                    Assert.True(text.Length > 0 && text.All(c => c == '\u2022'), $"document text is bullets only ({text.Length} chars)");
                    Assert.False(text.Contains("hunter", StringComparison.Ordinal), "the secret never appears");
                    Com.Release(doc); Com.Release(tp);
                    Assert.Equal(0L, UiaBoundary.Faults - faults, "no faults");
                }
                finally { Com.Release(simple); }
            });
        });

        t.Group("lifecycle", t =>
        {
            W(t, "a node removed by a re-render is disconnected; a stale provider held by a client answers UIA_E_ELEMENTNOTAVAILABLE on every interface and is freed by the client's last Release", () =>
            {
                using var f = new LifecycleHost();
                long faults = UiaBoundary.Faults;
                string extraId = f.NodeId("Extra");
                var el = f.A11y.Element(extraId);
                void* simple = el.Ref(UiaCom.Simple);
                void* frag = QI(simple, Iid.IID_IRawElementProviderFragment);
                Assert.Equal("Extra", PropString(simple, UiaIds.UIA_NamePropertyId));
                Assert.True(f.A11y.IsRegistered(el), "registered while its node is in the tree");
                int disconnectedBefore = f.A11y.ElementsDisconnected;

                f.SetExtra(false);
                Assert.False(el.Alive, "element disconnected after the re-render");
                Assert.Equal(disconnectedBefore + 1, f.A11y.ElementsDisconnected, "one element disconnected");
                // Precise, not a global count: on an interactive desktop OS-side UIA clients (WM_GETOBJECT from ctfmon, explorer, …) may
                // register elements for live nodes at any time (a Windows test VM console session, lane W3).
                Assert.False(f.A11y.IsRegistered(el), "the removed element is no longer registered");
                var leaked = f.A11y.RegisteredOutsideTree();
                Assert.Equal(0, leaked.Count, "no registered element outside the served tree: " + string.Join(", ", leaked));
                Assert.True(f.A11y.Element(extraId) is { Alive: false } ghost && !ReferenceEquals(ghost, el), "a lookup of the removed id yields a dead, unregistered element");
                // The client's two references are the only ones left: the element released its own when it disconnected.
                Assert.Equal(2L, UiaCom.RefCount((nint*)simple), "only the client's references remain");

                VARIANT v = default;
                Assert.Equal(Hr(UiaIds.UIA_E_ELEMENTNOTAVAILABLE), Hr(((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(simple)[Vt.IRawElementProviderSimple.GetPropertyValue])(simple, UiaIds.UIA_NamePropertyId, &v)), "GetPropertyValue");
                Assert.Equal(0, (int)v.vt);
                void* nav = (void*)1;
                Assert.Equal(Hr(UiaIds.UIA_E_ELEMENTNOTAVAILABLE), Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(frag)[Vt.IRawElementProviderFragment.Navigate])(frag, UiaIds.NavigateDirection_Parent, &nav)), "Navigate");
                Assert.True(nav == null, "Navigate out reset");
                nint rid = 1;
                Assert.Equal(Hr(UiaIds.UIA_E_ELEMENTNOTAVAILABLE), Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(frag)[Vt.IRawElementProviderFragment.GetRuntimeId])(frag, &rid)), "GetRuntimeId");
                Assert.Equal((nint)0, rid);
                void* pattern = null;
                Assert.Equal(UiaCom.E_NOINTERFACE, Com.QueryInterface(simple, Iid.IID_IInvokeProvider, &pattern), "pattern interfaces are gone");
                Assert.Equal(Hr(UiaIds.UIA_E_ELEMENTNOTAVAILABLE), Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(frag)[Vt.IRawElementProviderFragment.SetFocus])(frag)), "SetFocus");
                Com.Release(frag);
                Assert.Equal(1L, UiaCom.RefCount((nint*)simple));
                Com.Release(simple); // last reference: frees the object and its GCHandle (no crash = refcounting holds)

                f.SetExtra(true);
                var again = f.A11y.Element(f.NodeId("Extra"));
                Assert.True(again.Alive && !ReferenceEquals(again, el), "re-adding the node creates a new live element");
                void* s2 = again.Ref(UiaCom.Simple);
                Assert.Equal("Extra", PropString(s2, UiaIds.UIA_NamePropertyId));
                Com.Release(s2);
                Assert.Equal(0L, UiaBoundary.Faults - faults, "no faults on the way");
            });

            W(t, "a real UIA client (CUIAutomation, MTA thread) holding an element whose node was removed gets UIA_E_ELEMENTNOTAVAILABLE, and the process lives", () =>
            {
                using var f = new LifecycleHost();
                long faults = UiaBoundary.Faults;
                nint hwnd = f.Native.Hwnd;
                string? error = null;
                int hrBefore = -1, hrAfter = 0;
                string? nameBefore = null;
                var ready = new ManualResetEventSlim();
                var removed = new ManualResetEventSlim();
                var done = new ManualResetEventSlim();
                var client = new Thread(() =>
                {
                    Unk* uia = null, root = null, cond = null, all = null, extra = null;
                    try
                    {
                        Com.Hr(Ole32.CoInitializeEx(null, Ole32.COINIT_MULTITHREADED), "CoInitializeEx");
                        var clsid = Ole32.CLSID_CUIAutomation; var iid = Iid.IID_IUIAutomation;
                        Com.Hr(Ole32.CoCreateInstance(&clsid, null, Ole32.CLSCTX_INPROC_SERVER, &iid, (void**)&uia), "CoCreateInstance(CUIAutomation)");
                        Com.Hr(UiaClient.ElementFromHandle(uia, hwnd, &root), "ElementFromHandle");
                        Com.Hr(UiaClient.CreateTrueCondition(uia, &cond), "CreateTrueCondition");
                        Com.Hr(UiaClient.FindAll(root, UiaIds.TreeScope_Descendants, cond, &all), "FindAll");
                        int n = 0;
                        Com.Hr(UiaClient.get_Length(all, &n), "get_Length");
                        for (int i = 0; i < n && extra == null; i++)
                        {
                            Unk* el = null;
                            Com.Hr(UiaClient.GetElement(all, i, &el), "GetElement");
                            nint name = 0;
                            int hr = UiaClient.get_CurrentName(el, &name);
                            var s = OleAut32.FromBstr(name);
                            OleAut32.SysFreeString(name);
                            if (s == "Extra") { extra = el; hrBefore = hr; nameBefore = s; } else Com.Release(el);
                        }
                        if (extra == null) throw new InvalidOperationException("client did not find Extra");
                        ready.Set();
                        if (!removed.Wait(15000)) throw new TimeoutException("UI thread did not remove the node");
                        nint after = 0;
                        hrAfter = UiaClient.get_CurrentName(extra, &after);
                        OleAut32.SysFreeString(after);
                    }
                    catch (Exception e) { error = e.Message; }
                    finally
                    {
                        Com.Release(extra); Com.Release(all); Com.Release(cond); Com.Release(root); Com.Release(uia);
                        Ole32.CoUninitialize();
                        ready.Set();
                        done.Set();
                    }
                }) { IsBackground = true, Name = "uia-stale-client" };
                client.Start();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!ready.IsSet && sw.ElapsedMilliseconds < 15000) { Shared.Platform.PumpMessages(); Thread.Sleep(2); }
                f.SetExtra(false);
                removed.Set();
                while (!done.IsSet && sw.ElapsedMilliseconds < 30000) { Shared.Platform.PumpMessages(); Thread.Sleep(2); }
                Assert.True(done.IsSet, "client finished");
                Assert.Null(error);
                Console.WriteLine($"   before removal: hr={Hr(hrBefore)} name={nameBefore}; after: hr={Hr(hrAfter)}");
                Assert.Equal(0, hrBefore);
                Assert.Equal(Hr(UiaIds.UIA_E_ELEMENTNOTAVAILABLE), Hr(hrAfter), "stale element after removal");
                Assert.Equal(0L, UiaBoundary.Faults - faults, "no faults");
            });
        });
    }

    sealed class LifecycleHost : IDisposable
    {
        public readonly WindowHandle<RemovableForm> Handle;
        public readonly WindowsWindow Native;
        public readonly WindowsAccessibility A11y;
        public App App => Shared.Application.App;
        public LifecycleHost()
        {
            Handle = App.OpenWindow(new WindowOptions { Title = "gpx-a11y-lifecycle", Show = false, Focus = false, Bounds = new Bounds(new Point(90, 90), new Size(300, 160)) },
                (w, cx) => cx.New<RemovableForm>(_ => new RemovableForm()));
            Native = Shared.Platform.LastOpenedWindow ?? throw new InvalidOperationException("no native window");
            Handle.Window.AccessibilityActive = true;
            Frame();
            A11y = Native.UiAutomation ?? throw new AssertionException("core did not hand the accessibility tree to the Windows window");
        }
        public void Frame() { Shared.Pump(); Native.DrawNow(); Shared.Pump(); }
        public void SetExtra(bool show) { Handle.Update(App, (v, _, c) => { v.ShowExtra = show; c.Notify(); }); Frame(); }
        public string NodeId(string label) => (A11y.Tree.Nodes.FirstOrDefault(n => n.Label == label) ?? throw new AssertionException($"no node {label}")).Id;
        public void Dispose() { Native.Close(); Shared.Pump(); }
    }

    static nint* V(void* p) => *(nint**)p;
    static void* QI(void* p, Guid iid) { void* r = null; Com.Hr(Com.QueryInterface(p, iid, &r), "QueryInterface"); return r; }
    static string? PropString(void* simple, int prop)
    {
        VARIANT r = default;
        ((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(simple)[Vt.IRawElementProviderSimple.GetPropertyValue])(simple, prop, &r);
        if (r.vt != VARIANT.VT_BSTR) return null;
        var s = OleAut32.FromBstr(r.ptr);
        OleAut32.VariantClear(&r);
        return s;
    }

    static int? PropInt(void* simple, int prop)
    {
        VARIANT r = default;
        ((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(simple)[Vt.IRawElementProviderSimple.GetPropertyValue])(simple, prop, &r);
        return r.vt == VARIANT.VT_I4 ? r.lVal : null;
    }

    static int Probe(nint* obj, int k, int slot, byte* buf)
    {
        *(int*)buf = -1;
        ((delegate* unmanaged<void*, int*, int>)UiaCom.Vtable(k)[slot])(UiaCom.Iface(obj, k), (int*)buf);
        return *(int*)buf;
    }
}
#pragma warning restore CA1416
