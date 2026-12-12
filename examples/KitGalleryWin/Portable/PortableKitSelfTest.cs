// KitGallery self-test on Windows, Linux and headless (linked into each host): the portable checks of the macOS KitGallery
// self-test, driven through IKitDriver instead of AppKit events. Not ported: the NSAccessibility dump and AXNotification counters
// (Mac-only APIs; Linux AT-SPI has its own suite in tests/Gpx.Linux.Tests).
using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;

namespace KitGalleryExample;

static class PortableKitSelfTest
{
    // Label and the Gpx roles accepted for it (the macOS self-test checks the same controls).
    internal static readonly (string Label, AccessibilityRole[] Roles)[] KeyNodes =
    [
        ("Primary", [AccessibilityRole.Button]), ("Delete", [AccessibilityRole.Button]), ("Accept terms", [AccessibilityRole.CheckBox]),
        ("Notifications", [AccessibilityRole.Switch]), ("Dark", [AccessibilityRole.Switch]), ("Name", [AccessibilityRole.TextInput]),
        ("Account settings", [AccessibilityRole.TabList]), ("Account", [AccessibilityRole.Tab]), ("Plan", [AccessibilityRole.ComboBox]),
        ("People", [AccessibilityRole.Grid, AccessibilityRole.Table]), ("Score", [AccessibilityRole.ColumnHeader, AccessibilityRole.Cell]),
        ("Files", [AccessibilityRole.List]), ("Gpx.Kit", [AccessibilityRole.ListItem]), ("Context menu area", [AccessibilityRole.Group]),
    ];

    // As docs/ACCESSIBILITY.md documents the export.
    internal static string UiaType(AccessibilityRole r) => r switch
    {
        AccessibilityRole.Button => "Button", AccessibilityRole.CheckBox or AccessibilityRole.Switch => "CheckBox",
        AccessibilityRole.TextInput => "Edit", AccessibilityRole.TabList => "Tab", AccessibilityRole.Tab => "TabItem",
        AccessibilityRole.ComboBox => "ComboBox", AccessibilityRole.Grid => "DataGrid", AccessibilityRole.Table => "Table",
        AccessibilityRole.List => "List", AccessibilityRole.ListItem => "ListItem", AccessibilityRole.Group => "Group",
        AccessibilityRole.Row or AccessibilityRole.Cell => "DataItem", AccessibilityRole.ColumnHeader => "HeaderItem",
        AccessibilityRole.Menu => "Menu", AccessibilityRole.MenuItem => "MenuItem", AccessibilityRole.Dialog => "Window",
        AccessibilityRole.SpinButton => "Spinner",
        _ => r.ToString(),
    };

    static string Line(AccessibilityNode n) =>
        $"{n.Role} label={n.Label}" + (n.Value is { } v ? $" value={v}" : "") + (n.Toggled is { } t ? $" toggled={t}" : "") +
        (n.Focused ? " focused" : "") + $" id={n.Id}";

    static string Dump(AccessibilityTree tree) =>
        $"focused-element={FocusedLabel(tree) ?? "(none)"}\n" + string.Join("\n", tree.Nodes.Select(Line));

    static AccessibilityNode? Find(AccessibilityTree tree, string label, params AccessibilityRole[] roles) =>
        tree.Nodes.FirstOrDefault(n => n.Label == label && (roles.Length == 0 || roles.Contains(n.Role)));

    static string? FocusedLabel(AccessibilityTree tree) => tree.Focused >= 0 && tree.Focused < tree.Nodes.Count ? tree.Nodes[tree.Focused].Label : null;

    public static void Run(KitSelfTestRunner t, App cx, WindowHandle<GalleryView> handle, IKitDriver d)
    {
        t.Driver(d);
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            Task Frames(int n = 2) => Probe.Frames(window, n);
            var view = GalleryView.Current!;

            await Frames(3);
            for (int i = 0; i < 20 && Probe.BoundsOf("grid") is null; i++) await Frames(1);
            float s = window.ScaleFactor;
            var ri = window.RendererInfo;
            t.Fact("renderer", ri.ToString());
            if (Environment.GetEnvironmentVariable("GPX_RENDERER") is "wgpu")
                t.Check("renderer:wgpu", ri.Renderer.Equals("wgpu", StringComparison.OrdinalIgnoreCase), ri.ToString());
            t.Fact("renderer_is_software", ri.IsSoftware ? "true" : "false");
            t.Fact("scaleFactor", s.ToString(System.Globalization.CultureInfo.InvariantCulture));
            t.Fact("contentSize", $"{window.ViewportSize.Width}x{window.ViewportSize.Height}");
            t.Fact("palette_button_label", GalleryView.PaletteButtonLabel(cx));

            if (!await GalleryChecks.Exercise(t, cx, view, window, s, d)) return;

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
            d.Keys("escape"); await Frames(2);

            var fileNode = Find(window.AccessibilityTree, "File");
            pressed = fileNode is not null && window.PerformAccessibilityAction(fileNode.Id, AccessibilityAction.Click, cx);
            var menu = await TreeUntil(tr => Find(tr, "File", AccessibilityRole.Menu) is not null);
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-tree-menu.txt"), Dump(menu));
            t.Check("a11y:menu", pressed && Find(menu, "File", AccessibilityRole.Menu) is not null && Find(menu, "New file", AccessibilityRole.MenuItem) is not null
                && Find(menu, "Open…", AccessibilityRole.MenuItem) is not null,
                $"perform(File)={pressed}; menu items: {menu.Nodes.Count(n => n.Role == AccessibilityRole.MenuItem)}");
            d.Keys("escape"); await Frames(2);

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
            d.Keys("escape"); await Frames(2);
            window.AccessibilityActive = wasActive;

            t.Fact("diagnostics", window.Diagnostics.ToString());
        });
    }
}
