// App-wide model of native window tab groups. Behaviour follows GPUI app.rs SystemWindowTabController @7c643f45 (add_tab,
// sync_tab_group, remove_tab, move_tab_to_new_window, merge_all_windows, select_next_tab/select_previous_tab,
// get_next/prev_tab_group_window, update_tab_position/title, visibility); the implementation is original.
// Differences, all deliberate:
// - Gpx records every window it opens (an untabbed window is a group of one); upstream records only windows the platform reports as
//   tabbed and picks the rest up when they are activated.
// - Group order (next/previous group) is the group id order; upstream iterates a hash map, whose order is arbitrary.
// - AppKit performs Show Next/Previous Tab from the system Window menu (GpxNSWindow calls super and then
//   reports it), so the controller does not activate a window for it: the newly selected tab's activation re-syncs the model.
//   Upstream overrides AppKit's switch and activates the next tab itself. SelectNextTab/SelectPreviousTab below do activate, for
//   app-drawn tab bars and keyboard shortcuts.
namespace Gpx;

/// <summary>
/// The app's record of native window tab groups (GPUI: SystemWindowTabController): which windows are tabs of one native window, their
/// order, which tab was active last, and whether the tab bar is shown. Gpx keeps it up to date from window open/close/activation and
/// from the system Window menu's tab actions (<see cref="Window.ObserveSystemWindowTabActions(Action{SystemWindowTabAction, Window, App})"/>); an app that draws its own tab bar
/// reads it and observes it with <see cref="App.ObserveSystemWindowTabs(Action{App})"/> on its Context. Get it from <see cref="App.SystemWindowTabs"/>.
/// </summary>
public sealed class SystemWindowTabController
{
    readonly AppCore _core;
    readonly SortedDictionary<int, List<SystemWindowTab>> _groups = new();
    readonly Dictionary<WindowId, long> _lastActive = new();
    readonly List<SubEntry> _observers = new();
    long _activationSeq;
    bool? _visible;
    bool _changeQueued;

    internal SystemWindowTabController(AppCore core) { _core = core; }

    /// <summary>All tab groups in group order; each lists its tabs in tab order (GPUI: tab_groups).</summary>
    public IReadOnlyList<IReadOnlyList<SystemWindowTab>> TabGroups
    {
        get
        {
            var r = new List<IReadOnlyList<SystemWindowTab>>(_groups.Count);
            foreach (var g in _groups.Values) r.Add(g.ToArray());
            return r;
        }
    }

    /// <summary>The tabs of the group that holds window id, in tab order, or null when the window is not recorded (GPUI: tabs).</summary>
    public IReadOnlyList<SystemWindowTab>? Tabs(WindowId id) => GroupOf(id) is { } g ? _groups[g].ToArray() : null;

