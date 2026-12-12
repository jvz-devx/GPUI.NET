using Gpx;
using Gpx.ComponentKit;
using Gpx.Examples;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Testing;

namespace KitGalleryExample;

/// <summary>GPX_SELFTEST=1 / --self-test: drives the real window with synthesized AppKit events and checks state and presented pixels.</summary>
static class KitGallerySelfTest
{
    sealed class AppKitInput(Window native) : IGalleryInput
    {
        public void Click(Point logical) => native.SimulateClick(logical);
        public void Keys(string keys) => native.SimulateKeystrokes(keys);
        public void Text(string text) => native.SimulateText(text);
        public bool PrivateClipboard => true;
    }

    public static void Run(SelfTestRunner t, App cx, WindowHandle<GalleryView> handle, Window native)
    {
        t.Start(cx, async cx =>
        {
            var window = handle.Window;
            float s = native.ScaleFactor;
            async Task Frames(int n = 2) => await Probe.Frames(window, n);
            var view = GalleryView.Current!;

            await Frames(3);
            t.Renderer(native);
            if (!await GalleryChecks.Exercise(t, cx, view, native, s, new AppKitInput(native))) return;

            // Accessibility: walk the NSAccessibility tree in-process (no VoiceOver, no TCC permission).
            async Task<string> DumpUntil(Func<string, bool> ready)
            {
                string d = native.AccessibilityDump();      // the first query counts as a client asking: collection turns on
                for (int i = 0; i < 60 && !ready(d); i++) { await Frames(1); d = native.AccessibilityDump(); }
                return d;
            }
            bool offBefore = !native.IsAccessibilityRequested() && !window.AccessibilityActive;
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

            // Command palette: focus stays in the query field; the highlighted command is the reported focused element and follows Down.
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

            t.Fact("diagnostics", window.Diagnostics.ToString());
        }, TimeSpan.FromSeconds(60));
    }
}
