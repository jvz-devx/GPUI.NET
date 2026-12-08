using System.Text;
using Gpx.Platform.Mac.Native;

namespace Gpx.Platform.Mac;

// Accessibility (PARITY 3.4, agent A): mirrors the core window's AccessibilityTree (IPlatformAccessibility, set by the core) to
// NSAccessibility elements (native/src/gpx_ax.m). Upstream GPUI does this through AccessKit on macOS; this is an original
// implementation over plain NSAccessibilityElement. Collection stays off until an assistive client asks for the view's children.
public sealed unsafe partial class MacWindow
{
    IPlatformAccessibility? _a11y;
    bool _a11yRequested;

    /// <summary>The core window's accessibility tree (IPlatformWindow.Accessibility). Setting it while an assistive client is
    /// already attached activates it immediately.</summary>
    public IPlatformAccessibility? Accessibility
    {
        get => _a11y;
        set
        {
            if (ReferenceEquals(_a11y, value)) return;
            if (_a11y is not null) _a11y.TreeChanged -= PushAccessibility;
            _a11y = value;
            if (value is null) return;
            value.TreeChanged += PushAccessibility;
            if (_a11yRequested) ActivateAccessibility();
        }
    }

    /// <summary>True once an assistive client (or <see cref="AccessibilityDump"/>) asked for this window's elements.</summary>
    public bool AccessibilityRequested => _a11yRequested;

    internal void HandleAxActivate() { _a11yRequested = true; ActivateAccessibility(); }
    internal bool HandleAxAction(string nodeId, int action) => _a11y?.Perform(nodeId, (AccessibilityAction)action) == true;

    void ActivateAccessibility()
    {
        if (_a11y is null) return;
        if (!_a11y.Active) _a11y.Active = true;   // the core refreshes; the tree arrives with the next frame via TreeChanged
        PushAccessibility(_a11y.Tree);
        RequestFrame();
    }

