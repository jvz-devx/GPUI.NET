// Menus: DropdownMenu and ContextMenu on Kit's overlay layer + ListNavigator (arrow keys, Home/End,
// typeahead, Enter/Space to choose, Escape/outside click/Tab to close, focus returns to the trigger).
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>Kind of a <see cref="MenuItem"/>.</summary>
public enum MenuItemKind
{
    /// <summary>A command.</summary>
    Item,
    /// <summary>A horizontal rule.</summary>
    Separator,
    /// <summary>A non-interactive section label.</summary>
    Label,
}

/// <summary>An entry of a menu or command list: <c>Kit.MenuItem("Copy").Shortcut("secondary-c").OnSelect((w, cx) =&gt; ...)</c>.</summary>
public sealed class MenuItem
{
    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="kind">Command, separator or section label.</param>
    /// <param name="label">The visible and accessible text, also matched by typeahead (ignored for a separator).</param>
    public MenuItem(MenuItemKind kind, string label) { Kind = kind; Text = label; }
    // Read back by the menu panel, Select and the command palette (copies of those carry this file along: registry "requires").
    internal MenuItemKind Kind { get; }
    internal string Text { get; }
    // Shortcut shown on the right (display only), in binding syntax, e.g. "secondary-s"; formatted through KeyDisplay.
    internal string? ShortcutText { get; private set; }
    internal bool IsDisabled { get; private set; }
    internal bool IsDestructive { get; private set; }
    internal bool? IsChecked { get; private set; }
    internal IAction? BoundAction { get; private set; }
    internal Action<Window, App>? Handler;

    /// <summary>Shortcut hint shown on the right (display only), written like a key binding: "secondary-s" shows ⌘S on macOS and
    /// Ctrl+S on Windows (see <see cref="KeyDisplay"/>).</summary>
    /// <param name="keystrokes">Binding syntax ("secondary-s", "cmd-k cmd-s"), formatted with <see cref="KeyDisplay.Format(string)"/>
    /// and also exported as the item's accessible key shortcut. Text that doesn't parse is shown as written.</param>
    /// <returns>This item, for chaining.</returns>
    public MenuItem Shortcut(string keystrokes) { ShortcutText = keystrokes; return this; }
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public MenuItem OnSelect(Func<Window, App, ValueTask> handler) => throw new NotSupportedException();

    /// <summary>Called when the item is chosen (after the menu closed).</summary>
    /// <param name="handler">Runs on the UI thread when the item is clicked or chosen with Enter or Space, with the window and
    /// the app; before the <see cref="Action(IAction)"/> is dispatched, if both are set. A later call replaces it.</param>
    /// <returns>This item, for chaining.</returns>
    public MenuItem OnSelect(Action<Window, App> handler) { Handler = handler; return this; }
    /// <summary>Disabled items are skipped by keyboard navigation and ignore clicks.</summary>
    /// <param name="disabled">True to disable (the item renders dimmed); false re-enables.</param>
    /// <returns>This item, for chaining.</returns>
    public MenuItem Disabled(bool disabled = true) { IsDisabled = disabled; return this; }
    /// <summary>Destructive (danger-colored) item.</summary>
    /// <param name="destructive">True for the destructive text and highlight colors.</param>
    /// <returns>This item, for chaining.</returns>
    public MenuItem Destructive(bool destructive = true) { IsDestructive = destructive; return this; }
    /// <summary>Shows a check mark slot (checked or empty).</summary>
    /// <remarks>When any item of a menu has a check state, every row gets the check column. The state is exported as the
    /// item's toggled state (selected state in a <see cref="Select"/> list).</remarks>
    /// <param name="isChecked">True shows the check mark; false leaves the slot empty.</param>
    /// <returns>This item, for chaining.</returns>
    public MenuItem Checked(bool isChecked) { IsChecked = isChecked; return this; }
    /// <summary>
    /// Dispatches action when chosen (through the window, from the element focused before the menu opened), and shows its first
    /// key binding as the shortcut unless <see cref="Shortcut"/> was set.
    /// </summary>
    /// <param name="action">The action dispatched after the <see cref="OnSelect(Action{Window, App})"/> handler; it reaches the
    /// handlers of the element that had focus when the menu opened, or the window when nothing had focus.</param>
    /// <returns>This item, for chaining.</returns>
    public MenuItem Action(IAction action) { BoundAction = action; return this; }

