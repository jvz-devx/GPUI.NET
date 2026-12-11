// One frame of semantic state (accessibility tree + clip + focus) and the element view of a node.
using System.Globalization;
using System.Text;

namespace Gpx.Testing;

/// <summary>A snapshot of one drawn frame: the window's accessibility tree, the clip each node was painted under (when known),
/// the viewport and the focused element. Locators resolve against a frame.</summary>
public sealed class UiFrame
{
    readonly List<int>[] _children;
    readonly Dictionary<string, Bounds>? _clips;

    readonly Func<AccessibilityNode, bool> _isSecure;

    internal UiFrame(AccessibilityTree tree, Size viewport, string? focusedElementId, Dictionary<string, Bounds>? clips, IReadOnlyList<string> warnings, long serial,
        Func<AccessibilityNode, bool> isSecure)
    {
        _isSecure = isSecure;
        Tree = tree; Viewport = viewport; FocusedElementId = focusedElementId; _clips = clips; Warnings = warnings; Serial = serial;
        _children = new List<int>[tree.Nodes.Count];
        for (int i = 0; i < _children.Length; i++) _children[i] = [];
        foreach (var n in tree.Nodes) if (n.Parent >= 0 && n.Parent < _children.Length) _children[n.Parent].Add(n.Index);
    }

    /// <summary>The accessibility tree of the frame.</summary>
    public AccessibilityTree Tree { get; }
    /// <summary>Window content size (logical px).</summary>
    public Size Viewport { get; }
    /// <summary>GlobalElementId path of the element that owns keyboard focus (null: none, or it has no id).</summary>
    public string? FocusedElementId { get; }
    /// <summary>Accessibility warnings the window reported (for example a role on an element without an id).</summary>
    public IReadOnlyList<string> Warnings { get; }
    /// <summary>Frame counter within the session.</summary>
    public long Serial { get; }
    /// <summary>The nodes in tree (paint) order.</summary>
    public IReadOnlyList<AccessibilityNode> Nodes => Tree.Nodes;

    internal IEnumerable<string> ElementIds => _clips is null ? [] : _clips.Keys;

    internal IReadOnlyList<int> ChildrenOf(int index) => _children[index];

    /// <summary>True when the session treats the node as a secure (password-like) field: its value is never shown.</summary>
    /// <param name="n">A node of this frame.</param>
    /// <returns>The session's <see cref="UiSession.IsSecure"/> answer for the node.</returns>
    public bool IsSecure(AccessibilityNode n) => _isSecure(n);

    internal bool IsDescendant(int node, int ancestor)
    {
        for (int p = Tree.Nodes[node].Parent; p >= 0; p = Tree.Nodes[p].Parent) if (p == ancestor) return true;
        return false;
    }

    /// <summary>The element view of a node.</summary>
    /// <param name="index">Index into <see cref="Nodes"/>.</param>
    /// <returns>A new element snapshot over that node.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside <see cref="Nodes"/>.</exception>
    public UiElement Element(int index) => new(this, Tree.Nodes[index]);

    /// <summary>The accessible name: the label, or for text fields and combo boxes without a label, the placeholder.</summary>
    /// <param name="n">Any accessibility node.</param>
    /// <returns>The name, or null when the node has neither.</returns>
    public static string? AccessibleName(AccessibilityNode n) =>
        n.Label ?? (n.Role is AccessibilityRole.TextInput or AccessibilityRole.ComboBox ? n.Placeholder : null);

    /// <summary>Part of the node inside the viewport and its painted clip; null when nothing of it can be seen.</summary>
    /// <param name="n">A node of this frame.</param>
    /// <returns>The visible part in window logical px, or null.</returns>
    public Bounds? VisibleBounds(AccessibilityNode n)
    {
        if (n.Bounds.IsEmpty) return null;
        var v = n.Bounds.Intersect(new Bounds(0, 0, Viewport.Width, Viewport.Height));
        if (v.IsEmpty) return null;
        if (_clips is not null && _clips.TryGetValue(n.Id, out var clip)) { v = v.Intersect(clip); if (v.IsEmpty) return null; }
        return v;
    }

    /// <summary>True when the node is the keyboard focus owner or the node the accessibility tree reports as focused
    /// (which includes an active descendant such as the highlighted palette row).</summary>
    /// <param name="n">A node of this frame.</param>
    /// <returns>True when the node counts as focused in this frame.</returns>
    public bool IsFocused(AccessibilityNode n) => n.Focused || (FocusedElementId is not null && FocusedElementId == n.Id);