    void PushAccessibility(AccessibilityTree tree)
    {
        if (_closed || _native == 0) return;
        var nodes = tree.Nodes;
        var strings = new StringBuilder();
        var packed = new GpxAxNode[nodes.Count];
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            ref var g = ref packed[i];
            var (role, subrole) = AxRoleFor(n);
            g.Parent = n.Parent;
            g.X = n.Bounds.Left; g.Y = n.Bounds.Top; g.W = n.Bounds.Width; g.H = n.Bounds.Height;
            int f = n.Disabled ? GpxAxNode.Disabled : 0;
            if (n.Selected is { } sel) f |= GpxAxNode.HasSelected | (sel ? GpxAxNode.Selected : 0);
            if (n.Expanded is { } exp) f |= GpxAxNode.HasExpanded | (exp ? GpxAxNode.Expanded : 0);
            if (n.Toggled is { } t) { f |= GpxAxNode.Numeric; g.Value = t switch { AccessibilityToggled.True => 1, AccessibilityToggled.Mixed => 2, _ => 0 }; }
            else if (n.NumericValue is { } v) { f |= GpxAxNode.Numeric; g.Value = v; }
            // M3: secure (password) field. Only the length crosses into native code; the native side answers bullets.
            if (n.IsSecure) { f |= GpxAxNode.Secure; g.SecureLength = Math.Max(0, n.ValueLength ?? 0); }
            if (n.MinValue is { } mn) { f |= GpxAxNode.HasMin; g.Min = mn; }
            if (n.MaxValue is { } mx) { f |= GpxAxNode.HasMax; g.Max = mx; }
            if (!n.Disabled)
            {
                if (n.Actions.HasFlag(AccessibilityActions.Click)) f |= GpxAxNode.ActPress;
                if (n.Actions.HasFlag(AccessibilityActions.Focus)) f |= GpxAxNode.ActFocus;
                if (n.Actions.HasFlag(AccessibilityActions.Increment)) f |= GpxAxNode.ActIncrement;
                if (n.Actions.HasFlag(AccessibilityActions.Decrement)) f |= GpxAxNode.ActDecrement;
                if (n.Actions.HasFlag(AccessibilityActions.Expand)) f |= GpxAxNode.ActExpand;
                if (n.Actions.HasFlag(AccessibilityActions.Collapse)) f |= GpxAxNode.ActCollapse;
                if (n.Actions.HasFlag(AccessibilityActions.ShowMenu)) f |= GpxAxNode.ActShowMenu;
            }
            g.Flags = f;
            g.Level = n.Level is > 0 and var lv ? lv : -1;
            g.PosInSet = n.PositionInSet is > 0 and var ps ? ps : -1;
            g.SetSize = n.SizeOfSet is >= 0 and var ss ? ss : -1;
            g.RowIndex = n.RowIndex is >= 0 and var ri ? ri : -1;
            g.ColIndex = n.ColumnIndex is >= 0 and var ci ? ci : -1;
            g.RowCount = n.RowCount is >= 0 and var rc ? rc : -1;
            g.ColCount = n.ColumnCount is >= 0 and var cc ? cc : -1;
            var shortcut = n.KeyShortcuts is { Length: > 0 } ks ? DescribeKeyShortcuts(ks) : default;
            g.CmdMods = shortcut.CmdChar is null ? -1 : shortcut.CmdModifiers;
            Put(ref g, 0, n.Id); Put(ref g, 1, role); Put(ref g, 2, subrole); Put(ref g, 3, n.Label); Put(ref g, 4, n.Description);
            // Secure nodes: never the value (core already sends null; this keeps it out even if a value arrives).
            Put(ref g, 5, n.Toggled is null && n.NumericValue is null && !n.IsSecure ? n.Value : null); Put(ref g, 6, n.AuthorId); Put(ref g, 7, n.Placeholder);
            Put(ref g, 8, shortcut.Display); Put(ref g, 9, shortcut.CmdChar);
        }
        var text = strings.ToString();
        fixed (GpxAxNode* p = packed) fixed (char* s = text)
            N.gpx_window_ax_update(_native, p, packed.Length, s, tree.Focused);

