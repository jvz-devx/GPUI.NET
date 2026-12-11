// Tree: virtualized tree view. Expanded nodes are flattened into a visible-row list each render and
// shown through UniformList, so only on-screen rows become elements. Keyboard follows the common tree-view pattern
// (WAI-ARIA tree view practice): Up/Down move, Right expands or moves to the first child, Left collapses or moves to the
// parent, Home/End, Enter activates, letters jump by label (Kit's ListNavigator typeahead).
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>App-owned state of a <see cref="Tree{TKey}"/>: expanded nodes, selected node, scroll position.</summary>
public sealed class TreeState<TKey> where TKey : notnull
{
    internal readonly UniformListScrollHandle Scroll = new();
    internal readonly ListNavigator Typeahead = new();
    /// <summary>Expanded nodes.</summary>
    public HashSet<TKey> Expanded { get; } = [];
    /// <summary>Selected node (meaningful only while <see cref="HasSelection"/>; for value-type keys it is default otherwise).</summary>
    public TKey? Selected { get; private set; }
    /// <summary>Whether a node is selected.</summary>
    public bool HasSelection { get; private set; }
    /// <summary>The rows' scroll handle.</summary>
    public UniformListScrollHandle ScrollHandle => Scroll;

    /// <summary>Selects a node.</summary>
    /// <remarks>Only the state changes: the tree shows it on its next render, no <c>OnSelect</c> handler runs, the view is not
    /// refreshed and collapsed ancestors are not expanded (a node that isn't visible shows no selection).</remarks>
    /// <param name="key">The node to select.</param>
    public void Select(TKey key) { Selected = key; HasSelection = true; }
    /// <summary>Clears the selection.</summary>
    public void ClearSelection() { Selected = default; HasSelection = false; }
}