    /// <summary>Whether the native tab bar is shown (GPUI: is_visible). False until a window reported it.</summary>
    public bool IsVisible => _visible ?? false;
    /// <summary>Sets the tab bar visibility only if nobody set it yet (GPUI: init_visible).</summary>
    public void InitVisible(bool visible) { _core.CheckThread("SystemWindowTabController.InitVisible"); if (_visible is null) { _visible = visible; Changed(); } }
    /// <summary>Records the tab bar visibility (GPUI: set_visible).</summary>
    public void SetVisible(bool visible) { _core.CheckThread("SystemWindowTabController.SetVisible"); if (_visible != visible) { _visible = visible; Changed(); } }

    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete(SynchronousCallback.UseSpawn, error: true)]
    public Subscription Observe(Func<App, ValueTask> f)
        => throw new NotSupportedException(SynchronousCallback.UseSpawn);

    /// <summary>Calls f (deferred to the end of the current update) after the recorded groups, order, titles or visibility changed.
    /// .NET extension: upstream observers watch the controller global instead. The subscription has no owner: only Dispose ends it.
    /// From an entity, use <see cref="App.ObserveSystemWindowTabs(Action{App})"/> on its Context, which stops when the entity is
    /// released.</summary>
    public Subscription Observe(Action<App> f) => _core.AddListObserver(_observers, f);

    internal Subscription Observe(Action<App> f, EntitySlot? owner) => _core.AddListObserver(_observers, f, owner);

    /// <summary>Marks window id as the most recently active tab (GPUI: update_last_active).</summary>
    public void UpdateLastActive(WindowId id)
    {
        _core.CheckThread("SystemWindowTabController.UpdateLastActive");
        if (GroupOf(id) is null) return;
        _lastActive[id] = ++_activationSeq;
    }

    /// <summary>Moves window id's tab to index within its group; an index past the end is ignored (GPUI: update_tab_position).</summary>
    public void UpdateTabPosition(WindowId id, int index)
    {
        _core.CheckThread("SystemWindowTabController.UpdateTabPosition");
        if (!TryFind(id, out _, out var tabs, out int cur)) return;
        if (index < 0 || index >= tabs.Count || cur == index) return;
        var tab = tabs[cur];
        tabs.RemoveAt(cur);
        tabs.Insert(index, tab);
        Changed();
    }

    /// <summary>Renames window id's tab (GPUI: update_tab_title). Window.SetTitle calls it.</summary>
    public void UpdateTabTitle(WindowId id, string title)
    {
        _core.CheckThread("SystemWindowTabController.UpdateTabTitle");
        if (!TryFind(id, out _, out var tabs, out int i)) return;
        if (tabs[i].Title == title) return;
        tabs[i] = tabs[i] with { Title = title };
        Changed();
    }

    /// <summary>
    /// Records window id with the tab list the platform reports for it (GPUI: add_tab): when a group holds exactly the other windows of
    /// that list, the tab joins it at the end; otherwise the list becomes a new group. Ignored when the list does not contain id. A window
    /// that is already recorded leaves its old group first (Gpx records every window once; upstream calls add_tab only for new windows).
    /// </summary>
    public void AddTab(WindowId id, IReadOnlyList<SystemWindowTab> tabs)
    {
        _core.CheckThread("SystemWindowTabController.AddTab");
        SystemWindowTab? tab = null;
        foreach (var t in tabs) if (t.Handle.Id == id) { tab = t; break; }
        if (tab is null) return;
        if (GroupOf(id) is { } old)
        {
            var oldTabs = _groups[old];
            oldTabs.RemoveAt(IndexIn(oldTabs, id));
            if (oldTabs.Count == 0) _groups.Remove(old);
        }
        var expected = SortedIds(tabs, except: id);
        foreach (var (gid, group) in _groups)
            if (SortedIds(group, except: null).SequenceEqual(expected)) { group.Add(tab); Changed(); return; }
        _groups[NextGroupId()] = new List<SystemWindowTab>(tabs);
        Changed();
    }

    /// <summary>
    /// Replaces the recorded group that contains tabs with the group the platform reports (GPUI: sync_tab_group), for regrouping done
    /// outside Gpx (the user dragging a tab between windows, the OS restoring tabs). Membership decides: a group with exactly these windows
    /// is left as it is, so an order the app set with UpdateTabPosition survives. Windows that were already grouped together keep their
    /// recorded order among themselves; windows joining them take the platform's positions.
    /// </summary>
    public void SyncTabGroup(IReadOnlyList<SystemWindowTab> tabs)
    {
        _core.CheckThread("SystemWindowTabController.SyncTabGroup");
        var ids = new List<WindowId>(tabs.Count);
        foreach (var t in tabs) ids.Add(t.Handle.Id);
        foreach (var group in _groups.Values)
            if (group.Count == ids.Count && group.TrueForAll(t => ids.Contains(t.Handle.Id))) return;

        // The recorded group sharing the most of these windows (lowest group id on a tie) supplies their order.
        List<WindowId> existingOrder = new();
        int bestShared = -1;
        foreach (var group in _groups.Values)
        {
            int shared = group.Count(t => ids.Contains(t.Handle.Id));
            if (shared <= bestShared) continue;
            bestShared = shared;
            existingOrder = group.Select(t => t.Handle.Id).Where(ids.Contains).ToList();
        }
        int next = 0;
        var ordered = ids.Select(i => existingOrder.Contains(i) ? existingOrder[next++] : i).ToList();
        var sorted = tabs.OrderBy(t => ordered.IndexOf(t.Handle.Id)).ToList();

        foreach (var gid in _groups.Keys.ToArray())
        {
            var group = _groups[gid];
            group.RemoveAll(t => ids.Contains(t.Handle.Id));
            if (group.Count == 0) _groups.Remove(gid);
        }
        _groups[NextGroupId()] = sorted;
        Changed();
    }

    /// <summary>Forgets window id (GPUI: remove_tab); an emptied group goes away. Returns the removed tab, or null.</summary>
    public SystemWindowTab? RemoveTab(WindowId id)
    {
        _core.CheckThread("SystemWindowTabController.RemoveTab");
        if (!TryFind(id, out int g, out var tabs, out int i)) return null;
        var tab = tabs[i];
        tabs.RemoveAt(i);
        if (tabs.Count == 0) _groups.Remove(g);
        _lastActive.Remove(id);
        Changed();
        return tab;
    }

    /// <summary>Moves window id's tab into a new group of its own (GPUI: move_tab_to_new_window).</summary>
    public void MoveTabToNewWindow(WindowId id)
    {
        _core.CheckThread("SystemWindowTabController.MoveTabToNewWindow");
        if (GroupOf(id) is { } g && _groups[g].Count == 1) return;   // already alone: nothing changes
        long last = _lastActive.GetValueOrDefault(id);
        if (RemoveTab(id) is not { } tab) return;
        _groups[NextGroupId()] = [tab];
        if (last != 0) _lastActive[id] = last;
    }

    /// <summary>Merges every recorded group into window id's group, which keeps its tabs first, as group 0 (GPUI: merge_all_windows).
    /// Ignored when id is not recorded.</summary>
    public void MergeAllWindows(WindowId id)
    {
        _core.CheckThread("SystemWindowTabController.MergeAllWindows");
        MergeWhere(id, _ => true);
    }

    /// <summary>The tab after window id's tab in its group, wrapping around, or null when id is not recorded.</summary>
    public SystemWindowTab? NextTab(WindowId id) => Neighbour(id, +1);
    /// <summary>The tab before window id's tab in its group, wrapping around, or null when id is not recorded.</summary>
    public SystemWindowTab? PreviousTab(WindowId id) => Neighbour(id, -1);

    /// <summary>Activates the tab after window id's tab, wrapping around (GPUI: select_next_tab). For app-drawn tab bars and shortcuts;
    /// the system Window menu's Show Next Tab is done by the platform (see the file notes).</summary>
    public void SelectNextTab(WindowId id) => ActivateTab(NextTab(id));
    /// <summary>Activates the tab before window id's tab, wrapping around (GPUI: select_previous_tab).</summary>
    public void SelectPreviousTab(WindowId id) => ActivateTab(PreviousTab(id));

    /// <summary>The most recently active window of the group after window id's group, in group order, wrapping around (GPUI:
    /// get_next_tab_group_window); null when id is not recorded.</summary>
    public AnyWindowHandle? NextTabGroupWindow(WindowId id) => NeighbourGroupWindow(id, +1);
    /// <summary>The most recently active window of the group before window id's group (GPUI: get_prev_tab_group_window).</summary>
    public AnyWindowHandle? PreviousTabGroupWindow(WindowId id) => NeighbourGroupWindow(id, -1);

    // ---------------- wiring from Window (core) ----------------
    internal void WindowOpened(Window window)
    {
        InitVisible(window.TabBarVisible);
        var own = new SystemWindowTab(window.PlatformWindow.Title, window.Handle);
        var tabs = window.TabbedWindows() is { Count: > 0 } reported ? reported : [own];
        AddTab(window.Id, tabs);
        if (GroupOf(window.Id) is null || Duplicated()) SyncTabGroup(tabs);   // a platform list that matches no record: trust the platform
        if (window.NativeTabs is not null)
            window.ObserveSystemWindowTabActions((action, w, _) => HandleSystemAction(action, w));
    }

    internal void WindowActivated(Window window)
    {
        if (window.TabbedWindows() is { Count: > 0 } tabs) SyncTabGroup(tabs);
    }

    /// <summary>Applies a tab action the platform already performed (GPUI: the window's on_move_tab_to_new_window, on_merge_all_windows,
    /// on_select_next/previous_tab, on_toggle_tab_bar handlers).</summary>
    internal void HandleSystemAction(SystemWindowTabAction action, Window window)
    {
        switch (action)
        {
            case SystemWindowTabAction.MoveTabToNewWindow: MoveTabToNewWindow(window.Id); break;
            case SystemWindowTabAction.MergeAllWindows:
                // The platform merges windows that share the tabbing identifier (AppKit); without one it merges nothing.
                var tid = window.NativeTabs?.TabbingIdentifier;
                if (tid is not null) MergeWhere(window.Id, w => w.Window.NativeTabs?.TabbingIdentifier == tid);
                break;
            case SystemWindowTabAction.SelectNextTab or SystemWindowTabAction.SelectPreviousTab:
                break;   // done by the platform; the selected tab's activation syncs the model and its last-active mark
            case SystemWindowTabAction.ToggleTabBar: SetVisible(window.TabBarVisible); break;
        }
    }

    // ---------------- helpers ----------------
    int? GroupOf(WindowId id) => TryFind(id, out int g, out _, out _) ? g : null;
    // The group holding window id, its tab list and the tab's index in it.
    bool TryFind(WindowId id, out int group, out List<SystemWindowTab> tabs, out int index)
    {
        foreach (var (gid, list) in _groups)
            if ((index = IndexIn(list, id)) >= 0) { group = gid; tabs = list; return true; }
        (group, tabs, index) = (-1, null!, -1);
        return false;
    }
    static int IndexIn(List<SystemWindowTab> tabs, WindowId id) => tabs.FindIndex(t => t.Handle.Id == id);
    static List<ulong> SortedIds(IEnumerable<SystemWindowTab> tabs, WindowId? except) =>
        tabs.Where(t => t.Handle.Id != except).Select(t => t.Handle.Id.Value).Order().ToList();
    int NextGroupId() => _groups.Count == 0 ? 0 : _groups.Keys.Max() + 1;   // groups can be removed anywhere, so not Count
    bool Duplicated()
    {
        var seen = new HashSet<WindowId>();
        foreach (var g in _groups.Values) foreach (var t in g) if (!seen.Add(t.Handle.Id)) return true;
        return false;
    }

    void MergeWhere(WindowId id, Func<AnyWindowHandle, bool> include)
    {
        if (GroupOf(id) is not { } g) return;
        var all = new List<SystemWindowTab>(_groups[g]);
        var taken = new HashSet<WindowId>(all.Select(t => t.Handle.Id));
        foreach (var gid in _groups.Keys.ToArray())
        {
            if (gid == g) continue;
            var group = _groups[gid];
            var moving = group.Where(t => !taken.Contains(t.Handle.Id) && include(t.Handle)).ToList();
            if (moving.Count == 0) continue;
            all.AddRange(moving);
            group.RemoveAll(moving.Contains);
            if (group.Count == 0) _groups.Remove(gid);
        }
        _groups.Remove(g);
        // The merged group becomes group 0 (upstream). A group left out of the merge that had id 0 moves to a new id.
        if (_groups.Remove(0, out var leftover)) _groups[Math.Max(1, NextGroupId())] = leftover;
        _groups[0] = all;
        Changed();
    }

    SystemWindowTab? Neighbour(WindowId id, int step)
    {
        if (!TryFind(id, out _, out var tabs, out int i)) return null;
        int n = tabs.Count;
        return tabs[((i + step) % n + n) % n];
    }

    AnyWindowHandle? NeighbourGroupWindow(WindowId id, int step)
    {
        if (GroupOf(id) is not { } g) return null;
        var keys = _groups.Keys.ToList();
        int i = keys.IndexOf(g), n = keys.Count;
        var tabs = _groups[keys[((i + step) % n + n) % n]];
        SystemWindowTab best = tabs[0];
        long bestSeq = _lastActive.GetValueOrDefault(best.Handle.Id);
        foreach (var t in tabs)
        {
            long s = _lastActive.GetValueOrDefault(t.Handle.Id);
            if (s > bestSeq) { best = t; bestSeq = s; }
        }
        return best.Handle;
    }

    static void ActivateTab(SystemWindowTab? tab)
    {
        if (tab is { Handle.IsOpen: true }) tab.Handle.Window.Activate();
    }

    // Every public mutator checks the thread before it changes anything, so the queued flag below is never left set by a Defer
    // that throws off the UI thread.
    void Changed()
    {
        if (_changeQueued || _core.ShutDown) return;
        _changeQueued = true;
        _core.Defer(_ => { _changeQueued = false; _core.RunListObservers(_observers); });
    }
}