    internal bool Selectable => Kind == MenuItemKind.Item && !IsDisabled;
}

/// <summary>The operating system whose conventions <see cref="KeyDisplay"/> follows when it shows a key binding.</summary>
public enum KeyDisplayOs
{
    /// <summary>macOS: modifier glyphs in menu order ⌃⌥⇧⌘ and key glyphs (↩ ⌫ ⇥ ←), strokes separated by a space ("⇧⌘P").</summary>
    MacOS,
    /// <summary>Windows: the Win32 menu wording, "Ctrl+Shift+P"; the platform modifier is the Windows key ("Win"); strokes ", ".</summary>
    Windows,
    /// <summary>Linux and other desktops, as upstream GPUI displays a keystroke there: "ctrl-shift-P", super as "❖".</summary>
    Linux,
}

/// <summary>
/// Formats key bindings for display in the conventions of an operating system (upstream: Keystroke's display with an explicit
/// OperatingSystem in crates/gpui/src/platform/keystroke.rs). Kit menus, the command palette and examples show shortcuts through
/// this, so a Windows or Linux build never shows macOS glyphs. The overloads without an OS follow the host; pass a
/// <see cref="KeyDisplayOs"/> to show another OS's labels.
/// </summary>
public static class KeyDisplay
{
    // The operating system this process runs on.
    internal static KeyDisplayOs HostOs { get; } =
        OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ? KeyDisplayOs.MacOS
        : OperatingSystem.IsWindows() ? KeyDisplayOs.Windows
        : KeyDisplayOs.Linux;

    // The conventions the overloads without an OS and Kit components use (default HostOs). Not public: it is process-wide, so
    // apps pass a KeyDisplayOs instead; Kit's tests set it (and restore it) to render another OS's labels.
    internal static KeyDisplayOs Os { get; set; } = HostOs;

    /// <summary>Formats binding syntax for the host OS: "cmd-shift-p" → "⇧⌘P" on macOS, "ctrl-shift-p" → "Ctrl+Shift+P" on
    /// Windows, "ctrl-shift-P" on Linux. Multi-stroke "cmd-k cmd-s" → "⌘K ⌘S" (macOS). GPUI's "secondary-" is resolved for that OS:
    /// "secondary-s" → "⌘S" on macOS, "Ctrl+S" on Windows, "ctrl-S" on Linux. Null or blank yields an empty string.</summary>
    /// <param name="keystrokes">One or more keystrokes in binding syntax, separated by spaces.</param>
    /// <returns>The display text, the input unchanged when a stroke doesn't parse, or "" for null or blank input.</returns>
    public static string Format(string? keystrokes) => Format(keystrokes, Os);

    /// <summary>Formats binding syntax in the conventions of <paramref name="os"/>. Other text is shown as written; null or blank yields an empty string.</summary>
    /// <param name="keystrokes">One or more keystrokes in binding syntax, separated by spaces.</param>
    /// <param name="os">Whose conventions to follow; "secondary-" means cmd on <see cref="KeyDisplayOs.MacOS"/> and ctrl elsewhere.</param>
    /// <returns>The display text (strokes joined by ", " on Windows and by a space elsewhere), the input unchanged when a stroke
    /// doesn't parse, or "" for null or blank input.</returns>
    public static string Format(string? keystrokes, KeyDisplayOs os)
    {
        if (string.IsNullOrWhiteSpace(keystrokes)) return "";
        var parts = new List<string>();
        foreach (var stroke in keystrokes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            Keystroke k;
            try { k = Keystroke.Parse(stroke, secondaryIsPlatform: os == KeyDisplayOs.MacOS); }
            catch (FormatException) { return keystrokes; }
            parts.Add(os switch
            {
                KeyDisplayOs.MacOS => MacStroke(k),
                KeyDisplayOs.Windows => WindowsStroke(k),
                _ => LinuxStroke(k),
            });
        }
        return string.Join(os == KeyDisplayOs.Windows ? ", " : " ", parts);
    }

