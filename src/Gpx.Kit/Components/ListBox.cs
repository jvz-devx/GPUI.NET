// ListBox: a virtualized list of options with single or multiple selection. Only the visible rows become elements
// (UniformList), and the key index is rebuilt only when the app passes a new item list, so 100,000 items cost about what
// 30 do per frame. Keyboard follows the WAI-ARIA listbox practice with the desktop modifier model for multiple selection:
// arrows select, Shift extends from the anchor, Ctrl (Cmd on macOS) moves without selecting, Space toggles.
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>How many items a <see cref="ListBox{TKey}"/> lets the user select.</summary>
public enum ListBoxSelectionMode
{
    /// <summary>At most one item; selection follows the keyboard focus.</summary>
    Single,
    /// <summary>Any number of items: Shift extends, Ctrl (Cmd on macOS) toggles with a click and moves without selecting.</summary>
    Multiple,
}

/// <summary>
/// App-owned state of a <see cref="ListBox{TKey}"/>: selected items (by key), the focused item, the range anchor and the scroll
/// position. Keep one per list box in your view, like a scroll handle. Items that leave the list are dropped from the selection
/// at the next render.
/// </summary>
public sealed class ListBoxState<TKey> where TKey : notnull
{
    internal readonly UniformListScrollHandle Scroll = new();
    internal readonly ListNavigator Typeahead = new() { Loop = false };
    internal FocusHandle? Focus;
    readonly HashSet<TKey> _selected = [];
    IReadOnlyList<TKey> _items = [];
    readonly Dictionary<TKey, int> _index = [];
    int _indexedCount;
    bool _check = true;
    TKey? _focused, _anchor;
    bool _hasFocused, _hasAnchor;
    TKey? _reveal;
    bool _hasReveal;

    /// <summary>The selected items (in no particular order).</summary>
    public IReadOnlyCollection<TKey> Selected => _selected;
    /// <summary>Whether the item with this key is selected.</summary>
    /// <param name="key">The item key.</param>
    /// <returns>True when it is selected.</returns>
    public bool IsSelected(TKey key) => _selected.Contains(key);
    /// <summary>The item with the keyboard cursor (meaningful only while <see cref="HasFocusedItem"/>).</summary>
    public TKey? FocusedItem => _focused;
    /// <summary>Whether an item has the keyboard cursor.</summary>
    public bool HasFocusedItem => _hasFocused;
    /// <summary>The rows' scroll handle (ScrollToItem, VisibleRange).</summary>
    public UniformListScrollHandle ScrollHandle => Scroll;
    /// <summary>The list box's focus handle (null until it rendered once).</summary>
    public FocusHandle? FocusHandle => Focus;

    /// <summary>Selects only this item and moves the cursor and the range anchor to it.</summary>
    /// <remarks>Only the state changes: the list shows it on its next render, and no selection handler runs.</remarks>
    /// <param name="key">The item to select.</param>
    public void Select(TKey key) { _selected.Clear(); _selected.Add(key); SetFocused(key); SetAnchor(key); _check = true; }
    /// <summary>Replaces the selection (a single-selection list box keeps only one of them, the cursor item if selected).</summary>
    /// <param name="keys">The items to select.</param>
    public void SetSelected(IEnumerable<TKey> keys) { _selected.Clear(); _selected.UnionWith(keys); _check = true; }
    /// <summary>Clears the selection; the cursor stays where it is.</summary>
    public void ClearSelection() => _selected.Clear();
    /// <summary>Scrolls the least distance that shows the item with this key, for example after <see cref="Select"/> picked an
    /// item that may be off screen (GPUI: <c>scroll_to_reveal_item</c>).</summary>
    /// <remarks>The key is looked up when the list box next renders, so it may name an item that the items passed to that render
    /// add. A key that is not in that list is ignored.</remarks>
    /// <param name="key">The item to show.</param>
    public void ScrollToRevealItem(TKey key) { _reveal = key; _hasReveal = true; }

    void SetFocused(TKey key) { _focused = key; _hasFocused = true; }
    void SetAnchor(TKey key) { _anchor = key; _hasAnchor = true; }