    /// <summary>Ancestor chain, e.g. <c>Dialog "Command palette" &gt; List "Commands" &gt; ListItem "Show orders"</c>.</summary>
    /// <param name="n">A node of this frame.</param>
    /// <returns>The chain from the root to <paramref name="n"/>, joined with " &gt; ".</returns>
    public string PathOf(AccessibilityNode n)
    {
        var parts = new List<string>();
        for (var cur = n; ; )
        {
            parts.Add(Short(cur));
            if (cur.Parent < 0) break;
            cur = Tree.Nodes[cur.Parent];
        }
        parts.Reverse();
        return string.Join(" > ", parts);
    }

    internal static string Short(AccessibilityNode n)
    {
        var name = AccessibleName(n);
        var s = n.Role.ToString();
        if (name is not null) s += " " + TextMatch.Quote(name);
        else if (n.RowIndex is { } r) s += $" [row {r}{(n.ColumnIndex is { } c ? $", col {c}" : "")}]";
        return s;
    }

    internal static string Fmt(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    internal static string Fmt(Bounds b) => $"({Fmt(b.Left)}, {Fmt(b.Top)}, {Fmt(b.Size.Width)}×{Fmt(b.Size.Height)})";
}

/// <summary>An element as a locator resolved it in one frame. A snapshot: it does not update; resolve the locator again for new state.</summary>
public sealed class UiElement
{
    internal UiElement(UiFrame frame, AccessibilityNode node) { Frame = frame; Node = node; }

    /// <summary>The frame it was resolved in.</summary>
    public UiFrame Frame { get; }
    /// <summary>The accessibility node.</summary>
    public AccessibilityNode Node { get; }
    /// <summary>Role.</summary>
    public AccessibilityRole Role => Node.Role;
    /// <summary>Accessible name (label, or placeholder for unlabeled fields).</summary>
    public string? Name => UiFrame.AccessibleName(Node);
    /// <summary>Test id: the node's automation id set with <c>.AccessibilityId("...")</c>.</summary>
    public string? TestId => Node.AuthorId;
    /// <summary>String value (text field content), or null.</summary>
    public string? Value => Node.Value;
    /// <summary>GlobalElementId path of the element.</summary>
    public string Id => Node.Id;
    /// <summary>Bounds in window logical px.</summary>
    public Bounds Bounds => Node.Bounds;
    /// <summary>Visible part (viewport and clip), or null.</summary>
    public Bounds? VisibleBounds => Frame.VisibleBounds(Node);
    /// <summary>Some part is visible.</summary>
    public bool IsVisible => VisibleBounds is not null;
    /// <summary>Not marked disabled (AriaDisabled) itself or through an ancestor.</summary>
    public bool IsEnabled
    {
        get
        {
            for (var n = Node; ; n = Frame.Tree.Nodes[n.Parent]) { if (n.Disabled) return false; if (n.Parent < 0) return true; }
        }
    }
    /// <summary>Keyboard focus owner or the accessibility-focused node.</summary>
    public bool IsFocused => Frame.IsFocused(Node);
    /// <summary>Ancestor path.</summary>
    public string Path => Frame.PathOf(Node);

    /// <summary>One-line description used in diagnostics (secure values redacted).</summary>
    /// <returns>Role and name, test id, value, bounds, visible/enabled/focused/selected state, element id and ancestor path.</returns>
    public string Describe() => Describe(withPath: true);

    internal string Describe(bool withPath)
    {
        var sb = new StringBuilder(UiFrame.Short(Node));
        if (TestId is { } t) sb.Append(" testId=").Append(TextMatch.Quote(t));
        if (Value is { } v) sb.Append(" value=").Append(Frame.IsSecure(Node) ? $"[redacted: {v.Length} chars]" : TextMatch.Quote(v));
        else if (Node.IsSecure && Node.ValueLength is { } len) sb.Append(" value=").Append($"[redacted: {len} chars]");
        sb.Append(" bounds=").Append(UiFrame.Fmt(Bounds));
        sb.Append(IsVisible ? " visible" : " hidden");
        sb.Append(IsEnabled ? " enabled" : " disabled");
        if (IsFocused) sb.Append(" focused");
        if (Node.Selected == true) sb.Append(" selected");
        sb.Append(" id=").Append(Id);
        if (withPath) sb.Append(" path=").Append(Path);
        return sb.ToString();
    }

    /// <inheritdoc/>
    public override string ToString() => Describe();
}
