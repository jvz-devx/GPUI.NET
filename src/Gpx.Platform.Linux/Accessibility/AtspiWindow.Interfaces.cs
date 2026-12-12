// AT-SPI2 interfaces of a window's frame and nodes: Accessible, Component, Action, Text (read-only text + caret), Value,
// Selection, Table and TableCell, plus org.freedesktop.DBus.Properties / Introspectable. Method names and signatures follow
// at-spi2-core xml/*.xml. Calls are answered from the served snapshot; actions go to IPlatformAccessibility.Perform (UI thread in
// production, since the D-Bus connection posts handlers through the Linux dispatcher).
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Accessibility;

internal sealed partial class AtspiWindow
{
    /// <summary>Answers a call to the frame (key -1) or a node (key) of this window.</summary>
    internal DBusMessage? Handle(int key, DBusMessage m)
    {
        var s = _s;
        if (key < 0) return HandleFrame(s, m);
        return s.ByKey.TryGetValue(key, out int i) ? HandleNode(s, i, m) : HandleGone(m);
    }

    /// <summary>A removed (defunct) object: GetState answers {defunct}; everything else UnknownObject.</summary>
    internal static DBusMessage HandleGone(DBusMessage m)
    {
        if (m.Interface is Atspi.IAccessible or null && m.Member == "GetState") return m.CreateReply("au", AtspiStateSet.Of(AtspiState.Defunct).ToWire());
        return m.CreateError(DBusNames.ErrorUnknownObject, $"{m.Path} is defunct (its node left the accessibility tree)");
    }

    static DBusMessage NotImplemented(DBusMessage m) => m.CreateError(DBusNames.ErrorUnknownMethod, $"{m.Interface}.{m.Member} is not implemented on {m.Path}");

    // ---- frame ------------------------------------------------------------------------------------------------------------------
    static readonly string[] FrameInterfaces = [Atspi.IAccessible, Atspi.IComponent];

    AtspiStateSet FrameStates()
    {
        var st = AtspiStateSet.Of(AtspiState.Enabled, AtspiState.Sensitive, AtspiState.Showing, AtspiState.Visible, AtspiState.Resizable, AtspiState.Focusable);
        return _host.IsActive ? st.With(AtspiState.Active) : st;
    }

    DBusMessage? HandleFrame(Served s, DBusMessage m)
    {
        switch (m.Interface)
        {
            case Atspi.Properties: return AtspiProps.Handle(m, FrameInterfaces, (iface, name) => (iface, name) switch
            {
                (Atspi.IAccessible, "Name") => DBusVariant.Of(Title),
                (Atspi.IAccessible, "Description" or "Locale" or "AccessibleId" or "HelpText") => DBusVariant.Of(""),
                (Atspi.IAccessible, "Parent") => new DBusVariant("(so)", _bridge.Ref(Atspi.RootPath)),
                (Atspi.IAccessible, "ChildCount") => DBusVariant.Of(s.Top.Count),
                _ => null,
            }, null);
            case Atspi.Introspectable: return AtspiProps.Introspect(m, FrameInterfaces);
            case Atspi.IComponent: return Component(s, -1, m);
            case Atspi.IAccessible or null:
                switch (m.Member)
                {
                    case "GetRole": return m.CreateReply("u", (uint)AtspiRole.Frame);
                    case "GetRoleName" or "GetLocalizedRoleName": return m.CreateReply("s", AtspiMap.RoleName(AtspiRole.Frame));
                    case "GetState": return m.CreateReply("au", FrameStates().ToWire());
                    case "GetAttributes": return m.CreateReply("a{ss}", new Dictionary<string, string>());
                    case "GetIndexInParent": return m.CreateReply("i", _bridge.IndexOf(this));
                    case "GetInterfaces": return Atspi.Reply(m, "as", FrameInterfaces);
                    default: return AccessibleCommon(s, -1, m);
                }
        }
        return NotImplemented(m);
    }

