// One UI Automation element: the fragment root (window client area) or one node of the Gpx accessibility tree, identified by
// the node's stable id (GlobalElementId path). Owns one reference on its COM object while it is part of the tree.
using System.Runtime.Versioning;
using Gpx.Platform.Windows.Interop;
using static Gpx.Platform.Windows.Interop.UiaIds;

namespace Gpx.Platform.Windows.Accessibility;

[SupportedOSPlatform("windows")]
internal sealed unsafe class UiaElement(WindowsAccessibility owner, string? id, int runtimeKey)
{
    public readonly string? Id = id;
    public bool IsRoot => Id is null;
    public volatile bool Alive = true;
    readonly object _gate = new();
    nint* _native;

    /// <summary>Interface pointer without a new reference (for passing to UIA functions); null once disconnected (nothing would
    /// own a new object, and UIA functions answer a null provider with E_INVALIDARG).</summary>
    public void* Borrow(int k)
    {
        lock (_gate)
        {
            if (!Alive) return null;
            if (_native == null) _native = UiaCom.Create(this);
            return UiaCom.Iface(_native, k);
        }
    }

    /// <summary>Interface pointer with a new reference (for out parameters). A disconnected element hands out a fresh object owned
    /// only by the caller (it answers UIA_E_ELEMENTNOTAVAILABLE and is freed on the caller's last Release), so a stale element
    /// never keeps a native object alive by itself.</summary>
    public void* Ref(int k)
    {
        lock (_gate)
        {
            if (!Alive) return UiaCom.Iface(UiaCom.Create(this), k);
            if (_native == null) _native = UiaCom.Create(this);
            UiaCom.AddRef(_native);
            return UiaCom.Iface(_native, k);
        }
    }

    /// <summary>Marks the element removed, tells UIA to drop its references to the provider (UiaDisconnectProvider) and
    /// releases the element's own reference. Client references stay valid until released and answer UIA_E_ELEMENTNOTAVAILABLE.</summary>
    public void Disconnect()
    {
        nint* n;
        lock (_gate) { Alive = false; n = _native; _native = null; }
        if (n == null) return;
        try { UiaCore.UiaDisconnectProvider(UiaCom.Iface(n, UiaCom.Simple)); }
        catch (Exception ex) { UiaBoundary.Swallow("UiaDisconnectProvider", ex); }
        UiaCom.Release(n);
    }
    // A removed element never consults its owner again: its node is gone by definition.
    AccessibilityNode? Node => Id is null || !Alive ? null : owner.Node(Id);

    public bool Supports(int pattern)
    {
        var n = Node;
        if (n is null) return false;
        return pattern switch
        {
            UIA_InvokePatternId => n.Toggled is null && (n.Actions & AccessibilityActions.Click) != 0,
            UIA_TogglePatternId => n.Toggled is not null,
            UIA_ValuePatternId => n.Toggled is null && (n.Role == AccessibilityRole.TextInput || n.Value is not null),
            UIA_RangeValuePatternId => n.NumericValue is not null,
            UIA_ExpandCollapsePatternId => n.Expanded is not null,
            UIA_SelectionItemPatternId => n.Selected is not null,
            UIA_SelectionPatternId => owner.HasSelectableItems(n.Id),
            UIA_GridPatternId => n.Role is AccessibilityRole.Grid or AccessibilityRole.Table,
            UIA_GridItemPatternId => owner.GridPosition(n.Id) is not null,
            UIA_TextPatternId => n.Role == AccessibilityRole.TextInput,
            UIA_TablePatternId => n.Role == AccessibilityRole.Table || n.Role == AccessibilityRole.Grid && owner.ColumnHeaders(n.Id, null).Count > 0,
            UIA_TableItemPatternId => owner.GridPosition(n.Id) is { } tp && owner.Element(tp.GridId).Supports(UIA_TablePatternId),
            _ => false,
        };
    }