    internal IReadOnlyList<TKey> Items => _items;
    internal int Count => _items.Count;
    internal int IndexOf(TKey key) => _index.TryGetValue(key, out var i) ? i : -1;
    internal int FocusedIndex => _hasFocused ? IndexOf(_focused!) : -1;
    internal int AnchorIndex => _hasAnchor ? IndexOf(_anchor!) : -1;

    // Adopts the item list: rebuilds the key index when the list changed, then drops keys that left it from the selection,
    // the cursor and the anchor, and trims a single selection to one item. Cheap when nothing changed.
    internal void Sync(IReadOnlyList<TKey> items, ListBoxSelectionMode mode)
    {
        if (!ReferenceEquals(items, _items) || items.Count != _indexedCount)
        {
            _items = items;
            _index.Clear();
            _index.EnsureCapacity(items.Count);
            for (int i = 0; i < items.Count; i++)
                if (!_index.TryAdd(items[i], i)) throw new ArgumentException($"ListBox items need unique keys: '{items[i]}' appears twice (at {_index[items[i]]} and {i}).", nameof(items));
            _indexedCount = items.Count;
            _check = true;
        }
        if (_hasReveal)
        {
            if (_index.TryGetValue(_reveal!, out int reveal)) Scroll.ScrollToItem(reveal, ScrollStrategy.Nearest);
            _reveal = default; _hasReveal = false;
        }
        if (mode == ListBoxSelectionMode.Single && _selected.Count > 1) _check = true;
        if (!_check) return;
        _check = false;
        if (_hasFocused && !_index.ContainsKey(_focused!)) { _focused = default; _hasFocused = false; }
        if (_hasAnchor && !_index.ContainsKey(_anchor!)) { _anchor = default; _hasAnchor = false; }
        _selected.RemoveWhere(k => !_index.ContainsKey(k));
        if (mode == ListBoxSelectionMode.Single && _selected.Count > 1)
        {
            var keep = _hasFocused && _selected.Contains(_focused!) ? _focused! : _selected.MinBy(IndexOf)!;
            _selected.Clear();
            _selected.Add(keep);
        }
    }

    bool SelectOnly(int ix)
    {
        var key = _items[ix];
        bool changed = !(_selected.Count == 1 && _selected.Contains(key));
        if (changed) { _selected.Clear(); _selected.Add(key); }
        return changed;
    }

    bool SelectRange(int from, int to)
    {
        if (from > to) (from, to) = (to, from);
        bool changed = _selected.Count != to - from + 1;
        for (int i = from; i <= to && !changed; i++) changed = !_selected.Contains(_items[i]);
        if (!changed) return false;
        _selected.Clear();
        for (int i = from; i <= to; i++) _selected.Add(_items[i]);
        return true;
    }

    /// <summary>Moves the cursor to index (clamped). Plain: selects only it and sets the anchor. extend (multiple): selects the
    /// range from the anchor. focusOnly (multiple): moves the cursor without selecting. Returns whether the selection changed.</summary>
    internal bool MoveTo(int ix, bool extend, bool focusOnly, ListBoxSelectionMode mode)
    {
        if (_items.Count == 0) return false;
        ix = Math.Clamp(ix, 0, _items.Count - 1);
        SetFocused(_items[ix]);
        if (mode == ListBoxSelectionMode.Multiple && extend) return SelectRange(AnchorIndex is >= 0 and var a ? a : ix, ix);
        if (mode == ListBoxSelectionMode.Multiple && focusOnly) return false;
        SetAnchor(_items[ix]);
        return SelectOnly(ix);
    }

