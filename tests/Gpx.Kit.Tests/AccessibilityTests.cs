namespace Gpx.ComponentKit.Tests;

/// <summary>
/// Accessibility semantics of every Kit component on C's accessibility tree (PARITY 3.4): roles, labels, states, state changes after
/// interaction, and accessibility actions (Click, Expand, Collapse, ShowMenu, Focus) reaching app state. Headless; the Mac export of
/// the same tree is checked by the KitGallery self-test (a11y:* steps).
/// </summary>
static class AccessibilityTests
{
    static string Dump(AccessibilityTree t) => string.Join("; ", t.Nodes.Select(n => $"{n.Role}:{n.Label}"));

    static AccessibilityNode Node(AccessibilityTree t, AccessibilityRole role, string label)
    {
        var found = t.Nodes.Where(n => n.Role == role && n.Label == label).ToList();
        if (found.Count != 1) throw new AssertionException($"expected one {role} '{label}', found {found.Count}; tree: {Dump(t)}");
        return found[0];
    }

    static List<AccessibilityNode> All(AccessibilityTree t, AccessibilityRole role) => t.Nodes.Where(n => n.Role == role).ToList();

    static bool Has(AccessibilityTree t, AccessibilityRole role, string label) => t.Nodes.Any(n => n.Role == role && n.Label == label);

    static bool Under(AccessibilityTree t, AccessibilityNode n, AccessibilityNode ancestor)
    {
        for (int p = n.Parent; p >= 0; p = t.Nodes[p].Parent) if (p == ancestor.Index) return true;
        return false;
    }

    static AccessibilityNode? Focused(AccessibilityTree t) => t.Focused >= 0 ? t.Nodes[t.Focused] : null;

