// DX10 inspector model (agent E): joins B's per-node frame data (InspectorNode, FrameReport) with C's input state
// (InputSnapshot, FocusPath) and S's token provenance into rows an overlay or a test can read. Pure functions, no UI.
using System.Globalization;
using Gpx.Styling;

namespace Gpx.DevTools;

/// <summary>One line of the inspector panel.</summary>
/// <param name="Section">element, layout, paint, state, focus, tokens or frame.</param>
/// <param name="Key">Field name.</param>
/// <param name="Value">Formatted value.</param>
public sealed record InspectorRow(string Section, string Key, string Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Section}.{Key} = {Value}";
}

/// <summary>Builds inspector rows from a frame's data. All inputs are plain records, so tests can call it directly.</summary>
public static class InspectorModel
{
    /// <summary>Element id of the inspector's own panel. Nodes under it are never picked.</summary>
    public const string PanelId = "gpx-devtools-panel";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>For each node, whether it belongs to the inspector's panel (parents come before children in prepaint order).</summary>
    public static bool[] DevToolsMask(IReadOnlyList<InspectorNode> nodes)
    {
        var mask = new bool[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            bool own = n.Id is { } id && id.Path.Any(p => p.Name == PanelId);
            mask[i] = own || (n.Parent >= 0 && n.Parent < i && mask[n.Parent]);
        }
        return mask;
    }

    /// <summary>The innermost node (last in prepaint order) whose bounds and clip contain the point, skipping the inspector panel.</summary>
    public static InspectorNode? Pick(IReadOnlyList<InspectorNode> nodes, Point p)
    {
        var mask = DevToolsMask(nodes);
        for (int i = nodes.Count - 1; i >= 0; i--)
            if (!mask[i] && nodes[i].Bounds.Contains(p) && nodes[i].ContentMask.Contains(p)) return nodes[i];
        return null;
    }

    /// <summary>Finds the node with this element id in a (newer) frame; falls back to the same index and type for id-less nodes.</summary>
    public static InspectorNode? Resolve(IReadOnlyList<InspectorNode> nodes, InspectorNode previous)
    {
        if (previous.Id is { } id)
        {
            foreach (var n in nodes) if (id.Equals(n.Id)) return n;
            return null;
        }
        return previous.Index < nodes.Count && nodes[previous.Index].ElementType == previous.ElementType ? nodes[previous.Index] : null;
    }

    /// <summary>The first node whose element id ends with this name (e.g. "row-5").</summary>
    public static InspectorNode? FindById(IReadOnlyList<InspectorNode> nodes, string lastId)
    {
        foreach (var n in nodes) if (n.Id is { } id && id.Last.ToString() == lastId) return n;
        return null;
    }

    /// <summary>C's input state for the node (joined on GlobalElementId; null for elements without an id).</summary>
    public static InputNodeInfo? InputFor(InspectorNode node, InputSnapshot? input)
    {
        if (node.Id is null || input is null) return null;
        foreach (var i in input.Nodes) if (node.Id.Equals(i.Id)) return i;
        return null;
    }

    /// <summary>Root-to-parent chain of a node.</summary>
    public static IReadOnlyList<InspectorNode> Ancestors(IReadOnlyList<InspectorNode> nodes, InspectorNode node)
    {
        var chain = new List<InspectorNode>();
        int p = node.Parent;
        while (p >= 0 && p < nodes.Count) { chain.Add(nodes[p]); p = nodes[p].Parent; }
        chain.Reverse();
        return chain;
    }