    /// <summary>Accessible methods shared by frame (i = -1) and nodes: children, relations, application.</summary>
    DBusMessage AccessibleCommon(Served s, int i, DBusMessage m)
    {
        var kids = s.ChildrenOf(i);
        switch (m.Member)
        {
            case "GetChildAtIndex":
            {
                int k = (int)m.ReadBody()[0];
                return Atspi.Reply(m, "(so)", k >= 0 && k < kids.Count ? _bridge.Ref(NodePath(s.Keys[kids[k]])) : Atspi.Null);
            }
            case "GetChildren": return Atspi.Reply(m, "a(so)", kids.Select(c => (object)_bridge.Ref(NodePath(s.Keys[c]))).ToArray());
            case "GetRelationSet": return Atspi.Reply(m, "a(ua(so))", Relations(s, i));
            case "GetApplication": return Atspi.Reply(m, "(so)", _bridge.Ref(Atspi.RootPath));
            default: return NotImplemented(m);
        }
    }

    object[] Relations(Served s, int i)
    {
        if (i < 0 || s.Tree.Nodes[i].Controls is not { Count: > 0 } ids) return [];
        var targets = new List<object>();
        var seen = new HashSet<int> { i };
        foreach (var id in ids)
        {
            if (string.IsNullOrEmpty(id)) continue;
            if (!s.ByAuthorId.TryGetValue(id, out int target) && !s.ById.TryGetValue(id, out target)) continue;
            if (seen.Add(target)) targets.Add(_bridge.Ref(NodePath(s.Keys[target])));
        }
        return targets.Count == 0 ? [] : [new object[] { Atspi.ControllerFor, targets.ToArray() }];
    }

    // ---- nodes ------------------------------------------------------------------------------------------------------------------
    static bool HasEditableText(AccessibilityNode n) =>
        n is { Role: AccessibilityRole.TextInput, IsSecure: false, Disabled: false };

    internal List<string> Interfaces(Served s, int i)
    {
        var n = s.Tree.Nodes[i];
        var list = new List<string> { Atspi.IAccessible, Atspi.IComponent };
        if (AtspiMap.Actions(n).Count > 0) list.Add(Atspi.IAction);
        if (AtspiMap.HasText(n)) list.Add(Atspi.IText);
        if (HasEditableText(n)) list.Add(Atspi.IEditableText);
        if (!string.IsNullOrEmpty(n.Url)) list.Add(Atspi.IHyperlink);
        if (n.NumericValue is not null) list.Add(Atspi.IValue);
        if (AtspiMap.IsSelectionContainer(n.Role)) list.Add(Atspi.ISelection);
        if (n.Role is AccessibilityRole.Grid or AccessibilityRole.Table) list.Add(Atspi.ITable);
        if (IsTableCell(s, i)) list.Add(Atspi.ITableCell);
        return list;
    }

    static bool IsTableCell(Served s, int i) =>
        s.Tree.Nodes[i] is { Role: AccessibilityRole.Cell or AccessibilityRole.ColumnHeader, ColumnIndex: not null } && s.GridOf[i] >= 0;