    // macOS: the order AppKit menus use (⌃⌥⇧⌘), so Kit menus match the native menu bar.
    static string MacStroke(Keystroke k)
    {
        var s = "";
        if (k.Modifiers.Control) s += "⌃";
        if (k.Modifiers.Alt) s += "⌥";
        if (k.Modifiers.Shift) s += "⇧";
        if (k.Modifiers.Platform) s += "⌘";
        return s + k.Key switch
        {
            "enter" => "↩", "escape" => "Esc", "backspace" => "⌫", "delete" => "⌦", "tab" => "⇥", "space" => "Space",
            "up" => "↑", "down" => "↓", "left" => "←", "right" => "→",
            _ => TitleKey(k.Key),
        };
    }

    // Windows: the same words as the native Win32 menu text (Gpx.Platform.Windows WindowsKeyDisplay): Ctrl, Alt, Win, Shift, Fn.
    static string WindowsStroke(Keystroke k)
    {
        var parts = new List<string>(5);
        if (k.Modifiers.Control) parts.Add("Ctrl");
        if (k.Modifiers.Alt) parts.Add("Alt");
        if (k.Modifiers.Platform) parts.Add("Win");
        if (k.Modifiers.Shift) parts.Add("Shift");
        if (k.Modifiers.Function) parts.Add("Fn");
        parts.Add(k.Key switch
        {
            "enter" => "Enter", "escape" => "Esc", "backspace" => "Backspace", "delete" => "Del", "insert" => "Ins", "tab" => "Tab",
            "space" => "Space", "left" => "Left", "right" => "Right", "up" => "Up", "down" => "Down", "home" => "Home", "end" => "End",
            "pageup" => "PgUp", "pagedown" => "PgDn",
            ['f', .. var n] when n.Length is 1 or 2 && n.All(char.IsAsciiDigit) => "F" + n,
            _ => TitleKey(k.Key),
        });
        return string.Join("+", parts);
    }

    // Linux: upstream's display for non-macOS hosts: word prefixes "ctrl-", "alt-", super as "❖", "shift-"; a one-character key
    // upper-cased, named keys as written ("enter", "f5").
    static string LinuxStroke(Keystroke k)
    {
        var s = "";
        if (k.Modifiers.Control) s += "ctrl-";
        if (k.Modifiers.Alt) s += "alt-";
        if (k.Modifiers.Platform) s += "❖";
        if (k.Modifiers.Shift) s += "shift-";
        return s + (k.Key.Length == 1 ? k.Key.ToUpperInvariant() : k.Key);
    }

    static string TitleKey(string key) => key.Length switch
    {
        0 => "",
        1 => key.ToUpperInvariant(),
        _ => char.ToUpperInvariant(key[0]) + key[1..],
    };

    /// <summary>The first binding of action in binding syntax ("cmd-s", "cmd-k cmd-s"), or null (for AriaKeyShortcuts).</summary>
    /// <param name="cx">The app whose keymap (<see cref="App.Keymap"/>) is searched.</param>
    /// <param name="action">The action to look up.</param>
    /// <returns>The keystrokes of the first binding the keymap lists for the action, joined by spaces; null when it has none.</returns>
    public static string? BindingFor(App cx, IAction action)
    {
        foreach (var b in cx.Keymap.BindingsForAction(action))
            return string.Join(" ", b.Keystrokes.Select(k => k.ToString()));
        return null;
    }