    /// <summary>A click on the item at index: plain selects only it; extend (Shift, multiple) selects the range from the anchor;
    /// toggle (Ctrl/Cmd, multiple) adds or removes it. Returns whether the selection changed.</summary>
    internal bool Click(int ix, bool extend, bool toggle, ListBoxSelectionMode mode)
    {
        if (ix < 0 || ix >= _items.Count) return false;
        if (mode == ListBoxSelectionMode.Multiple && extend) { SetFocused(_items[ix]); return SelectRange(AnchorIndex is >= 0 and var a ? a : ix, ix); }
        if (mode == ListBoxSelectionMode.Multiple && toggle)
        {
            var key = _items[ix];
            SetFocused(key); SetAnchor(key);
            if (!_selected.Remove(key)) _selected.Add(key);
            return true;
        }
        return MoveTo(ix, false, false, mode);
    }

    /// <summary>Space: toggles the cursor item (multiple) or selects it (single); with extend (Shift, multiple) selects the range
    /// from the anchor to the cursor. Returns whether the selection changed.</summary>
    internal bool ToggleFocused(bool extend, ListBoxSelectionMode mode)
    {
        int f = FocusedIndex;
        if (f < 0) return false;
        if (mode == ListBoxSelectionMode.Single) return SelectOnly(f);
        return extend ? SelectRange(AnchorIndex is >= 0 and var a ? a : f, f) : Click(f, false, true, mode);
    }

    /// <summary>Selects every item (multiple only). Returns whether the selection changed.</summary>
    internal bool SelectAll(ListBoxSelectionMode mode)
    {
        if (mode != ListBoxSelectionMode.Multiple || _selected.Count == _items.Count) return false;
        foreach (var k in _items) _selected.Add(k);
        return true;
    }
}

/// <summary>
/// A virtualized list box over app data:
/// <code>
/// Kit.ListBox("files", _files, names, n =&gt; n).AriaLabel("Files").SelectionMode(ListBoxSelectionMode.Multiple)
///    .OnSelectionChange((selected, w, cx) =&gt; ...).OnActivate((name, w, cx) =&gt; Open(name))
/// </code>
/// Up/Down, Page Up/Down and Home/End move the cursor and select; letters jump by label. With multiple selection, Shift
/// extends from the anchor, Ctrl (Cmd on macOS) moves the cursor without selecting, Space toggles the cursor item, Shift+Space
/// selects the range to it and Ctrl+A (Cmd+A) selects everything. Click selects; Shift+click and Ctrl/Cmd+click extend and
/// toggle. Enter or a double click activates.
/// </summary>
public sealed class ListBox<TKey> : IRenderOnce where TKey : notnull
{
    readonly ElementId _id;
    readonly ListBoxState<TKey> _state;
    readonly IReadOnlyList<TKey> _items;
    readonly Func<TKey, string> _label;
    Func<TKey, IIntoElement>? _content;
    ListBoxSelectionMode _mode;
    Action<IReadOnlyCollection<TKey>, Window, App>? _onSelectionChange;
    Action<TKey, Window, App>? _onActivate;
    Length _height = Length.Rems(16);
    bool _fill, _disabled;
    float _rowHeight = 32;
    string? _ariaLabel;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">The list box's element id; it also keys its focus handle, so it must be unique among the Kit controls of
    /// the rendering view, and it is the default accessible name.</param>
    /// <param name="state">Selection, cursor and scroll position, kept by the app across renders (one per list box).</param>
    /// <param name="items">The item keys in display order, unique (a duplicate throws <see cref="ArgumentException"/>). The key
    /// index is rebuilt when this is a different list or its count changed, so pass a new list after editing it in place.</param>
    /// <param name="label">An item's text: shown in the row (unless <see cref="ItemContent"/> is set), its accessible name and what
    /// typeahead matches. Called for visible rows each frame and during typeahead, so keep it cheap.</param>
    public ListBox(ElementId id, ListBoxState<TKey> state, IReadOnlyList<TKey> items, Func<TKey, string> label)
    { _id = id; _state = state; _items = items; _label = label; }