    DBusMessage? HandleNode(Served s, int i, DBusMessage m)
    {
        var n = s.Tree.Nodes[i];
        var ifaces = Interfaces(s, i);
        if (m.Interface is not null && m.Interface != Atspi.Properties && m.Interface != Atspi.Introspectable && !ifaces.Contains(m.Interface))
            return m.CreateError(Atspi.ErrorUnknownInterface, $"{m.Path} ({n.Role}) does not implement {m.Interface}");
        switch (m.Interface)
        {
            case Atspi.Properties: return AtspiProps.Handle(m, ifaces, (iface, name) => NodeProperty(s, i, iface, name), (msg, iface, name, v) => SetNodeProperty(s, i, msg, iface, name, v));
            case Atspi.Introspectable: return AtspiProps.Introspect(m, ifaces);
            case Atspi.IComponent: return Component(s, i, m);
            case Atspi.IAction: return Action(n, m);
            case Atspi.IText: return Text(s, i, m);
            case Atspi.IHyperlink: return Hyperlink(s, i, m);
            case Atspi.IEditableText: return EditText(s, i, m);
            case Atspi.ISelection: return Selection(s, i, m);
            case Atspi.ITable: return Table(s, i, m);
            case Atspi.ITableCell: return TableCell(s, i, m);
            case Atspi.IValue: return NotImplemented(m); // Value has properties only
            case Atspi.IAccessible or null:
                switch (m.Member)
                {
                    case "GetRole": return m.CreateReply("u", (uint)AtspiMap.Role(n));
                    case "GetRoleName" or "GetLocalizedRoleName": return m.CreateReply("s", AtspiMap.RoleName(AtspiMap.Role(n)));
                    case "GetState": return m.CreateReply("au", AtspiMap.States(n).ToWire());
                    case "GetAttributes": return m.CreateReply("a{ss}", AtspiMap.Attributes(n, n.Role is AccessibilityRole.Row or AccessibilityRole.Cell ? s.RowOf[i] : n.RowIndex, n.ColumnIndex));
                    case "GetIndexInParent": return m.CreateReply("i", s.IndexInParent(i));
                    case "GetInterfaces": return Atspi.Reply(m, "as", ifaces.ToArray());
                    default: return AccessibleCommon(s, i, m);
                }
        }
        return NotImplemented(m);
    }

    DBusMessage Hyperlink(Served s, int i, DBusMessage m)
    {
        switch (m.Member)
        {
            case "GetObject" or "GetURI":
                if (m.Signature != "i") return m.CreateError(Atspi.ErrorInvalidArgs, "Expected an anchor index (i)");
                bool first = (int)m.ReadBody()[0] == 0;
                if (m.Member == "GetURI") return m.CreateReply("s", first ? s.Tree.Nodes[i].Url! : "");
                return Atspi.Reply(m, "(so)", first ? _bridge.Ref(NodePath(s.Keys[i])) : Atspi.Null);
            case "IsValid":
                if (!string.IsNullOrEmpty(m.Signature)) return m.CreateError(Atspi.ErrorInvalidArgs, "IsValid takes no arguments");
                return m.CreateReply("b", true);
            default: return NotImplemented(m);
        }
    }

    DBusVariant? NodeProperty(Served s, int i, string iface, string name)
    {
        var n = s.Tree.Nodes[i];
        switch (iface, name)
        {
            case (Atspi.IAccessible, "Name"): return DBusVariant.Of(AtspiMap.Name(n));
            case (Atspi.IAccessible, "Description"): return DBusVariant.Of(n.Description ?? "");
            case (Atspi.IAccessible, "Parent"): return new DBusVariant("(so)", _bridge.Ref(ParentPath(s, i)));
            case (Atspi.IAccessible, "ChildCount"): return DBusVariant.Of(s.Children[i].Count);
            case (Atspi.IAccessible, "Locale" or "HelpText"): return DBusVariant.Of("");
            case (Atspi.IAccessible, "AccessibleId"): return DBusVariant.Of(n.AuthorId ?? "");
            case (Atspi.IHyperlink, "NAnchors"): return DBusVariant.Of(1);
            case (Atspi.IHyperlink, "StartIndex" or "EndIndex"): return DBusVariant.Of(-1);
            case (Atspi.IAction, "NActions"): return DBusVariant.Of(AtspiMap.Actions(n).Count);
            case (Atspi.IText, "CharacterCount"): return DBusVariant.Of(TextOf(n).Length);
            case (Atspi.IText, "CaretOffset"): return DBusVariant.Of(CaretOf(n));
            case (Atspi.IValue, "CurrentValue"): return new DBusVariant("d", n.NumericValue ?? 0);
            case (Atspi.IValue, "MinimumValue"): return new DBusVariant("d", n.MinValue ?? 0);
            case (Atspi.IValue, "MaximumValue"): return new DBusVariant("d", n.MaxValue ?? Math.Max(1, n.NumericValue ?? 0));
            case (Atspi.IValue, "MinimumIncrement"): return new DBusVariant("d", n.Step ?? 0);
            case (Atspi.IValue, "Text"): return DBusVariant.Of(AtspiMap.ExposedText(n) ?? "");
            case (Atspi.ISelection, "NSelectedChildren"): return DBusVariant.Of(s.Children[i].Count(c => s.Tree.Nodes[c].Selected == true));
            case (Atspi.ITable, "NRows"): return DBusVariant.Of(TableSize(s, i).Rows);
            case (Atspi.ITable, "NColumns"): return DBusVariant.Of(TableSize(s, i).Columns);
            case (Atspi.ITable, "Caption" or "Summary"): return new DBusVariant("(so)", Atspi.Null);
            case (Atspi.ITable, "NSelectedRows"): return DBusVariant.Of(SelectedRows(s, i).Count);
            case (Atspi.ITable, "NSelectedColumns"): return DBusVariant.Of(0);
            case (Atspi.ITableCell, "ColumnSpan" or "RowSpan"): return DBusVariant.Of(1);
            case (Atspi.ITableCell, "Position"): return new DBusVariant("(ii)", new object[] { s.RowOf[i] ?? -1, n.ColumnIndex ?? -1 });
            case (Atspi.ITableCell, "Table"): return new DBusVariant("(so)", s.GridOf[i] >= 0 ? _bridge.Ref(NodePath(s.Keys[s.GridOf[i]])) : Atspi.Null);
            default: return null;
        }
    }

