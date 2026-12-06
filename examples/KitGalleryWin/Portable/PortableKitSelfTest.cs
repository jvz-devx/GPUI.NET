// KitGallery self-test on Windows, Linux and headless (lane X3, K2). The same checks as the macOS KitGallery self-test
// (examples/KitGallery/KitGallerySelfTest.cs) where they are portable, driven through IKitDriver instead of AppKit events:
//   layout probes · light capture + pixel probes · dialog (click opens, Tab stays inside, Escape closes, focus back on the opener:
//   Space reopens) · dropdown keyboard select · command palette (secondary-k = ctrl-k, typing, Enter) · DataGrid keyboard range +
//   sort keeps the selection (+ copy as TSV when the clipboard is private) · light/dark switch without layout change + dark capture ·
//   accessibility: the Gpx tree every backend exports (roles + labels, visible grid cells only, press checkbox, dialog, menu,
//   palette active descendant) and, where the driver has one, the native export seen by an in-process client (UIA on Windows).
// Not ported: the macOS NSAccessibility dump and AXNotification counters (Mac-only APIs; Linux AT-SPI has its own suite in
// tests/Gpx.Linux.Tests). Shared by KitGalleryWin, KitGalleryLinux and the headless host (linked).
using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;

namespace KitGalleryExample;

static class PortableKitSelfTest
{
    static uint Rgb(Rgba c) => (uint)((int)MathF.Round(c.R * 255) << 16 | (int)MathF.Round(c.G * 255) << 8 | (int)MathF.Round(c.B * 255));
    static Bounds B(string probe) => Probe.BoundsOf(probe) ?? throw new InvalidOperationException($"probe '{probe}' was not painted");

    /// <summary>Key nodes of the gallery's accessibility tree: label and the Gpx roles accepted for it (the macOS self-test checks
    /// the same controls through NSAccessibility).</summary>
    internal static readonly (string Label, AccessibilityRole[] Roles)[] KeyNodes =
    [
        ("Primary", [AccessibilityRole.Button]), ("Delete", [AccessibilityRole.Button]), ("Accept terms", [AccessibilityRole.CheckBox]),
        ("Notifications", [AccessibilityRole.Switch]), ("Dark", [AccessibilityRole.Switch]), ("Name", [AccessibilityRole.TextInput]),
        ("Account settings", [AccessibilityRole.TabList]), ("Account", [AccessibilityRole.Tab]), ("Plan", [AccessibilityRole.ComboBox]),
        ("People", [AccessibilityRole.Grid, AccessibilityRole.Table]), ("Score", [AccessibilityRole.ColumnHeader, AccessibilityRole.Cell]),
        ("Files", [AccessibilityRole.List]), ("Gpx.Kit", [AccessibilityRole.ListItem]), ("Context menu area", [AccessibilityRole.Group]),
    ];

    /// <summary>UIA control type for a Gpx role, as Gpx.Platform.Windows documents its export (docs/ACCESSIBILITY.md).</summary>
    internal static string UiaType(AccessibilityRole r) => r switch
    {
        AccessibilityRole.Button => "Button", AccessibilityRole.CheckBox or AccessibilityRole.Switch => "CheckBox",
        AccessibilityRole.TextInput => "Edit", AccessibilityRole.TabList => "Tab", AccessibilityRole.Tab => "TabItem",
        AccessibilityRole.ComboBox => "ComboBox", AccessibilityRole.Grid => "DataGrid", AccessibilityRole.Table => "Table",
        AccessibilityRole.List => "List", AccessibilityRole.ListItem => "ListItem", AccessibilityRole.Group => "Group",
        AccessibilityRole.Row or AccessibilityRole.Cell => "DataItem", AccessibilityRole.ColumnHeader => "HeaderItem",
        AccessibilityRole.Menu => "Menu", AccessibilityRole.MenuItem => "MenuItem", AccessibilityRole.Dialog => "Window",
        _ => r.ToString(),
    };

    static string Line(AccessibilityNode n) =>
        $"{n.Role} label={n.Label}" + (n.Value is { } v ? $" value={v}" : "") + (n.Toggled is { } t ? $" toggled={t}" : "") +
        (n.Focused ? " focused" : "") + $" id={n.Id}";

    static string Dump(AccessibilityTree tree)
    {
        var focused = tree.Focused >= 0 && tree.Focused < tree.Nodes.Count ? tree.Nodes[tree.Focused].Label : null;
        return $"focused-element={focused ?? "(none)"}\n" + string.Join("\n", tree.Nodes.Select(Line));
    }

    static AccessibilityNode? Find(AccessibilityTree tree, string label, params AccessibilityRole[] roles) =>
        tree.Nodes.FirstOrDefault(n => n.Label == label && (roles.Length == 0 || roles.Contains(n.Role)));