    /// <summary>Performs an accessibility action like an assistive client and returns the next frame's tree.</summary>
    static AccessibilityTree Do(TestAppContext cx, AccessibilityNode n, AccessibilityAction action)
    {
        Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(n.Id, action, app)), $"{action} on {n.Role} '{n.Label}' ({n.Id}) was not handled");
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    sealed record Duplicate : IAction;

    public static void Register(TestRegistry t)
    {
        t.Group("a11y", t =>
        {
            t.Test("structured ids keep independent slider, number field and splitter state", () =>
            {
                double slider = 10, number = 20;
                using var cx = H.Open((_, _) => Div().Flex().FlexCol().W(400)
                    .Child(Kit.Slider(("row", 7), slider).AriaLabel("First slider").OnChange((v, w, _) => { slider = v; w.Refresh(); }))
                    .Child(Kit.Slider("row-7", 80).AriaLabel("Second slider"))
                    .Child(Kit.NumericUpDown(7, number).AriaLabel("First number").OnChange((v, w, _) => { number = v; w.Refresh(); }))
                    .Child(Kit.NumericUpDown("7", 90).AriaLabel("Second number"))
                    .Child(Kit.Splitter(("pane", 7), Div(), Div()).DefaultSplit(0.25).Height(Length.Px(80)).KeyStep(20).AriaLabel("First split"))
                    .Child(Kit.Splitter("pane-7", Div(), Div()).DefaultSplit(0.75).Height(Length.Px(80)).AriaLabel("Second split")));
                var tree = H.Ax(cx);
                tree = Do(cx, Node(tree, AccessibilityRole.Slider, "First slider"), AccessibilityAction.Increment);
                Assert.Equal(11.0, slider);
                Assert.Equal(80.0, Node(tree, AccessibilityRole.Slider, "Second slider").NumericValue);
                tree = Do(cx, Node(tree, AccessibilityRole.SpinButton, "First number"), AccessibilityAction.Increment);
                Assert.Equal(21.0, number);
                Assert.Equal("21", Node(tree, AccessibilityRole.TextInput, "First number").Value);
                Assert.Equal("90", Node(tree, AccessibilityRole.TextInput, "Second number").Value);
                tree = Do(cx, Node(tree, AccessibilityRole.Separator, "First split"), AccessibilityAction.Increment);
                Assert.Equal(30.0, Node(tree, AccessibilityRole.Separator, "First split").NumericValue);
                Assert.Equal(75.0, Node(tree, AccessibilityRole.Separator, "Second split").NumericValue);
            });

            t.Test("derived triggers and roving items keep distinct focus ids", () =>
            {
                using var cx = H.Open((_, _) => Div().Flex().FlexCol().W(400)
                    .Child(Kit.Expander(("row", 7), "First"))
                    .Child(Kit.Expander("row-7", "Second"))
                    .Child(Kit.Tabs(7, "a").Tab("a", "Number"))
                    .Child(Kit.Tabs("7", "a").Tab("a", "String"))
                    .Child(Kit.RadioGroup("r", "x:radio:y").Option("x:radio:y", "Left"))
                    .Child(Kit.RadioGroup("r:radio:x", "y").Option("y", "Right")));
                var tree = H.Ax(cx);
                foreach (string label in new[] { "First", "Second", "Number", "String", "Left", "Right" })
                {
                    var target = tree.Nodes.Single(n => n.Label == label);
                    tree = Do(cx, target, AccessibilityAction.Focus);
                    Assert.Equal(label, Focused(tree)?.Label);
                    Assert.Equal(target.Id, cx.Window!.FocusedElementId);
                }
            });

            t.Test("button-checkbox-switch: roles, labels, toggled state, disabled, Click reaches app state", () =>
            {
                int saves = 0; bool terms = false, wifi = true;
                using var cx = H.Open((w, app) => Div().Flex().FlexCol().Gap(8).P(10)
                    .Child(Kit.Button("Save").OnClick((_, _, _) => saves++))
                    .Child(Kit.Button("×").Id("close").AriaLabel("Close panel").Ghost())
                    .Child(Kit.Button("Archive").Disabled().OnClick((_, _, _) => saves += 100))
                    .Child(Kit.Checkbox("terms", terms).Label("Accept terms").Description("Required").OnChange((v, w2, _) => { terms = v; w2.Refresh(); }))
                    .Child(Kit.Switch("wifi", wifi).Label("Wi-Fi").OnChange((v, w2, _) => { wifi = v; w2.Refresh(); }))
                    // No visible label: the row's own text names them, so AriaLabel gives the toggle its accessible name.
                    .Child(Div().Flex().Gap(8).Child("Bluetooth").Child(Kit.Switch("bt", false).AriaLabel("Bluetooth")))
                    .Child(Kit.Checkbox("row-3", true).AriaLabel("Select row 3"))
                    .Child(Kit.Checkbox("named", false).Label("Visible").AriaLabel("Spoken")));
                var tree = H.Ax(cx);
                var save = Node(tree, AccessibilityRole.Button, "Save");
                Assert.True(save.Actions.HasFlag(AccessibilityActions.Click) && save.Actions.HasFlag(AccessibilityActions.Focus), $"save actions {save.Actions}");
                Assert.True(Has(tree, AccessibilityRole.Button, "Close panel") && !Has(tree, AccessibilityRole.Button, "×"), "AriaLabel replaces the glyph label");
                var archive = Node(tree, AccessibilityRole.Button, "Archive");
                Assert.True(archive.Disabled && !archive.Actions.HasFlag(AccessibilityActions.Click), "disabled button has no Click action");
                var box = Node(tree, AccessibilityRole.CheckBox, "Accept terms");
                Assert.Equal(AccessibilityToggled.False, box.Toggled);
                Assert.Equal("Required", box.Description);
                var sw = Node(tree, AccessibilityRole.Switch, "Wi-Fi");
                Assert.Equal(AccessibilityToggled.True, sw.Toggled);
                Assert.Equal(AccessibilityToggled.False, Node(tree, AccessibilityRole.Switch, "Bluetooth").Toggled);
                Assert.Equal(AccessibilityToggled.True, Node(tree, AccessibilityRole.CheckBox, "Select row 3").Toggled);
                Assert.True(Has(tree, AccessibilityRole.CheckBox, "Spoken") && !Has(tree, AccessibilityRole.CheckBox, "Visible"),
                    "AriaLabel takes precedence over the visible label");

                tree = Do(cx, save, AccessibilityAction.Click);
                Assert.Equal(1, saves);
                tree = Do(cx, box, AccessibilityAction.Click);
                Assert.True(terms, "Click toggled the app-owned checkbox value");
                Assert.Equal(AccessibilityToggled.True, Node(tree, AccessibilityRole.CheckBox, "Accept terms").Toggled);
                tree = Do(cx, sw, AccessibilityAction.Click);
                Assert.False(wifi, "Click toggled the switch");
                Assert.Equal(AccessibilityToggled.False, Node(tree, AccessibilityRole.Switch, "Wi-Fi").Toggled);
                Assert.False(cx.Update(app => cx.Window!.PerformAccessibilityAction(archive.Id, AccessibilityAction.Click, app)), "disabled button refuses Click");
                Assert.Equal(1, saves);

                tree = Do(cx, Node(tree, AccessibilityRole.Switch, "Wi-Fi"), AccessibilityAction.Focus);
                Assert.Equal("Wi-Fi", Focused(tree)?.Label, "Focus action focuses the switch");
            });

            t.Test("textfield: label, description/error and disabled on C's TextInput node itself (value, placeholder)", () =>
            {
                Entity<TextInput>? name = null, email = null;
                string? error = null;
                using var cx = H.Open((w, app) =>
                {
                    name ??= TextInput.New(app, "Ada", "Your name");
                    email ??= TextInput.New(app, "", "you@example.com");
                    return Div().Flex().FlexCol().Gap(8).P(10).W(300)
                        .Child(Kit.TextField(name).Label("Name").Description("Shown on your profile"))
                        .Child(Kit.TextField(email).Label("Email").Error(error).Disabled(error is not null));
                });
                var tree = H.Ax(cx);
                var input = Node(tree, AccessibilityRole.TextInput, "Name");
                Assert.Equal("Ada", input.Value);
                Assert.Equal("Shown on your profile", input.Description);
                Assert.False(Has(tree, AccessibilityRole.Group, "Name"), "no labelled wrapper group any more");
                Assert.Equal("Your name", input.Placeholder);
                tree = Do(cx, input, AccessibilityAction.Focus);
                Assert.Equal(input.Id, Focused(tree)?.Id, "Focus action focuses the input");
                cx.SimulateKeystrokes("secondary-a backspace G r a c e");   // cmd-a on macOS, ctrl-a on Windows/Linux
                tree = H.Ax(cx);
                Assert.True(tree.Nodes.Any(n => n.Role == AccessibilityRole.TextInput && n.Value == "Grace"), "value follows typing");

                error = "Enter a valid email address.";
                cx.Update(_ => cx.Window!.Refresh());
                tree = H.Ax(cx);
                var emailInput = Node(tree, AccessibilityRole.TextInput, "Email");
                Assert.True(emailInput.Disabled, "disabled field");
                Assert.Equal("Enter a valid email address.", emailInput.Description, "error replaces the description");
            });

            // R15-NOTES dogfood: a search box without a visible label had no accessible name; TextField cleared the input's own label.
            t.Test("textfield: AriaLabel names a field without a visible label and overrides Label", () =>
            {
                Entity<TextInput>? search = null, both = null;
                using var cx = H.Open((w, app) =>
                {
                    search ??= TextInput.New(app, "", "Search notes");
                    both ??= TextInput.New(app);
                    return Div().Flex().FlexCol().Gap(8).P(10).W(300)
                        .Child(Kit.TextField(search).AriaLabel("Search"))
                        .Child(Kit.TextField(both).Label("Name").AriaLabel("Full name"));
                });
                var tree = H.Ax(cx);
                var input = Node(tree, AccessibilityRole.TextInput, "Search");
                Assert.Equal("Search notes", input.Placeholder);
                Node(tree, AccessibilityRole.TextInput, "Full name");
            });

            t.Test("textarea: Label or AriaLabel, description and error name C's multi-line TextInput node; its value keeps line breaks", () =>
            {
                Entity<TextInput>? notes = null, bare = null;
                string? error = null;
                using var cx = H.Open((w, app) =>
                {
                    notes ??= TextInput.NewMultiLine(app, "line one\nline two", "Write here");
                    bare ??= TextInput.NewMultiLine(app);
                    return Div().Flex().FlexCol().Gap(8).P(10).W(300)
                        .Child(Kit.TextArea(notes).Label("Notes").Description("Saved with the order").Error(error))
                        .Child(Kit.TextArea(bare).Label("Hidden").AriaLabel("Comment"));
                });
                var tree = H.Ax(cx);
                var input = Node(tree, AccessibilityRole.TextInput, "Notes");
                Assert.Equal("line one\nline two", input.Value);
                Assert.Equal("Write here", input.Placeholder);
                Assert.Equal("Saved with the order", input.Description);
                Node(tree, AccessibilityRole.TextInput, "Comment");
                error = "Too short.";
                H.Refresh(cx);
                Assert.Equal("Too short.", Node(H.Ax(cx), AccessibilityRole.TextInput, "Notes").Description, "the error replaces the description");
            });

            t.Test("tabs: TabList / Tab (selected, position, disabled) / TabPanel; Click selects", () =>
            {
                string tab = "account";
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tabs("settings", tab).AriaLabel("Settings")
                    .Tab("account", "Account").Tab("password", "Password").Tab("billing", "Billing", disabled: true)
                    .OnChange((v, w2, _) => { tab = v; w2.Refresh(); })
                    .Content(v => Div().Child("Panel " + v))));
                var tree = H.Ax(cx);
                var list = Node(tree, AccessibilityRole.TabList, "Settings");
                var tabs = All(tree, AccessibilityRole.Tab);
                Assert.SequenceEqual(new[] { "Account", "Password", "Billing" }, tabs.Select(x => x.Label));
                Assert.True(tabs.All(x => x.Parent == list.Index && x.SizeOfSet == 3), "tabs are children of the tab list, set size 3");
                Assert.SequenceEqual(new[] { 1, 2, 3 }, tabs.Select(x => x.PositionInSet ?? 0));
                Assert.SequenceEqual(new bool?[] { true, false, false }, tabs.Select(x => x.Selected));
                Assert.True(tabs[2].Disabled && !tabs[2].Actions.HasFlag(AccessibilityActions.Click), "disabled tab");
                Assert.Equal("Account", All(tree, AccessibilityRole.TabPanel).Single().Label);

                tree = Do(cx, tabs[1], AccessibilityAction.Click);
                Assert.Equal("password", tab);
                Assert.SequenceEqual(new bool?[] { false, true, false }, All(tree, AccessibilityRole.Tab).Select(x => x.Selected));
                Assert.Equal("Password", All(tree, AccessibilityRole.TabPanel).Single().Label);
            });

            t.Test("dropdown-menu: trigger expanded, Menu/MenuItem with shortcuts and positions, highlight is the focused node, Click chooses", () =>
            {
                var chosen = new List<string>();
                using var cx = H.Open((w, app) =>
                {
                    app.BindKeys(new KeyBinding("cmd-shift-d", new Duplicate()));
                    return Div().P(10).Child(Kit.DropdownMenu("file", "File").Items(
                        Kit.MenuLabel("File"),
                        Kit.MenuItem("New file").Shortcut("cmd-n").OnSelect((_, _) => chosen.Add("new")),
                        Kit.MenuItem("Duplicate").Action(new Duplicate()),
                        Kit.MenuSeparator(),
                        Kit.MenuItem("Wrap lines").Checked(true).OnSelect((_, _) => chosen.Add("wrap")),
                        Kit.MenuItem("Delete").Disabled()));
                });
                var tree = H.Ax(cx);
                var trigger = Node(tree, AccessibilityRole.Button, "File");
                Assert.Equal(false, trigger.Expanded);
                Assert.False(tree.Nodes.Any(n => n.Role == AccessibilityRole.Menu), "no menu while closed");

                tree = Do(cx, trigger, AccessibilityAction.Click);
                Assert.Equal(true, Node(tree, AccessibilityRole.Button, "File").Expanded);
                var menu = Node(tree, AccessibilityRole.Menu, "File");
                var items = All(tree, AccessibilityRole.MenuItem);
                Assert.SequenceEqual(new[] { "New file", "Duplicate", "Wrap lines", "Delete" }, items.Select(i => i.Label));
                Assert.True(items.All(i => Under(tree, i, menu)), "items are inside the menu");
                Assert.SequenceEqual(new[] { 1, 2, 3, 4 }, items.Select(i => i.PositionInSet ?? 0));
                Assert.Equal("cmd-n", items[0].KeyShortcuts);
                Assert.True(items[1].KeyShortcuts is { } ks && ks.Contains("cmd") && ks.EndsWith("d"), $"shortcut from the action's binding: {items[1].KeyShortcuts}");
                Assert.Equal(AccessibilityToggled.True, items[2].Toggled);
                Assert.True(items[3].Disabled, "disabled item");
                Assert.Equal("New file", Focused(tree)?.Label, "accessibility press opens with the first item highlighted (active descendant)");

                cx.SimulateKeystrokes("down");
                tree = H.Ax(cx);
                Assert.Equal("Duplicate", Focused(tree)?.Label, "highlight follows arrow keys");

                tree = Do(cx, Node(tree, AccessibilityRole.MenuItem, "Wrap lines"), AccessibilityAction.Click);
                Assert.SequenceEqual(new[] { "wrap" }, chosen);
                Assert.False(tree.Nodes.Any(n => n.Role == AccessibilityRole.Menu), "menu closed after choosing");
                Assert.Equal(false, Node(tree, AccessibilityRole.Button, "File").Expanded);
                Assert.Equal("File", Focused(tree)?.Label, "focus returned to the trigger");
            });

            t.Test("context-menu: labelled area, ShowMenu action opens the menu", () =>
            {
                var chosen = new List<string>();
                using var cx = H.Open((w, app) => Div().P(20).Child(Kit.ContextMenu("ctx", Div().W(200).H(60).Child("Canvas")).AriaLabel("Canvas")
                    .Items(Kit.MenuItem("Back").OnSelect((_, _) => chosen.Add("back")), Kit.MenuItem("Reload").OnSelect((_, _) => chosen.Add("reload")))));
                var tree = H.Ax(cx);
                var area = Node(tree, AccessibilityRole.Group, "Canvas");
                Assert.True(area.Actions.HasFlag(AccessibilityActions.ShowMenu), $"ShowMenu offered: {area.Actions}");
                tree = Do(cx, area, AccessibilityAction.ShowMenu);
                var menu = Node(tree, AccessibilityRole.Menu, "Canvas");
                Assert.Equal(2, All(tree, AccessibilityRole.MenuItem).Count);
                Assert.Equal("Back", Focused(tree)?.Label);
                var overlay = H.Overlay(cx, "ctx").Bounds;
                Assert.True(overlay.Top >= area.Bounds.Center.Y - 1 && overlay.Left >= area.Bounds.Center.X - 1, $"menu opens at the area's center: {overlay} vs {area.Bounds}");
                tree = Do(cx, Node(tree, AccessibilityRole.MenuItem, "Reload"), AccessibilityAction.Click);
                Assert.SequenceEqual(new[] { "reload" }, chosen);
                Assert.False(tree.Nodes.Any(n => n.Role == AccessibilityRole.Menu));
            });

            t.Test("select: ComboBox (label, value, expanded) + List/ListItem (selected); Click chooses", () =>
            {
                string? plan = "pro";
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.Select("plan", plan).AriaLabel("Plan")
                    .Option("free", "Free").Option("pro", "Pro").Option("team", "Team").Option("ent", "Enterprise", disabled: true)
                    .OnChange((v, w2, _) => { plan = v; w2.Refresh(); })));
                var tree = H.Ax(cx);
                var combo = Node(tree, AccessibilityRole.ComboBox, "Plan");
                Assert.Equal("Pro", combo.Value);
                Assert.Equal(false, combo.Expanded);
                tree = Do(cx, combo, AccessibilityAction.Click);
                Assert.Equal(true, Node(tree, AccessibilityRole.ComboBox, "Plan").Expanded);
                var list = Node(tree, AccessibilityRole.List, "Plan");
                var options = All(tree, AccessibilityRole.ListItem);
                Assert.SequenceEqual(new[] { "Free", "Pro", "Team", "Enterprise" }, options.Select(o => o.Label));
                Assert.True(options.All(o => o.Parent == list.Index), "options are children of the list");
                Assert.SequenceEqual(new bool?[] { false, true, false, false }, options.Select(o => o.Selected));
                Assert.True(options[3].Disabled, "disabled option");
                Assert.Equal("Pro", Focused(tree)?.Label, "the selected option is highlighted on open");
                tree = Do(cx, options[2], AccessibilityAction.Click);
                Assert.Equal("team", plan);
                combo = Node(tree, AccessibilityRole.ComboBox, "Plan");
                Assert.Equal("Team", combo.Value);
                Assert.Equal(false, combo.Expanded);
                Assert.Equal("Plan", Focused(tree)?.Label, "focus back on the combo box");
            });

            t.Test("dialog: Dialog/AlertDialog with title and description; footer buttons inside; Click closes and focus returns", () =>
            {
                bool open = false, alert = false;
                using var cx = H.Open((w, app) => Div().P(10)
                    .Child(Kit.Button("Delete project").OnClick((_, w2, _) => { open = true; w2.Refresh(); }))
                    .Child(Kit.Dialog("confirm", open).Title("Delete project?").Description("This cannot be undone.").Alert(alert)
                        .Footer(Kit.Button("Cancel").Outline().OnClick((_, w2, _) => { open = false; w2.Refresh(); }), Kit.Button("Delete").Destructive())
                        .OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
                var tree = H.Ax(cx);
                Assert.False(tree.Nodes.Any(n => n.Role is AccessibilityRole.Dialog or AccessibilityRole.AlertDialog), "nothing while closed");
                tree = Do(cx, Node(tree, AccessibilityRole.Button, "Delete project"), AccessibilityAction.Click);
                var dialog = Node(tree, AccessibilityRole.Dialog, "Delete project?");
                Assert.Equal("This cannot be undone.", dialog.Description);
                var cancel = Node(tree, AccessibilityRole.Button, "Cancel");
                Assert.True(Under(tree, cancel, dialog) && Under(tree, Node(tree, AccessibilityRole.Button, "Delete"), dialog), "footer buttons are inside the dialog");
                Assert.True(Focused(tree) is { } f && Under(tree, f, dialog), "focus moved into the dialog");
                tree = Do(cx, cancel, AccessibilityAction.Click);
                Assert.False(open, "Click on Cancel reached the app");
                Assert.False(tree.Nodes.Any(n => n.Role == AccessibilityRole.Dialog), "dialog gone");
                Assert.Equal("Delete project", Focused(tree)?.Label, "focus restored to the opener");

                alert = true; open = true;
                cx.Update(_ => cx.Window!.Refresh());
                tree = H.Ax(cx);
                Assert.Equal("This cannot be undone.", Node(tree, AccessibilityRole.AlertDialog, "Delete project?").Description);
            });

            t.Test("popover-tooltip-toast: popover is a labelled Dialog, tooltip a Tooltip node, toasts are labelled groups (errors: AlertDialog)", () =>
            {
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(80).Flex().FlexRow().Gap(16)
                    .Child(Kit.Popover("filters", "Filters").Content(() => Div().Child(Kit.Checkbox("only-open", true).Label("Only open"))))
                    .Child(Kit.Tooltip("tip", Kit.Button("Save").AnchoredBy(a), "Save (⌘S)")));
                var tree = H.Ax(cx);
                var trigger = Node(tree, AccessibilityRole.Button, "Filters");
                Assert.Equal(false, trigger.Expanded);
                tree = Do(cx, trigger, AccessibilityAction.Click);
                var pop = Node(tree, AccessibilityRole.Dialog, "Filters");
                Assert.True(Under(tree, Node(tree, AccessibilityRole.CheckBox, "Only open"), pop), "popover content inside the popover node");
                Assert.Equal(true, Node(tree, AccessibilityRole.Button, "Filters").Expanded);
                cx.SimulateKeystrokes("escape");
                tree = H.Ax(cx);
                Assert.False(Has(tree, AccessibilityRole.Dialog, "Filters"), "escape closed the popover");

                cx.SimulateMouseMove(H.Center(a));
                cx.AdvanceClock(TimeSpan.FromMilliseconds(600));
                tree = H.Ax(cx);
                Assert.True(Has(tree, AccessibilityRole.Tooltip, "Save (⌘S)"), "tooltip node while shown: " + Dump(tree));
                cx.SimulateMouseMove(new Point(600, 400));
                tree = H.Ax(cx);
                Assert.False(tree.Nodes.Any(n => n.Role == AccessibilityRole.Tooltip), "tooltip node gone");

                cx.Update(app => app.ShowToast("Saved", "All changes stored.", duration: TimeSpan.Zero));
                cx.Update(app => app.ShowToast("Upload failed", "Disk full.", ToastVariant.Destructive, TimeSpan.Zero));
                tree = H.Ax(cx);
                var region = Node(tree, AccessibilityRole.Group, "Notifications");
                var saved = Node(tree, AccessibilityRole.Group, "Saved");
                var failed = Node(tree, AccessibilityRole.AlertDialog, "Upload failed");
                Assert.Equal("All changes stored.", saved.Description);
                Assert.Equal("Disk full.", failed.Description);
                Assert.True(Under(tree, saved, region) && Under(tree, failed, region), "toasts inside the notifications region");
                var dismiss = tree.Nodes.Where(n => n.Role == AccessibilityRole.Button && n.Label == "Dismiss notification").ToList();
                Assert.Equal(2, dismiss.Count, "each toast has a labelled dismiss button");
                tree = Do(cx, dismiss.Single(d => Under(tree, d, saved)), AccessibilityAction.Click);
                Assert.SequenceEqual(new[] { "Upload failed" }, cx.App.Toasts().Select(x => x.Title), "Click dismissed the toast");
                Assert.False(Has(tree, AccessibilityRole.Group, "Saved"));
            });

            t.Test("command-palette: Dialog with query TextInput and a List of commands; highlight is selected and the active descendant; Click runs", () =>
            {
                bool open = true; var ran = new List<string>();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.CommandPalette("palette", open)
                    .Commands(Kit.Command("Open file").Group("File").Shortcut("cmd-o").OnRun((_, _) => ran.Add("open")),
                              Kit.Command("Toggle dark theme").Group("View").OnRun((_, _) => ran.Add("dark")),
                              Kit.Command("Sort rows").Group("Data").OnRun((_, _) => ran.Add("sort")))
                    .OnOpenChange((v, w2, _) => { open = v; w2.Refresh(); })));
                var tree = H.Ax(cx);
                var dialog = Node(tree, AccessibilityRole.Dialog, "Command palette");
                var query = tree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput);
                Assert.True(Under(tree, query, dialog), "query field inside the palette");
                Assert.Equal("Search commands", query.Label);
                Assert.Equal("Open file", Focused(tree)?.Label, "focus is in the query field; the highlighted command is its active descendant");
                Assert.False(query.Focused, "the query node defers to the active descendant");
                var list = Node(tree, AccessibilityRole.List, "Commands");
                var rows = All(tree, AccessibilityRole.ListItem);
                Assert.SequenceEqual(new[] { "Open file", "Toggle dark theme", "Sort rows" }, rows.Select(r => r.Label));
                Assert.True(rows.All(r => r.Parent == list.Index && r.SizeOfSet == 3), "rows in the list");
                Assert.Equal("cmd-o", rows[0].KeyShortcuts);
                Assert.Equal("File", rows[0].Description, "group as description");
                Assert.SequenceEqual(new bool?[] { true, false, false }, rows.Select(r => r.Selected));
                cx.SimulateKeystrokes("down");
                tree = H.Ax(cx);
                Assert.SequenceEqual(new bool?[] { false, true, false }, All(tree, AccessibilityRole.ListItem).Select(r => r.Selected));
                Assert.Equal("Toggle dark theme", Focused(tree)?.Label, "active descendant follows Down");
                cx.SimulateInput("sort");
                tree = H.Ax(cx);
                Assert.SequenceEqual(new[] { "Sort rows" }, All(tree, AccessibilityRole.ListItem).Select(r => r.Label), "list follows the query");
                tree = Do(cx, Node(tree, AccessibilityRole.ListItem, "Sort rows"), AccessibilityAction.Click);
                Assert.SequenceEqual(new[] { "sort" }, ran);
                Assert.False(open, "palette closed");
                Assert.False(tree.Nodes.Any(n => n.Role == AccessibilityRole.Dialog));
            });

            t.Test("datagrid: Grid size counts all 100k rows, only visible Row/Cell nodes, cursor cell is the active descendant, Click selects", () =>
            {
                const int N = 100_000;
                var state = new DataGridState<int>();
                var a = new KitAnchor();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.DataGrid("people", state, new IndexRows(N)).AriaLabel("People")
                    .Column("Id", k => k.ToString()).Column("Name", k => "Row " + k).Column("Value", k => (k * 7 % 1000).ToString(), c => c.RightAligned())
                    .AnchoredBy(a)));
                var tree = H.Ax(cx);
                var grid = Node(tree, AccessibilityRole.Grid, "People");
                Assert.Equal(N + 1, grid.RowCount, "header row + every data row, virtualized ones included");
                Assert.Equal(3, grid.ColumnCount);
                var headers = All(tree, AccessibilityRole.ColumnHeader);
                Assert.SequenceEqual(new[] { "Id", "Name", "Value" }, headers.Select(h => h.Label));
                Assert.True(headers.All(h => h.RowIndex == 0 && Under(tree, h, grid)), "headers are row 0");
                int visible = state.ScrollHandle.VisibleRange.Count;
                var rowNodes = All(tree, AccessibilityRole.Row);
                Assert.Equal(visible + 1, rowNodes.Count, $"one Row node per visible row + header (visible {visible})");
                var cells = All(tree, AccessibilityRole.Cell);
                Assert.Equal(visible * 3, cells.Count);
                var c21 = cells.Single(c => c.RowIndex == 3 && c.ColumnIndex == 1);
                Assert.Equal("Row 2", c21.Label, "data row 2 is grid row 3");
                Assert.True(Under(tree, c21, rowNodes.Single(r => r.RowIndex == 3)), "cell inside its row");

                cx.SimulateClick(new Point(H.B(a).Left + 1 + 70, H.B(a).Top + 1 + 36 + 32 + 16));
                tree = H.Ax(cx);
                var focused = Focused(tree);
                Assert.True(focused is { Role: AccessibilityRole.Cell, RowIndex: 2, ColumnIndex: 0 }, $"cursor cell is the focused node, got {focused?.Role} {focused?.RowIndex},{focused?.ColumnIndex}");
                cx.SimulateKeystrokes("shift-down");
                tree = H.Ax(cx);
                Assert.SequenceEqual(new[] { 2, 3 }, All(tree, AccessibilityRole.Row).Where(r => r.Selected == true).Select(r => r.RowIndex ?? -1));
                Assert.Equal(2, All(tree, AccessibilityRole.Cell).Count(c => c.Selected == true));

                tree = Do(cx, All(tree, AccessibilityRole.Cell).Single(c => c.RowIndex == 6 && c.ColumnIndex == 2), AccessibilityAction.Click);
                Assert.Equal(new GridCell<int>(5, 2), state.Selection.Cursor!.Value, "Click moved the cursor to that cell");
                Assert.True(Focused(tree) is { RowIndex: 6, ColumnIndex: 2 }, "and it is the focused node");

                cx.SimulateScroll(H.Center(a), new Point(0, -3200));
                cx.RunUntilParked();
                tree = H.Ax(cx);
                int first = state.ScrollHandle.VisibleRange.Start;
                Assert.True(first > 50, $"scrolled to {first}");
                Assert.True(All(tree, AccessibilityRole.Row).Count <= state.ScrollHandle.VisibleRange.Count + 1, "still only visible rows");
                Assert.True(All(tree, AccessibilityRole.Row).Any(r => r.RowIndex == first + 1), "row indices follow the scroll position");
            });

            t.Test("tree: List/ListItem with level, expanded, position; Expand/Collapse/Click actions; selection is the focused node", () =>
            {
                var children = new Dictionary<string, string[]> { ["src"] = ["app.cs", "lib"], ["lib"] = ["a.cs"] };
                IReadOnlyList<string> Kids(string n) => children.TryGetValue(n, out var k) ? k : [];
                var state = new TreeState<string>();
                using var cx = H.Open((w, app) => Div().P(10).Child(Kit.Tree("files", state, ["src", "README.md"], Kids, n => n).AriaLabel("Files")));
                var tree = H.Ax(cx);
                var list = Node(tree, AccessibilityRole.List, "Files");
                var src = Node(tree, AccessibilityRole.ListItem, "src");
                Assert.True(src.Level == 1 && src.Expanded == false && src.PositionInSet == 1 && src.SizeOfSet == 2, $"src level {src.Level} expanded {src.Expanded} pos {src.PositionInSet}/{src.SizeOfSet}");
                Assert.True(src.Actions.HasFlag(AccessibilityActions.Expand) && src.Actions.HasFlag(AccessibilityActions.Click), $"src actions {src.Actions}");
                var readme = Node(tree, AccessibilityRole.ListItem, "README.md");
                Assert.True(readme.Expanded is null && !readme.Actions.HasFlag(AccessibilityActions.Expand), "leaf has no expanded state");
                Assert.True(Under(tree, readme, list));

                tree = Do(cx, src, AccessibilityAction.Expand);
                Assert.True(state.Expanded.Contains("src"), "Expand reached the tree state");
                Assert.Equal(true, Node(tree, AccessibilityRole.ListItem, "src").Expanded);
                var lib = Node(tree, AccessibilityRole.ListItem, "lib");
                Assert.True(lib.Level == 2 && lib.PositionInSet == 2 && lib.SizeOfSet == 2, $"lib level {lib.Level} pos {lib.PositionInSet}/{lib.SizeOfSet}");

                tree = Do(cx, Node(tree, AccessibilityRole.ListItem, "app.cs"), AccessibilityAction.Click);
                Assert.Equal("app.cs", state.Selected);
                Assert.Equal("app.cs", Focused(tree)?.Label, "the selected row is the focused node");
                Assert.Equal(true, Node(tree, AccessibilityRole.ListItem, "app.cs").Selected);
                cx.SimulateKeystrokes("down");
                tree = H.Ax(cx);
                Assert.Equal("lib", Focused(tree)?.Label, "focus follows keyboard selection");

                tree = Do(cx, Node(tree, AccessibilityRole.ListItem, "src"), AccessibilityAction.Collapse);
                Assert.False(state.Expanded.Contains("src"), "Collapse reached the tree state");
                Assert.False(Has(tree, AccessibilityRole.ListItem, "app.cs"), "children hidden");
            });
        });
    }
}