    DBusMessage SetNodeProperty(Served s, int i, DBusMessage m, string iface, string name, DBusVariant value)
    {
        var n = s.Tree.Nodes[i];
        if (iface == Atspi.IValue && name == "CurrentValue")
        {
            // One step toward the requested value through the node's increment/decrement actions (Gpx has no "set value" action).
            double target = Convert.ToDouble(value.Innermost(), System.Globalization.CultureInfo.InvariantCulture), current = n.NumericValue ?? 0;
            if (target == current) return m.CreateReply();
            var action = target > current ? AccessibilityAction.Increment : AccessibilityAction.Decrement;
            if ((n.Actions & (AccessibilityActions)(1 << (int)action)) != 0 && _source.Perform(n.Id, action)) return m.CreateReply();
            return m.CreateError(Atspi.ErrorPropertyReadOnly, $"{n.Role} \"{n.Label}\" cannot change its value (no {action} action)");
        }
        return m.CreateError(Atspi.ErrorPropertyReadOnly, $"{iface}.{name} is read-only");
    }

    // ---- Component ----------------------------------------------------------------------------------------------------------------
    Bounds? ParentBounds(Served s, int i) => i >= 0 && s.Tree.Nodes[i].Parent is var p && p >= 0 && p < i ? s.Tree.Nodes[p].Bounds : null;