    /// <summary>The display text (for the host OS) of the first binding of action in the app's keymap, or null.</summary>
    /// <param name="cx">The app whose keymap is searched.</param>
    /// <param name="action">The action to look up.</param>
    /// <returns><see cref="BindingFor"/> formatted with <see cref="Format(string)"/>, or null when the action has no binding.</returns>
    public static string? ForAction(App cx, IAction action) => ForAction(cx, action, Os);

    /// <summary>The display text (for os) of the first binding of action in the app's keymap, or null.</summary>
    /// <param name="cx">The app whose keymap is searched.</param>
    /// <param name="action">The action to look up.</param>
    /// <param name="os">Whose display conventions to use.</param>
    /// <returns><see cref="BindingFor"/> formatted for <paramref name="os"/>, or null when the action has no binding.</returns>
    public static string? ForAction(App cx, IAction action, KeyDisplayOs os) =>
        BindingFor(cx, action) is { } binding ? Format(binding, os) : null;
}

/// <summary>Retained open/highlight state of a menu.</summary>
internal sealed class MenuState
{
    public bool Open;
    public bool ByKeyboard;
    public readonly ListNavigator Nav = new();
    public readonly KitAnchor Anchor = new();
    public Bounds? PointAnchor;
    public FocusHandle? ReturnFocus;
}

/// <summary>Builds the menu surface shared by DropdownMenu, ContextMenu and Select.</summary>
internal static class MenuPanel
{
    /// <summary>Rejects asynchronous callbacks.</summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    [Obsolete("This callback must be synchronous. Start async work with cx.Spawn, then apply the result in a separate synchronous Update. If this lambda always throws, cast it to the matching Action<...> delegate.", error: true)]
    public static Div Build(Window window, App cx, ElementId id, IReadOnlyList<MenuItem> items, MenuState st, int layerIndex, Func<Window, App, ValueTask> close, Func<Point, bool>? ignoreOutside, Length? minWidth = null, bool listbox = false, string? ariaLabel = null) => throw new NotSupportedException();

