using Gpx.Platform.Windows;
using Gpx.Platform.Windows.Accessibility;
using Gpx.Platform.Windows.Interop;
using Gpx.Testing;

namespace Gpx.Windows.Tests;

/// <summary>A small form with accessibility semantics (C's builders): a button, a check box and a labelled text field.</summary>
sealed class A11yForm : IRender<A11yForm>
{
    public int Saves;
    public bool Agreed;
    public readonly Entity<Gpx.Components.TextInput> Name;

    public A11yForm(Context<A11yForm> cx) { Name = Gpx.Components.TextInput.New(cx, placeholder: "Your name"); }

    public IIntoElement Render(Window window, Context<A11yForm> cx) =>
        Ui.Div().Id("form").Flex().FlexCol().Gap2().P4().SizeFull().Bg(Rgba.White)
            .Child(Ui.Div().Id("save").Role(AccessibilityRole.Button).AriaLabel("Save").AccessibilityId("save-button")
                .W(120).H(32).Bg(new Rgba(0.8f, 0.85f, 1, 1))
                .OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Saves++; c.Notify(); })))
            .Child(Ui.Div().Id("agree").Role(AccessibilityRole.CheckBox).AriaLabel("I agree").AriaToggled(Agreed)
                .W(120).H(24).Bg(Agreed ? new Rgba(0.6f, 0.9f, 0.6f, 1) : new Rgba(0.9f, 0.9f, 0.9f, 1))
                .OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Agreed = !self.Agreed; c.Notify(); })))
            .Child(Name);
}

/// <summary>Range, disclosure and tab semantics: a slider with Increment/Decrement handlers, a disclosure button and a two-tab list.</summary>
sealed class WidgetForm : IRender<WidgetForm>
{
    public double Volume = 40;
    public bool Open;
    public int Tab;

    public IIntoElement Render(Window window, Context<WidgetForm> cx)
    {
        var me = cx.Entity;
        return Ui.Div().Id("widgets").Flex().FlexCol().Gap2().P4().SizeFull().Bg(Rgba.White)
            .Child(Ui.Div().Id("volume").Role(AccessibilityRole.Slider).AriaLabel("Volume").AriaNumericValue(Volume, 0, 100, 10)
                .W(160).H(20).Bg(new Rgba(0.85f, 0.85f, 0.85f, 1))
                .OnAccessibilityAction(AccessibilityAction.Increment, (_, app) => me.Update(app, (s, c) => { s.Volume = Math.Min(100, s.Volume + 10); c.Notify(); }))
                .OnAccessibilityAction(AccessibilityAction.Decrement, (_, app) => me.Update(app, (s, c) => { s.Volume = Math.Max(0, s.Volume - 10); c.Notify(); })))
            .Child(Ui.Div().Id("details").Role(AccessibilityRole.Button).AriaLabel("Details").AriaExpanded(Open)
                .W(120).H(24).Bg(new Rgba(0.8f, 0.85f, 1, 1))
                .OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Open = !self.Open; c.Notify(); })))
            .Child(Ui.Div().Id("tabs").Role(AccessibilityRole.TabList).AriaLabel("Sections").Flex().Gap2()
                .Child(TabButton(cx, 0, "One"))
                .Child(TabButton(cx, 1, "Two")))
            // 3 x 2 grid with only rows 0 and 1 painted (row 2 is "virtualized"): rows carry the row index, cells the column.
            .Child(Ui.Div().Id("grid").Role(AccessibilityRole.Grid).AriaLabel("Scores").AriaGridSize(3, 2).Flex().FlexCol()
                .Child(Ui.Div().Id("header-row").Role(AccessibilityRole.Row).Flex()
                    .Child(Ui.Div().Id("head-name").Role(AccessibilityRole.ColumnHeader).AriaLabel("Name").AriaGridPosition(column: 0).W(60).H(16))
                    .Child(Ui.Div().Id("head-score").Role(AccessibilityRole.ColumnHeader).AriaLabel("Score").AriaGridPosition(column: 1).W(60).H(16)))
                .Child(GridRow(0, "Ann", "12")).Child(GridRow(1, "Bob", "7")));
    }

    static Div GridRow(int row, string name, string score) =>
        Ui.Div().Id("row-" + row).Role(AccessibilityRole.Row).AriaGridPosition(row: row).Flex()
            .Child(Ui.Div().Id($"cell-{row}-0").Role(AccessibilityRole.Cell).AriaLabel(name).AriaGridPosition(column: 0).W(60).H(16))
            .Child(Ui.Div().Id($"cell-{row}-1").Role(AccessibilityRole.Cell).AriaLabel(score).AriaGridPosition(column: 1).W(60).H(16));

    Div TabButton(Context<WidgetForm> cx, int index, string label) =>
        Ui.Div().Id("tab-" + index).Role(AccessibilityRole.Tab).AriaLabel(label).AriaSelected(Tab == index).AriaPositionInSet(index + 1, 2)
            .W(60).H(24).Bg(Tab == index ? new Rgba(0.6f, 0.8f, 1, 1) : new Rgba(0.9f, 0.9f, 0.9f, 1))
            .OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self.Tab = index; c.Notify(); }));
}