    DBusMessage Component(Served s, int i, DBusMessage m)
    {
        var n = i >= 0 ? s.Tree.Nodes[i] : null;
        switch (m.Member)
        {
            case "GetExtents":
            {
                var coord = (AtspiCoord)(uint)m.ReadBody()[0];
                var (x, y, w, h) = n is null ? FrameExtents(coord) : Extents(n.Bounds, coord, ParentBounds(s, i));
                return Atspi.Reply(m, "(iiii)", new object[] { x, y, w, h });
            }
            case "GetPosition":
            {
                var coord = (AtspiCoord)(uint)m.ReadBody()[0];
                var (x, y, _, _) = n is null ? FrameExtents(coord) : Extents(n.Bounds, coord, ParentBounds(s, i));
                return m.CreateReply("ii", x, y);
            }
            case "GetSize":
            {
                var (_, _, w, h) = n is null ? FrameExtents(AtspiCoord.Window) : Extents(n.Bounds, AtspiCoord.Window, null);
                return m.CreateReply("ii", w, h);
            }
            case "Contains":
            {
                var b = m.ReadBody();
                var p = ToWindow((int)b[0], (int)b[1], (AtspiCoord)(uint)b[2], ParentBounds(s, i));
                bool inside = n is null ? new Bounds(Point.Zero, _host.ContentSize).Contains(p) : n.Bounds.Contains(p);
                return m.CreateReply("b", inside);
            }
            case "GetAccessibleAtPoint":
            {
                var b = m.ReadBody();
                var p = ToWindow((int)b[0], (int)b[1], (AtspiCoord)(uint)b[2], ParentBounds(s, i));
                int hit = HitTest(s, i, p);
                return Atspi.Reply(m, "(so)", hit >= 0 ? _bridge.Ref(NodePath(s.Keys[hit])) : Atspi.Null);
            }
            case "GetLayer": return m.CreateReply("u", n is null ? 7u : 3u); // LAYER_WINDOW / LAYER_WIDGET
            case "GetMDIZOrder": return m.CreateReply("n", (short)-1);
            case "GetAlpha": return m.CreateReply("d", 1.0);
            case "GrabFocus": return m.CreateReply("b", n is not null && (n.Actions & AccessibilityActions.Focus) != 0 && _source.Perform(n.Id, AccessibilityAction.Focus));
            case "ScrollTo": return m.CreateReply("b", n is not null && (n.Actions & AccessibilityActions.ScrollIntoView) != 0 && _source.Perform(n.Id, AccessibilityAction.ScrollIntoView));
            case "SetExtents" or "SetPosition" or "SetSize" or "ScrollToPoint": return m.CreateReply("b", false);
            default: return NotImplemented(m);
        }
    }

    /// <summary>Deepest descendant of i (-1: of the frame) whose bounds contain p; children painted later win.</summary>
    static int HitTest(Served s, int i, Point p)
    {
        var kids = s.ChildrenOf(i);
        for (int k = kids.Count - 1; k >= 0; k--)
        {
            int c = kids[k];
            if (!s.Tree.Nodes[c].Bounds.Contains(p)) continue;
            int deeper = HitTest(s, c, p);
            return deeper >= 0 ? deeper : c;
        }
        return -1;
    }

    // ---- Action ---------------------------------------------------------------------------------------------------------------
    DBusMessage Action(AccessibilityNode n, DBusMessage m)
    {
        var actions = AtspiMap.Actions(n);
        switch (m.Member)
        {
            case "GetActions": return Atspi.Reply(m, "a(sss)", actions.Select(a => (object)new object[] { a.Name, a.Description, "" }).ToArray());
            case "GetName" or "GetLocalizedName" or "GetDescription" or "GetKeyBinding" or "DoAction":
            {
                int k = (int)m.ReadBody()[0];
                bool valid = k >= 0 && k < actions.Count;
                return m.Member switch
                {
                    "GetName" or "GetLocalizedName" => m.CreateReply("s", valid ? actions[k].Name : ""),
                    "GetDescription" => m.CreateReply("s", valid ? actions[k].Description : ""),
                    "GetKeyBinding" => m.CreateReply("s", valid && k == 0 ? n.KeyShortcuts ?? "" : ""),
                    _ => m.CreateReply("b", valid && _source.Perform(n.Id, actions[k].Action)),
                };
            }
            default: return NotImplemented(m);
        }
    }

    // ---- Text (read-only) ---------------------------------------------------------------------------------------------------------
    AtspiText TextOf(AccessibilityNode n)
    {
        if (_text is { } t && t.NodeId == n.Id && (!n.IsSecure || (t.Secure && t.Text.Length == n.ValueLength))) return t.Text;
        return new AtspiText(n.Role == AccessibilityRole.TextInput ? AtspiMap.ExposedText(n) ?? "" : AtspiMap.Name(n));
    }

    int CaretOf(AccessibilityNode n)
    {
        if (_text is { } t && t.NodeId == n.Id) return t.Caret;
        return n.Role == AccessibilityRole.TextInput ? 0 : -1;
    }