    public static Div Build(Window window, App cx, ElementId id, IReadOnlyList<MenuItem> items, MenuState st, int layerIndex,
        Action<Window, App> close, Func<Point, bool>? ignoreOutside, Length? minWidth = null, bool listbox = false, string? ariaLabel = null)
    {
        var t = cx.KitTheme();
        var c = t.Colors;
        var nav = st.Nav;
        nav.Count = items.Count;
        nav.IsDisabled = i => !items[i].Selectable;
        nav.Label = i => items[i].Text;
        if (st.ByKeyboard && nav.Highlighted < 0) nav.First();
        st.ByKeyboard = false;

        void Choose(int i, Window w, App app)
        {
            if (i < 0 || i >= items.Count || !items[i].Selectable) return;
            var item = items[i];
            var ret = st.ReturnFocus;
            close(w, app);
            item.Handler?.Invoke(w, app);
            if (item.BoundAction is { } a)
            {
                if (ret is not null) ret.DispatchAction(a, w, app);
                else w.DispatchAction(a, app);
            }
        }

        var panel = KitStyle.PopoverSurface(Ui.Div(), t).Occlude()
            .Flex().FlexCol().P(4).MinW(minWidth ?? Length.Rems(8)).KeyContext("KitMenu")
            // Accessibility: a Menu of MenuItems (a List of ListItems for Select). Focus stays on this panel (the focus scope's
            // container), so the highlighted item is reported as focused through AriaActiveDescendant.
            .Id(new ElementId(id.ToString() + (listbox ? ":listbox" : ":menu")))
            .Role(listbox ? AccessibilityRole.List : AccessibilityRole.Menu)
            .DismissableLayer((_, w, app) => close(w, app), layerIndex: layerIndex, ignore: ignoreOutside)
            .OnKeyDown((e, w, app) =>
            {
                var k = e.Keystroke;
                if (k.Key == "tab") { app.StopPropagation(); close(w, app); return; }
                if ((k.Key is "enter" or "space") && !k.Modifiers.Any) { app.StopPropagation(); Choose(nav.Highlighted, w, app); return; }
                if (nav.HandleKey(k, app.Now)) { app.StopPropagation(); w.Refresh(); }
            });
        if (ariaLabel is not null) panel.AriaLabel(ariaLabel);
        bool anyCheck = items.Any(i => i.IsChecked is not null);
        int setSize = items.Count(i => i.Kind == MenuItemKind.Item), position = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            int ix = i;
            switch (item.Kind)
            {
                case MenuItemKind.Separator:
                    panel.Child(Ui.Div().H(1).My(4).Mx(-4).Bg(c.Border));
                    continue;
                case MenuItemKind.Label:
                    panel.Child(Ui.Div().Px(8).Py(6).TextSize(t.Typography.Xs).FontWeight(t.Typography.Semibold).TextColor(c.MutedForeground).Child(item.Text));
                    continue;
            }
            bool hi = nav.Highlighted == ix;
            position++;
            var row = Ui.Div().Id(new ElementId(id.ToString() + ":item:" + ix))
                .Flex().FlexRow().ItemsCenter().Gap(8).Px(8).H(Length.Rems(2)).Rounded(t.Radius.Sm)
                .TextSize(t.Typography.Sm).WhitespaceNowrap()
                .TextColor(item.IsDestructive ? c.Destructive : c.PopoverForeground);
            if (hi) row.Bg(item.IsDestructive ? KitColor.Fade(c.Destructive, 0.12f) : c.Accent);
            if (anyCheck) row.Child(Ui.Div().W(14).Child(item.IsChecked == true ? "✓" : ""));
            row.Child(Ui.Div().Flex1().Child(item.Text));
            var shortcut = item.ShortcutText is { } sc ? KeyDisplay.Format(sc) : item.BoundAction is { } act ? KeyDisplay.ForAction(cx, act) : null;
            row.Role(listbox ? AccessibilityRole.ListItem : AccessibilityRole.MenuItem).AriaLabel(item.Text)
                .AriaPositionInSet(position, setSize).AriaDisabled(item.IsDisabled).AriaActiveDescendant(hi);
            if (listbox) row.AriaSelected(item.IsChecked == true);
            else if (item.IsChecked is { } check) row.AriaToggled(check);
            var keys = item.ShortcutText ?? (item.BoundAction is { } act2 ? KeyDisplay.BindingFor(cx, act2) : null);
            if (keys is not null) row.AriaKeyShortcuts(keys);
            if (shortcut is not null) row.Child(Ui.Div().Pl(16).TextSize(t.Typography.Xs).TextColor(c.MutedForeground).Child(shortcut));
            if (item.IsDisabled) row.Opacity(0.5f);
            else
            {
                row.OnMouseMove((_, w, _) => { if (nav.Highlighted != ix) { nav.Highlighted = ix; w.Refresh(); } })
                   .OnClick((_, w, app) => Choose(ix, w, app));
            }
            panel.Child(row);
        }
        return panel;
    }
}

/// <summary>
/// A button that opens a menu: <c>Kit.DropdownMenu("file-menu", "File").Items(Kit.MenuItem("Open").OnSelect(...), Kit.MenuSeparator(), ...)</c>.
/// Open state is kept by Kit (uncontrolled); keyboard: Enter/Space/Down open with the first item highlighted.
/// </summary>
public sealed class DropdownMenu : IRenderOnce
{
    readonly ElementId _id;
    readonly string _label;
    readonly List<MenuItem> _items = [];
    ButtonVariant _variant = ButtonVariant.Outline;
    KitSize _size = KitSize.Medium;
    OverlayAlign _align = OverlayAlign.Start;
    bool _disabled;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">Keys the menu's retained open state and its overlay; the trigger button's id is derived from it
    /// (<c>id + ":trigger"</c>), so it must be unique within the rendering view.</param>
    /// <param name="label">The trigger button's text and the menu's accessible name.</param>
    public DropdownMenu(ElementId id, string label) { _id = id; _label = label; }

