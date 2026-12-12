// AT-SPI2 bridge, window side. One frame object per window and one object per node of the window's accessibility tree
// (src/Gpx/Interactivity/Accessibility.cs). Paths: /org/a11y/atspi/accessible/w<window>/n<key>; a key stays with its node id while the
// node is in the tree and is never reused, so a reference an assistive technology keeps to a removed node answers as defunct.
// Tree diffs become Object:ChildrenChanged / PropertyChange / StateChanged / BoundsChanged / SelectionChanged / TextChanged events,
// focus moves become StateChanged(focused) + Focus:Focus, and the focused text input's caret and selection (from the window's input
// handler, read after every frame) become TextCaretMoved / TextSelectionChanged.
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Accessibility;

/// <summary>What the AT-SPI adapter needs from a platform window (X11Window in production, a fake in tests).</summary>
internal interface IAtspiWindowHost
{
    /// <summary>Window title (the frame's accessible name).</summary>
    string Title { get; }
    /// <summary>Whether the window has keyboard focus.</summary>
    bool IsActive { get; }
    /// <summary>Device pixels per logical pixel.</summary>
    float ScaleFactor { get; }
    /// <summary>Top-left of the content area on the screen, device pixels.</summary>
    (int X, int Y) ClientOriginOnScreen();
    /// <summary>Content size, logical pixels.</summary>
    Size ContentSize { get; }
    /// <summary>The focused element's input handler (UI thread only), or null.</summary>
    IPlatformInputHandler? InputHandler { get; }
    /// <summary>True on the UI thread (where the input handler may be called).</summary>
    bool IsUiThread { get; }
    string? ReadClipboardText();
    bool TryWriteClipboardText(string text);
}

/// <summary>Exposes one window's accessibility tree on the accessibility bus.</summary>
internal sealed partial class AtspiWindow : IDisposable
{
    readonly AtspiBridge _bridge;
    readonly IAtspiWindowHost _host;
    readonly IPlatformAccessibility _source;
    readonly object _lock = new();
    readonly Dictionary<string, int> _keys = new();
    int _nextKey = 1;
    volatile Served _s = Served.Empty;
    volatile TextSnapshot? _text;
    float _scale;
    string _title;
    bool _disposed;

    public AtspiWindow(AtspiBridge bridge, IAtspiWindowHost host, IPlatformAccessibility source)
    {
        _bridge = bridge; _host = host; _source = source;
        _title = Title;
        Id = bridge.NewWindowId();
        FramePath = $"{Atspi.AccessiblePrefix}/w{Id}";
        ApplyTree(source.Tree);
        source.TreeChanged += OnTreeChanged;
        bridge.Register(this);
    }

    /// <summary>Window number in object paths.</summary>
    public int Id { get; }
    /// <summary>Object path of the window's frame.</summary>
    public string FramePath { get; }
    /// <summary>The window title (NUL sent as U+FFFD, see AtspiMap.Clean).</summary>
    public string Title => AtspiMap.Clean(_host.Title);
    /// <summary>The tree currently served.</summary>
    public AccessibilityTree Tree => _s.Tree;
    /// <summary>Object path of a node of the served tree, or null.</summary>
    public string? PathOf(string nodeId) { var s = _s; return s.ById.TryGetValue(nodeId, out var i) ? NodePath(s.Keys[i]) : null; }
    string NodePath(int key) => $"{FramePath}/n{key}";

    // ---- activation -------------------------------------------------------------------------------------------------------------
    /// <summary>The bridge joined the accessibility bus: switch tree collection on (UI thread).</summary>
    internal void Activate() => _bridge.Post(() =>
    {
        if (_disposed || !_bridge.Enabled) return;
        foreach (var item in CacheItems(_bridge.IndexOf(this))) _bridge.CacheSignal("AddAccessible", Atspi.CacheItem, item);
        if (!_source.Active) _source.Active = true;
    });

    /// <summary>The bridge is leaving the bus: every served object becomes defunct (sent through via while it is still open), then tree
    /// collection goes off (UI thread).</summary>
    internal void Deactivate(DBusConnection? via)
    {
        if (via is not null) EmitAllDefunct(via);
        _bridge.Post(() => { if (!_disposed && _source.Active) _source.Active = false; });
    }

