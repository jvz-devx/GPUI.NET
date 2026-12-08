using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace KitGalleryExample;

/// <summary>
/// GPX_SELFTEST=1 / --self-test: drives the real window with synthesized AppKit events (MacWindow.Simulate*) and checks state
/// and presented-frame pixels: variant colors, dialog focus restore (Escape then Space reopens from the restored opener),
/// dropdown keyboard selection, command palette (cmd-k, typing, Enter), DataGrid keyboard selection and sort-stable selection,
/// light/dark switch without layout change. Evidence: artifacts/selftest/KitGallery/selftest.json + PNGs.
/// </summary>
static class KitGallerySelfTest
{
    static uint Rgb(Rgba c) => (uint)((int)MathF.Round(c.R * 255) << 16 | (int)MathF.Round(c.G * 255) << 8 | (int)MathF.Round(c.B * 255));
    static Bounds B(string probe) => Probe.BoundsOf(probe) ?? throw new InvalidOperationException($"probe '{probe}' was not painted");

    public static void Run(SelfTestRunner t, App cx, WindowHandle<GalleryView> handle, MacWindow native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            float s = native.ScaleFactor;
            SelfTestRunner.PixelProbe At(string name, string probe, float dx, float dy, Rgba expect, int tol = 8)
            {
                var b = B(probe);
                return new(name, (int)((b.Left + dx) * s), (int)((dy < 0 ? b.Center.Y : b.Top + dy) * s), Rgb(expect), tol);
            }
            async Task Frames(int n = 2) => await SelfTestRunner.Frames(window, n);
            var view = GalleryView.Current!;

            await Frames(3);
            t.Renderer(native);
            string[] probes = ["dark-switch", "btn-primary", "btn-destructive", "open-dialog", "file-menu", "sort", "grid"];
            var missing = probes.Where(p => Probe.BoundsOf(p) is null).ToList();
            t.Check("layout:all-probes-painted", missing.Count == 0, missing.Count == 0 ? $"{probes.Length} probes painted" : "missing: " + string.Join(", ", missing));
            if (missing.Count > 0) return;

            var light = KitTheme.Light.Colors;
            t.Capture("light", native,
                At("primary-fill", "btn-primary", 5, -1, light.Primary),
                At("destructive-fill", "btn-destructive", 5, -1, light.Destructive));

            // Dialog: open by click, Tab cycles inside, Escape closes and focus returns to the opener (Space reopens it).
            native.SimulateClick(B("open-dialog").Center);
            await Frames();
            t.Check("dialog:opens-on-click", view.DialogOpen, $"open={view.DialogOpen}");
            t.Capture("dialog-open", native);
            native.SimulateKeystrokes("tab tab tab");
            await Frames();
            t.Check("dialog:tab-stays-inside", view.DialogOpen, "tab x3 keeps the dialog open and focus trapped");
            native.SimulateKeystrokes("escape");
            await Frames();
            t.Check("dialog:escape-closes", !view.DialogOpen, view.Status);
            int opens = view.DialogOpens;
            native.SimulateKeystrokes("space");
            await Frames();
            t.Check("dialog:focus-restored-to-opener", view.DialogOpen && view.DialogOpens == opens + 1, "space after escape reopened the dialog from the opener");
            native.SimulateKeystrokes("escape");
            await Frames();

            // Dropdown: click opens, Down + Enter selects the first item.
            native.SimulateClick(B("file-menu").Center);
            await Frames();
            native.SimulateKeystrokes("down enter");
            await Frames();
            t.Check("menu:keyboard-select", view.Status == "Menu: New file", view.Status);

            // Command palette: cmd-k, type, Enter runs the best match.
            int toasts = cx.Toasts().Count;
            native.SimulateKeystrokes("secondary-k");
            await Frames();
            t.Check("palette:cmd-k-opens", view.PaletteOpen, $"open={view.PaletteOpen}");
            native.SimulateText("toast");
            await Frames();
            native.SimulateKeystrokes("enter");
            await Frames();
            t.Check("palette:runs-command", !view.PaletteOpen && cx.Toasts().Count == toasts + 1, view.Status);

            // DataGrid: click a cell, extend with Shift+Down, then sort: the same records stay selected.
            var g = B("grid");
            native.SimulateClick(new Point(g.Left + 64 + 40, g.Top + 1 + 36 + 16));
            await Frames();
            native.SimulateKeystrokes("down shift-down shift-down");
            await Frames();
            var sel = view.Grid.Selection;
            t.Check("grid:keyboard-range", sel.Cursor?.Row == 3 && sel.SelectedCount(view.Rows) == 3, $"cursor={sel.Cursor}, selected={sel.SelectedCount(view.Rows)}");
            if (Environment.GetEnvironmentVariable("GPX_PASTEBOARD_NAME") is { Length: > 0 })
            {
                native.SimulateKeystrokes("secondary-c");
                await Frames();
                var text = cx.ReadClipboardText() ?? "";
                t.Check("grid:copy-tsv-private-pasteboard", text.Split('\n').Length == 3 && text.Contains("Alan"), text.Replace("\n", "\\n"));
            }
            native.SimulateClick(B("sort").Center);
            await Frames();
            t.Check("grid:sort-keeps-selection", sel.Cursor?.Row == 3 && sel.IsRowSelected(1) && sel.IsRowSelected(3) && view.Rows.IndexOf(3) != 3,
                $"cursor={sel.Cursor}, row 3 now at index {view.Rows.IndexOf(3)}");

            // Light → dark through the switch: colors change, geometry does not.
            var before = probes.ToDictionary(p => p, B);
            native.SimulateClick(B("dark-switch").Center);
            await Frames(3);
            var dark = KitTheme.Dark.Colors;
            t.Check("theme:dark", view.Dark && cx.KitTheme().Appearance == Gpx.Styling.ThemeAppearance.Dark, cx.KitTheme().Name);
            var moved = probes.Where(p => B(p) != before[p]).ToList();
            t.Check("theme:geometry-unchanged", moved.Count == 0, moved.Count == 0 ? "probe bounds identical" : "moved: " + string.Join(", ", moved));
            t.Capture("dark", native,
                At("primary-fill", "btn-primary", 5, -1, dark.Primary),
                At("destructive-fill", "btn-destructive", 5, -1, dark.Destructive));
            // Accessibility (Kit a11y): walk this window's NSAccessibility tree in-process, as an assistive client would
            // (MacWindow.AccessibilityDump/Perform call the NSAccessibility protocol on our own view: no VoiceOver, no TCC permission).
            async Task<string> DumpUntil(Func<string, bool> ready)
            {
                string d = native.AccessibilityDump();      // the first query counts as a client asking: collection turns on
                for (int i = 0; i < 60 && !ready(d); i++) { await Frames(1); d = native.AccessibilityDump(); }
                return d;
            }
            bool offBefore = !native.AccessibilityRequested && !window.AccessibilityActive;
            var dump = await DumpUntil(d => d.Contains("AXTable label=People", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump.txt"), dump);
            string[] expected =
            [
                "AXButton label=Primary", "AXButton label=Delete", "AXCheckBox label=Accept terms", "AXCheckBox/AXSwitch label=Notifications",
                "AXCheckBox/AXSwitch label=Dark", "AXTextField label=Name", "AXTabGroup label=Account settings",
                "AXRadioButton/AXTabButton label=Account", "AXComboBox label=Plan", "AXTable label=People", "AXRow", "AXCell label=Score",
                "AXList label=Files", "AXGroup label=Gpx.Kit", "AXGroup label=Context menu area",
            ];
            var missingAx = expected.Where(e => !dump.Contains(e, StringComparison.Ordinal)).ToArray();
            t.Check("a11y:kit-roles-and-labels", offBefore && missingAx.Length == 0,
                $"collection off before the first query: {offBefore}; {dump.Split('\n').Length} lines in a11y-dump.txt; missing: {(missingAx.Length == 0 ? "none" : string.Join(", ", missingAx))}");
            int cellLines = dump.Split('\n').Count(l => l.Contains("AXCell label=", StringComparison.Ordinal));
            var visible = view.Grid.ScrollHandle.VisibleRange;
            t.Check("a11y:grid-visible-cells-only", cellLines > 0 && cellLines <= (visible.Count + 3) * 4,
                $"{cellLines} AXCell elements (header + visible rows {visible}, 4 columns; {view.Rows.Count:N0} rows in the model)");

            bool terms = view.Terms;
            int pressed = native.AccessibilityPerform("Accept terms", AccessibilityAction.Click);
            await Frames(2);
            t.Check("a11y:press-checkbox", pressed == 1 && view.Terms == !terms, $"perform(Accept terms, Click)={pressed}; terms {terms} → {view.Terms}");

            pressed = native.AccessibilityPerform("Open dialog", AccessibilityAction.Click);
            var dialogDump = await DumpUntil(d => d.Contains("AXGroup/AXDialog label=Edit profile", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump-dialog.txt"), dialogDump);
            t.Check("a11y:dialog", pressed == 1 && view.DialogOpen && dialogDump.Contains("AXGroup/AXDialog label=Edit profile", StringComparison.Ordinal)
                && dialogDump.Contains("AXButton label=Save changes", StringComparison.Ordinal), $"perform(Open dialog)={pressed}; open={view.DialogOpen}");
            native.SimulateKeystrokes("escape");
            await Frames(2);

            pressed = native.AccessibilityPerform("File", AccessibilityAction.Click);
            var menuDump = await DumpUntil(d => d.Contains("AXMenu label=File", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump-menu.txt"), menuDump);
            t.Check("a11y:menu", pressed == 1 && menuDump.Contains("AXMenu label=File", StringComparison.Ordinal)
                && menuDump.Contains("AXMenuItem label=New file", StringComparison.Ordinal) && menuDump.Contains("AXMenuItem label=Open…", StringComparison.Ordinal),
                $"perform(File)={pressed}; menu items in dump: {menuDump.Split('\n').Count(l => l.Contains("AXMenuItem", StringComparison.Ordinal))}");
            native.SimulateKeystrokes("escape");
            await Frames(2);

            // Command palette (C2's AriaActiveDescendantFor): focus stays in the query field, the highlighted command is what the
            // NSAccessibility export reports as the focused element, and it follows Down.
            pressed = native.AccessibilityPerform(GalleryView.PaletteButtonLabel(cx), AccessibilityAction.Click);
            var palDump = await DumpUntil(d => d.Contains("AXGroup/AXDialog label=Command palette", StringComparison.Ordinal)
                && d.StartsWith("AXGroup focused-element=Open dialog", StringComparison.Ordinal));
            native.SimulateKeystrokes("down");
            var palDump2 = await DumpUntil(d => d.StartsWith("AXGroup focused-element=Show toast", StringComparison.Ordinal));
            File.WriteAllText(Path.Combine(t.OutDir, "a11y-dump-palette.txt"), palDump2);
            static string FirstLine(string d) => d.Split('\n')[0];
            t.Check("a11y:palette-active-descendant", pressed == 1 && view.PaletteOpen
                && palDump.StartsWith("AXGroup focused-element=Open dialog", StringComparison.Ordinal)
                && palDump2.StartsWith("AXGroup focused-element=Show toast", StringComparison.Ordinal)
                && palDump2.Contains("AXTextField label=Search commands", StringComparison.Ordinal),
                $"perform(Search commands)={pressed}; open={view.PaletteOpen}; after open: {FirstLine(palDump)}; after down: {FirstLine(palDump2)}");
            native.SimulateKeystrokes("escape");
            await Frames(2);
            var notes = native.AccessibilityNotifications;
            t.Fact("a11y.notifications", $"updates={notes.Updates} layout={notes.LayoutChanged} focus={notes.FocusChanged} value={notes.ValueChanged} destroyed={notes.Destroyed}");

            t.Fact("diagnostics", window.Diagnostics.ToString());
        }, TimeSpan.FromSeconds(60));
    }
}