    /// <summary>Menu entries.</summary>
    /// <param name="items">Entries appended in order (each call adds to the earlier ones).</param>
    /// <returns>This menu, for chaining.</returns>
    public DropdownMenu Items(params MenuItem[] items) { _items.AddRange(items); return this; }
    /// <summary>Trigger button variant (default Outline).</summary>
    /// <param name="variant">The trigger's look.</param>
    /// <returns>This menu, for chaining.</returns>
    public DropdownMenu Variant(ButtonVariant variant) { _variant = variant; return this; }
    /// <summary>Trigger size.</summary>
    /// <param name="size">The trigger button's size; default <see cref="KitSize.Medium"/>.</param>
    /// <returns>This menu, for chaining.</returns>
    public DropdownMenu Size(KitSize size) { _size = size; return this; }
    /// <summary>Menu alignment under the trigger.</summary>
    /// <param name="align">Edge of the trigger the menu lines up with; default <see cref="OverlayAlign.Start"/>. The menu opens
    /// below the trigger, or above when it doesn't fit.</param>
    /// <returns>This menu, for chaining.</returns>
    public DropdownMenu Align(OverlayAlign align) { _align = align; return this; }
    /// <summary>Disables the trigger.</summary>
    /// <param name="disabled">True to disable; false re-enables.</param>
    /// <returns>This menu, for chaining.</returns>
    public DropdownMenu Disabled(bool disabled = true) { _disabled = disabled; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var st = KitState.Get(window, _id, () => new MenuState());
        var items = _items.ToArray();
        var label = _label;
        var trigger = Kit.Button(_label).Id(new ElementId(GlobalElementId.FromPath(_id) + ":trigger")).Variant(_variant).Size(_size).Disabled(_disabled)
            .Pressed(st.Open).Expanded(st.Open).Trailing(Ui.Div().TextSize(Length.Rems(0.625f)).Child("▾"))
            .OnClick((e, w, app) =>
            {
                if (st.Open) { st.Open = false; w.Refresh(); return; }
                Open(st, w, e.IsKeyboard || e.IsAccessibility);
            });
        var wrapped = Ui.Div().Child(trigger.AnchoredBy(st.Anchor))
            .OnKeyDown((e, w, app) =>
            {
                if (st.Open || e.Keystroke.Modifiers.Any) return;
                if (e.Keystroke.Key is "down" or "up")
                {
                    app.StopPropagation();
                    Open(st, w, true);
                    if (e.Keystroke.Key == "up") { st.ByKeyboard = false; st.Nav.Count = items.Length; st.Nav.IsDisabled = i => !items[i].Selectable; st.Nav.Last(); }
                }
            });
        if (st.Open)
        {
            var id = _id;
            OverlayRequest? req = null;
            req = Overlays.Request(window, new OverlayRequest
            {
                Key = id,
                Anchor = st.Anchor,
                Side = OverlaySide.Bottom,
                Align = _align,
                Build = (w, app) => new FocusScope(new ElementId(id.ToString() + ":scope"),
                    MenuPanel.Build(w, app, id, items, st, req!.Index, (w2, a2) => { st.Open = false; w2.Refresh(); },
                        p => st.Anchor.Bounds?.Contains(p) == true, st.Anchor.Bounds is { } b ? Length.Px(b.Width) : null, ariaLabel: label))
                    .AutoFocus().Restore(),
            });
        }
        return wrapped;
    }