    /// <summary>StateChanged(defunct) for the frame's children and every node (window closed or bridge leaving).</summary>
    internal void EmitAllDefunct(DBusConnection? via = null)
    {
        var s = _s;
        foreach (int t in s.Top) _bridge.Emit(FramePath, Atspi.EventObject, "ChildrenChanged", "remove", s.Top.IndexOf(t), 0, new DBusVariant("(so)", _bridge.Ref(NodePath(s.Keys[t]))), via);
        for (int i = s.Keys.Length - 1; i >= 0; i--)
            _bridge.CacheSignal("RemoveAccessible", "(so)", _bridge.Ref(NodePath(s.Keys[i])), via);
        _bridge.CacheSignal("RemoveAccessible", "(so)", _bridge.Ref(FramePath), via);
        for (int i = 0; i < s.Tree.Nodes.Count; i++) _bridge.Emit(NodePath(s.Keys[i]), Atspi.EventObject, "StateChanged", "defunct", 1, 0, DBusVariant.Of(0), via);
    }

    /// <summary>Window closed: leave the application root.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _source.TreeChanged -= OnTreeChanged;
        _bridge.Unregister(this);
    }

    // ---- window hooks (UI thread) -------------------------------------------------------------------------------------------------
    /// <summary>After each frame: serve a tree that arrived without TreeChanged, report title changes and the focused field's caret.</summary>
    internal void AfterFrame()
    {
        if (_disposed) return;
        try
        {
            if (!ReferenceEquals(_source.Tree, _s.Source) || _scale != _host.ScaleFactor) ApplyTree(_source.Tree);
            if (!_bridge.Enabled) return;
            var title = Title;
            if (title != _title) { _title = title; _bridge.Emit(FramePath, Atspi.EventObject, "PropertyChange", "accessible-name", 0, 0, DBusVariant.Of(title)); }
            RefreshText();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Report("after frame", e); }
    }

    /// <summary>The window gained or lost keyboard focus.</summary>
    internal void OnActiveChanged(bool active)
    {
        if (_disposed || !_bridge.Enabled) return;
        _bridge.Emit(FramePath, Atspi.EventObject, "StateChanged", "active", active ? 1 : 0, 0, DBusVariant.Of(0));
        _bridge.Emit(FramePath, Atspi.EventWindow, active ? "Activate" : "Deactivate", "", 0, 0, DBusVariant.Of(Title));
    }

    /// <summary>Accessibility must never break a frame: failures are logged once per place, not thrown.</summary>
    static readonly HashSet<string> s_reported = [];
    static void Report(string where, Exception e)
    {
        lock (s_reported) if (!s_reported.Add(where)) return;
        Console.Error.WriteLine($"[gpx-linux] AT-SPI {where}: {e}");
    }

    // ---- served tree ----------------------------------------------------------------------------------------------------------
    /// <summary>Immutable view of one tree: node keys, lookup tables, children, and grid structure.</summary>
    internal sealed class Served
    {
        public static readonly Served Empty = Create(new AccessibilityTree([], -1));
        static Served Create(AccessibilityTree empty) => new(empty, empty, [], new(), new(), [], [], [], []);
        /// <summary>The tree as the window handed it over (identity: has it changed?).</summary>
        public readonly AccessibilityTree Source;
        /// <summary>The tree served: Source with NUL cleaned out of its strings (AtspiMap.Clean).</summary>
        public readonly AccessibilityTree Tree;
        public readonly int[] Keys;
        public readonly Dictionary<int, int> ByKey;
        public readonly Dictionary<string, int> ById;
        public readonly Dictionary<string, int> ByAuthorId = new(StringComparer.Ordinal);
        public readonly AccessibilityLive[] EffectiveLive;
        public readonly List<int>[] Children;
        public readonly List<int> Top;
        /// <summary>Nearest Grid/Table ancestor per node (-1 none).</summary>
        public readonly int[] GridOf;
        /// <summary>Effective 0-based row per node: its own RowIndex or the nearest Row ancestor's (null none).</summary>
        public readonly int?[] RowOf;

        public Served(AccessibilityTree source, AccessibilityTree tree, int[] keys, Dictionary<int, int> byKey, Dictionary<string, int> byId, List<int>[] children, List<int> top, int[] gridOf, int?[] rowOf)
        { Source = source; Tree = tree; Keys = keys; ByKey = byKey; ById = byId; Children = children; Top = top; GridOf = gridOf; RowOf = rowOf;
            EffectiveLive = new AccessibilityLive[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                var node = tree.Nodes[i];
                if (node.AuthorId is { Length: > 0 } id) ByAuthorId.TryAdd(id, i);
                int parent = node.Parent;
                EffectiveLive[i] = node.Live ?? (parent >= 0 && parent < i ? EffectiveLive[parent] : AccessibilityLive.Off);
            }
            SiblingIndex = new int[keys.Length];
            foreach (var siblings in children.Append(top))
                for (int index = 0; index < siblings.Count; index++) SiblingIndex[siblings[index]] = index;
        }

        public List<int> ChildrenOf(int i) => i < 0 ? Top : Children[i];
        readonly int[] SiblingIndex;
        public int IndexInParent(int i) => SiblingIndex[i];
    }

    Served Build(AccessibilityTree source)
    {
        var tree = AtspiMap.Clean(source);
        int count = tree.Nodes.Count;
        var keys = new int[count];
        var byKey = new Dictionary<int, int>(count);
        var byId = new Dictionary<string, int>(count);
        var children = new List<int>[count];
        var top = new List<int>();
        var gridOf = new int[count];
        var rowOf = new int?[count];
        var live = new HashSet<string>();
        for (int i = 0; i < count; i++)
        {
            var n = tree.Nodes[i];
            if (!_keys.TryGetValue(n.Id, out int key)) { key = _nextKey++; _keys[n.Id] = key; }
            keys[i] = key; byKey[key] = i; byId[n.Id] = i; live.Add(n.Id);
            children[i] = [];
            if (n.Parent < 0 || n.Parent >= i) top.Add(i); else children[n.Parent].Add(i);
            // Parents precede children (paint order), so the parent's grid/row are already known.
            int p = n.Parent >= 0 && n.Parent < i ? n.Parent : -1;
            gridOf[i] = p < 0 ? -1 : tree.Nodes[p].Role is AccessibilityRole.Grid or AccessibilityRole.Table ? p : gridOf[p];
            rowOf[i] = n.RowIndex ?? (p >= 0 && tree.Nodes[p].Role != AccessibilityRole.Grid && tree.Nodes[p].Role != AccessibilityRole.Table ? rowOf[p] : null);
        }
        // Retire keys of nodes that left the tree: a node that comes back gets a new object (new path).
        if (_keys.Count != live.Count) foreach (var id in _keys.Keys.Where(k => !live.Contains(k)).ToArray()) _keys.Remove(id);
        return new Served(source, tree, keys, byKey, byId, children, top, gridOf, rowOf);
    }

    void OnTreeChanged(AccessibilityTree tree)
    {
        try { ApplyTree(tree); }
        catch (Exception e) when (e is not OutOfMemoryException) { Report("tree change", e); } // never break a frame
    }

    readonly record struct Ev(string Path, string Iface, string Member, string Detail, int D1, int D2, DBusVariant Any);

    void ApplyTree(AccessibilityTree tree)
    {
        if (_disposed) return;
        var events = new List<Ev>();
        lock (_lock)
        {
            var old = _s;
            bool reused = ReferenceEquals(old.Source, tree);
            float scale = _host.ScaleFactor;
            bool scaleChanged = _scale != scale;
            if (reused && !scaleChanged) return;
            var neu = reused ? old : Build(tree);
            // A client can query the new tree before AfterFrame samples the new caret and selection.
            if (_text is { } text && (!neu.ById.TryGetValue(text.NodeId, out int focused) || focused != tree.Focused
                || tree.Nodes[focused].Role != AccessibilityRole.TextInput || tree.Nodes[focused].IsSecure != old.Tree.Nodes[old.Tree.Focused].IsSecure))
                _text = null;
            _scale = scale;
            _s = neu;
            if (_bridge.Enabled)
            {
                for (int i = old.Keys.Length - 1; i >= 0; i--)
                    if (!neu.ByKey.ContainsKey(old.Keys[i])) _bridge.CacheSignal("RemoveAccessible", "(so)", _bridge.Ref(NodePath(old.Keys[i])));
                for (int i = 0; i < neu.Keys.Length; i++)
                    if (!old.ByKey.ContainsKey(neu.Keys[i])) _bridge.CacheSignal("AddAccessible", Atspi.CacheItem, NodeCacheItem(neu, i));
                Diff(old, neu, events, scaleChanged);
            }
        }
        foreach (var e in events) _bridge.Emit(e.Path, e.Iface, e.Member, e.Detail, e.D1, e.D2, e.Any);
    }

    string ParentPath(Served s, int i) => s.Tree.Nodes[i].Parent is var p && p >= 0 && p < i ? NodePath(s.Keys[p]) : FramePath;
    string? ParentId(Served s, int i) => s.Tree.Nodes[i].Parent is var p && p >= 0 && p < i ? s.Tree.Nodes[p].Id : null;
    DBusVariant RefOf(Served s, int i) => new("(so)", _bridge.Ref(NodePath(s.Keys[i])));

    void Diff(Served old, Served neu, List<Ev> ev, bool scaleChanged)
    {
        // 1. Nodes that left (or moved to another parent): children-changed on the old parent, then defunct.
        for (int i = 0; i < old.Tree.Nodes.Count; i++)
        {
            var n = old.Tree.Nodes[i];
            bool gone = !neu.ById.TryGetValue(n.Id, out int j);
            bool moved = !gone && ParentId(old, i) != ParentId(neu, j);
            if (!gone && !moved) continue;
            string? pid = ParentId(old, i);
            bool parentStays = pid is null || (neu.ById.TryGetValue(pid, out _));
            if (parentStays || moved) ev.Add(new(ParentPath(old, i), Atspi.EventObject, "ChildrenChanged", "remove", old.IndexInParent(i), 0, RefOf(old, i)));
            if (gone) ev.Add(new(NodePath(old.Keys[i]), Atspi.EventObject, "StateChanged", "defunct", 1, 0, DBusVariant.Of(0)));
        }
        // 2. Nodes that arrived (or moved here): children-changed on the new parent when the parent already existed.
        for (int j = 0; j < neu.Tree.Nodes.Count; j++)
        {
            var n = neu.Tree.Nodes[j];
            bool added = !old.ById.TryGetValue(n.Id, out int i);
            bool moved = !added && ParentId(old, i) != ParentId(neu, j);
            if (added && AtspiMap.OptionalName(n) is { } name) Announce(neu, j, name, ev);
            if (!added && !moved) continue;
            string? pid = ParentId(neu, j);
            if (pid is null || old.ById.ContainsKey(pid) || moved)
                ev.Add(new(ParentPath(neu, j), Atspi.EventObject, "ChildrenChanged", "add", neu.IndexInParent(j), 0, RefOf(neu, j)));
        }
        // 3. Nodes in both trees: name, description, role, value, text, states, bounds; selection on the container.
        var selectionChanged = new HashSet<int>();
        for (int j = 0; j < neu.Tree.Nodes.Count; j++)
        {
            var b = neu.Tree.Nodes[j];
            if (!old.ById.TryGetValue(b.Id, out int i)) continue;
            var a = old.Tree.Nodes[i];
            if (!scaleChanged && a == b with { Index = a.Index, Parent = a.Parent }) continue;
            string path = NodePath(neu.Keys[j]);
            // libatspi caches interfaces independently of the role. Refresh the same object when masking or disabling a field.
            if (HasEditableText(a) != HasEditableText(b))
                _bridge.CacheSignal("AddAccessible", Atspi.CacheItem, NodeCacheItem(neu, j));
            if (AtspiMap.OptionalName(a) != AtspiMap.OptionalName(b))
            {
                string name = AtspiMap.Name(b);
                ev.Add(new(path, Atspi.EventObject, "PropertyChange", "accessible-name", 0, 0, DBusVariant.Of(name)));
                Announce(neu, j, name, ev);
            }
            if ((a.Description ?? "") != (b.Description ?? "")) ev.Add(new(path, Atspi.EventObject, "PropertyChange", "accessible-description", 0, 0, DBusVariant.Of(b.Description ?? "")));
            if (AtspiMap.Role(a) != AtspiMap.Role(b)) ev.Add(new(path, Atspi.EventObject, "PropertyChange", "accessible-role", 0, 0, DBusVariant.Of((uint)AtspiMap.Role(b))));
            if (a.NumericValue != b.NumericValue && b.NumericValue is { } nv) ev.Add(new(path, Atspi.EventObject, "PropertyChange", "accessible-value", 0, 0, new DBusVariant("d", nv)));
            if (a.IsSecure == b.IsSecure && b.Role == AccessibilityRole.TextInput && AtspiMap.ExposedText(b) is { } bt && AtspiMap.ExposedText(a) != bt && !(_text?.NodeId == b.Id && neu.Tree.Focused == j))
                TextChangeEvents(path, new AtspiText(AtspiMap.ExposedText(a) ?? ""), new AtspiText(bt), ev);
            var sa = AtspiMap.States(a); var sb = AtspiMap.States(b);
            if (sa != sb)
                foreach (var st in new AtspiStateSet(sa.Bits ^ sb.Bits).States())
                {
                    if (st == AtspiState.Focused) continue; // focus is reported once below, from the tree's focused index
                    ev.Add(new(path, Atspi.EventObject, "StateChanged", AtspiMap.StateName(st), sb.Has(st) ? 1 : 0, 0, DBusVariant.Of(0)));
                }
            if (a.Selected != b.Selected && b.Parent >= 0 && AtspiMap.IsSelectionContainer(neu.Tree.Nodes[b.Parent].Role)) selectionChanged.Add(b.Parent);
            if (scaleChanged || a.Bounds != b.Bounds)
            {
                var (x, y, w, h) = Extents(b.Bounds, AtspiCoord.Screen, null);
                ev.Add(new(path, Atspi.EventObject, "BoundsChanged", "", 0, 0, new DBusVariant("(iiii)", new object[] { x, y, w, h })));
            }
        }
        foreach (int c in selectionChanged) ev.Add(new(NodePath(neu.Keys[c]), Atspi.EventObject, "SelectionChanged", "", 0, 0, DBusVariant.Of(0)));
        // 4. Focus.
        string? oldFocus = old.Tree.Focused >= 0 && old.Tree.Focused < old.Tree.Nodes.Count ? old.Tree.Nodes[old.Tree.Focused].Id : null;
        string? newFocus = neu.Tree.Focused >= 0 && neu.Tree.Focused < neu.Tree.Nodes.Count ? neu.Tree.Nodes[neu.Tree.Focused].Id : null;
        if (oldFocus != newFocus)
        {
            if (oldFocus is not null && neu.ById.TryGetValue(oldFocus, out int o))
                ev.Add(new(NodePath(neu.Keys[o]), Atspi.EventObject, "StateChanged", "focused", 0, 0, DBusVariant.Of(0)));
            if (newFocus is not null)
            {
                string path = NodePath(neu.Keys[neu.Tree.Focused]);
                ev.Add(new(path, Atspi.EventObject, "StateChanged", "focused", 1, 0, DBusVariant.Of(0)));
                ev.Add(new(path, Atspi.EventFocus, "Focus", "", 0, 0, DBusVariant.Of(0)));
            }
        }
    }

    void Announce(Served snapshot, int index, string name, List<Ev> events)
    {
        if (snapshot.Tree.Nodes[index].IsSecure) return;
        var live = snapshot.EffectiveLive[index];
        if (live is AccessibilityLive.Polite or AccessibilityLive.Assertive)
        {
            int politeness = live == AccessibilityLive.Polite ? 1 : 2;
            events.Add(new(NodePath(snapshot.Keys[index]), Atspi.EventObject, "Announcement", "", politeness, 0, DBusVariant.Of(name)));
        }
    }

    static void TextChangeEvents(string path, AtspiText oldText, AtspiText newText, List<Ev> ev)
    {
        var (start, removed, inserted) = AtspiText.Diff(oldText, newText);
        if (removed.Length > 0) ev.Add(new(path, Atspi.EventObject, "TextChanged", "delete", start, new AtspiText(removed).Length, DBusVariant.Of(removed)));
        if (inserted.Length > 0) ev.Add(new(path, Atspi.EventObject, "TextChanged", "insert", start, new AtspiText(inserted).Length, DBusVariant.Of(inserted)));
    }

    // ---- text of the focused field ----------------------------------------------------------------------------------------------
    internal sealed record TextSnapshot(string NodeId, AtspiText Text, int Caret, int SelStart, int SelEnd, bool Secure);

    void RefreshText()
    {
        var s = _s;
        AccessibilityNode? node = s.Tree.Focused >= 0 && s.Tree.Focused < s.Tree.Nodes.Count ? s.Tree.Nodes[s.Tree.Focused] : null;
        TextSnapshot? next = null;
        if (node is { Role: AccessibilityRole.TextInput } && _host.InputHandler is { } h)
        {
            // A secure input never reads the input handler's text: its content is ValueLength bullets.
            bool secure = node.IsSecure || h.IsSecure;
            string raw = secure ? new string('\u2022', Math.Max(0, node.ValueLength ?? 0)) : node.Value ?? "";
            if (!secure && node.Value is null) { try { raw = h.TextForRange(new Utf16Range(0, int.MaxValue), out _) ?? ""; } catch (Exception e) when (e is not OutOfMemoryException) { raw = ""; } }
            var text = new AtspiText(raw);
            var sel = h.SelectedTextRange(false);
            int s16 = Math.Clamp(sel?.Range.Start ?? raw.Length, 0, raw.Length), e16 = Math.Clamp(sel?.Range.End ?? s16, s16, raw.Length);
            int ss = text.FromUtf16(s16), se = text.FromUtf16(e16);
            next = new TextSnapshot(node.Id, text, sel is { Reversed: true } ? ss : se, ss, se, secure);
        }
        var prev = _text;
        _text = next;
        if (next is null || !s.ById.TryGetValue(next.NodeId, out int idx)) return;
        string path = NodePath(s.Keys[idx]);
        bool same = prev?.NodeId == next.NodeId;
        var ev = new List<Ev>();
        if (same && prev!.Secure == next.Secure && prev.Text.Text != next.Text.Text)
            TextChangeEvents(path, prev.Text, next.Text, ev);
        if (!same || prev!.Caret != next.Caret) ev.Add(new(path, Atspi.EventObject, "TextCaretMoved", "", next.Caret, 0, DBusVariant.Of(0)));
        if (same && (prev!.SelStart != next.SelStart || prev.SelEnd != next.SelEnd) && (prev.SelEnd > prev.SelStart || next.SelEnd > next.SelStart)) ev.Add(new(path, Atspi.EventObject, "TextSelectionChanged", "", 0, 0, DBusVariant.Of(0)));
        foreach (var e in ev) _bridge.Emit(e.Path, e.Iface, e.Member, e.Detail, e.D1, e.D2, e.Any);
    }

    // ---- coordinates ------------------------------------------------------------------------------------------------------------
    /// <summary>Extents of window-logical bounds in the requested coordinate type (device pixels; Parent: relative to parentBounds,
    /// or to the window when null).</summary>
    internal (int X, int Y, int W, int H) Extents(Bounds b, AtspiCoord coord, Bounds? parentBounds)
    {
        float s = _host.ScaleFactor;
        int x = (int)MathF.Round(b.Left * s), y = (int)MathF.Round(b.Top * s), w = (int)MathF.Round(b.Width * s), h = (int)MathF.Round(b.Height * s);
        switch (coord)
        {
            case AtspiCoord.Screen: { var (ox, oy) = _host.ClientOriginOnScreen(); return (ox + x, oy + y, w, h); }
            case AtspiCoord.Parent when parentBounds is { } p: return (x - (int)MathF.Round(p.Left * s), y - (int)MathF.Round(p.Top * s), w, h);
            default: return (x, y, w, h);
        }
    }

    /// <summary>A point in the requested coordinate type → window logical pixels.</summary>
    internal Point ToWindow(int x, int y, AtspiCoord coord, Bounds? parentBounds)
    {
        float s = _host.ScaleFactor;
        switch (coord)
        {
            case AtspiCoord.Screen: { var (ox, oy) = _host.ClientOriginOnScreen(); return new Point((x - ox) / s, (y - oy) / s); }
            case AtspiCoord.Parent when parentBounds is { } p: return new Point(x / s + p.Left, y / s + p.Top);
            default: return new Point(x / s, y / s);
        }
    }

    /// <summary>The frame's extents: the content area.</summary>
    internal (int X, int Y, int W, int H) FrameExtents(AtspiCoord coord)
    {
        var sz = _host.ContentSize;
        float s = _host.ScaleFactor;
        int w = (int)MathF.Round(sz.Width * s), h = (int)MathF.Round(sz.Height * s);
        if (coord == AtspiCoord.Screen) { var (ox, oy) = _host.ClientOriginOnScreen(); return (ox, oy, w, h); }
        return (0, 0, w, h);
    }
}