    // ---- IRawElementProviderSimple -----------------------------------------------------------------------------------------
    public int GetPatternProvider(int pattern, void** ret)
    {
        if (!Supports(pattern)) return UiaCom.S_OK;
        *ret = Ref(pattern switch
        {
            UIA_InvokePatternId => UiaCom.Invoke, UIA_TogglePatternId => UiaCom.Toggle, UIA_RangeValuePatternId => UiaCom.RangeValue,
            UIA_ExpandCollapsePatternId => UiaCom.ExpandCollapse, UIA_SelectionItemPatternId => UiaCom.SelectionItem,
            UIA_SelectionPatternId => UiaCom.Selection, UIA_GridPatternId => UiaCom.Grid, UIA_GridItemPatternId => UiaCom.GridItem,
            UIA_TextPatternId => UiaCom.Text, UIA_TablePatternId => UiaCom.Table, UIA_TableItemPatternId => UiaCom.TableItem, _ => UiaCom.Value,
        });
        return UiaCom.S_OK;
    }

    public int GetHostRawElementProvider(void** ret) => IsRoot ? UiaCore.UiaHostProviderFromHwnd(owner.Native.Hwnd, ret) : UiaCom.S_OK;

    public int GetPropertyValue(int prop, VARIANT* v)
    {
        if (IsRoot)
        {
            // The HWND host supplies name, control type (pane/window) and bounds; we only add the framework id.
            if (prop == UIA_FrameworkIdPropertyId) Str(v, "Gpx");
            return UiaCom.S_OK;
        }
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        switch (prop)
        {
            case UIA_ControlTypePropertyId: I4(v, ControlType(n.Role)); break;
            case UIA_NamePropertyId: { var name = n.Label ?? (n.Role is AccessibilityRole.StaticText or AccessibilityRole.Heading or AccessibilityRole.Label ? n.Value : null) ?? (n.Role == AccessibilityRole.TextInput ? n.Placeholder : null); if (name is not null) Str(v, name); break; }
            case UIA_AcceleratorKeyPropertyId: if (n.KeyShortcuts is not null) Str(v, n.KeyShortcuts); break;
            case UIA_HasKeyboardFocusPropertyId: Bool(v, n.Focused); break;
            case UIA_IsKeyboardFocusablePropertyId: Bool(v, (n.Actions & AccessibilityActions.Focus) != 0 && !n.Disabled); break;
            case UIA_IsEnabledPropertyId: Bool(v, !n.Disabled); break;
            case UIA_AutomationIdPropertyId: Str(v, n.AuthorId ?? n.Id); break;
            case UIA_ClassNamePropertyId: Str(v, "Gpx." + n.Role); break;
            case UIA_HelpTextPropertyId: if (n.Description is not null) Str(v, n.Description); break;
            case UIA_IsControlElementPropertyId: Bool(v, true); break;
            case UIA_IsContentElementPropertyId: Bool(v, n.Role is not (AccessibilityRole.Group or AccessibilityRole.ScrollArea or AccessibilityRole.Canvas)); break;
            case UIA_IsPasswordPropertyId: Bool(v, n.IsSecure); break; // secure (password) field: value and text are masked below
            case UIA_IsOffscreenPropertyId:
            {
                var s = owner.Native.ContentSize;
                Bool(v, !n.Bounds.Intersects(new Bounds(0, 0, s.Width, s.Height)));
                break;
            }
            case UIA_FrameworkIdPropertyId: Str(v, "Gpx"); break;
            case UIA_ValueValuePropertyId: if (Supports(UIA_ValuePatternId)) Str(v, ExposedValue(n)); break;
            case UIA_ValueIsReadOnlyPropertyId: if (Supports(UIA_ValuePatternId)) Bool(v, ReadOnly(n)); break;
            case UIA_ToggleToggleStatePropertyId: if (n.Toggled is not null) I4(v, WindowsAccessibility.ToggleState(n.Toggled)); break;
            case UIA_PositionInSetPropertyId: if (n.PositionInSet is { } p) I4(v, p); break;
            case UIA_SizeOfSetPropertyId: if (n.SizeOfSet is { } z) I4(v, z); break;
            case UIA_LevelPropertyId: if (n.Level is { } l) I4(v, l); break;
            case UIA_IsDialogPropertyId: Bool(v, n.Role is AccessibilityRole.Dialog or AccessibilityRole.AlertDialog); break;
            case UIA_RangeValueValuePropertyId: if (n.NumericValue is { } nv) R8(v, nv); break;
            case UIA_RangeValueMinimumPropertyId: if (n.NumericValue is not null) R8(v, n.MinValue ?? n.NumericValue.Value); break;
            case UIA_RangeValueMaximumPropertyId: if (n.NumericValue is not null) R8(v, n.MaxValue ?? n.NumericValue.Value); break;
            case UIA_RangeValueSmallChangePropertyId: case UIA_RangeValueLargeChangePropertyId: if (n.NumericValue is not null) R8(v, n.Step ?? 0); break;
            case UIA_RangeValueIsReadOnlyPropertyId: if (n.NumericValue is not null) Bool(v, RangeReadOnly(n)); break;
            case UIA_ExpandCollapseExpandCollapseStatePropertyId: if (n.Expanded is { } ex) I4(v, ex ? ExpandCollapseState_Expanded : ExpandCollapseState_Collapsed); break;
            case UIA_SelectionItemIsSelectedPropertyId: if (n.Selected is { } sel) Bool(v, sel); break;
            case UIA_SelectionCanSelectMultiplePropertyId: if (Supports(UIA_SelectionPatternId)) Bool(v, false); break;
            case UIA_SelectionIsSelectionRequiredPropertyId: if (Supports(UIA_SelectionPatternId)) Bool(v, SelectionRequired(n)); break;
            case UIA_GridRowCountPropertyId: if (Supports(UIA_GridPatternId)) I4(v, owner.GridSize(n.Id).Rows); break;
            case UIA_GridColumnCountPropertyId: if (Supports(UIA_GridPatternId)) I4(v, owner.GridSize(n.Id).Columns); break;
            case UIA_GridItemRowPropertyId: if (owner.GridPosition(n.Id) is { } gr) I4(v, gr.Row); break;
            case UIA_GridItemColumnPropertyId: if (owner.GridPosition(n.Id) is { } gc) I4(v, gc.Column); break;
            case UIA_GridItemRowSpanPropertyId: case UIA_GridItemColumnSpanPropertyId: if (owner.GridPosition(n.Id) is not null) I4(v, 1); break;
            case UIA_TableRowOrColumnMajorPropertyId: if (Supports(UIA_TablePatternId)) I4(v, RowOrColumnMajor_RowMajor); break;
            case UIA_GridItemContainingGridPropertyId:
                if (owner.GridPosition(n.Id) is { } gp && owner.Element(gp.GridId) is { } grid) { v->vt = VARIANT.VT_UNKNOWN; v->ptr = (nint)grid.Ref(UiaCom.Simple); }
                break;
        }
        return UiaCom.S_OK;
    }