        void Put(ref GpxAxNode g, int k, string? v)
        {
            if (v is null) { g.StrOff[k] = 0; g.StrLen[k] = -1; return; }
            g.StrOff[k] = strings.Length; g.StrLen[k] = v.Length;
            strings.Append(v);
        }
    }

    /// <summary>
    /// Key shortcut text for NSAccessibility from Gpx binding syntax ("cmd-shift-p", "cmd-k cmd-s"): Display is what VoiceOver reads
    /// (AXKeyShortcutsValue, "⇧⌘P", strokes separated by spaces); for a single stroke, CmdChar/CmdModifiers are the menu item attributes
    /// (AXMenuItemCmdChar, AXMenuItemCmdModifiers: 0 = ⌘ only, +1 shift, +2 option, +4 control, +8 no ⌘). Text that is not binding
    /// syntax (already "⌘K") is passed through as Display only.
    /// </summary>
    public static (string? Display, string? CmdChar, int CmdModifiers) DescribeKeyShortcuts(string keys)
    {
        var strokes = keys.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (strokes.Length == 0) return (null, null, 0);
        var display = new StringBuilder();
        string? cmdChar = null; int mods = 0;
        foreach (var stroke in strokes)
        {
            // "cmd--" is cmd + minus: the last part is the key even when it is "-".
            string key; string[] modParts;
            if (stroke.EndsWith("--", StringComparison.Ordinal)) { key = "-"; modParts = stroke[..^2].Split('-', StringSplitOptions.RemoveEmptyEntries); }
            else { var parts = stroke.Split('-'); key = parts[^1]; modParts = parts[..^1]; }
            bool ctrl = false, alt = false, shift = false, cmd = false, known = key.Length > 0;
            foreach (var p in modParts)
                switch (p.ToLowerInvariant())
                {
                    case "ctrl" or "control": ctrl = true; break;
                    case "alt" or "option" or "opt": alt = true; break;
                    case "shift": shift = true; break;
                    case "cmd" or "super" or "platform" or "win" or "command": cmd = true; break;
                    default: known = false; break;
                }
            if (!known) return (keys, null, 0);
            if (display.Length > 0) display.Append(' ');
            if (ctrl) display.Append('⌃');
            if (alt) display.Append('⌥');
            if (shift) display.Append('⇧');
            if (cmd) display.Append('⌘');
            var shown = KeyName(key);
            display.Append(shown);
            if (strokes.Length == 1 && shown.Length == 1)
            {
                cmdChar = shown;
                mods = (shift ? 1 : 0) | (alt ? 2 : 0) | (ctrl ? 4 : 0) | (cmd ? 0 : 8);
            }
        }
        return (display.ToString(), cmdChar, mods);

        static string KeyName(string k) => k.ToLowerInvariant() switch
        {
            "enter" or "return" => "↩", "escape" or "esc" => "⎋", "backspace" => "⌫", "delete" => "⌦", "tab" => "⇥",
            "space" => "Space", "up" => "↑", "down" => "↓", "left" => "←", "right" => "→", "home" => "↖", "end" => "↘",
            "pageup" => "⇞", "pagedown" => "⇟",
            _ => k.Length == 1 ? k.ToUpperInvariant() : char.ToUpperInvariant(k[0]) + k[1..],
        };
    }

    /// <summary>Role and subrole for one node: a secure text input is AXTextField / AXSecureTextField, as NSSecureTextField reports itself
    /// (AccessKit 0.26.3, locked by upstream @7c643f45, maps Role::PasswordInput the same way); everything else follows <see cref="AxRole"/>.</summary>
    internal static (string Role, string? Subrole) AxRoleFor(AccessibilityNode n)
        => n.IsSecure && n.Role == AccessibilityRole.TextInput ? ("AXTextField", "AXSecureTextField") : AxRole(n.Role);

    /// <summary>NSAccessibility role and subrole for a core role (VoiceOver names these: "button", "checkbox", "switch"...).</summary>
    public static (string Role, string? Subrole) AxRole(AccessibilityRole role) => role switch
    {
        AccessibilityRole.Button => ("AXButton", null),
        AccessibilityRole.CheckBox => ("AXCheckBox", null),
        AccessibilityRole.Switch => ("AXCheckBox", "AXSwitch"),
        AccessibilityRole.RadioButton => ("AXRadioButton", null),
        AccessibilityRole.TextInput => ("AXTextField", null),
        AccessibilityRole.Label or AccessibilityRole.StaticText => ("AXStaticText", null),
        AccessibilityRole.Heading => ("AXHeading", null),
        AccessibilityRole.Link => ("AXLink", null),
        AccessibilityRole.Image or AccessibilityRole.Canvas => ("AXImage", null),
        AccessibilityRole.List => ("AXList", null),
        AccessibilityRole.ListItem => ("AXGroup", null),
        AccessibilityRole.Grid or AccessibilityRole.Table => ("AXTable", null),
        AccessibilityRole.Row => ("AXRow", null),
        AccessibilityRole.Cell or AccessibilityRole.ColumnHeader => ("AXCell", null),
        AccessibilityRole.Menu => ("AXMenu", null),
        AccessibilityRole.MenuBar => ("AXMenuBar", null),
        AccessibilityRole.MenuItem => ("AXMenuItem", null),
        AccessibilityRole.Dialog => ("AXGroup", "AXDialog"),
        AccessibilityRole.AlertDialog => ("AXGroup", "AXSystemDialog"),
        AccessibilityRole.Tab => ("AXRadioButton", "AXTabButton"),
        AccessibilityRole.TabList => ("AXTabGroup", null),
        AccessibilityRole.Slider => ("AXSlider", null),
        AccessibilityRole.ProgressIndicator => ("AXProgressIndicator", null),
        AccessibilityRole.ScrollArea => ("AXScrollArea", null),
        AccessibilityRole.Toolbar => ("AXToolbar", null),
        AccessibilityRole.ComboBox => ("AXComboBox", null),
        _ => ("AXGroup", null),   // Group, TabPanel, Tooltip
    };

    // ---- in-process inspection through the NSAccessibility protocol (tests, diagnostics; no TCC permission) ----

    /// <summary>Text dump of the view's accessibility subtree as an assistive client reads it (role[/subrole], label, value,
    /// identifier, enabled, focused, frame in view coordinates after a round trip through screen coordinates, allowed actions).
    /// The first call counts as an assistive client asking: it activates the tree.</summary>
    public string AccessibilityDump()
    {
        if (_native == 0) return "";
        int n = N.gpx_window_ax_dump(_native, null, 0);
        var buf = new char[Math.Max(n, 1)];
        fixed (char* b = buf) n = N.gpx_window_ax_dump(_native, b, buf.Length);
        return new string(buf, 0, Math.Min(n, buf.Length));
    }

    /// <summary>Performs an action on the element with this label through NSAccessibility (accessibilityPerformPress etc.).
    /// 1 handled, 0 refused by the app, -1 action not allowed on that element, -2 no such element.</summary>
    public int AccessibilityPerform(string label, AccessibilityAction action)
    {
        if (_native == 0) return -2;
        fixed (char* l = label) return N.gpx_window_ax_perform(_native, l, label.Length, (int)action);
    }

    /// <summary>Label of the element NSAccessibility hit-tests at a point in window logical px ("&lt;view&gt;" for the content view).</summary>
    public string AccessibilityHitTest(Point p)
    {
        if (_native == 0) return "";
        char* buf = stackalloc char[256];
        int n = N.gpx_window_ax_hit(_native, p.X, p.Y, buf, 256);
        return new string(buf, 0, Math.Min(n, 256));
    }

    /// <summary>Identity of the element with this label (0 = none); stable across tree updates for the same node id.</summary>
    public ulong AccessibilityElementHandle(string label)
    {
        if (_native == 0) return 0;
        fixed (char* l = label) return N.gpx_window_ax_element(_native, l, label.Length);
    }

    /// <summary>Tree updates applied and NSAccessibility notifications posted for this window.</summary>
    public (int Updates, int LayoutChanged, int FocusChanged, int ValueChanged, int Destroyed) AccessibilityNotifications
    {
        get
        {
            int* o = stackalloc int[5];
            if (_native == 0) return default;
            N.gpx_window_ax_stats(_native, o);
            return (o[0], o[1], o[2], o[3], o[4]);
        }
    }

    // ---- window chrome (PARITY 3.2) ----
    bool _edited;
    /// <summary>Opaque / transparent / blurred (NSVisualEffectView behind the Gpx view; public API only).</summary>
    public void SetBackgroundAppearance(WindowBackgroundAppearance appearance)
    { if (!_closed && _native != 0) N.gpx_window_set_background_appearance(_native, (int)appearance); }
    /// <summary>Starts a system window drag with the current mouse-down (custom titlebars). False when no button is down.</summary>
    public bool TryStartWindowMove() => !_closed && _native != 0 && _simpleFullscreen is null && N.gpx_window_start_move(_native) != 0;   // M5: none in simple fullscreen, as upstream
    /// <inheritdoc cref="IPlatformWindow.StartWindowMove"/>
    public void StartWindowMove() => TryStartWindowMove();
    /// <summary>Marks the document edited (dot in the close button).</summary>
    public void SetEdited(bool edited) { _edited = edited; if (!_closed && _native != 0) N.gpx_window_set_edited(_native, edited ? 1 : 0); }
    /// <summary>Whether SetEdited(true) is in effect.</summary>
    public bool IsEdited => _edited;
    /// <summary>The AppKit window chrome as "key=value;…" (appearance, opaque, effect view, titlebar, close button position, level,
    /// edited, movable): read back from NSWindow for tests and diagnostics.</summary>
    public string DescribeChrome()
    {
        if (_closed || _native == 0) return "";
        char* buf = stackalloc char[4096];
        int n = N.gpx_window_chrome(_native, buf, 4096);
        return new string(buf, 0, Math.Min(n, 4096));
    }

    /// <summary>Occlusion handling: change notifications seen, frames forced because the window became visible (renderers that skip
    /// occluded frames, e.g. wgpu, repaint then), and whether the window server reports it visible now.</summary>
    public (int Changes, int ForcedRedraws, bool VisibleNow) Occlusion
    {
        get
        {
            int* o = stackalloc int[3];
            if (_native == 0) return default;
            N.gpx_window_occlusion_stats(_native, o);
            return (o[0], o[1], o[2] != 0);
        }
    }

    /// <summary>Posts NSWindowDidChangeOcclusionStateNotification for this window (tests).</summary>
    internal void SimulateOcclusionChange() { if (!_closed && _native != 0) N.gpx_window_post_occlusion_change(_native); }

    /// <summary>Opens the system character palette (PARITY 2.11; upstream show_character_palette). The chosen character arrives
    /// through NSTextInputClient insertText:. <see cref="MacPlatform.CharacterPaletteHandler"/> intercepts it (tests).</summary>
    public void ShowCharacterPalette()
    {
        if (_closed || _native == 0) return;
        if (MacPlatform.CharacterPaletteHandler?.Invoke(this) == true) return;
        N.gpx_window_show_character_palette(_native);
    }

    // ------------------------------------------------------------------ file drop + gestures (PARITY 2.9), test entry points
    /// <summary>Runs the NSDraggingDestination handler path for one drop phase (tests; no real drag). For Entered, the paths go
    /// through a private named pasteboard as file URLs and are read back the way draggingEntered: reads them. Returns the handled
    /// flag the view would give AppKit (performDragOperation: returns it for Submit).</summary>
    internal bool SimulateFileDrop(FileDropPhase phase, Point position, IReadOnlyList<string>? paths = null, string? pasteboardName = null)
    {
        var joined = paths is null ? "" : string.Join('\0', paths);
        var pb = pasteboardName ?? "";
        if (phase == FileDropPhase.Entered && pb.Length == 0) throw new ArgumentException("Entered needs a private pasteboard name", nameof(pasteboardName));
        fixed (char* j = joined) fixed (char* n = pb)
            return N.gpx_window_simulate_file_drop(_native, (int)phase, position.X, position.Y, j, joined.Length, n, pb.Length) != 0;
    }

    /// <summary>Runs the pressureChangeWithEvent: handler path (tests). Stage 0..2.</summary>
    internal bool SimulatePressure(Point position, float pressure, int stage, Modifiers modifiers = default)
        => N.gpx_window_simulate_gesture(_native, Ev.Pressure, position.X, position.Y, pressure, stage, NativeMods(modifiers)) != 0;

    /// <summary>Runs the magnifyWithEvent: handler path (tests). nsEventPhase = NSEventPhase bits (1 began, 4 changed, 8 ended, 16 cancelled).</summary>
    internal bool SimulateMagnify(Point position, float magnification, int nsEventPhase, Modifiers modifiers = default)
        => N.gpx_window_simulate_gesture(_native, Ev.Magnify, position.X, position.Y, magnification, nsEventPhase, NativeMods(modifiers)) != 0;

    /// <summary>Moves the window frame's top-left to a screen point (top-left of the primary display, y down). OnMoved follows
    /// (windowDidMove:). Used by tests; not part of IPlatformWindow.</summary>
    public void MoveTo(Point screenTopLeft) => N.gpx_window_set_origin(_native, screenTopLeft.X, screenTopLeft.Y);
}