    DBusMessage Text(Served s, int i, DBusMessage m)
    {
        var n = s.Tree.Nodes[i];
        var text = TextOf(n);
        var snap = _text is { } t && t.NodeId == n.Id ? t : null;
        var b = m.Signature.Length > 0 ? m.ReadBody() : [];
        switch (m.Member)
        {
            case "GetText": return m.CreateReply("s", text.Sub((int)b[0], (int)b[1]));
            case "GetCharacterAtOffset": return m.CreateReply("i", text.CharAt((int)b[0]));
            case "GetTextAtOffset" or "GetTextBeforeOffset" or "GetTextAfterOffset":
            {
                int off = (int)b[0]; uint type = (uint)b[1];
                var (st, en) = m.Member == "GetTextAtOffset" ? text.At(off, type) : m.Member == "GetTextBeforeOffset" ? text.Before(off, type) : text.After(off, type);
                return m.CreateReply("sii", text.Sub(st, en), st, en);
            }
            case "GetStringAtOffset":
            {
                var (st, en) = text.Unit((int)b[0], (uint)b[1]);
                return m.CreateReply("sii", text.Sub(st, en), st, en);
            }
            case "GetNSelections": return m.CreateReply("i", snap is { } sn && sn.SelEnd > sn.SelStart ? 1 : 0);
            case "GetSelection":
            {
                bool has = (int)b[0] == 0 && snap is { } sg && sg.SelEnd > sg.SelStart;
                return m.CreateReply("ii", has ? snap!.SelStart : 0, has ? snap!.SelEnd : 0);
            }
            case "SetCaretOffset" or "AddSelection" or "RemoveSelection" or "SetSelection" or "ScrollSubstringTo" or "ScrollSubstringToPoint":
                return m.CreateReply("b", false); // read-only text interface
            case "GetAttributes": return m.CreateReply("a{ss}ii", new Dictionary<string, string>(), 0, text.Length);
            case "GetAttributeRun": return m.CreateReply("a{ss}ii", new Dictionary<string, string>(), 0, text.Length);
            case "GetAttributeValue": return m.CreateReply("s", "");
            case "GetDefaultAttributes" or "GetDefaultAttributeSet": return m.CreateReply("a{ss}", new Dictionary<string, string>());
            case "GetBoundedRanges": return Atspi.Reply(m, "a(iisv)", Array.Empty<object>());
            case "GetCharacterExtents":
            {
                int off = (int)b[0];
                var (x, y, w, h) = RangeExtents(s, i, text, off, off + 1, (AtspiCoord)(uint)b[1]);
                return m.CreateReply("iiii", x, y, w, h);
            }
            case "GetRangeExtents":
            {
                var (x, y, w, h) = RangeExtents(s, i, text, (int)b[0], (int)b[1], (AtspiCoord)(uint)b[2]);
                return m.CreateReply("iiii", x, y, w, h);
            }
            case "GetOffsetAtPoint":
            {
                if (snap is null || !_host.IsUiThread || _host.InputHandler is not { } h) return m.CreateReply("i", -1);
                var p = ToWindow((int)b[0], (int)b[1], (AtspiCoord)(uint)b[2], ParentBounds(s, i));
                return m.CreateReply("i", h.CharacterIndexForPoint(p) is { } u ? text.FromUtf16(u) : -1);
            }
            default: return NotImplemented(m);
        }
    }

    /// <summary>Screen extents of a character range: measured by the focused field's input handler on the UI thread, else the node's
    /// bounds (the whole field).</summary>
    (int, int, int, int) RangeExtents(Served s, int i, AtspiText text, int start, int end, AtspiCoord coord)
    {
        var n = s.Tree.Nodes[i];
        if (_text is { } t && t.NodeId == n.Id && _host.IsUiThread && _host.InputHandler is { } h
            && h.BoundsForRange(new Utf16Range(text.ToUtf16(start), text.ToUtf16(Math.Max(start, end)))) is { } r)
            return Extents(r, coord, ParentBounds(s, i));
        return Extents(n.Bounds, coord, ParentBounds(s, i));
    }