    static void Open(MenuState st, Window w, bool byKeyboard)
    {
        st.Open = true;
        st.ByKeyboard = byKeyboard;
        st.Nav.Highlighted = -1;
        st.Nav.ResetTypeahead();
        st.ReturnFocus = w.FocusedHandle;
        w.Refresh();
    }
}

/// <summary>
/// A right-click menu over any content: <c>Kit.ContextMenu("row-menu", content).Items(...)</c>. Opens at the mouse position.
/// </summary>
public sealed class ContextMenu : IRenderOnce
{
    readonly ElementId _id;
    readonly IIntoElement _content;
    readonly List<MenuItem> _items = [];
    string? _ariaLabel;
    bool _fill;

    /// <summary>Creates the component; same as the <c>Kit</c> factory (public so copied source from <c>./gx add</c> can build it).</summary>
    /// <param name="id">The area's element id, which also keys the menu's retained state and its overlay.</param>
    /// <param name="content">The element a right click opens the menu over.</param>
    public ContextMenu(ElementId id, IIntoElement content) { _id = id; _content = content; }

    /// <summary>Fill the parent: the area grows in a flex column (as ListBox.Fill does) and is itself a flex column, so content
    /// with <c>Flex1()</c> or <c>SizeFull()</c>, such as a virtualized list, gets the space. By default the area is as large as
    /// its content.</summary>
    /// <param name="fill">True to fill; false sizes the area to the content.</param>
    /// <returns>This context menu, for chaining.</returns>
    public ContextMenu Fill(bool fill = true) { _fill = fill; return this; }

    /// <summary>Menu entries.</summary>
    /// <param name="items">Entries appended in order (each call adds to the earlier ones).</param>
    /// <returns>This context menu, for chaining.</returns>
    public ContextMenu Items(params MenuItem[] items) { _items.AddRange(items); return this; }
    /// <summary>Name of the area read by screen readers; its ShowMenu accessibility action opens the menu at the area's center.</summary>
    /// <param name="label">The accessible name of the area and of the menu.</param>
    /// <returns>This context menu, for chaining.</returns>
    public ContextMenu AriaLabel(string label) { _ariaLabel = label; return this; }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, App cx)
    {
        var st = KitState.Get(window, _id, () => new MenuState());
        var items = _items.ToArray();
        void OpenAt(Point p, bool byKeyboard, Window w)
        {
            st.Open = true;
            st.ByKeyboard = byKeyboard;
            st.Nav.Highlighted = -1;
            st.PointAnchor = new Bounds(p, new Size(0, 0));
            st.ReturnFocus = w.FocusedHandle;
            w.Refresh();
        }
        var area = Ui.Div().Id(_id).Child(_content)
            .Role(AccessibilityRole.Group)
            .OnAccessibilityAction(AccessibilityAction.ShowMenu, (w, _) => OpenAt(st.Anchor.Bounds?.Center ?? Point.Zero, true, w))
            .OnMouseDown(MouseButton.Right, (e, w, app) =>
            {
                OpenAt(e.Position, false, w);
                app.StopPropagation();
            });
        if (_ariaLabel is not null) area.AriaLabel(_ariaLabel);
        if (_fill) area.Flex1().MinH(Length.Px(0)).Flex().FlexCol();
        if (st.Open)
        {
            var id = _id;
            var ariaLabel = _ariaLabel;
            OverlayRequest? req = null;
            req = Overlays.Request(window, new OverlayRequest
            {
                Key = id,
                AnchorBounds = st.PointAnchor,
                Side = OverlaySide.Bottom,
                Gap = 2,
                Build = (w, app) => new FocusScope(new ElementId(id.ToString() + ":scope"),
                    MenuPanel.Build(w, app, id, items, st, req!.Index, (w2, a2) => { st.Open = false; w2.Refresh(); }, null, ariaLabel: ariaLabel))
                    .AutoFocus().Restore(),
            });
        }
        return area.AnchoredBy(st.Anchor);
    }
}
