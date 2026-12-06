// Owner: agent C. Tab order (behavior mirrors gpui/src/tab_stop.rs: sort by tab-index path, then insertion order).
namespace Gpx;

/// <summary>Per-frame collection of focusable elements in paint order, with tab-group paths.</summary>
internal sealed class TabStopMap
{
    readonly struct Node(int[] path, int order, FocusHandle handle)
    {
        public readonly int[] Path = path;
        public readonly int Order = order;
        public readonly FocusHandle Handle = handle;
    }

    readonly List<Node> _nodes = [];
    readonly List<int> _groupPath = [];
    int _order;
    bool _sorted;
    // Insertions of this frame in order (cached-view replay; added by B, coord/issues/B-C2-replay-files.md).
    readonly List<(int[] Path, FocusHandle Handle)> _log = [];

    public int Count => _nodes.Count;

    public void Clear() { _nodes.Clear(); _groupPath.Clear(); _log.Clear(); _order = 0; _sorted = false; }

    /// <summary>Number of insertions this frame (start of a replay range).</summary>
    public int LogCount => _log.Count;
    /// <summary>Insertions since from, with their full tab-group paths.</summary>
    public (int[] Path, FocusHandle Handle)[] CaptureLog(int from) => _log.GetRange(from, _log.Count - from).ToArray();
    /// <summary>Re-inserts a captured stop (its group path was recorded with it).</summary>
    public void InsertPath(int[] path, FocusHandle handle)
    {
        _nodes.Add(new Node(path, _order++, handle));
        _log.Add((path, handle));
        _sorted = false;
    }
    public void BeginGroup(int tabIndex) => _groupPath.Add(tabIndex);
    public void EndGroup() { if (_groupPath.Count > 0) _groupPath.RemoveAt(_groupPath.Count - 1); }

    public void Insert(FocusHandle handle)
    {
        var path = new int[_groupPath.Count + 1];
        _groupPath.CopyTo(path);
        path[^1] = handle.TabIndexValue;
        _nodes.Add(new Node(path, _order++, handle));
        _log.Add((path, handle));
        _sorted = false;
    }

    void EnsureSorted()
    {
        if (_sorted) return;
        _nodes.Sort(static (a, b) =>
        {
            int n = Math.Min(a.Path.Length, b.Path.Length);
            for (int i = 0; i < n; i++) { int c = a.Path[i].CompareTo(b.Path[i]); if (c != 0) return c; }
            int lc = a.Path.Length.CompareTo(b.Path.Length);
            return lc != 0 ? lc : a.Order.CompareTo(b.Order);
        });
        _sorted = true;
    }

    int PositionOf(FocusId id)
    {
        int found = -1;
        for (int i = 0; i < _nodes.Count; i++) if (_nodes[i].Handle.Id == id) found = i; // last insertion wins
        return found;
    }

    public FocusHandle? Next(FocusId? focused)
    {
        EnsureSorted();
        if (_nodes.Count == 0) return null;
        int start = focused is { } f ? PositionOf(f) + 1 : 0;
        for (int k = 0; k < _nodes.Count; k++)
        {
            var n = _nodes[(start + k) % _nodes.Count];
            if (n.Handle.IsTabStop) return n.Handle;
        }
        return null;
    }

    public FocusHandle? Prev(FocusId? focused)
    {
        EnsureSorted();
        if (_nodes.Count == 0) return null;
        int pos = focused is { } f ? PositionOf(f) : -1;
        int end = pos < 0 ? _nodes.Count : pos;
        for (int k = 1; k <= _nodes.Count; k++)
        {
            var n = _nodes[((end - k) % _nodes.Count + _nodes.Count) % _nodes.Count];
            if (n.Handle.IsTabStop) return n.Handle;
        }
        return null;
    }

    /// <summary>Tab-stop handles in traversal order (for tests/diagnostics).</summary>
    public IReadOnlyList<FocusHandle> Ordered()
    {
        EnsureSorted();
        var list = new List<FocusHandle>();
        foreach (var n in _nodes) if (n.Handle.IsTabStop) list.Add(n.Handle);
        return list;
    }
}