    // ---- Selection ------------------------------------------------------------------------------------------------------------------
    DBusMessage Selection(Served s, int i, DBusMessage m)
    {
        var kids = s.Children[i];
        var selected = kids.Where(c => s.Tree.Nodes[c].Selected == true).ToList();
        switch (m.Member)
        {
            case "GetSelectedChild":
            {
                int k = (int)m.ReadBody()[0];
                return Atspi.Reply(m, "(so)", k >= 0 && k < selected.Count ? _bridge.Ref(NodePath(s.Keys[selected[k]])) : Atspi.Null);
            }
            case "IsChildSelected":
            {
                int k = (int)m.ReadBody()[0];
                return m.CreateReply("b", k >= 0 && k < kids.Count && s.Tree.Nodes[kids[k]].Selected == true);
            }
            case "SelectChild":
            {
                // Selecting an item = activating it (the Kit lists, tabs and grids select on click), like UIA's SelectionItem.Select.
                int k = (int)m.ReadBody()[0];
                if (k < 0 || k >= kids.Count) return m.CreateReply("b", false);
                var c = s.Tree.Nodes[kids[k]];
                return m.CreateReply("b", c.Selected == true || ((c.Actions & AccessibilityActions.Click) != 0 && _source.Perform(c.Id, AccessibilityAction.Click)));
            }
            case "DeselectSelectedChild" or "DeselectChild" or "SelectAll" or "ClearSelection": return m.CreateReply("b", false);
            default: return NotImplemented(m);
        }
    }

    // ---- Table / TableCell ------------------------------------------------------------------------------------------------------------
    (int Rows, int Columns) TableSize(Served s, int g)
    {
        var n = s.Tree.Nodes[g];
        int maxRow = -1, maxCol = -1;
        if (n.RowCount is null || n.ColumnCount is null)
            for (int i = 0; i < s.Tree.Nodes.Count; i++)
            {
                if (s.GridOf[i] != g) continue;
                if (s.RowOf[i] is { } r && s.Tree.Nodes[i].Role != AccessibilityRole.ColumnHeader) maxRow = Math.Max(maxRow, r);
                if (s.Tree.Nodes[i].ColumnIndex is { } c) maxCol = Math.Max(maxCol, c);
            }
        return (n.RowCount ?? maxRow + 1, n.ColumnCount ?? maxCol + 1);
    }

    /// <summary>The materialized cell at (row, column) of grid g, or -1 (virtualized rows are not in the tree).</summary>
    static int CellAt(Served s, int g, int row, int column)
    {
        for (int i = 0; i < s.Tree.Nodes.Count; i++)
            if (s.GridOf[i] == g && s.Tree.Nodes[i] is { Role: AccessibilityRole.Cell } c && c.ColumnIndex == column && s.RowOf[i] == row) return i;
        return -1;
    }

    static int ColumnHeaderOf(Served s, int g, int column)
    {
        for (int i = 0; i < s.Tree.Nodes.Count; i++)
            if (s.GridOf[i] == g && s.Tree.Nodes[i] is { Role: AccessibilityRole.ColumnHeader } h && h.ColumnIndex == column) return i;
        return -1;
    }

    static List<int> SelectedRows(Served s, int g)
    {
        var rows = new SortedSet<int>();
        for (int i = 0; i < s.Tree.Nodes.Count; i++)
            if (s.GridOf[i] == g && s.Tree.Nodes[i].Selected == true && s.RowOf[i] is { } r && s.Tree.Nodes[i].Role is AccessibilityRole.Row or AccessibilityRole.Cell) rows.Add(r);
        return [.. rows];
    }