/// <summary>
/// W7: UI Automation export. Two levels: (1) our provider objects called through their COM vtables exactly as UIAutomationCore
/// calls them (no OS client involved), and (2) the real UIA client (CUIAutomation, UIAutomationCore.dll) walking our window from
/// a background MTA thread while the UI thread pumps messages — what Narrator/Accessibility Insights do, minus speech.
/// Synthetic/in-process: no Narrator run, no screen reader, no OS permission. Narrator itself is the interactive-console lane.
/// </summary>
#pragma warning disable CA1416 // every body runs only on Windows
static unsafe class AccessibilityTests
{
    static void W(TestRegistry t, string name, Action body)
    {
        if (OperatingSystem.IsWindows()) t.Test(name, body);
        else t.Skip(name, "Windows only (UI Automation)");
    }

    sealed class Form : IDisposable
    {
        public readonly WindowHandle<A11yForm> Handle;
        public readonly WindowsWindow Native;
        public readonly WindowsAccessibility A11y;
        public App App => Shared.Application.App;
        public A11yForm View => Handle.Read(App);
        public Form()
        {
            Gpx.Components.TextInput.DefaultBlinkInterval = null;
            Handle = App.OpenWindow(new WindowOptions { Title = "gpx-a11y-test", Show = false, Focus = false, Bounds = new Bounds(new Point(70, 70), new Size(360, 240)) },
                (w, cx) => cx.New<A11yForm>(c => new A11yForm(c)));
            Native = Shared.Platform.LastOpenedPlatformWindow as WindowsWindow ?? throw new InvalidOperationException("no native window");
            Frame();
            // No test wiring: core hands the tree to IPlatformWindow.Accessibility on the first frame, the Windows window builds its
            // UIA provider from it.
            A11y = Native.UiAutomation ?? throw new AssertionException("core did not hand the accessibility tree to the Windows window");
        }
        public void Frame() { Shared.Pump(); Native.DrawNow(); Shared.Pump(); }
        public void Dispose() { Native.Close(); Shared.Pump(); }
    }

