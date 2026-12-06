using Gpx.Platform.Mac;
using Gpx.Testing;

namespace Gpx.Render.Tests;

/// <summary>PARITY 3.4 (A part): the core's accessibility tree mirrored to NSAccessibility. Checked in-process through the
/// NSAccessibility protocol (children, role, label, value, frame, hit test, perform press/increment/focus): no TCC permission,
/// no VoiceOver. The tree comes from a fake IPlatformAccessibility shaped like C's core output.</summary>
static class AccessibilityTests
{
    sealed class FakeTree : IPlatformAccessibility
    {
        public bool Active { get; set; }
        public AccessibilityTree Tree { get; private set; } = new([], -1);
        public event Action<AccessibilityTree>? TreeChanged;
        public readonly List<(string Id, AccessibilityAction Action)> Performed = [];
        public Func<string, AccessibilityAction, bool>? OnPerform;
        public void Set(AccessibilityTree t) { Tree = t; TreeChanged?.Invoke(t); }
        public bool Perform(string id, AccessibilityAction a) { Performed.Add((id, a)); return OnPerform?.Invoke(id, a) ?? false; }
    }

    static AccessibilityNode Node(int i, int parent, string id, AccessibilityRole role, string? label, Bounds b,
        AccessibilityActions actions = AccessibilityActions.None, AccessibilityToggled? toggled = null, bool disabled = false,
        double? num = null, double? min = null, double? max = null, string? value = null, string? authorId = null,
        string? description = null, string? placeholder = null) =>
        new(i, parent, id, authorId, role, label, description, value, placeholder, null, toggled, null, null, disabled, num, min, max,
            null, null, null, null, null, null, null, null, b, false, actions);

    // Profile group with a text field, a checkbox, a button, a disabled button and a slider.
    sealed class Form
    {
        public bool Agreed; public double Volume = 5; public int Focused = -1; public bool WithOff = true; public string Name = "Ada";
        public AccessibilityTree Build()
        {
            var n = new List<AccessibilityNode>
            {
                Node(0, -1, "v/form", AccessibilityRole.Group, "Profile", new Bounds(10, 10, 280, 180)),
                Node(1, 0, "v/form/name", AccessibilityRole.TextInput, "Name", new Bounds(20, 20, 200, 24), AccessibilityActions.Focus,
                    value: Name, placeholder: "Your name", authorId: "name-field"),
                Node(2, 0, "v/form/agree", AccessibilityRole.CheckBox, "I agree", new Bounds(20, 50, 120, 20),
                    AccessibilityActions.Click | AccessibilityActions.Focus, toggled: Agreed ? AccessibilityToggled.True : AccessibilityToggled.False),
                Node(3, 0, "v/form/save", AccessibilityRole.Button, "Save", new Bounds(20, 80, 80, 28),
                    AccessibilityActions.Click | AccessibilityActions.Focus, description: "Saves the profile"),
            };
            if (WithOff) n.Add(Node(n.Count, 0, "v/form/off", AccessibilityRole.Button, "Off", new Bounds(110, 80, 80, 28), disabled: true));
            n.Add(Node(n.Count, 0, "v/form/vol", AccessibilityRole.Slider, "Volume", new Bounds(20, 120, 200, 20),
                AccessibilityActions.Increment | AccessibilityActions.Decrement, num: Volume, min: 0, max: 10));
            return new AccessibilityTree(n, Focused);
        }
    }

    static string Line(string dump, string label)
        => dump.Split('\n').FirstOrDefault(l => l.Contains(" label=" + label + " ")) ?? throw new AssertionException($"no element '{label}' in:\n{dump}");