    static string? FocusedLabel(AccessibilityTree tree) => tree.Focused >= 0 && tree.Focused < tree.Nodes.Count ? tree.Nodes[tree.Focused].Label : null;

    public static void Run(KitSelfTestRunner t, App cx, IPlatformDispatcher dispatcher, WindowHandle<GalleryView> handle, IKitDriver d)
    {
        t.Driver(d);
        t.Start(cx, dispatcher, async cx =>
        {
            var window = handle.Window;
            var native = d.Native;
            Task Frames(int n = 2) => KitSelfTestRunner.Frames(window, n);
            var view = GalleryView.Current!;

            await Frames(3);
            for (int i = 0; i < 20 && Probe.BoundsOf("grid") is null; i++) await Frames(1);
            float s = native.ScaleFactor;
            KitSelfTestRunner.PixelProbe At(string name, string probe, float dx, float dy, Rgba expect, int tol = 8)
            {
                var b = B(probe);
                return new(name, (int)((b.Left + dx) * s), (int)((dy < 0 ? b.Center.Y : b.Top + dy) * s), Rgb(expect), tol);
            }
            var ri = native.RendererInfo;
            t.Fact("renderer", ri.ToString());
            if (Environment.GetEnvironmentVariable("GPX_RENDERER") is "wgpu")
                t.Check("renderer:wgpu", ri.Renderer.Equals("wgpu", StringComparison.OrdinalIgnoreCase), ri.ToString());
            t.Fact("renderer_is_software", ri.IsSoftware ? "true" : "false");
            t.Fact("scaleFactor", s.ToString(System.Globalization.CultureInfo.InvariantCulture));
            t.Fact("contentSize", $"{native.ContentSize.Width}x{native.ContentSize.Height}");
            t.Fact("palette_button_label", GalleryView.PaletteButtonLabel(cx));

            string[] probes = ["dark-switch", "btn-primary", "btn-destructive", "open-dialog", "file-menu", "sort", "grid"];
            var missing = probes.Where(p => Probe.BoundsOf(p) is null).ToList();
            t.Check("layout:all-probes-painted", missing.Count == 0, missing.Count == 0 ? $"{probes.Length} probes painted" : "missing: " + string.Join(", ", missing));
            if (missing.Count > 0) return;
            var viewport = new Bounds(Point.Zero, window.ViewportSize);
            var body = view.BodyScroll;
            var bodyViewport = viewport.Intersect(body.Bounds);
            var offscreen = probes.Where(p => p is not ("sort" or "grid") &&
                !(p == "dark-switch" ? viewport : bodyViewport).Contains(B(p).Center)).ToList();

            var light = KitTheme.Light.Colors;
            t.Capture("light", native,
                At("primary-fill", "btn-primary", 5, -1, light.Primary),
                At("destructive-fill", "btn-destructive", 5, -1, light.Destructive));

            // Dialog: open by click, Tab cycles inside, Escape closes and focus returns to the opener (Space reopens it).
            d.Click(B("open-dialog").Center);
            await Frames();
            t.Check("dialog:opens-on-click", view.DialogOpen, $"open={view.DialogOpen}");
            t.Capture("dialog-open", native);
            bool stayedInside = true;
            for (int i = 0; i < 3; i++)
            {
                d.Keys("tab");
                await Frames();
                stayedInside &= window.FocusPath.Any(node => node.Id?.ToString().Contains("dialog:panel", StringComparison.Ordinal) == true);
            }
            t.Check("dialog:tab-stays-inside", view.DialogOpen && stayedInside, $"tab x3 inside dialog: {stayedInside}; focus: {string.Join("/", window.FocusPath.Select(node => node.Id))}");
            d.Keys("escape");
            await Frames();
            t.Check("dialog:escape-closes", !view.DialogOpen, view.Status);
            int opens = view.DialogOpens;
            d.Keys("space");
            await Frames();
            t.Check("dialog:focus-restored-to-opener", view.DialogOpen && view.DialogOpens == opens + 1, "space after escape reopened the dialog from the opener");
            d.Keys("escape");
            await Frames();

            // Dropdown: click opens, Down + Enter selects the first item.
            d.Click(B("file-menu").Center);
            await Frames();
            d.Keys("down enter");
            await Frames();
            t.Check("menu:keyboard-select", view.Status == "Menu: New file", view.Status);

            // Command palette: secondary-k (ctrl-k here), type, Enter runs the best match.
            d.Keys("secondary-k");
            await Frames();
            t.Check("palette:secondary-k-opens", view.PaletteOpen, $"open={view.PaletteOpen}");
            d.Text("toast");
            await Frames();
            d.Keys("enter");
            await Frames();
            t.Check("palette:runs-command", !view.PaletteOpen && view.Status == "Toast from palette.", view.Status);

            // DataGrid: click a cell, extend with Shift+Down, then sort: the same records stay selected.
            var initialOffset = body.Offset;
            Point FirstCell() => new(B("grid").Left + 64 + 40, B("grid").Top + 1 + 36 + 16);
            if (!bodyViewport.Contains(B("grid").Center) || !bodyViewport.Contains(B("sort").Center) || !bodyViewport.Contains(FirstCell()))
            {
                // Place the sort button and the first rows together inside the scrolling body.
                body.ScrollBy(new Point(0, bodyViewport.Top + 8 - B("sort").Top));
                await Frames();
            }
            foreach (var probe in new[] { "sort", "grid" })
                if (!bodyViewport.Contains(B(probe).Center)) offscreen.Add(probe);
            if (!bodyViewport.Contains(FirstCell())) offscreen.Add("first grid cell");
            t.Check("layout:probes-inside-viewport", offscreen.Count == 0,
                $"viewport={viewport.Size}, body={bodyViewport}, scrollY={body.Offset.Y}, sort={B("sort").Center}, grid={B("grid").Center}, cell={FirstCell()}; outside: {string.Join(", ", offscreen)}");
            d.Click(FirstCell());
            await Frames();
            d.Keys("down shift-down shift-down");
            await Frames();
            var sel = view.Grid.Selection;
            t.Check("grid:keyboard-range", sel.Cursor?.Row == 3 && sel.SelectedCount(view.Rows) == 3, $"cursor={sel.Cursor}, selected={sel.SelectedCount(view.Rows)}");
            if (d.PrivateClipboard && Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") is { Length: > 0 })
            {
                d.Keys("secondary-c");
                await Frames();
                var text = cx.ReadClipboardText() ?? "";
                t.Check("grid:copy-tsv-private-clipboard", text.Split('\n').Length == 3 && text.Contains("Alan"), text.Replace("\n", "\\n"));
            }
            else t.NotChecked("grid:copy-tsv-private-clipboard", d.PrivateClipboard
                ? "GPX_PASTEBOARD_NAME not set: copy would write the real clipboard"
                : "this backend has no private clipboard (GPX_PASTEBOARD_NAME); a copy would write the desktop's clipboard");
            d.Click(B("sort").Center);
            await Frames();
            t.Check("grid:sort-keeps-selection", sel.Cursor?.Row == 3 && sel.IsRowSelected(1) && sel.IsRowSelected(3) && view.Rows.IndexOf(3) != 3,
                $"cursor={sel.Cursor}, row 3 now at index {view.Rows.IndexOf(3)}");

            // Light -> dark through the switch: colors change, geometry does not.
            if (body.Offset != initialOffset)
            {
                body.Offset = initialOffset;
                await Frames();
            }
            var before = probes.ToDictionary(p => p, B);
            d.Click(B("dark-switch").Center);
            await Frames(3);
            var dark = KitTheme.Dark.Colors;
            t.Check("theme:dark", view.Dark && cx.KitTheme().Appearance == Gpx.Styling.ThemeAppearance.Dark, cx.KitTheme().Name);
            var moved = probes.Where(p => B(p) != before[p]).ToList();
            t.Check("theme:geometry-unchanged", moved.Count == 0, moved.Count == 0 ? "probe bounds identical" : "moved: " + string.Join(", ", moved));
            t.Capture("dark", native,
                At("primary-fill", "btn-primary", 5, -1, dark.Primary),
                At("destructive-fill", "btn-destructive", 5, -1, dark.Destructive));

            // Accessibility, Gpx level: the tree every backend exports (NSAccessibility, UIA, AT-SPI read this).
            bool wasActive = window.AccessibilityActive;
            t.Fact("a11y_active_before_selftest", wasActive ? "true (a client asked already)" : "false");
            window.AccessibilityActive = true;
            async Task<AccessibilityTree> TreeUntil(Func<AccessibilityTree, bool> ready)
            {
                await Frames(1);
                var tr = window.AccessibilityTree;
                for (int i = 0; i < 60 && !ready(tr); i++) { await Frames(1); tr = window.AccessibilityTree; }
                return tr;
            }
            var tree = await TreeUntil(tr => Find(tr, "People") is not null);
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-tree.txt"), Dump(tree));
            var missingAx = KeyNodes.Where(k => Find(tree, k.Label, k.Roles) is null).Select(k => $"{string.Join("|", k.Roles)} {k.Label}").ToList();
            bool rows = tree.Nodes.Any(n => n.Role == AccessibilityRole.Row);
            t.Check("a11y:kit-roles-and-labels", missingAx.Count == 0 && rows,
                $"{tree.Nodes.Count} nodes in a11y-tree.txt; rows present: {rows}; missing: {(missingAx.Count == 0 ? "none" : string.Join(", ", missingAx))}");
            int cells = tree.Nodes.Count(n => n.Role is AccessibilityRole.Cell or AccessibilityRole.ColumnHeader);
            var visible = view.Grid.ScrollHandle.VisibleRange;
            t.Check("a11y:grid-visible-cells-only", cells > 0 && cells <= (visible.Count + 3) * 4,
                $"{cells} cell/header nodes (visible rows {visible}, 4 columns; {view.Rows.Count:N0} rows in the model)");

            // Native export, before any a11y action changes the window (dialog closed, light/dark state as above).
            var snap = await d.NativeAccessibility(TimeSpan.FromSeconds(20));
            if (snap is null) t.NotChecked("a11y:native-export", $"driver {d.Name} has no in-process native accessibility client (Linux: AT-SPI is covered by tests/Gpx.Linux.Tests; headless has no OS export)");
            else
            {
                File.WriteAllText(Path.Combine(t.OutDir, "a11y-native.json"), snap.Json);
                var want = KeyNodes.Select(k => Find(tree, k.Label, k.Roles)).Where(n => n is not null).Select(n => UiaType(n!.Role) + ":" + n!.Label).Distinct().ToList();
                var absent = want.Where(w => !snap.Items.Any(i => i == w || i.StartsWith(w + " #", StringComparison.Ordinal))).ToList();
                t.Check("a11y:native-export", snap.Error is null && absent.Count == 0,
                    $"{snap.Client}: {snap.Items.Count} elements; error: {snap.Error ?? "none"}; missing: {(absent.Count == 0 ? "none" : string.Join(", ", absent))}");
            }

            bool terms = view.Terms;
            var termsNode = Find(tree, "Accept terms", AccessibilityRole.CheckBox);
            bool pressed = termsNode is not null && window.PerformAccessibilityAction(termsNode.Id, AccessibilityAction.Click, cx);
            await Frames(2);
            t.Check("a11y:press-checkbox", pressed && view.Terms == !terms, $"perform(Accept terms, Click)={pressed}; terms {terms} -> {view.Terms}");

            var openNode = Find(window.AccessibilityTree, "Open dialog", AccessibilityRole.Button);
            pressed = openNode is not null && window.PerformAccessibilityAction(openNode.Id, AccessibilityAction.Click, cx);
            var dlg = await TreeUntil(tr => Find(tr, "Edit profile", AccessibilityRole.Dialog) is not null);
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-tree-dialog.txt"), Dump(dlg));
            t.Check("a11y:dialog", pressed && view.DialogOpen && Find(dlg, "Edit profile", AccessibilityRole.Dialog) is not null && Find(dlg, "Save changes", AccessibilityRole.Button) is not null,
                $"perform(Open dialog)={pressed}; open={view.DialogOpen}");
            d.Keys("escape");
            await Frames(2);

            var fileNode = Find(window.AccessibilityTree, "File");
            pressed = fileNode is not null && window.PerformAccessibilityAction(fileNode.Id, AccessibilityAction.Click, cx);
            var menu = await TreeUntil(tr => Find(tr, "File", AccessibilityRole.Menu) is not null);
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-tree-menu.txt"), Dump(menu));
            t.Check("a11y:menu", pressed && Find(menu, "File", AccessibilityRole.Menu) is not null && Find(menu, "New file", AccessibilityRole.MenuItem) is not null
                && Find(menu, "Open…", AccessibilityRole.MenuItem) is not null,
                $"perform(File)={pressed}; menu items: {menu.Nodes.Count(n => n.Role == AccessibilityRole.MenuItem)}");
            d.Keys("escape");
            await Frames(2);

            // Command palette: focus stays in the query field; the highlighted command is the focused element and follows Down.
            var palNode = Find(window.AccessibilityTree, GalleryView.PaletteButtonLabel(cx));
            pressed = palNode is not null && window.PerformAccessibilityAction(palNode.Id, AccessibilityAction.Click, cx);
            var pal = await TreeUntil(tr => Find(tr, "Command palette", AccessibilityRole.Dialog) is not null && FocusedLabel(tr) == "Open dialog");
            d.Keys("down");
            var pal2 = await TreeUntil(tr => FocusedLabel(tr) == "Show toast");
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-tree-palette.txt"), Dump(pal2));
            t.Check("a11y:palette-active-descendant", pressed && view.PaletteOpen && FocusedLabel(pal) == "Open dialog" && FocusedLabel(pal2) == "Show toast"
                && Find(pal2, "Search commands", AccessibilityRole.TextInput) is not null,
                $"perform({GalleryView.PaletteButtonLabel(cx)})={pressed}; open={view.PaletteOpen}; after open: {FocusedLabel(pal) ?? "(none)"}; after down: {FocusedLabel(pal2) ?? "(none)"}");
            d.Keys("escape");
            await Frames(2);
            window.AccessibilityActive = wasActive;

            t.Fact("diagnostics", window.Diagnostics.ToString());
        });
    }
}