/// <summary>
/// A virtualized tree over app data:
/// <code>
/// Kit.Tree("files", _tree, roots, node =&gt; node.Children, node =&gt; node.Name).OnActivate((node, w, cx) =&gt; Open(node))
/// </code>
/// </summary>
public sealed class Tree<TKey> : IRenderOnce where TKey : notnull
{
    readonly ElementId _id;
    readonly TreeState<TKey> _state;
    readonly IReadOnlyList<TKey> _roots;
    readonly Func<TKey, IReadOnlyList<TKey>> _children;
    readonly Func<TKey, string> _label;
    Action<TKey, Window, App>? _onActivate;
    Action<TKey, Window, App>? _onSelect;
    Length _height = Length.Rems(16);
    float _rowHeight = 28;
    string? _ariaLabel;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">The tree's element id; it also keys the tree's focus handle, so it must be unique among the Kit controls
    /// of the rendering view (a duplicate makes the render throw <see cref="InvalidOperationException"/>), and it is the default
    /// accessible name.</param>
    /// <param name="state">Expanded nodes, selection and scroll position, kept by the app across renders (one per tree).</param>
    /// <param name="roots">The top-level nodes.</param>
    /// <param name="children">A node's children, or an empty list for a leaf. Called for every shown node on each render and
    /// again for each key press or row click, so keep it cheap.</param>
    /// <param name="label">A node's text, also its accessible name and the text typeahead matches.</param>
    public Tree(ElementId id, TreeState<TKey> state, IReadOnlyList<TKey> roots, Func<TKey, IReadOnlyList<TKey>> children, Func<TKey, string> label)
    { _id = id; _state = state; _roots = roots; _children = children; _label = label; }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Tree<TKey> OnActivate(Func<TKey, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Enter or double-click on a leaf node (on a node with children, both expand or collapse it instead).</summary>
    /// <param name="handler">Runs on the UI thread with the activated node, the window and the app. A later call replaces it.</param>
    /// <returns>This tree, for chaining.</returns>
    public Tree<TKey> OnActivate(Action<TKey, Window, App> handler) { _onActivate = handler; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public Tree<TKey> OnSelect(Func<TKey, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>A node was selected by click or keyboard.</summary>
    /// <remarks>It runs after <see cref="TreeState{TKey}.Selected"/> was updated, also when the node was already selected (a
    /// second click on it). <see cref="TreeState{TKey}.Select"/> called by the app does not run it.</remarks>
    /// <param name="handler">Runs on the UI thread with the selected node, the window and the app. A later call replaces it.</param>
    /// <returns>This tree, for chaining.</returns>
    public Tree<TKey> OnSelect(Action<TKey, Window, App> handler) { _onSelect = handler; return this; }
    /// <summary>Height of the tree (rows scroll inside).</summary>
    /// <param name="height">The tree's height (default 16rem).</param>
    /// <returns>This tree, for chaining.</returns>
    public Tree<TKey> Height(Length height) { _height = height; return this; }
    /// <summary>Name read by screen readers ("Files"); default: the tree id.</summary>
    /// <param name="label">The tree's accessible name.</param>
    /// <returns>This tree, for chaining.</returns>
    public Tree<TKey> AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Row height in px (default 28).</summary>
    /// <param name="px">Height of every row in pixels; rows are virtualized at this uniform height.</param>
    /// <returns>This tree, for chaining.</returns>
    public Tree<TKey> RowHeight(float px) { _rowHeight = px; return this; }

    internal readonly record struct Row(TKey Key, int Depth, int Parent, bool HasChildren, int Position, int SetSize);

    // Visible rows plus each row's 1-based position among its siblings and the sibling count (accessibility set position).
    internal static List<Row> FlattenRows(IReadOnlyList<TKey> roots, Func<TKey, IReadOnlyList<TKey>> children, ISet<TKey> expanded)
    {
        var rows = new List<Row>();
        void Walk(IReadOnlyList<TKey> nodes, int depth, int parent)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                var kids = children(n);
                int ix = rows.Count;
                rows.Add(new Row(n, depth, parent, kids.Count > 0, i + 1, nodes.Count));
                if (kids.Count > 0 && expanded.Contains(n)) Walk(kids, depth + 1, ix);
            }
        }
        Walk(roots, 0, -1);
        return rows;
    }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = _state;
        var roots = _roots; var children = _children;
        var rows = FlattenRows(roots, children, st.Expanded);
        var label = _label;
        var onActivate = _onActivate; var onSelect = _onSelect;
        var focus = KitState.FocusHandle(window, cx, _id, "tree");
        int selIx = st.HasSelection ? rows.FindIndex(r => EqualityComparer<TKey>.Default.Equals(r.Key, st.Selected!)) : -1;
        float rowH = _rowHeight;

        void SelectAt(int ix, Window w, App app)
        {
            if (ix < 0 || ix >= rows.Count) return;
            st.Select(rows[ix].Key);
            st.Scroll.ScrollToItem(ix, ScrollStrategy.Nearest);
            onSelect?.Invoke(rows[ix].Key, w, app);
            w.Refresh();
        }
        void Toggle(TKey k, Window w)
        {
            if (!st.Expanded.Remove(k)) st.Expanded.Add(k);
            w.Refresh();
        }
        // Row handlers find their node in the current rows: keys handled since the frame was painted may have re-flattened them.
        // -1 when the node is no longer shown (a key collapsed its parent).
        int RowOf(TKey key)
        {
            rows = FlattenRows(roots, children, st.Expanded);
            return rows.FindIndex(r => EqualityComparer<TKey>.Default.Equals(r.Key, key));
        }

        var nav = st.Typeahead;
        nav.Count = rows.Count;
        nav.Label = i => label(rows[i].Key);
        nav.IsDisabled = _ => false;
        nav.Loop = false;
        nav.Highlighted = selIx;

        // One hover refinement for all unselected rows of this render instead of one per row. The rows only read it.
        var rowHover = new StyleRefinement().Bg(KitColor.Fade(c.Accent, 0.5f));
        var list = Ui.UniformList("rows", rows.Count, (range, w, app) =>
        {
            var items = new List<IIntoElement>(range.Count);
            for (int i = range.Start; i < range.End; i++)
            {
                var (key, depth, _, hasKids, position, setSize) = rows[i];
                var text = label(key);
                bool expanded = hasKids && st.Expanded.Contains(key);
                bool selected = i == selIx;
                var row = Ui.Div().Id(i).Flex().FlexRow().ItemsCenter().Gap(4).H(rowH).Pl(8 + depth * 16).Pr(8).Rounded(t.Radius.Sm)
                    .WhitespaceNowrap()
                    .Child(Ui.Div().Id("chevron").W(14).TextColor(c.MutedForeground).Child(hasKids ? (expanded ? "▾" : "▸") : "")
                        .OnMouseDown(MouseButton.Left, (_, w2, a2) =>
                        {
                            if (!hasKids) return;
                            a2.StopPropagation();
                            w2.Focus(focus);
                            if (RowOf(key) is not (>= 0 and var at)) return;
                            Toggle(key, w2); SelectAt(at, w2, a2);
                        }))
                    .Child(text)
                    // Accessibility (List/ListItem with level, expanded, selection; the selected row is the active descendant
                    // while the tree has focus). Click selects; Expand/Collapse toggle nodes with children.
                    .Role(AccessibilityRole.ListItem).AriaLabel(text).AriaLevel(depth + 1).AriaPositionInSet(position, setSize)
                    .AriaSelected(selected).AriaActiveDescendant(selected)
                    .OnAccessibilityAction(AccessibilityAction.Click, (w2, a2) => { w2.Focus(focus); SelectAt(RowOf(key), w2, a2); })
                    .OnMouseDown(MouseButton.Left, (e, w2, a2) =>
                    {
                        w2.Focus(focus);
                        if (RowOf(key) is not (>= 0 and var at)) return;
                        SelectAt(at, w2, a2);
                        if (e.ClickCount == 2) { if (hasKids) Toggle(key, w2); else onActivate?.Invoke(key, w2, a2); }
                    });
                if (hasKids)
                {
                    row.AriaExpanded(expanded)
                       .OnAccessibilityAction(AccessibilityAction.Expand, (w2, _) => { if (!st.Expanded.Contains(key)) Toggle(key, w2); })
                       .OnAccessibilityAction(AccessibilityAction.Collapse, (w2, _) => { if (st.Expanded.Contains(key)) Toggle(key, w2); });
                }
                if (selected) row.Bg(focus.IsFocused(w) ? c.Accent : KitColor.Fade(c.Accent, 0.6f)).TextColor(c.AccentForeground);
                else row.Hover(rowHover);
                items.Add(row);
            }
            return items;
        }).TrackScroll(st.Scroll).Flex1();

        return Ui.Div().Id(_id).TrackFocus(focus).KeyContext("KitTree")
            .Role(AccessibilityRole.List).AriaLabel(_ariaLabel ?? _id.ToString()).Flex().FlexCol().H(_height).P(4)
            .Rounded(t.Radius.Md).Border(1).BorderColor(c.Border).Bg(c.Background).TextSize(t.Typography.Sm)
            .FocusVisible(KitStyle.FocusRing(t))
            .Child(list)
            .OnKeyDown((e, w, app) =>
            {
                var k = e.Keystroke;
                if (k.Modifiers.Control || k.Modifiers.Platform || k.Modifiers.Alt) return;
                // Read the rows and selection now, not from the last render: several keys can arrive before the next frame, and an
                // expand or collapse changes the rows.
                rows = FlattenRows(roots, children, st.Expanded);
                int cur = st.HasSelection ? rows.FindIndex(r => EqualityComparer<TKey>.Default.Equals(r.Key, st.Selected!)) : -1;
                nav.Count = rows.Count;
                nav.Highlighted = cur;
                switch (k.Key)
                {
                    case "down": SelectAt(cur < 0 ? 0 : Math.Min(rows.Count - 1, cur + 1), w, app); break;
                    case "up": SelectAt(cur < 0 ? 0 : Math.Max(0, cur - 1), w, app); break;
                    case "home": SelectAt(0, w, app); break;
                    case "end": SelectAt(rows.Count - 1, w, app); break;
                    case "right" when cur >= 0:
                        if (rows[cur].HasChildren && !st.Expanded.Contains(rows[cur].Key)) Toggle(rows[cur].Key, w);
                        else if (rows[cur].HasChildren) SelectAt(cur + 1, w, app);
                        break;
                    case "left" when cur >= 0:
                        if (rows[cur].HasChildren && st.Expanded.Contains(rows[cur].Key)) Toggle(rows[cur].Key, w);
                        else if (rows[cur].Parent >= 0) SelectAt(rows[cur].Parent, w, app);
                        break;
                    case "enter" when cur >= 0:
                        if (rows[cur].HasChildren) Toggle(rows[cur].Key, w); else onActivate?.Invoke(rows[cur].Key, w, app);
                        break;
                    default:
                        if (k.KeyChar is { Length: 1 } ch && !char.IsControl(ch[0]) && nav.Typeahead(ch, app.Now)) SelectAt(nav.Highlighted, w, app);
                        else return;
                        break;
                }
                app.StopPropagation();
            });
    }
}