    public static void Register(TestRegistry t) => t.Group("a11y", t =>
    {
        if (Environment.GetEnvironmentVariable("GPX_SKIP_WINDOW") == "1") { t.Skip("all", "GPX_SKIP_WINDOW=1"); return; }
        var P = WindowTests.P;

        t.Test("tree stays off until an assistive client asks; asking activates it", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-off", Bounds = new Bounds(200, 200, 300, 200) });
            try
            {
                var fake = new FakeTree(); var form = new Form(); fake.Set(form.Build());
                ((IPlatformWindow)w).Accessibility = fake;
                Assert.True(ReferenceEquals(fake, ((IPlatformWindow)w).Accessibility), "IPlatformWindow.Accessibility stored");
                for (int i = 0; i < 5; i++) P.PumpEvents(0.01);
                Assert.True(!fake.Active && !w.AccessibilityRequested, "no collection before an assistive client asks");
                Assert.Equal(0, w.AccessibilityNotifications.Updates);
                var dump = w.AccessibilityDump();   // [view accessibilityChildren]
                Assert.True(fake.Active && w.AccessibilityRequested, "first accessibilityChildren activates collection");
                Assert.True(dump.Contains("label=Profile"), dump);
            }
            finally { w.Dispose(); }
        });

        t.Test("NSAccessibility mirrors roles, labels, values, frames and allowed actions", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y", Bounds = new Bounds(220, 220, 300, 200) });
            try
            {
                var fake = new FakeTree(); var form = new Form(); fake.Set(form.Build());
                w.Accessibility = fake;
                var d = w.AccessibilityDump();
                Assert.True(d.StartsWith("AXGroup "), "content view is an AXGroup:\n" + d);
                var group = Line(d, "Profile");
                Assert.True(group.StartsWith("  AXGroup ") && group.Contains("frame=10,10,280,180"), group);
                var name = Line(d, "Name");
                Assert.True(name.StartsWith("    AXTextField ") && name.Contains("value=Ada") && name.Contains("id=name-field")
                    && name.Contains("placeholder=Your name") && name.Contains("actions=focus"), name);
                var agree = Line(d, "I agree");
                Assert.True(agree.Contains("AXCheckBox ") && agree.Contains("value=0") && agree.Contains("actions=press,focus") && agree.Contains("frame=20,50,120,20"), agree);
                var save = Line(d, "Save");
                Assert.True(save.Contains("AXButton ") && save.Contains("help=Saves the profile") && save.Contains("enabled=1"), save);
                var off = Line(d, "Off");
                Assert.True(off.Contains("enabled=0") && off.Contains("actions= ") || off.EndsWith("actions="), off);
                var vol = Line(d, "Volume");
                Assert.True(vol.Contains("AXSlider ") && vol.Contains("value=5") && vol.Contains("min=0") && vol.Contains("max=10")
                    && vol.Contains("actions=increment,decrement"), vol);
                Assert.True(!d.Contains("PARENT-MISMATCH"), "every child's accessibilityParent is the element that lists it");
                Assert.Equal("AXCheckBox", MacWindow.AxRole(AccessibilityRole.Switch).Role);
                Assert.Equal("AXSwitch", MacWindow.AxRole(AccessibilityRole.Switch).Subrole);
            }
            finally { w.Dispose(); }
        });