    static bool ReadOnly(AccessibilityNode n) => n.Disabled || n.Role != AccessibilityRole.TextInput;

    /// <summary>U+2022 BULLET: the mask character of a secure field, as Gpx.Components.TextInput paints it (and NSSecureTextField,
    /// Chromium's password fields use).</summary>
    internal const char SecureMask = '\u2022';

    /// <summary>The value UIA may see. A secure (password) node never carries its text (core exports Value = null); UIA gets one
    /// bullet per grapheme (ValueLength), as a masked Win32/Chromium password field shows, so a screen reader can tell how many
    /// characters were typed but never which ones.</summary>
    internal static string ExposedValue(AccessibilityNode n) => n.IsSecure ? new string(SecureMask, Math.Max(0, n.ValueLength ?? 0)) : n.Value ?? "";

    static void I4(VARIANT* v, int x) { v->vt = VARIANT.VT_I4; v->lVal = x; }
    static void R8(VARIANT* v, double x) { v->vt = VARIANT.VT_R8; v->dblVal = x; }
    static bool RangeReadOnly(AccessibilityNode n) => n.Disabled || (n.Actions & (AccessibilityActions.Increment | AccessibilityActions.Decrement)) == 0;
    static void Bool(VARIANT* v, bool b) { v->vt = VARIANT.VT_BOOL; v->boolVal = (short)(b ? -1 : 0); }
    static void Str(VARIANT* v, string s) { v->vt = VARIANT.VT_BSTR; v->ptr = OleAut32.Bstr(s); }