    /// <summary>Single (default) or multiple selection.</summary>
    /// <param name="mode">The selection mode.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> SelectionMode(ListBoxSelectionMode mode) { _mode = mode; return this; }
    /// <summary>Custom row content in place of the label text (the label stays the accessible name and the typeahead text).</summary>
    /// <param name="content">Builds a visible row's content; called for visible rows only.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> ItemContent(Func<TKey, IIntoElement> content) { _content = content; return this; }
    /// <summary>Height of the list box (default 16rem); rows scroll inside it.</summary>
    /// <param name="height">The height; ignored while <see cref="Fill"/> is on.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> Height(Length height) { _height = height; return this; }
    /// <summary>Fills the remaining height of a flex-column parent (Flex1, MinH 0) instead of a fixed height.</summary>
    /// <param name="fill">True to fill; false uses <see cref="Height"/>.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> Fill(bool fill = true) { _fill = fill; return this; }
    /// <summary>Row height in px (default 32).</summary>
    /// <param name="px">Height of every row; rows are virtualized at this uniform height.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> RowHeight(float px) { _rowHeight = px; return this; }
    /// <summary>Disabled: ignores input, skipped by Tab, dimmed.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> Disabled(bool disabled = true) { _disabled = disabled; return this; }
    /// <summary>Name read by screen readers ("Files"); default: the id.</summary>
    /// <param name="label">The accessible name.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> AriaLabel(string label) { _ariaLabel = label; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public ListBox<TKey> OnSelectionChange(Func<IReadOnlyCollection<TKey>, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called after the user changed the selection.</summary>
    /// <remarks>The state already holds the new selection when it runs. <see cref="ListBoxState{TKey}.Select"/> and the other
    /// state methods called by the app do not run it.</remarks>
    /// <param name="handler">Runs on the UI thread with <see cref="ListBoxState{TKey}.Selected"/>, the window and the app. A later
    /// call replaces it.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> OnSelectionChange(Action<IReadOnlyCollection<TKey>, Window, App> handler) { _onSelectionChange = handler; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public ListBox<TKey> OnActivate(Func<TKey, Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Enter on the cursor item, or a double click on an item.</summary>
    /// <param name="handler">Runs on the UI thread with the item, the window and the app. A later call replaces it.</param>
    /// <returns>This list box, for chaining.</returns>
    public ListBox<TKey> OnActivate(Action<TKey, Window, App> handler) { _onActivate = handler; return this; }

    static bool Secondary(Modifiers m) => OperatingSystem.IsMacOS() ? m.Platform : m.Control;

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var st = _state;
        var mode = _mode;
        st.Sync(_items, mode);
        var label = _label; var content = _content;
        var onChange = _onSelectionChange; var onActivate = _onActivate;
        bool disabled = _disabled;
        var focus = KitState.FocusHandle(window, cx, _id, "list box");
        focus.TabStop(!disabled);
        st.Focus = focus;
        int count = st.Count;
        int cursor = st.FocusedIndex;
        bool focused = focus.IsFocused(window);
        float rowH = _rowHeight;

        void Changed(bool changed, Window w, App app)
        {
            if (st.FocusedIndex is >= 0 and var f) st.Scroll.ScrollToItem(f, ScrollStrategy.Nearest);
            if (changed) onChange?.Invoke(st.Selected, w, app);
            w.Refresh();
        }

        var rowHover = new StyleRefinement().Bg(KitColor.Fade(c.Accent, 0.5f));
        var list = Ui.UniformList("rows", count, (range, w, app) =>
        {
            var items = new List<IIntoElement>(range.Count);
            for (int i = range.Start; i < range.End; i++)
            {
                var key = st.Items[i];
                var text = label(key);
                bool sel = st.IsSelected(key);
                bool isCursor = i == cursor;
                int ix = i;
                var row = Ui.Div().Id(i).Flex().FlexRow().ItemsCenter().Gap(8).H(rowH).Px(8).Rounded(t.Radius.Sm)
                    .WhitespaceNowrap().OverflowHidden().Border(1).BorderColor(Rgba.Transparent)
                    .Child(content is null ? Ui.Div().Child(text) : content(key))
                    .Role(AccessibilityRole.ListItem).AriaLabel(text).AriaSelected(sel).AriaPositionInSet(i + 1, count)
                    .AriaActiveDescendant(isCursor)
                    .OnAccessibilityAction(AccessibilityAction.Click, (w2, a2) =>
                    {
                        w2.Focus(focus);
                        if (disabled) return;
                        Changed(st.Click(ix, false, mode == ListBoxSelectionMode.Multiple, mode), w2, a2);
                    })
                    .OnMouseDown(MouseButton.Left, (e, w2, a2) =>
                    {
                        if (disabled) return;
                        w2.Focus(focus);
                        // A double click activates the item without changing a selection the first click made.
                        if (e.ClickCount == 2) { onActivate?.Invoke(key, w2, a2); return; }
                        Changed(st.Click(ix, e.Modifiers.Shift, Secondary(e.Modifiers), mode), w2, a2);
                    });
                if (sel) row.Bg(focused ? c.Accent : KitColor.Fade(c.Accent, 0.6f)).TextColor(c.AccentForeground);
                else if (!disabled) row.Hover(rowHover);
                if (isCursor && focused && w.LastInputWasKeyboard) row.BorderColor(c.Ring);
                items.Add(row);
            }
            return items;
        }).TrackScroll(st.Scroll).Flex1();