        t.Test("press, increment and focus go through NSAccessibility to Perform; updates post notifications", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-act", Bounds = new Bounds(240, 240, 300, 200) });
            try
            {
                var fake = new FakeTree(); var form = new Form(); fake.Set(form.Build());
                fake.OnPerform = (id, a) =>
                {
                    switch (id, a)
                    {
                        case ("v/form/agree", AccessibilityAction.Click): form.Agreed = !form.Agreed; break;
                        case ("v/form/vol", AccessibilityAction.Increment): form.Volume++; break;
                        case ("v/form/vol", AccessibilityAction.Decrement): form.Volume--; break;
                        case ("v/form/save", AccessibilityAction.Focus): form.Focused = 3; break;
                        default: return false;
                    }
                    fake.Set(form.Build());
                    return true;
                };
                w.Accessibility = fake;
                w.AccessibilityDump();
                var n0 = w.AccessibilityNotifications;
                ulong saveHandle = w.AccessibilityElementHandle("Save");
                Assert.True(saveHandle != 0, "Save element exists");

                Assert.Equal(1, w.AccessibilityPerform("I agree", AccessibilityAction.Click), "accessibilityPerformPress handled");
                Assert.True(Line(w.AccessibilityDump(), "I agree").Contains("value=1"), "checkbox value follows the new tree");
                Assert.Equal(n0.ValueChanged + 1, w.AccessibilityNotifications.ValueChanged, "ValueChanged posted once");

                Assert.Equal(-1, w.AccessibilityPerform("Off", AccessibilityAction.Click), "disabled button: press not allowed");
                Assert.Equal(-1, w.AccessibilityPerform("Volume", AccessibilityAction.Click), "slider has no press");
                Assert.Equal(-2, w.AccessibilityPerform("Nope", AccessibilityAction.Click));
                Assert.True(fake.Performed.All(p => p.Id != "v/form/off"), "refused actions never reach the app");

                Assert.Equal(1, w.AccessibilityPerform("Volume", AccessibilityAction.Increment));
                Assert.True(Line(w.AccessibilityDump(), "Volume").Contains("value=6"), "slider incremented");
                Assert.Equal(1, w.AccessibilityPerform("Volume", AccessibilityAction.Decrement));

                Assert.Equal(1, w.AccessibilityPerform("Save", AccessibilityAction.Focus), "setAccessibilityFocused: routed");
                var d = w.AccessibilityDump();
                Assert.True(Line(d, "Save").Contains("focused=1") && d.StartsWith("AXGroup focused-element=Save"), d);
                Assert.True(w.AccessibilityNotifications.FocusChanged > n0.FocusChanged, "FocusedUIElementChanged posted");

                int layout = w.AccessibilityNotifications.LayoutChanged;
                form.WithOff = false; fake.Set(form.Build());
                Assert.True(!w.AccessibilityDump().Contains("label=Off "), "removed node is gone");
                Assert.True(w.AccessibilityNotifications.LayoutChanged > layout && w.AccessibilityNotifications.Destroyed >= 1, "layout + destroyed posted");
                Assert.Equal(saveHandle, w.AccessibilityElementHandle("Save"), "element identity kept across updates (same node id)");
                Assert.Equal(4, fake.Performed.Count, "press, increment, decrement, focus reached the app; refused ones did not");
            }
            finally { w.Dispose(); }
        });

        t.Test("hit testing returns the deepest element under a point", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-hit", Bounds = new Bounds(260, 260, 300, 200) });
            try
            {
                var fake = new FakeTree(); fake.Set(new Form().Build());
                w.Accessibility = fake;
                w.AccessibilityDump();
                Assert.Equal("Volume", w.AccessibilityHitTest(new Point(100, 130)));
                Assert.Equal("Save", w.AccessibilityHitTest(new Point(30, 90)));
                Assert.Equal("Profile", w.AccessibilityHitTest(new Point(250, 170)));
                Assert.Equal("<view>", w.AccessibilityHitTest(new Point(295, 195)));
            }
            finally { w.Dispose(); }
        });

        // K2-a11y-export-for-A (A2): level, set position, grid counts/indices, key shortcuts, Expand/Collapse (AXDisclosing) and ShowMenu.
        t.Test("tree rows export level, position in set, AXDisclosing; Expand/Collapse go through AXDisclosing", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-tree", Bounds = new Bounds(250, 250, 300, 200) });
            try
            {
                bool open = true, kitOpen = false;
                AccessibilityTree Build() => new(
                [
                    Node(0, -1, "t", AccessibilityRole.List, "Files", new Bounds(10, 10, 200, 120), AccessibilityActions.Focus),
                    Node(1, 0, "t/src", AccessibilityRole.ListItem, "src", new Bounds(14, 14, 180, 24),
                        AccessibilityActions.Click | AccessibilityActions.Expand | AccessibilityActions.Collapse)
                        with { Level = 1, PositionInSet = 1, SizeOfSet = 2, Expanded = open },
                    Node(2, 0, "t/kit", AccessibilityRole.ListItem, "Gpx.Kit", new Bounds(14, 40, 180, 24),
                        AccessibilityActions.Click | (kitOpen ? AccessibilityActions.Collapse : AccessibilityActions.Expand))
                        with { Level = 2, PositionInSet = 1, SizeOfSet = 3, Expanded = kitOpen },
                    Node(3, 0, "t/leaf", AccessibilityRole.ListItem, "Kit.cs", new Bounds(14, 66, 180, 24), AccessibilityActions.Click)
                        with { Level = 3, PositionInSet = 3, SizeOfSet = 3 },
                ], -1);
                var fake = new FakeTree();
                fake.OnPerform = (id, a) =>
                {
                    switch (id, a)
                    {
                        case ("t/kit", AccessibilityAction.Expand): kitOpen = true; break;
                        case ("t/kit", AccessibilityAction.Collapse): kitOpen = false; break;
                        case ("t/src", AccessibilityAction.Collapse): open = false; break;
                        default: return false;
                    }
                    fake.Set(Build());
                    return true;
                };
                fake.Set(Build());
                w.Accessibility = fake;
                var d = w.AccessibilityDump();
                var src = Line(d, "src");
                Assert.True(src.Contains("level=0") && src.Contains("disclosing=1") && src.Contains("pos=1/2") && src.Contains("index=0")
                    && src.Contains("actions=press,expand,collapse") && src.Contains("disclosing-settable"), "AXDisclosureLevel is 0-based (Level 1 → 0):\n" + src);
                var kit = Line(d, "Gpx.Kit");
                Assert.True(kit.StartsWith("    AXGroup ") && kit.Contains("level=1") && kit.Contains("disclosing=0") && kit.Contains("pos=1/3")
                    && kit.Contains("actions=press,expand") && !kit.Contains("collapse"), "role kept (AXGroup); level 2 of a 1-of-3 set:\n" + kit);
                var leaf = Line(d, "Kit.cs");
                Assert.True(leaf.Contains("level=2") && leaf.Contains("pos=3/3") && leaf.Contains("index=2") && !leaf.Contains("disclosing"),
                    "leaf row: no AXDisclosing without an expanded state:\n" + leaf);

                Assert.Equal(-1, w.AccessibilityPerform("Gpx.Kit", AccessibilityAction.Collapse), "collapse not offered on a closed row");
                Assert.Equal(-1, w.AccessibilityPerform("Kit.cs", AccessibilityAction.Expand), "leaf has no disclosure");
                Assert.Equal(1, w.AccessibilityPerform("Gpx.Kit", AccessibilityAction.Expand), "setAccessibilityDisclosed:YES routed");
                kit = Line(w.AccessibilityDump(), "Gpx.Kit");
                Assert.True(kit.Contains("disclosing=1") && kit.Contains("actions=press,collapse"), "new state comes back with the tree:\n" + kit);
                Assert.Equal(1, w.AccessibilityPerform("src", AccessibilityAction.Collapse));
                Assert.True(Line(w.AccessibilityDump(), "src").Contains("disclosing=0"), "src collapsed");
                Assert.True(fake.Performed.SequenceEqual([("t/kit", AccessibilityAction.Expand), ("t/src", AccessibilityAction.Collapse)]),
                    "only the allowed actions reached the app: " + string.Join(", ", fake.Performed));
            }
            finally { w.Dispose(); }
        });

        t.Test("virtualized grid: row 5,001 of 100,001 (AXRowCount, AXIndex, cell ranges, ARIA indices)", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-grid", Bounds = new Bounds(260, 260, 300, 200) });
            try
            {
                var n = new List<AccessibilityNode>
                {
                    Node(0, -1, "g", AccessibilityRole.Grid, "People", new Bounds(10, 10, 280, 180), AccessibilityActions.Focus)
                        with { RowCount = 100_001, ColumnCount = 4 },
                    Node(1, 0, "g/h", AccessibilityRole.Row, null, new Bounds(10, 10, 280, 20)) with { RowIndex = 0 },
                    Node(2, 1, "g/h/2", AccessibilityRole.ColumnHeader, "Score", new Bounds(150, 10, 70, 20)) with { RowIndex = 0, ColumnIndex = 2 },
                };
                for (int r = 5000; r < 5003; r++)
                {
                    int ri = n.Count;
                    n.Add(Node(ri, 0, $"g/{r}", AccessibilityRole.Row, $"Row {r}", new Bounds(10, 30 + (r - 5000) * 20, 280, 20)) with { RowIndex = r });
                    n.Add(Node(n.Count, ri, $"g/{r}/2", AccessibilityRole.Cell, $"Score {r}", new Bounds(150, 30 + (r - 5000) * 20, 70, 20))
                        with { RowIndex = r, ColumnIndex = 2 });
                }
                var fake = new FakeTree(); fake.Set(new AccessibilityTree(n, -1));
                w.Accessibility = fake;
                var d = w.AccessibilityDump();
                var grid = Line(d, "People");
                Assert.True(grid.Contains("AXTable ") && grid.Contains("rows=100001 cols=4 aria-rows=100001 aria-cols=4"), grid);
                var row = Line(d, "Row 5001");
                Assert.True(row.Contains("AXRow ") && row.Contains("index=5001") && row.Contains("aria-row=5002 aria-col=-"),
                    "AXIndex is 0-based, aria-rowindex 1-based:\n" + row);
                var cell = Line(d, "Score 5001");
                Assert.True(cell.Contains("AXCell ") && cell.Contains("cell=5001,2") && cell.Contains("aria-row=5002 aria-col=3") && !cell.Contains("index="),
                    "cell: AXRowIndexRange/AXColumnIndexRange, no AXIndex:\n" + cell);
                Assert.True(Line(d, "Score").Contains("cell=0,2"), "header cell in row 0");
                Assert.Equal(9, d.Split('\n').Count(l => l.Contains(" label=")), "only the materialized rows have elements (header + 3 rows)");
            }
            finally { w.Dispose(); }
        });

        t.Test("key shortcuts (AXKeyShortcutsValue, AXMenuItemCmdChar/Modifiers) and ShowMenu", () =>
        {
            var (disp, ch, mods) = MacWindow.DescribeKeyShortcuts("cmd-shift-p");
            Assert.True(disp == "⇧⌘P" && ch == "P" && mods == 1, $"{disp} {ch} {mods}");
            (disp, ch, mods) = MacWindow.DescribeKeyShortcuts("ctrl-alt-delete");
            Assert.True(disp == "⌃⌥⌦" && ch == "⌦" && mods == (2 | 4 | 8), $"{disp} {ch} {mods}");
            (disp, ch, _) = MacWindow.DescribeKeyShortcuts("cmd-k cmd-s");
            Assert.True(disp == "⌘K ⌘S" && ch is null, "chords: display only");
            (disp, ch, _) = MacWindow.DescribeKeyShortcuts("cmd--");
            Assert.True(disp == "⌘-" && ch == "-", "cmd + minus: " + disp);
            (disp, ch, _) = MacWindow.DescribeKeyShortcuts("⌘K");
            Assert.True(disp == "⌘K" && ch is null, "already-symbolic text passes through");

            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-keys", Bounds = new Bounds(270, 270, 300, 200) });
            try
            {
                var fake = new FakeTree { OnPerform = (id, a) => id == "area" && a == AccessibilityAction.ShowMenu };
                fake.Set(new AccessibilityTree(
                [
                    Node(0, -1, "menu", AccessibilityRole.Menu, "File", new Bounds(10, 10, 160, 80)),
                    Node(1, 0, "menu/save", AccessibilityRole.MenuItem, "Save", new Bounds(10, 10, 160, 20), AccessibilityActions.Click)
                        with { KeyShortcuts = "cmd-s", PositionInSet = 1, SizeOfSet = 3 },
                    Node(2, 0, "menu/palette", AccessibilityRole.MenuItem, "Command palette", new Bounds(10, 30, 160, 20), AccessibilityActions.Click)
                        with { KeyShortcuts = "cmd-shift-p", PositionInSet = 2, SizeOfSet = 3 },
                    Node(3, 0, "menu/chord", AccessibilityRole.MenuItem, "Save all", new Bounds(10, 50, 160, 20), AccessibilityActions.Click)
                        with { KeyShortcuts = "cmd-k cmd-s", PositionInSet = 3, SizeOfSet = 3 },
                    Node(4, -1, "area", AccessibilityRole.Group, "Context menu area", new Bounds(10, 100, 200, 60), AccessibilityActions.ShowMenu),
                ], -1));
                w.Accessibility = fake;
                var d = w.AccessibilityDump();
                Assert.True(Line(d, "Save").Contains("keys=⌘S cmdchar=S cmdmods=0") && Line(d, "Save").Contains("pos=1/3"), Line(d, "Save"));
                Assert.True(Line(d, "Command palette").Contains("keys=⇧⌘P cmdchar=P cmdmods=1"), Line(d, "Command palette"));
                var chord = Line(d, "Save all");
                Assert.True(chord.Contains("keys=⌘K ⌘S") && !chord.Contains("cmdchar"), chord);
                Assert.True(Line(d, "Context menu area").Contains("actions=showmenu") && Line(d, "Context menu area").Contains(" AXShowMenu"), Line(d, "Context menu area"));
                Assert.Equal(-1, w.AccessibilityPerform("Save", AccessibilityAction.ShowMenu), "ShowMenu not offered on Save");
                Assert.Equal(1, w.AccessibilityPerform("Context menu area", AccessibilityAction.ShowMenu), "accessibilityPerformShowMenu routed");
                Assert.True(fake.Performed.SequenceEqual([("area", AccessibilityAction.ShowMenu)]), string.Join(", ", fake.Performed));
            }
            finally { w.Dispose(); }
        });

        t.Test("closed window: accessibility calls are inert", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "a11y-closed", Bounds = new Bounds(280, 280, 200, 100) });
            var fake = new FakeTree(); fake.Set(new Form().Build());
            w.Accessibility = fake;
            w.AccessibilityDump();
            w.Dispose();
            fake.Set(new Form { Agreed = true }.Build());   // TreeChanged after close: ignored
            Assert.Equal("", w.AccessibilityDump());
            Assert.Equal(-2, w.AccessibilityPerform("Save", AccessibilityAction.Click));
        });

        t.Test("show_character_palette is routed (intercepted; the palette is system UI)", () =>
        {
            var w = (MacWindow)P.OpenWindow(new WindowOptions { Title = "palette", Bounds = new Bounds(300, 300, 120, 60) });
            int calls = 0;
            MacPlatform.CharacterPaletteHandler = mw => { calls += ReferenceEquals(mw, w) ? 1 : 100; return true; };
            try
            {
                ((IPlatformWindow)w).ShowCharacterPalette();
                Assert.Equal(1, calls, "IPlatformWindow.ShowCharacterPalette reaches MacWindow");
                w.Dispose();
                w.ShowCharacterPalette();
                Assert.Equal(1, calls, "no-op after close");
            }
            finally { MacPlatform.CharacterPaletteHandler = null; w.Dispose(); }
        });
    });
}