    /// <summary>All inspector rows for one node.</summary>
    /// <param name="nodes">The frame's nodes (FrameReport.Nodes).</param>
    /// <param name="node">The selected node.</param>
    /// <param name="frame">The frame report, for the frame section.</param>
    /// <param name="input">Window.InputSnapshot() after that frame, for state and focus.</param>
    /// <param name="focusPath">Window.FocusPath.</param>
    /// <param name="theme">Active theme, for token provenance (null: tokens are not looked up).</param>
    public static IReadOnlyList<InspectorRow> Describe(IReadOnlyList<InspectorNode> nodes, InspectorNode node, FrameReport? frame,
        InputSnapshot? input, IReadOnlyList<(GlobalElementId? Id, string? KeyContext)>? focusPath, Theme? theme)
    {
        var rows = new List<InspectorRow>();
        void Add(string s, string k, string v) => rows.Add(new InspectorRow(s, k, v));

        // element
        Add("element", "type", node.ElementType);
        Add("element", "id", node.Id?.ToString() ?? "(none)");
        Add("element", "view", node.View is { } v ? "entity " + v.Value.ToString(Inv) : "(none)");
        var anc = Ancestors(nodes, node);
        Add("element", "path", string.Join(" > ", anc.Skip(Math.Max(0, anc.Count - 5)).Select(Label).Append(Label(node))));
        Add("element", "index", $"{node.Index} depth {node.Depth} parent {node.Parent}");

        // frame (agent B)
        if (frame is not null)
        {
            Add("frame", "frame", $"#{frame.Frame}{(frame.PaintOnly ? " paint-only" : "")}");
            Add("frame", "reason", frame.Reasons.Count == 0 ? "(none recorded)" : string.Join(", ", frame.Reasons));
            Add("frame", "time ms", $"layout {F(frame.LayoutMs)} paint {F(frame.PaintMs)} platform {F(frame.PlatformDrawMs)} total {F(frame.TotalMs)}");
            Add("frame", "scene", $"quads {frame.Quads} sprites {frame.Sprites} shadows {frame.Shadows} underlines {frame.Underlines} primitives {frame.Primitives}");
            Add("frame", "nodes", $"elements {frame.Nodes.Count} layout nodes {frame.LayoutNodes} text cache {frame.TextCacheHits} hit / {frame.TextCacheMisses} miss");
        }
        // layout
        Add("layout", "bounds", B(node.Bounds));
        Add("layout", "clip", B(node.ContentMask));
        var vis = node.Bounds.Intersect(node.ContentMask);
        bool clipped = vis.Width < node.Bounds.Width - 0.01f || vis.Height < node.Bounds.Height - 0.01f;
        Add("layout", "clipped", clipped ? $"yes, visible {B(vis)}" : "no");
        if (node.AvailableSpace is { } avail) Add("layout", "available", $"{avail.Width} x {avail.Height} (layout root)");
        if (node.LayoutStyle is { } st)
        {
            Add("layout", "size", $"w {st.Width} h {st.Height}; min {st.MinWidth} x {st.MinHeight}; max {st.MaxWidth} x {st.MaxHeight}");
            Add("layout", "display", $"{st.Display} {st.Position} {st.FlexDirection} grow {F(st.FlexGrow)} shrink {F(st.FlexShrink)} basis {st.FlexBasis}");
            Add("layout", "padding", $"{st.PaddingTop} {st.PaddingRight} {st.PaddingBottom} {st.PaddingLeft}");
            Add("layout", "margin", $"{st.MarginTop} {st.MarginRight} {st.MarginBottom} {st.MarginLeft}");
            Add("layout", "gap", $"{st.GapX} x {st.GapY}");
            Add("layout", "overflow", $"{st.OverflowX} / {st.OverflowY}");
            if (st.Background is { } bg) Add("paint", "background", bg.Kind == BackgroundKind.Solid ? Hex(bg.Color0) : $"{bg.Kind} {Hex(bg.Color0)} -> {Hex(bg.Color1)}");
            if (st.BorderColor is { } bc) Add("paint", "border", $"{Hex(bc)} {st.BorderTop} {st.BorderRight} {st.BorderBottom} {st.BorderLeft} {st.BorderStyle}");
            if (st.Text.Color is { } tc) Add("paint", "text color", Hex(tc));
            if (st.Opacity is { } op) Add("paint", "opacity", F(op));
        }
        else Add("layout", "style", "not recorded for this element");
        Add("paint", "scene", $"primitives {node.SceneFirst}..{node.SceneFirst + node.SceneCount} ({node.SceneCount}, incl. children)");

        // state (agent C)
        var inp = InputFor(node, input);
        if (inp is null) Add("state", "input", node.Id is null ? "no element id: no input state recorded" : "no hitbox/listeners in the last frame");
        else
        {
            Add("state", "hovered/active", $"{YN(inp.Hovered)} / {YN(inp.Active)}");
            Add("state", "focus", inp.Focus is null ? "not focusable" : $"focused {YN(inp.Focused)}, visible {YN(inp.FocusVisible)}, contains {YN(inp.ContainsFocus)}, tab {(inp.TabStop ? inp.TabIndex.ToString(Inv) : "no")}");
            if (inp.KeyContext is { } kc) Add("state", "key context", kc);
            if (inp.Group is { } g) Add("state", "group", g);
            if (inp.Cursor is { } cur) Add("state", "cursor", cur.ToString());
            if (inp.HitboxBehavior is { } hb) Add("state", "hitbox", hb.ToString());
            if (inp.Listeners.Count > 0) Add("state", "listeners", string.Join(", ", inp.Listeners));
            if (inp.Actions.Count > 0) Add("state", "actions", string.Join(", ", inp.Actions));
            if (inp.ScrollOffset is { } so) Add("state", "scroll", $"offset {so} max {inp.ScrollMax}");
        }
        if (node.Interactivity is { } ia) Add("state", "disabled", YN(StateStyles.IsDisabled(ia)));
        else Add("state", "disabled", "not reported (element has no Interactivity)");

        // focus (window-wide)
        if (input is not null)
        {
            Add("focus", "focused", input.Focused is { } f ? f.ToString() ?? "?" : "(none)");
            Add("focus", "dispatch path", input.DispatchPath.Length == 0 ? "(root)" : input.DispatchPath);
            Add("focus", "modality", input.KeyboardModality ? "keyboard" : "pointer");
        }
        if (focusPath is not null)
            Add("focus", "path", focusPath.Count == 0 ? "(none)" : string.Join(" > ", focusPath.Select(p => (p.Id?.Last.ToString() ?? "?") + (p.KeyContext is null ? "" : $" [{p.KeyContext}]"))));

        // tokens (agent S)
        if (!StyleProvenance.IsSupported) Add("tokens", "provenance", "not available (trimmed by feature switch)");
        else if (node.LayoutStyle is null || theme is null) Add("tokens", "provenance", "not available (no style or theme)");
        else
        {
            // With B's Interactivity link, S's Explain attributes each value to the state layer (base, hover, active, focus, …) and the
            // preset that set it. Source needs StyleProvenance.Enabled before the preset ran (Inspector.Activate turns it on).
            var prov = StyleProvenance.Explain(node.LayoutStyle, node.Interactivity, theme);
            int n = 0;
            foreach (var r in prov)
            {
                if (r.Tokens.Count == 0 && r.Source is null) continue;
                string layer = node.Interactivity is null ? "" : $" [{r.Layer.ToString().ToLowerInvariant()}]";
                Add("tokens", r.Field, $"{Val(r.Value)} <- {(r.Tokens.Count > 0 ? string.Join(" | ", r.Tokens) : "no token")}{(r.Source is null ? "" : " via " + r.Source)}{layer}{(r.Note is null ? "" : " (" + r.Note + ")")}");
                n++;
            }
            if (n == 0) Add("tokens", "provenance", "no value of this node matches a theme token");
        }

        return rows;
    }

    /// <summary>Rows as text, one per line ("section.key = value").</summary>
    public static string Format(IEnumerable<InspectorRow> rows) => string.Join("\n", rows.Select(r => r.ToString()));

    static string Label(InspectorNode n) => n.Id is { } id ? $"{n.ElementType}#{id.Last}" : n.ElementType;
    static string F(double v) => v.ToString("0.##", Inv);
    static string B(Bounds b) => $"x {F(b.Left)} y {F(b.Top)} w {F(b.Width)} h {F(b.Height)}";
    static string YN(bool b) => b ? "yes" : "no";
    static string Hex(Rgba c)
    {
        static int C(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
        return c.A >= 0.999f ? $"#{C(c.R):x2}{C(c.G):x2}{C(c.B):x2}" : $"#{C(c.R):x2}{C(c.G):x2}{C(c.B):x2}{C(c.A):x2}";
    }
    static string Val(object? v) => v switch { null => "null", Rgba c => Hex(c), Background b => b.Kind == BackgroundKind.Solid ? Hex(b.Color0) : b.ToString(), _ => v.ToString() ?? "" };
}