    sealed class WidgetHost : IDisposable
    {
        public readonly WindowHandle<WidgetForm> Handle;
        public readonly WindowsWindow Native;
        public readonly WindowsAccessibility A11y;
        public App App => Shared.Application.App;
        public WidgetForm View => Handle.Read(App);
        public WidgetHost()
        {
            Handle = App.OpenWindow(new WindowOptions { Title = "gpx-a11y-widgets", Show = false, Focus = false, Bounds = new Bounds(new Point(80, 80), new Size(360, 200)) },
                (w, cx) => cx.New<WidgetForm>(_ => new WidgetForm()));
            Native = Shared.Platform.LastOpenedPlatformWindow as WindowsWindow ?? throw new InvalidOperationException("no native window");
            Handle.Window.AccessibilityActive = true;
            Frame();
            A11y = Native.UiAutomation ?? throw new AssertionException("core did not hand the accessibility tree to the Windows window");
        }
        public void Frame() { Shared.Pump(); Native.DrawNow(); Shared.Pump(); }
        public void Dispose() { Native.Close(); Shared.Pump(); }
        /// <summary>The pattern interface of a node, fetched the way UIAutomationCore does it (GetPatternProvider, then QueryInterface).</summary>
        public void* Pattern(string label, int patternId, Guid iid)
        {
            var node = A11y.Tree.Nodes.FirstOrDefault(n => n.Label == label) ?? throw new AssertionException($"no node {label}");
            void* simple = A11y.Element(node.Id).Ref(UiaCom.Simple), provider = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simple)[Vt.IRawElementProviderSimple.GetPatternProvider])(simple, patternId, &provider), "GetPatternProvider");
            Assert.True(provider != null, $"{label} supports pattern {patternId}");
            void* iface = QI(provider, iid);
            Com.Release(provider); Com.Release(simple);
            return iface;
        }
        public void* Simple(string label) => A11y.Element(A11y.Tree.Nodes.First(n => n.Label == label).Id).Ref(UiaCom.Simple);
    }

    // ---- direct provider calls (vtable level) ----------------------------------------------------------------------------
    static nint* V(void* p) => *(nint**)p;
    static int Prop(void* simple, int prop, out VARIANT v)
    {
        VARIANT r = default;
        int hr = ((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(simple)[Vt.IRawElementProviderSimple.GetPropertyValue])(simple, prop, &r);
        v = r;
        return hr;
    }
    static string? PropString(void* simple, int prop)
    {
        Prop(simple, prop, out var v);
        if (v.vt != VARIANT.VT_BSTR) return null;
        var s = OleAut32.FromBstr(v.ptr);
        OleAut32.VariantClear(&v);
        return s;
    }
    static int PropInt(void* simple, int prop) { Prop(simple, prop, out var v); return v.vt == VARIANT.VT_I4 ? v.lVal : int.MinValue; }
    static void* Nav(void* fragment, int dir)
    {
        void* r = null;
        Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(fragment)[Vt.IRawElementProviderFragment.Navigate])(fragment, dir, &r), "Navigate");
        return r;
    }
    static void* QI(void* p, Guid iid) { void* r = null; Com.Hr(Com.QueryInterface(p, iid, &r), "QueryInterface"); return r; }

    public static void Register(TestRegistry t) => t.Group("a11y", t =>
    {
        W(t, "WM_GETOBJECT(UiaRootObjectId) returns a provider and turns tree collection on", () =>
        {
            using var f = new Form();
            Assert.False(f.Handle.Window.AccessibilityActive, "collection off before any assistive request");
            nint r = f.Native.SendMessage(0x003D, 0, UiaIds.UiaRootObjectId);
            Assert.True(r != 0, "UiaReturnRawElementProvider result");
            Assert.True(f.Handle.Window.AccessibilityActive, "first request activates the tree");
            f.Frame();
            Assert.Equal(1, f.A11y.RootRequests);
            var tree = f.A11y.Tree;
            Console.WriteLine("   tree: " + string.Join(" | ", tree.Nodes.Select(n => $"{n.Role}:{n.Label ?? n.Placeholder}")));
            Assert.True(tree.Nodes.Any(n => n.Role == AccessibilityRole.Button && n.Label == "Save"), "Save button node");
        });

        W(t, "provider vtables: navigation, control types, names, automation id, runtime ids, bounds, patterns", () =>
        {
            using var f = new Form();
            f.Handle.Window.AccessibilityActive = true;
            f.Frame();
            var root = f.A11y.RootElement;
            void* rootFrag = root.Borrow(UiaCom.Fragment);
            var seen = new List<(int Type, string? Name, string? AutomationId)>();
            for (void* child = Nav(rootFrag, UiaIds.NavigateDirection_FirstChild); child != null;)
            {
                void* simple = QI(child, Iid.IID_IRawElementProviderSimple);
                seen.Add((PropInt(simple, UiaIds.UIA_ControlTypePropertyId), PropString(simple, UiaIds.UIA_NamePropertyId), PropString(simple, UiaIds.UIA_AutomationIdPropertyId)));
                // parent of every top-level node is the fragment root
                void* parent = Nav(child, UiaIds.NavigateDirection_Parent);
                Assert.True(parent != null, "parent");
                Com.Release(parent);
                Com.Release(simple);
                void* next = Nav(child, UiaIds.NavigateDirection_NextSibling);
                // descend into the first child level too (the form div has no role, so its children are top-level)
                Com.Release(child);
                child = next;
            }
            Console.WriteLine("   top-level: " + string.Join(" | ", seen.Select(s => $"{s.Type}:{s.Name}:{s.AutomationId}")));
            Assert.True(seen.Any(s => s.Type == UiaIds.UIA_ButtonControlTypeId && s.Name == "Save" && s.AutomationId == "save-button"), "button");
            Assert.True(seen.Any(s => s.Type == UiaIds.UIA_CheckBoxControlTypeId && s.Name == "I agree"), "check box");
            Assert.True(seen.Any(s => s.Type == UiaIds.UIA_EditControlTypeId && s.Name == "Your name"), "edit named by its placeholder");

            var save = f.A11y.Tree.Nodes.First(n => n.Label == "Save");
            var el = f.A11y.Element(save.Id);
            void* frag = el.Ref(UiaCom.Fragment);
            nint sa = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(frag)[Vt.IRawElementProviderFragment.GetRuntimeId])(frag, &sa), "GetRuntimeId");
            Assert.True(sa != 0, "runtime id array");
            OleAut32.SafeArrayDestroy(sa);
            UiaRect rect;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, UiaRect*, int>)V(frag)[Vt.IRawElementProviderFragment.get_BoundingRectangle])(frag, &rect), "BoundingRectangle");
            var o = f.Native.ClientOriginOnScreen();
            Assert.Near(120 * f.Native.ScaleFactor, (float)rect.width, 1.5f);
            Assert.True(rect.left >= o.X && rect.top >= o.Y, $"rect {rect.left},{rect.top} inside the client origin {o}");
            void* invoke = null;
            void* simpleSave = QI(frag, Iid.IID_IRawElementProviderSimple);
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simpleSave)[Vt.IRawElementProviderSimple.GetPatternProvider])(simpleSave, UiaIds.UIA_InvokePatternId, &invoke), "GetPatternProvider");
            Assert.True(invoke != null, "button supports Invoke");
            void* invokeIface = QI(invoke, Iid.IID_IInvokeProvider);
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(invokeIface)[Vt.IInvokeProvider.Invoke])(invokeIface), "Invoke");
            f.Frame();
            Assert.Equal(1, f.View.Saves);
            void* toggleOnButton = null;
            ((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simpleSave)[Vt.IRawElementProviderSimple.GetPatternProvider])(simpleSave, UiaIds.UIA_TogglePatternId, &toggleOnButton);
            Assert.True(toggleOnButton == null, "button has no Toggle pattern");
            Com.Release(invokeIface); Com.Release(invoke); Com.Release(simpleSave); Com.Release(frag);
        });

        W(t, "RangeValue, ExpandCollapse and SelectionItem patterns drive Increment/Decrement, disclosure clicks and tab selection", () =>
        {
            using var f = new WidgetHost();
            // RangeValue on the slider
            void* range = f.Pattern("Volume", UiaIds.UIA_RangeValuePatternId, Iid.IID_IRangeValueProvider);
            double Get(int slot) { double d = 0; Com.Hr(((delegate* unmanaged[Stdcall]<void*, double*, int>)V(range)[slot])(range, &d), "RangeValue get"); return d; }
            Assert.Equal(40.0, Get(Vt.IRangeValueProvider.get_Value));
            Assert.Equal(0.0, Get(Vt.IRangeValueProvider.get_Minimum));
            Assert.Equal(100.0, Get(Vt.IRangeValueProvider.get_Maximum));
            Assert.Equal(10.0, Get(Vt.IRangeValueProvider.get_SmallChange));
            int ro = -1;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(range)[Vt.IRangeValueProvider.get_IsReadOnly])(range, &ro), "get_IsReadOnly");
            Assert.Equal(0, ro);
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, double, int>)V(range)[Vt.IRangeValueProvider.SetValue])(range, 70), "SetValue(70)");
            f.Frame();
            Assert.Equal(70.0, f.View.Volume);
            Assert.Equal(70.0, Get(Vt.IRangeValueProvider.get_Value));
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, double, int>)V(range)[Vt.IRangeValueProvider.SetValue])(range, 50), "SetValue(50)");
            f.Frame();
            Assert.Equal(50.0, f.View.Volume);
            int bad = ((delegate* unmanaged[Stdcall]<void*, double, int>)V(range)[Vt.IRangeValueProvider.SetValue])(range, 200);
            Assert.Equal(UiaCom.E_INVALIDARG, bad);
            void* slider = f.Simple("Volume");
            Prop(slider, UiaIds.UIA_RangeValueValuePropertyId, out var pv);
            Assert.Equal((int)VARIANT.VT_R8, (int)pv.vt);
            Assert.Equal(50.0, pv.dblVal);
            Assert.Equal(UiaIds.UIA_SliderControlTypeId, PropInt(slider, UiaIds.UIA_ControlTypePropertyId));
            Com.Release(slider); Com.Release(range);

            // ExpandCollapse on the disclosure button (no Expand action: falls back to Click)
            void* ec = f.Pattern("Details", UiaIds.UIA_ExpandCollapsePatternId, Iid.IID_IExpandCollapseProvider);
            int State() { int s = -1; Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(ec)[Vt.IExpandCollapseProvider.get_ExpandCollapseState])(ec, &s), "get_ExpandCollapseState"); return s; }
            Assert.Equal(UiaIds.ExpandCollapseState_Collapsed, State());
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(ec)[Vt.IExpandCollapseProvider.Expand])(ec), "Expand");
            f.Frame();
            Assert.True(f.View.Open, "Expand opened the disclosure");
            Assert.Equal(UiaIds.ExpandCollapseState_Expanded, State());
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(ec)[Vt.IExpandCollapseProvider.Expand])(ec), "Expand again");
            f.Frame();
            Assert.True(f.View.Open, "Expand on an expanded node is a no-op, not a toggle");
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(ec)[Vt.IExpandCollapseProvider.Collapse])(ec), "Collapse");
            f.Frame();
            Assert.False(f.View.Open, "Collapse closed it");
            void* details = f.Simple("Details");
            Assert.Equal(UiaIds.ExpandCollapseState_Collapsed, PropInt(details, UiaIds.UIA_ExpandCollapseExpandCollapseStatePropertyId));
            void* invokeOnDisclosure = null;
            ((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(details)[Vt.IRawElementProviderSimple.GetPatternProvider])(details, UiaIds.UIA_InvokePatternId, &invokeOnDisclosure);
            Assert.True(invokeOnDisclosure != null, "disclosure keeps Invoke");
            Com.Release(invokeOnDisclosure); Com.Release(details); Com.Release(ec);

            // SelectionItem on the tabs
            void* two = f.Pattern("Two", UiaIds.UIA_SelectionItemPatternId, Iid.IID_ISelectionItemProvider);
            int Selected(void* p) { int s = -1; Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(p)[Vt.ISelectionItemProvider.get_IsSelected])(p, &s), "get_IsSelected"); return s; }
            Assert.Equal(0, Selected(two));
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(two)[Vt.ISelectionItemProvider.Select])(two), "Select");
            f.Frame();
            Assert.Equal(1, f.View.Tab);
            Assert.Equal(1, Selected(two));
            int remove = ((delegate* unmanaged[Stdcall]<void*, int>)V(two)[Vt.ISelectionItemProvider.RemoveFromSelection])(two);
            Assert.Equal(UiaIds.UIA_E_NOTSUPPORTED, remove);
            void* container = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, void**, int>)V(two)[Vt.ISelectionItemProvider.get_SelectionContainer])(two, &container), "get_SelectionContainer");
            Assert.True(container != null, "tab reports its tab list as the selection container");
            Assert.Equal(UiaIds.UIA_TabControlTypeId, PropInt(container, UiaIds.UIA_ControlTypePropertyId));
            Assert.Equal("Sections", PropString(container, UiaIds.UIA_NamePropertyId));
            void* one = f.Simple("One");
            Prop(one, UiaIds.UIA_SelectionItemIsSelectedPropertyId, out var sel);
            Assert.Equal((int)VARIANT.VT_BOOL, (int)sel.vt);
            Assert.Equal(0, (int)sel.boolVal);
            Com.Release(one); Com.Release(container); Com.Release(two);

            // Selection on the tab list: one selected tab, single selection, selection required
            void* tabsSel = f.Pattern("Sections", UiaIds.UIA_SelectionPatternId, Iid.IID_ISelectionProvider);
            nint arr = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(tabsSel)[Vt.ISelectionProvider.GetSelection])(tabsSel, &arr), "GetSelection");
            Assert.True(arr != 0, "selection array");
            var selectedNames = new List<string?>();
            int lo = 0, hi = -1;
            Com.Hr(OleAut32.SafeArrayGetLBound(arr, 1, &lo), "SafeArrayGetLBound");
            Com.Hr(OleAut32.SafeArrayGetUBound(arr, 1, &hi), "SafeArrayGetUBound");
            for (int i = lo; i <= hi; i++)
            {
                void* item = null;
                Com.Hr(OleAut32.SafeArrayGetElement(arr, &i, &item), "SafeArrayGetElement"); // AddRefs the element
                selectedNames.Add(PropString(item, UiaIds.UIA_NamePropertyId));
                Com.Release(item);
            }
            OleAut32.SafeArrayDestroy(arr);
            Assert.Equal("Two", string.Join(",", selectedNames));
            int multi = -1, required = -1;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(tabsSel)[Vt.ISelectionProvider.get_CanSelectMultiple])(tabsSel, &multi), "get_CanSelectMultiple");
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(tabsSel)[Vt.ISelectionProvider.get_IsSelectionRequired])(tabsSel, &required), "get_IsSelectionRequired");
            Assert.Equal(0, multi);
            Assert.Equal(1, required);
            Com.Release(tabsSel);
        });

        W(t, "Grid, GridItem, Table and TableItem patterns: declared size, cells by row/column, virtualized rows, containing grid, column headers", () =>
        {
            using var f = new WidgetHost();
            void* grid = f.Pattern("Scores", UiaIds.UIA_GridPatternId, Iid.IID_IGridProvider);
            int Count(int slot) { int c = -1; Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(grid)[slot])(grid, &c), "Grid count"); return c; }
            Assert.Equal(3, Count(Vt.IGridProvider.get_RowCount));
            Assert.Equal(2, Count(Vt.IGridProvider.get_ColumnCount));
            void* Item(int r, int c, out int hr) { void* p = null; hr = ((delegate* unmanaged[Stdcall]<void*, int, int, void**, int>)V(grid)[Vt.IGridProvider.GetItem])(grid, r, c, &p); return p; }
            void* bobScore = Item(1, 1, out int hr1);
            Com.Hr(hr1, "GetItem(1,1)");
            Assert.True(bobScore != null, "cell (1,1) found");
            Assert.Equal("7", PropString(bobScore, UiaIds.UIA_NamePropertyId));
            Assert.Equal(1, PropInt(bobScore, UiaIds.UIA_GridItemRowPropertyId));
            Assert.Equal(1, PropInt(bobScore, UiaIds.UIA_GridItemColumnPropertyId));
            void* virtualized = Item(2, 0, out int hr2);
            Assert.Equal(0, hr2);
            Assert.True(virtualized == null, "row 2 is declared but not painted: null, not an error");
            Item(3, 0, out int hr3);
            Assert.Equal(UiaCom.E_INVALIDARG, hr3);

            void* gridItem = QI(bobScore, Iid.IID_IGridItemProvider);
            int row = -1, col = -1, span = -1;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(gridItem)[Vt.IGridItemProvider.get_Row])(gridItem, &row), "get_Row");
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(gridItem)[Vt.IGridItemProvider.get_Column])(gridItem, &col), "get_Column");
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(gridItem)[Vt.IGridItemProvider.get_RowSpan])(gridItem, &span), "get_RowSpan");
            Assert.Equal(1, row); Assert.Equal(1, col); Assert.Equal(1, span);
            void* containing = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, void**, int>)V(gridItem)[Vt.IGridItemProvider.get_ContainingGrid])(gridItem, &containing), "get_ContainingGrid");
            Assert.Equal("Scores", PropString(containing, UiaIds.UIA_NamePropertyId));
            Prop(bobScore, UiaIds.UIA_GridItemContainingGridPropertyId, out var cg);
            Assert.Equal((int)VARIANT.VT_UNKNOWN, (int)cg.vt);
            OleAut32.VariantClear(&cg);

            void* ann = Item(0, 0, out _);
            Assert.Equal("Ann", PropString(ann, UiaIds.UIA_NamePropertyId));
            void* annCell = f.Simple("Ann");
            void* annFrag = QI(annCell, Iid.IID_IRawElementProviderFragment);
            void* noGridItemOnRow = null;
            // Navigate hands out IRawElementProviderFragment; GetPatternProvider lives on IRawElementProviderSimple, so QI first. (Calling
            // the Simple slot on the Fragment pointer ran Fragment::GetRuntimeId with a bogus out-pointer: the a Windows test VM crash, see a11y/regression.)
            void* rowFrag = Nav(annFrag, UiaIds.NavigateDirection_Parent);
            void* rowSimple = QI(rowFrag, Iid.IID_IRawElementProviderSimple);
            Com.Release(rowFrag);
            Com.Release(annFrag);
            ((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(rowSimple)[Vt.IRawElementProviderSimple.GetPatternProvider])(rowSimple, UiaIds.UIA_GridItemPatternId, &noGridItemOnRow);
            Assert.True(noGridItemOnRow == null, "rows are not grid items, cells are");
            Com.Release(rowSimple); Com.Release(annCell); Com.Release(ann);

            // Table / TableItem: column headers (Narrator reads "Score, 7")
            List<string?> Names(nint sa)
            {
                var names = new List<string?>();
                int lo = 0, hi = -1;
                OleAut32.SafeArrayGetLBound(sa, 1, &lo); OleAut32.SafeArrayGetUBound(sa, 1, &hi);
                for (int i = lo; i <= hi; i++) { void* e = null; OleAut32.SafeArrayGetElement(sa, &i, &e); names.Add(PropString(e, UiaIds.UIA_NamePropertyId)); Com.Release(e); }
                OleAut32.SafeArrayDestroy(sa);
                return names;
            }
            void* table = f.Pattern("Scores", UiaIds.UIA_TablePatternId, Iid.IID_ITableProvider);
            nint heads = 0, rowHeads = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(table)[Vt.ITableProvider.GetColumnHeaders])(table, &heads), "GetColumnHeaders");
            Assert.Equal("Name,Score", string.Join(",", Names(heads)));
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(table)[Vt.ITableProvider.GetRowHeaders])(table, &rowHeads), "GetRowHeaders");
            Assert.Equal(0, Names(rowHeads).Count);
            int major = -1;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(table)[Vt.ITableProvider.get_RowOrColumnMajor])(table, &major), "RowOrColumnMajor");
            Assert.Equal(UiaIds.RowOrColumnMajor_RowMajor, major);
            void* scoreCell = f.Simple("7");
            void* tableItem = QI(scoreCell, Iid.IID_ITableItemProvider);
            nint cellHeads = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(tableItem)[Vt.ITableItemProvider.GetColumnHeaderItems])(tableItem, &cellHeads), "GetColumnHeaderItems");
            Assert.Equal("Score", string.Join(",", Names(cellHeads)));
            Assert.Equal(3, Count(Vt.IGridProvider.get_RowCount)); // the header row has no row index: not counted, not a grid item
            Com.Release(tableItem); Com.Release(scoreCell); Com.Release(table);
            Com.Release(containing); Com.Release(gridItem); Com.Release(bobScore); Com.Release(grid);
        });

        W(t, "real UIA client (CUIAutomation, MTA thread) finds the controls, invokes, toggles and reads the edit value", () =>
        {
            using var f = new Form();
            string? error = null;
            var found = new List<string>();
            int saves = -1, toggleBefore = -1, toggleAfter = -1;
            var done = new ManualResetEventSlim();
            nint hwnd = f.Native.Hwnd;
            var client = new Thread(() =>
            {
                Unk* uia = null, root = null, cond = null, all = null;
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
                    for (int i = 0; i < n; i++)
                    {
                        Unk* el = null;
                        Com.Hr(UiaClient.GetElement(all, i, &el), "GetElement");
                        int type = 0; nint name = 0;
                        UiaClient.get_CurrentControlType(el, &type);
                        UiaClient.get_CurrentName(el, &name);
                        var s = OleAut32.FromBstr(name) ?? "";
                        OleAut32.SysFreeString(name);
                        found.Add($"{type}:{s}");
                        if (type == UiaIds.UIA_ButtonControlTypeId && s == "Save")
                        {
                            Unk* p = null;
                            Com.Hr(UiaClient.GetCurrentPattern(el, UiaIds.UIA_InvokePatternId, &p), "GetCurrentPattern(Invoke)");
                            Com.Hr(UiaClient.Invoke(p), "Invoke");
                            Com.Release(p);
                        }
                        if (type == UiaIds.UIA_CheckBoxControlTypeId)
                        {
                            Unk* p = null;
                            Com.Hr(UiaClient.GetCurrentPattern(el, UiaIds.UIA_TogglePatternId, &p), "GetCurrentPattern(Toggle)");
                            int state = -1;
                            UiaClient.get_CurrentToggleState(p, &state);
                            toggleBefore = state;
                            Com.Hr(UiaClient.Toggle(p), "Toggle");
                            Com.Release(p);
                        }
                        Com.Release(el);
                    }
                }
                catch (Exception e) { error = e.Message; }
                finally
                {
                    Com.Release(all); Com.Release(cond); Com.Release(root); Com.Release(uia);
                    Ole32.CoUninitialize();
                    done.Set();
                }
            }) { IsBackground = true, Name = "uia-client" };
            client.Start();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!done.IsSet && sw.ElapsedMilliseconds < 15000) { Shared.Platform.PumpMessages(); Thread.Sleep(2); }
            f.Frame();
            Console.WriteLine($"   UIA client saw {found.Count} elements: {string.Join(" | ", found)}");
            Assert.True(done.IsSet, "UIA client finished within 15 s");
            Assert.True(error is null, "client error: " + error);
            saves = f.View.Saves;
            toggleAfter = f.View.Agreed ? 1 : 0;
            Assert.True(found.Contains($"{UiaIds.UIA_ButtonControlTypeId}:Save"), "client found the Save button");
            Assert.True(found.Contains($"{UiaIds.UIA_CheckBoxControlTypeId}:I agree"), "client found the check box");
            Assert.True(found.Contains($"{UiaIds.UIA_EditControlTypeId}:Your name"), "client found the edit");
            Assert.Equal(1, saves);
            Assert.Equal(0, toggleBefore);
            Assert.Equal(1, toggleAfter);
            Assert.True(f.A11y.RootRequests > 0, "the client reached us through WM_GETOBJECT");
        });

        W(t, "Value pattern: SetValue replaces the TextInput text through the IME bridge; tree reports the new value", () =>
        {
            using var f = new Form();
            f.Handle.Window.AccessibilityActive = true;
            f.Frame();
            var edit = f.A11y.Tree.Nodes.First(n => n.Role == AccessibilityRole.TextInput);
            var el = f.A11y.Element(edit.Id);
            void* simple = el.Ref(UiaCom.Simple);
            void* value = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simple)[Vt.IRawElementProviderSimple.GetPatternProvider])(simple, UiaIds.UIA_ValuePatternId, &value), "GetPatternProvider(Value)");
            Assert.True(value != null, "edit supports Value");
            void* vp = QI(value, Iid.IID_IValueProvider);
            int ro = 1;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(vp)[Vt.IValueProvider.get_IsReadOnly])(vp, &ro), "IsReadOnly");
            Assert.Equal(0, ro);
            fixed (char* s = "Ada Lovelace") Com.Hr(((delegate* unmanaged[Stdcall]<void*, char*, int>)V(vp)[Vt.IValueProvider.SetValue])(vp, s), "SetValue");
            f.Frame();
            Assert.Equal("Ada Lovelace", f.View.Name.Read(f.App).Text);
            nint b = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(vp)[Vt.IValueProvider.get_Value])(vp, &b), "get_Value");
            Assert.Equal("Ada Lovelace", OleAut32.FromBstr(b));
            OleAut32.SysFreeString(b);
            Com.Release(vp); Com.Release(value); Com.Release(simple);
        });

        W(t, "TextPattern on the focused TextInput: document text, caret selection, word/character moves, find, attributes, bounds", () =>
        {
            using var f = new Form();
            f.Handle.Window.AccessibilityActive = true;
            f.Frame();
            var edit = f.A11y.Tree.Nodes.First(n => n.Role == AccessibilityRole.TextInput);
            void* simple = f.A11y.Element(edit.Id).Ref(UiaCom.Simple);
            void* frag = QI(simple, Iid.IID_IRawElementProviderFragment);
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int>)V(frag)[Vt.IRawElementProviderFragment.SetFocus])(frag), "SetFocus");
            f.Frame();
            void* value = null;
            ((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simple)[Vt.IRawElementProviderSimple.GetPatternProvider])(simple, UiaIds.UIA_ValuePatternId, &value);
            void* vp = QI(value, Iid.IID_IValueProvider);
            fixed (char* s = "Hello wide world") Com.Hr(((delegate* unmanaged[Stdcall]<void*, char*, int>)V(vp)[Vt.IValueProvider.SetValue])(vp, s), "SetValue");
            f.Frame();
            Com.Release(vp); Com.Release(value);
            Assert.True(f.A11y.Tree.Nodes.First(n => n.Id == edit.Id).Focused, "edit focused");

            void* tp = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(simple)[Vt.IRawElementProviderSimple.GetPatternProvider])(simple, UiaIds.UIA_TextPatternId, &tp), "GetPatternProvider(Text)");
            Assert.True(tp != null, "edit supports TextPattern");
            void* text = QI(tp, Iid.IID_ITextProvider);
            Com.Release(tp);
            int supported = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int*, int>)V(text)[Vt.ITextProvider.get_SupportedTextSelection])(text, &supported), "SupportedTextSelection");
            Assert.Equal(UiaIds.SupportedTextSelection_Single, supported);

            string Text(void* r) { nint b = 0; Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, nint*, int>)V(r)[Vt.ITextRangeProvider.GetText])(r, -1, &b), "GetText"); var s = OleAut32.FromBstr(b) ?? ""; OleAut32.SysFreeString(b); return s; }
            int Move(void* r, int unit, int count) { int m = 0; Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, int, int*, int>)V(r)[Vt.ITextRangeProvider.Move])(r, unit, count, &m), "Move"); return m; }
            void Expand(void* r, int unit) => Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, int>)V(r)[Vt.ITextRangeProvider.ExpandToEnclosingUnit])(r, unit), "ExpandToEnclosingUnit");

            void* doc = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, void**, int>)V(text)[Vt.ITextProvider.get_DocumentRange])(text, &doc), "DocumentRange");
            Assert.Equal("Hello wide world", Text(doc));

            nint arr = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(text)[Vt.ITextProvider.GetSelection])(text, &arr), "GetSelection");
            int lo = 0, hi = -1;
            OleAut32.SafeArrayGetLBound(arr, 1, &lo); OleAut32.SafeArrayGetUBound(arr, 1, &hi);
            Assert.Equal(0, hi - lo, "one selection range");
            void* caret = null;
            Com.Hr(OleAut32.SafeArrayGetElement(arr, &lo, &caret), "SafeArrayGetElement");
            OleAut32.SafeArrayDestroy(arr);
            Assert.Equal("", Text(caret));
            int cmp = 9;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, void*, int, int*, int>)V(caret)[Vt.ITextRangeProvider.CompareEndpoints])(caret, UiaIds.TextPatternRangeEndpoint_Start, doc, UiaIds.TextPatternRangeEndpoint_End, &cmp), "CompareEndpoints");
            Assert.Equal(0, cmp); // caret at the end of the text

            nint rects = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(caret)[Vt.ITextRangeProvider.GetBoundingRectangles])(caret, &rects), "GetBoundingRectangles");
            int rlo = 0, rhi = -1;
            OleAut32.SafeArrayGetLBound(rects, 1, &rlo); OleAut32.SafeArrayGetUBound(rects, 1, &rhi);
            Assert.Equal(4, rhi - rlo + 1, "one rectangle for the caret");
            double height = 0; int hIndex = 3;
            OleAut32.SafeArrayGetElement(rects, &hIndex, &height);
            OleAut32.SafeArrayDestroy(rects);
            Assert.True(height > 0, $"caret rectangle height {height}");

            // word and character navigation from the caret (Narrator: ctrl+left, read word / character)
            Assert.Equal(-1, Move(caret, UiaIds.TextUnit_Word, -1));
            Expand(caret, UiaIds.TextUnit_Word);
            Assert.Equal("world", Text(caret));
            Assert.Equal(-1, Move(caret, UiaIds.TextUnit_Word, -1));
            Assert.Equal("wide ", Text(caret));
            Assert.Equal(2, Move(caret, UiaIds.TextUnit_Character, 2));
            Assert.Equal("d", Text(caret));
            int moved = 0;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, int, int, int*, int>)V(caret)[Vt.ITextRangeProvider.MoveEndpointByUnit])(caret, UiaIds.TextPatternRangeEndpoint_End, UiaIds.TextUnit_Character, 3, &moved), "MoveEndpointByUnit");
            Assert.Equal(3, moved);
            Assert.Equal("de w", Text(caret));
            Expand(caret, UiaIds.TextUnit_Document);
            Assert.Equal("Hello wide world", Text(caret));
            Assert.Equal(0, Move(caret, UiaIds.TextUnit_Document, 1)); // nothing after the last document unit

            void* found = null;
            nint needle = OleAut32.Bstr("WIDE");
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, nint, int, int, void**, int>)V(doc)[Vt.ITextRangeProvider.FindText])(doc, needle, 0, 1, &found), "FindText");
            OleAut32.SysFreeString(needle);
            Assert.True(found != null, "found ignoring case");
            Assert.Equal("wide", Text(found));

            VARIANT attr = default;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(doc)[Vt.ITextRangeProvider.GetAttributeValue])(doc, UiaIds.UIA_IsReadOnlyAttributeId, &attr), "GetAttributeValue(IsReadOnly)");
            Assert.Equal((int)VARIANT.VT_BOOL, (int)attr.vt);
            Assert.Equal(0, (int)attr.boolVal);
            VARIANT other = default;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(doc)[Vt.ITextRangeProvider.GetAttributeValue])(doc, 40005 /* FontName */, &other), "GetAttributeValue(FontName)");
            Assert.Equal((int)VARIANT.VT_UNKNOWN, (int)other.vt); // UIA's reserved "not supported" value

            void* enclosing = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, void**, int>)V(doc)[Vt.ITextRangeProvider.GetEnclosingElement])(doc, &enclosing), "GetEnclosingElement");
            Assert.Equal("Your name", PropString(enclosing, UiaIds.UIA_NamePropertyId));
            Assert.Equal(UiaIds.UIA_E_NOTSUPPORTED, ((delegate* unmanaged[Stdcall]<void*, int>)V(doc)[Vt.ITextRangeProvider.Select])(doc));

            // typing moves the caret: the next frame raises TextSelectionChanged/TextChanged when a client listens, and the
            // snapshot follows
            f.Native.SimulateImeCommit("!");
            f.Frame();
            void* doc2 = null;
            Com.Hr(((delegate* unmanaged[Stdcall]<void*, void**, int>)V(text)[Vt.ITextProvider.get_DocumentRange])(text, &doc2), "DocumentRange 2");
            Assert.Equal("Hello wide world!", Text(doc2));

            var save = f.A11y.Element(f.A11y.Tree.Nodes.First(n => n.Label == "Save").Id);
            Assert.False(save.Supports(UiaIds.UIA_TextPatternId), "buttons have no TextPattern");
            Com.Release(doc2); Com.Release(enclosing); Com.Release(found); Com.Release(caret); Com.Release(doc);
            Com.Release(text); Com.Release(frag); Com.Release(simple);
        });

        W(t, "removed nodes are disconnected: stale providers answer UIA_E_ELEMENTNOTAVAILABLE", () =>
        {
            using var f = new Form();
            f.Handle.Window.AccessibilityActive = true;
            f.Frame();
            var save = f.A11y.Tree.Nodes.First(n => n.Label == "Save");
            var el = f.A11y.Element(save.Id);
            void* simple = el.Ref(UiaCom.Simple);
            f.Handle.Window.AccessibilityActive = false; // empties the tree on the next frame → every node removed
            f.Frame();
            // Core empties its tree without TreeChanged when collection goes off; WindowsAccessibility.SyncTree (after each frame) catches it.
            Assert.False(el.Alive, "element disconnected");
            Assert.Equal(0, f.A11y.LiveElementCount, "no element of the old tree stays registered");
            Assert.Equal(1L, UiaCom.RefCount((nint*)simple), "only the client's reference remains");
            VARIANT v = default;
            int hr = ((delegate* unmanaged[Stdcall]<void*, int, VARIANT*, int>)V(simple)[Vt.IRawElementProviderSimple.GetPropertyValue])(simple, UiaIds.UIA_NamePropertyId, &v);
            Assert.Equal(UiaIds.UIA_E_ELEMENTNOTAVAILABLE, hr);
            Com.Release(simple); // last reference: frees the object (no crash = refcounting holds)
        });

        // Lane W1: COM boundary hardening (portable), the a Windows test VM crash regression and node lifecycle (Windows).
        AccessibilityBoundaryTests.Register(t);
    });
}
#pragma warning restore CA1416