    /// <summary>AccessibilityRole → UIA control type (mapping choices follow common Windows conventions: switches are check
    /// boxes with the Toggle pattern, rows/cells are data items, dialogs are windows with IsDialog).</summary>
    internal static int ControlType(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => UIA_ButtonControlTypeId,
        AccessibilityRole.CheckBox or AccessibilityRole.Switch => UIA_CheckBoxControlTypeId,
        AccessibilityRole.RadioButton => UIA_RadioButtonControlTypeId,
        AccessibilityRole.TextInput => UIA_EditControlTypeId,
        AccessibilityRole.Label or AccessibilityRole.StaticText or AccessibilityRole.Heading => UIA_TextControlTypeId,
        AccessibilityRole.Link => UIA_HyperlinkControlTypeId,
        AccessibilityRole.Image => UIA_ImageControlTypeId,
        AccessibilityRole.Group => UIA_GroupControlTypeId,
        AccessibilityRole.List => UIA_ListControlTypeId,
        AccessibilityRole.ListItem => UIA_ListItemControlTypeId,
        AccessibilityRole.Grid => UIA_DataGridControlTypeId,
        AccessibilityRole.Row or AccessibilityRole.Cell => UIA_DataItemControlTypeId,
        AccessibilityRole.ColumnHeader => UIA_HeaderItemControlTypeId,
        AccessibilityRole.Table => UIA_TableControlTypeId,
        AccessibilityRole.Menu => UIA_MenuControlTypeId,
        AccessibilityRole.MenuBar => UIA_MenuBarControlTypeId,
        AccessibilityRole.MenuItem => UIA_MenuItemControlTypeId,
        AccessibilityRole.Dialog or AccessibilityRole.AlertDialog => UIA_WindowControlTypeId,
        AccessibilityRole.Tab => UIA_TabItemControlTypeId,
        AccessibilityRole.TabList => UIA_TabControlTypeId,
        AccessibilityRole.Slider => UIA_SliderControlTypeId,
        AccessibilityRole.ProgressIndicator => UIA_ProgressBarControlTypeId,
        AccessibilityRole.Toolbar => UIA_ToolBarControlTypeId,
        AccessibilityRole.Tooltip => UIA_ToolTipControlTypeId,
        AccessibilityRole.ComboBox => UIA_ComboBoxControlTypeId,
        AccessibilityRole.TabPanel or AccessibilityRole.ScrollArea => UIA_PaneControlTypeId,
        _ => UIA_CustomControlTypeId,
    };

    // ---- IRawElementProviderFragment / FragmentRoot ------------------------------------------------------------------------
    public int Navigate(int direction, void** ret)
    {
        var target = owner.Navigate(this, direction);
        if (target is not null) *ret = target.Ref(UiaCom.Fragment);
        return UiaCom.S_OK;
    }

    public int GetRuntimeId(nint* ret)
    {
        if (IsRoot) return UiaCom.S_OK; // fragment roots return NULL: UIA uses the HWND host's runtime id
        nint sa = OleAut32.SafeArrayCreateVector(VARIANT.VT_I4, 0, 2);
        if (sa == 0) return unchecked((int)0x8007000E); // E_OUTOFMEMORY
        int i0 = 0, i1 = 1, a = UiaAppendRuntimeId, b = runtimeKey;
        OleAut32.SafeArrayPutElement(sa, &i0, &a);
        OleAut32.SafeArrayPutElement(sa, &i1, &b);
        *ret = sa;
        return UiaCom.S_OK;
    }

    public int GetBoundingRectangle(UiaRect* r)
    {
        if (IsRoot) return UiaCom.S_OK; // the host supplies the root's rectangle
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        var w = owner.Native;
        var origin = w.ClientOriginOnScreen();
        float s = w.ScaleFactor;
        *r = new UiaRect { left = origin.X + n.Bounds.Left * s, top = origin.Y + n.Bounds.Top * s, width = n.Bounds.Size.Width * s, height = n.Bounds.Size.Height * s };
        return UiaCom.S_OK;
    }