        var nav = st.Typeahead;
        var root = Ui.Div().Id(_id).TrackFocus(focus).KeyContext("KitListBox")
            .Role(AccessibilityRole.List).AriaLabel(_ariaLabel ?? _id.ToString()).AriaDisabled(disabled)
            .AriaMultiSelectable(mode == ListBoxSelectionMode.Multiple)
            .Flex().FlexCol().P(4).Rounded(t.Radius.Md).Border(1).BorderColor(c.Border).Bg(c.Background).TextSize(t.Typography.Sm)
            .Child(list);
        if (_fill) root.Flex1().MinH(Length.Px(0)); else root.H(_height);
        if (disabled) return root.Opacity(0.5f).CursorNotAllowed();
        return root.FocusVisible(KitStyle.FocusRing(t))
            .OnKeyDown((e, w, app) =>
            {
                var k = e.Keystroke;
                var m = k.Modifiers;
                if (m.Alt || m.Function) return;
                bool sec = Secondary(m), shift = m.Shift;
                // The other platform modifier (Ctrl on macOS, Super elsewhere) is not ours.
                if (OperatingSystem.IsMacOS() ? m.Control : m.Platform) return;
                int n = st.Count;
                int cur = st.FocusedIndex;
                int page = Math.Max(1, st.Scroll.VisibleRange.Count - 1);
                int? target = k.Key switch
                {
                    "down" => cur < 0 ? 0 : cur + 1,
                    "up" => cur < 0 ? 0 : cur - 1,
                    "pagedown" => cur < 0 ? 0 : cur + page,
                    "pageup" => cur < 0 ? 0 : cur - page,
                    "home" => 0,
                    "end" => n - 1,
                    _ => null,
                };
                if (target is { } to)
                {
                    if (n == 0) return;
                    app.StopPropagation();
                    Changed(st.MoveTo(to, shift, sec && !shift, mode), w, app);
                    return;
                }
                switch (k.Key)
                {
                    case "space" when !sec || mode == ListBoxSelectionMode.Multiple:
                        if (cur < 0) { if (n > 0) Changed(st.MoveTo(0, false, false, mode), w, app); }
                        else Changed(st.ToggleFocused(shift, mode), w, app);
                        break;
                    case "a" when sec && !shift && mode == ListBoxSelectionMode.Multiple:
                        Changed(st.SelectAll(mode), w, app);
                        break;
                    case "enter" when !sec && !shift:
                        if (cur >= 0) onActivate?.Invoke(st.Items[cur], w, app);
                        break;
                    default:
                        if (sec || k.KeyChar is not { Length: 1 } ch || char.IsControl(ch[0])) return;
                        nav.Count = n;
                        nav.Label = i => label(st.Items[i]);
                        nav.Highlighted = cur;
                        if (!nav.Typeahead(ch, app.Now)) return;
                        Changed(st.MoveTo(nav.Highlighted, false, false, mode), w, app);
                        break;
                }
                app.StopPropagation();
            });
    }
}
