// Roving focus group: one tab stop for a group of items; arrow keys move focus between them
// (tab lists, toolbars, radio groups, segmented controls). Behavior follows common desktop/ARIA practice.
namespace Gpx.ComponentKit.Base;

/// <summary>Which arrow keys move focus in a <see cref="RovingFocusGroup"/>.</summary>
public enum RovingOrientation
{
    /// <summary>Left/Right.</summary>
    Horizontal,
    /// <summary>Up/Down.</summary>
    Vertical,
    /// <summary>All four arrows.</summary>
    Both,
}

/// <summary>
/// Roving focus for a group of items (build one per render). Only the current item is a tab stop, so Tab enters and leaves the
/// group in one step; arrow keys, Home and End move focus between enabled items.
/// <code>
/// var group = RovingFocusGroup.Begin(window, cx, "toolbar");
/// foreach (var tool in tools) row.Child(Ui.Div().Pressable(window, cx, tool.Id, ...).TrackFocus(group.Item(tool.Id, current: tool == active)));
/// group.Attach(row);
/// </code>
/// </summary>
public sealed class RovingFocusGroup
{
    sealed class GroupState { public FocusId? LastFocused; }
    readonly record struct Entry(FocusHandle Handle, bool Current, bool Disabled);

    readonly Window _window;
    readonly App _cx;
    readonly ElementId _id;
    readonly GroupState _state;
    readonly List<Entry> _items = [];
    RovingOrientation _orientation = RovingOrientation.Horizontal;
    bool _loop = true;
    Action<int, Window, App>? _onFocusItem;

    RovingFocusGroup(Window window, App cx, ElementId id)
    {
        _window = window; _cx = cx; _id = id;
        _state = KitState.Get(window, id, () => new GroupState());
    }

    /// <summary>Starts a group for this render.</summary>
    public static RovingFocusGroup Begin(Window window, App cx, ElementId id) => new(window, cx, id);

    /// <summary>Arrow keys that move focus (default horizontal).</summary>
    public RovingFocusGroup Orientation(RovingOrientation o) { _orientation = o; return this; }
    /// <summary>Whether moving past the last item wraps to the first (default true).</summary>
    public RovingFocusGroup Loop(bool loop) { _loop = loop; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public RovingFocusGroup OnFocusItem(Func<int, Window, App, ValueTask> f) => throw new NotSupportedException();

    /// <summary>Called with the item index after arrow keys moved focus to it (Tabs use it to select).</summary>
    public RovingFocusGroup OnFocusItem(Action<int, Window, App> f) { _onFocusItem = f; return this; }

    /// <summary>The focus handle of the next item (retained by itemId). current marks the item Tab should land on.</summary>
    public FocusHandle Item(ElementId itemId, bool current = false, bool disabled = false)
    {
        var h = KitState.FocusHandle(_window, _cx, itemId, "roving focus item");
        _items.Add(new Entry(h, current, disabled));
        return h;
    }

    /// <summary>Number of items added so far.</summary>
    public int Count => _items.Count;

    /// <summary>Index of the item Tab lands on: the focused item, else the last focused, else the current, else the first enabled.</summary>
    public int TabStopIndex()
    {
        // Plain loops: this runs for every group on every render, and predicates over _window or the last focus id
        // would allocate delegates.
        var items = _items;
        for (int i = 0; i < items.Count; i++)
            if (!items[i].Disabled && items[i].Handle.IsFocused(_window)) return i;
        if (_state.LastFocused is { } lf)
            for (int i = 0; i < items.Count; i++)
                if (items[i].Handle.Id == lf && !items[i].Disabled && items[i].Current) return i;
        for (int i = 0; i < items.Count; i++)
            if (items[i].Current && !items[i].Disabled) return i;
        for (int i = 0; i < items.Count; i++)
            if (!items[i].Disabled) return i;
        return -1;
    }

    /// <summary>Finishes the group: sets tab stops and adds the arrow-key handling to container (which must contain the items).</summary>
    public T Attach<T>(T container) where T : IInteractiveElement
    {
        int stop = TabStopIndex();
        for (int i = 0; i < _items.Count; i++) _items[i].Handle.TabStop(i == stop);
        var items = _items.ToArray();
        var orientation = _orientation; var loop = _loop; var onFocus = _onFocusItem; var state = _state;
        container.OnKeyDown((e, w, app) =>
        {
            var k = e.Keystroke;
            if (k.Modifiers.Any) return;
            int cur = Array.FindIndex(items, x => x.Handle.IsFocused(w));
            if (cur < 0) return;
            int target = k.Key switch
            {
                "right" when orientation != RovingOrientation.Vertical => Step(items, cur, +1, loop),
                "down" when orientation != RovingOrientation.Horizontal => Step(items, cur, +1, loop),
                "left" when orientation != RovingOrientation.Vertical => Step(items, cur, -1, loop),
                "up" when orientation != RovingOrientation.Horizontal => Step(items, cur, -1, loop),
                "home" => Step(items, -1, +1, false),
                "end" => Step(items, items.Length, -1, false),
                _ => -2,
            };
            if (target == -2) return;
            app.StopPropagation();
            if (target < 0 || target == cur) return;
            state.LastFocused = items[target].Handle.Id;
            w.Focus(items[target].Handle);
            onFocus?.Invoke(target, w, app);
        });
        return container;
    }

    static int Step(Entry[] items, int from, int dir, bool loop)
    {
        int n = items.Length;
        for (int k = 1; k <= n; k++)
        {
            int i = from + dir * k;
            if (loop) i = ((i % n) + n) % n;
            else if (i < 0 || i >= n) return -1;
            if (!items[i].Disabled) return i;
        }
        return -1;
    }
}