    public int SetFocus()
    {
        var n = Node;
        if (n is null) return UiaCom.S_OK;
        if (n.Disabled) return UIA_E_ELEMENTNOTENABLED;
        owner.Perform(n.Id, AccessibilityAction.Focus);
        return UiaCom.S_OK;
    }

    public int GetFragmentRoot(void** ret) { *ret = owner.RootElement.Ref(UiaCom.Root); return UiaCom.S_OK; }

    public int ElementProviderFromPoint(double x, double y, void** ret)
    {
        var w = owner.Native;
        var origin = w.ClientOriginOnScreen();
        float s = w.ScaleFactor;
        var hit = owner.HitTest(new Point((float)((x - origin.X) / s), (float)((y - origin.Y) / s)));
        if (hit is not null) *ret = hit.Ref(UiaCom.Fragment);
        return UiaCom.S_OK;
    }

    public int GetFocus(void** ret)
    {
        var f = owner.Focused();
        if (f is not null) *ret = f.Ref(UiaCom.Fragment);
        return UiaCom.S_OK;
    }

    // ---- patterns ------------------------------------------------------------------------------------------------------------
    public int Invoke()
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        if (n.Disabled) return UIA_E_ELEMENTNOTENABLED;
        owner.Perform(n.Id, AccessibilityAction.Click);
        owner.RaiseInvoked(this);
        return UiaCom.S_OK;
    }

    public int Toggle()
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        if (n.Disabled) return UIA_E_ELEMENTNOTENABLED;
        if ((n.Actions & AccessibilityActions.Click) == 0) return UIA_E_NOTSUPPORTED;
        owner.Perform(n.Id, AccessibilityAction.Click); // Gpx toggles flip on click (Checkbox/Switch in Gpx.Components)
        return UiaCom.S_OK;
    }

    public int GetToggleState(int* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = WindowsAccessibility.ToggleState(n.Toggled);
        return UiaCom.S_OK;
    }

    public int SetValue(string value)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        if (ReadOnly(n)) return UIA_E_ELEMENTNOTENABLED;
        owner.ReplaceText(n.Id, n.IsSecure ? null : (n.Value ?? "").Length, value);
        return UiaCom.S_OK;
    }

    public int GetValue(nint* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = OleAut32.Bstr(ExposedValue(n));
        return UiaCom.S_OK;
    }

    public int GetIsReadOnly(int* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = ReadOnly(n) ? 1 : 0;
        return UiaCom.S_OK;
    }

    // RangeValue: the tree has no "set value" action, so SetValue steps with Increment/Decrement (Step, default 1) toward the
    // target, clamped to Min/Max (AccessKit's numeric SetValue has no Gpx equivalent yet).
    public int RangeSetValue(double target)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        if (RangeReadOnly(n)) return UIA_E_ELEMENTNOTENABLED;
        if (double.IsNaN(target)) return UiaCom.E_INVALIDARG;
        if (n.MinValue is { } lo && target < lo || n.MaxValue is { } hi && target > hi) return UiaCom.E_INVALIDARG;
        double step = n.Step is > 0 ? n.Step.Value : 1, current = n.NumericValue ?? 0;
        int steps = (int)Math.Clamp(Math.Round((target - current) / step), -10000, 10000);
        var action = steps > 0 ? AccessibilityAction.Increment : AccessibilityAction.Decrement;
        for (int i = 0; i < Math.Abs(steps); i++) owner.Perform(n.Id, action);
        return UiaCom.S_OK;
    }

    /// <summary>which: 0 value, 1 max, 2 min, 3 large change, 4 small change.</summary>
    public int RangeGet(int which, double* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        double v = n.NumericValue ?? 0;
        *ret = which switch { 1 => n.MaxValue ?? v, 2 => n.MinValue ?? v, 3 or 4 => n.Step ?? 0, _ => v };
        return UiaCom.S_OK;
    }

    public int RangeGetIsReadOnly(int* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = RangeReadOnly(n) ? 1 : 0;
        return UiaCom.S_OK;
    }

    // ExpandCollapse: the node's Expand/Collapse actions, else Click (disclosure buttons toggle on click).
    public int ExpandCollapse(bool expand)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        if (n.Disabled) return UIA_E_ELEMENTNOTENABLED;
        if (n.Expanded == expand) return UiaCom.S_OK;
        var (flag, action) = expand ? (AccessibilityActions.Expand, AccessibilityAction.Expand) : (AccessibilityActions.Collapse, AccessibilityAction.Collapse);
        if ((n.Actions & flag) != 0) owner.Perform(n.Id, action);
        else if ((n.Actions & AccessibilityActions.Click) != 0) owner.Perform(n.Id, AccessibilityAction.Click);
        else return UIA_E_NOTSUPPORTED;
        return UiaCom.S_OK;
    }

    public int GetExpandCollapseState(int* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = n.Expanded == true ? ExpandCollapseState_Expanded : ExpandCollapseState_Collapsed;
        return UiaCom.S_OK;
    }

    // SelectionItem: Gpx list items/tabs select on click; there is no deselect action, so RemoveFromSelection of a selected item
    // is not supported (single-selection containers).
    public int Select()
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        if (n.Disabled) return UIA_E_ELEMENTNOTENABLED;
        if (n.Selected == true) return UiaCom.S_OK;
        if ((n.Actions & AccessibilityActions.Click) == 0) return UIA_E_NOTSUPPORTED;
        owner.Perform(n.Id, AccessibilityAction.Click);
        return UiaCom.S_OK;
    }

    public int RemoveFromSelection()
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        return n.Selected == true ? UIA_E_NOTSUPPORTED : UiaCom.S_OK;
    }

    public int GetIsSelected(int* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = n.Selected == true ? 1 : 0;
        return UiaCom.S_OK;
    }

    public int GetSelectionContainer(void** ret)
    {
        if (Id is null) return UiaCom.S_OK;
        var c = owner.SelectionContainerOf(Id);
        if (c is not null) *ret = c.Ref(UiaCom.Simple);
        return UiaCom.S_OK;
    }

    // Selection (container): the selected items whose nearest selection container is this element. Gpx models single selection
    // (no multi-select flag in the tree), so CanSelectMultiple is false; tab lists always have a selected tab.
    static bool SelectionRequired(AccessibilityNode n) => n.Role == AccessibilityRole.TabList;

    public int GetSelection(nint* ret)
    {
        if (Id is null) return UiaCom.S_OK;
        var selected = owner.SelectedItemsOf(Id);
        nint sa = OleAut32.SafeArrayCreateVector(VARIANT.VT_UNKNOWN, 0, (uint)selected.Count);
        if (sa == 0) return unchecked((int)0x8007000E); // E_OUTOFMEMORY
        for (int i = 0; i < selected.Count; i++)
        {
            void* p = selected[i].Ref(UiaCom.Simple);
            int index = i;
            OleAut32.SafeArrayPutElement(sa, &index, p); // VT_UNKNOWN: the array takes its own reference
            Com.Release(p);
        }
        *ret = sa;
        return UiaCom.S_OK;
    }

    public int GetCanSelectMultiple(int* ret) { *ret = 0; return Node is null ? UIA_E_ELEMENTNOTAVAILABLE : UiaCom.S_OK; }

    public int GetIsSelectionRequired(int* ret)
    {
        var n = Node;
        if (n is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = SelectionRequired(n) ? 1 : 0;
        return UiaCom.S_OK;
    }

    // Grid: counts from the grid's AriaGridSize, else from the highest row/column index of its cells. GetItem finds the materialized
    // cell; a virtualized (not painted) cell inside the counts returns null, outside them E_INVALIDARG.
    public int GridGetCount(bool rows, int* ret)
    {
        if (Id is null || Node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        var (r, c) = owner.GridSize(Id);
        *ret = rows ? r : c;
        return UiaCom.S_OK;
    }

    public int GridGetItem(int row, int column, void** ret)
    {
        if (Id is null || Node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        var (rows, columns) = owner.GridSize(Id);
        if (row < 0 || column < 0 || row >= rows || column >= columns) return UiaCom.E_INVALIDARG;
        if (owner.GridCell(Id, row, column) is { } cell) *ret = cell.Ref(UiaCom.Simple);
        return UiaCom.S_OK;
    }

    /// <summary>which: 0 row, 1 column.</summary>
    public int GridItemGet(int which, int* ret)
    {
        if (Id is null || owner.GridPosition(Id) is not { } p) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = which == 0 ? p.Row : p.Column;
        return UiaCom.S_OK;
    }

    public int GridItemGetContainingGrid(void** ret)
    {
        if (Id is null || owner.GridPosition(Id) is not { } p) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = owner.Element(p.GridId).Ref(UiaCom.Simple);
        return UiaCom.S_OK;
    }

    // ---- TextPattern (TextInput nodes; see UiaTextRange.cs) -------------------------------------------------------------------
    /// <summary>Current text: the focused field's snapshot from its input handler, else the node's value.</summary>
    public string TextContent() => Id is null ? "" : owner.TextOf(Id);

    public bool TextReadOnly() => Node is not { } n || n.Disabled;

    /// <summary>Screen rectangles (device pixels) of [start, end); empty when the bounds are not known (see WindowsAccessibility.TextBounds).</summary>
    public List<UiaRect> TextBounds(int start, int end) => Id is null ? [] : owner.TextBounds(Id, start, end);

    public int TextGetSelection(nint* ret)
    {
        if (Id is null || Node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        var ranges = new List<UiaTextRange>();
        if (owner.TextSelectionOf(Id) is { } sel) ranges.Add(new UiaTextRange(this, sel.Start, sel.End));
        *ret = UiaTextRange.Array(ranges);
        return *ret == 0 ? unchecked((int)0x8007000E) : UiaCom.S_OK;
    }

    public int TextGetVisibleRanges(nint* ret)
    {
        if (Id is null || Node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = UiaTextRange.Array([new UiaTextRange(this, 0, TextContent().Length)]);
        return *ret == 0 ? unchecked((int)0x8007000E) : UiaCom.S_OK;
    }

    public int TextGetDocumentRange(void** ret)
    {
        if (Id is null || Node is null) return UIA_E_ELEMENTNOTAVAILABLE;
        *ret = UiaTextRange.Create(new UiaTextRange(this, 0, TextContent().Length));
        return UiaCom.S_OK;
    }

    public int TextRangeFromPoint(UiaPoint point, void** ret)
    {
        if (Id is null || Node is not { } n) return UIA_E_ELEMENTNOTAVAILABLE;
        int index = owner.TextIndexAtScreenPoint(Id, point.x, point.y)
            ?? (point.x < owner.Native.ClientOriginOnScreen().X + (n.Bounds.Left + n.Bounds.Width / 2) * owner.Native.ScaleFactor ? 0 : TextContent().Length);
        *ret = UiaTextRange.Create(new UiaTextRange(this, index, index));
        return UiaCom.S_OK;
    }

    // ---- Table / TableItem --------------------------------------------------------------------------------------------------
    /// <summary>A SAFEARRAY (VT_UNKNOWN) of the elements' IRawElementProviderSimple; the array holds its own references.</summary>
    public int ElementArray(IReadOnlyList<UiaElement> elements, nint* ret)
    {
        nint sa = OleAut32.SafeArrayCreateVector(VARIANT.VT_UNKNOWN, 0, (uint)elements.Count);
        if (sa == 0) return unchecked((int)0x8007000E);
        for (int i = 0; i < elements.Count; i++)
        {
            void* p = elements[i].Ref(UiaCom.Simple);
            int index = i;
            OleAut32.SafeArrayPutElement(sa, &index, p);
            Com.Release(p);
        }
        *ret = sa;
        return UiaCom.S_OK;
    }

    public int TableColumnHeaders(nint* ret) => Id is null || Node is null ? UIA_E_ELEMENTNOTAVAILABLE : ElementArray(owner.ColumnHeaders(Id, null), ret);

    public int TableItemColumnHeaders(nint* ret)
    {
        if (Id is null || owner.GridPosition(Id) is not { } p) return UIA_E_ELEMENTNOTAVAILABLE;
        return ElementArray(owner.ColumnHeaders(p.GridId, p.Column), ret);
    }
}