    DBusMessage Table(Served s, int g, DBusMessage m)
    {
        var (rows, cols) = TableSize(s, g);
        var b = m.Signature.Length > 0 ? m.ReadBody() : [];
        bool IsSelected(int row, int column)
        {
            if (row < 0 || row >= rows || column < 0 || column >= cols) return false;
            int cell = CellAt(s, g, row, column);
            // A selected row may contain a partial cell range. Only inherit row selection
            // when the cell does not expose a selection state of its own.
            if (cell >= 0 && s.Tree.Nodes[cell].Selected is bool selected) return selected;
            return SelectedRows(s, g).Contains(row);
        }
        object[] RefOrNull(int i) => i >= 0 ? _bridge.Ref(NodePath(s.Keys[i])) : Atspi.Null;
        switch (m.Member)
        {
            case "GetAccessibleAt": return Atspi.Reply(m, "(so)", RefOrNull(CellAt(s, g, (int)b[0], (int)b[1])));
            case "GetIndexAt": { int r = (int)b[0], c = (int)b[1]; return m.CreateReply("i", r >= 0 && c >= 0 && c < cols && r < rows ? r * cols + c : -1); }
            case "GetRowAtIndex": { int k = (int)b[0]; return m.CreateReply("i", cols > 0 && k >= 0 && k < rows * cols ? k / cols : -1); }
            case "GetColumnAtIndex": { int k = (int)b[0]; return m.CreateReply("i", cols > 0 && k >= 0 && k < rows * cols ? k % cols : -1); }
            case "GetRowDescription": return m.CreateReply("s", "");
            case "GetColumnDescription": { int h = ColumnHeaderOf(s, g, (int)b[0]); return m.CreateReply("s", h >= 0 ? AtspiMap.Name(s.Tree.Nodes[h]) : ""); }
            case "GetRowExtentAt" or "GetColumnExtentAt": { int r = (int)b[0], c = (int)b[1]; return m.CreateReply("i", r >= 0 && c >= 0 && r < rows && c < cols ? 1 : 0); }
            case "GetRowHeader": return Atspi.Reply(m, "(so)", Atspi.Null);
            case "GetColumnHeader": return Atspi.Reply(m, "(so)", RefOrNull(ColumnHeaderOf(s, g, (int)b[0])));
            case "GetSelectedRows": return m.CreateReply("ai", SelectedRows(s, g).ToArray());
            case "GetSelectedColumns": return m.CreateReply("ai", Array.Empty<int>());
            case "IsRowSelected": return m.CreateReply("b", SelectedRows(s, g).Contains((int)b[0]));
            case "IsColumnSelected": return m.CreateReply("b", false);
            case "IsSelected": return m.CreateReply("b", IsSelected((int)b[0], (int)b[1]));
            case "AddRowSelection" or "AddColumnSelection" or "RemoveRowSelection" or "RemoveColumnSelection": return m.CreateReply("b", false);
            case "GetRowColumnExtentsAtIndex":
            {
                int k = (int)b[0];
                if (cols <= 0 || k < 0 || k >= rows * cols) return m.CreateReply("biiiib", false, 0, 0, 0, 0, false);
                int r = k / cols, c = k % cols;
                return m.CreateReply("biiiib", true, r, c, 1, 1, IsSelected(r, c));
            }
            default: return NotImplemented(m);
        }
    }

    DBusMessage TableCell(Served s, int i, DBusMessage m)
    {
        var n = s.Tree.Nodes[i];
        int g = s.GridOf[i];
        switch (m.Member)
        {
            case "GetRowColumnSpan": return m.CreateReply("biiii", true, s.RowOf[i] ?? -1, n.ColumnIndex ?? -1, 1, 1);
            case "GetColumnHeaderCells":
            {
                int h = n.Role == AccessibilityRole.ColumnHeader || n.ColumnIndex is not { } c ? -1 : ColumnHeaderOf(s, g, c);
                return Atspi.Reply(m, "a(so)", h >= 0 ? new object[] { _bridge.Ref(NodePath(s.Keys[h])) } : Array.Empty<object>());
            }
            case "GetRowHeaderCells": return Atspi.Reply(m, "a(so)", Array.Empty<object>());
            default: return NotImplemented(m);
        }
    }
}
