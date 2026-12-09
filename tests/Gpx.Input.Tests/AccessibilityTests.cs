using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

static class AccessibilityTests
{
    public static void Register(TestRegistry t) => t.Group("a11y", t =>
    {
        t.Test("metadata/url controls and live survive recording without exporting secure values", () =>
        {
            string[] targets = ["a b", "view/form/child"];
            var (cx, _) = Harness.Open((_, _) =>
            {
                var field = Div().Id("input").Role(AccessibilityRole.TextInput)
                    .AriaValue("🔐x").AriaSecure().AriaControls(targets).AriaLive(AccessibilityLive.Assertive);
                return Div().Id("link").Role(AccessibilityRole.Link).AriaUrl("https://example.test/").Child(field);
            });
            var window = cx.Window!;
            window.AccessibilityActive = true;
            cx.RunUntilParked();
            var tree = window.AccessibilityTree;
            Assert.Equal("https://example.test/", tree.Nodes[0].Url);
            Assert.True(tree.Nodes[0].Live is null && tree.Nodes[0].Controls is null);
            var field = tree.Nodes[1];
            Assert.Equal(AccessibilityLive.Assertive, field.Live);
            Assert.True(field.IsSecure && field.Value is null);
            Assert.Equal(2, field.ValueLength);
            Assert.SequenceEqual(targets, field.Controls!);

            string[] copy = [.. targets];
            var equal = field with { Controls = copy };
            Assert.True(field == equal && field.GetHashCode() == equal.GetHashCode());
            AccessibilityTree With(AccessibilityNode node) => new([tree.Nodes[0], node], tree.Focused);
            Assert.True(tree.SameAs(With(equal)));
            copy[0] = targets[0] = "changed";
            Assert.Equal("a b", equal.Controls![0]);
            Assert.Equal("a b", field.Controls![0]);
            Assert.False(tree.SameAs(With(field with { Controls = ["view/form/child", "a b"] })));
            Assert.False(tree.SameAs(With(field with { Controls = targets })));
        });

        t.Test("tree/only id+role elements are nodes; parents, labels, values, toggles, bounds; changes raise TreeChanged", () =>
        {
            bool agreed = false; int saves = 0;
            Entity<TextInput>? name = null;
            var (cx, h) = Harness.Open((w, c) =>
            {
                name ??= TextInput.New(c, "Ada", "Your name");
                return Div().Id("form").Role(AccessibilityRole.Group).AriaLabel("Profile").Flex().FlexCol().Gap(4)
                    .Child(Div().Id("plain").Child("not a node: no role"))
                    .Child(Div().W(200).H(30).Child(name))
                    .Child(Kit.Checkbox("agree", agreed).Label("I agree").OnChange((v, _, _) => agreed = v))
                    .Child(Kit.Button("Save").Id("save").OnClick((_, _, _) => saves++))
                    .Child(Kit.Button("Disabled").Id("off").Disabled());
            });
            var w = cx.Window!;
            Assert.Equal(0, w.AccessibilityTree.Nodes.Count, "off by default");
            int changes = 0;
            w.AccessibilityTreeChanged += (_, _) => changes++;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var tree = w.AccessibilityTree;
            Assert.SequenceEqual(new[] { AccessibilityRole.Group, AccessibilityRole.TextInput, AccessibilityRole.CheckBox, AccessibilityRole.Button, AccessibilityRole.Button },
                tree.Nodes.Select(n => n.Role));
            var form = tree.Nodes[0];
            Assert.Equal("Profile", form.Label);
            Assert.True(tree.Nodes.Skip(1).All(n => n.Parent == form.Index), "children point at the group");
            var input = tree.Nodes[1];
            Assert.Equal("Ada", input.Value); Assert.Equal("Your name", input.Placeholder);
            Assert.True(input.Actions.HasFlag(AccessibilityActions.Focus));
            var box = tree.Find("view-1/form/agree")!;
            Assert.Equal(AccessibilityToggled.False, box.Toggled); Assert.Equal("I agree", box.Label);
            Assert.True(box.Bounds.Size.Width > 0 && box.Bounds.Size.Height > 0, "bounds in window px");
            var off = tree.Find("view-1/form/off")!;
            Assert.True(off.Disabled && !off.Actions.HasFlag(AccessibilityActions.Click), "disabled: no click action");
            Assert.Equal(1, changes);
            cx.Update(app => w.PerformAccessibilityAction("view-1/form/agree", AccessibilityAction.Click, app));
            cx.RunUntilParked();
            Assert.True(agreed, "AX press toggles the checkbox");
            Assert.Equal(AccessibilityToggled.True, w.AccessibilityTree.Find("view-1/form/agree")!.Toggled);
            Assert.Equal(2, changes, "tree change notified once");
            Assert.True(cx.Update(app => w.PerformAccessibilityAction("view-1/form/save", AccessibilityAction.Click, app)));
            Assert.Equal(1, saves);
            Assert.False(cx.Update(app => w.PerformAccessibilityAction("view-1/form/off", AccessibilityAction.Click, app)), "disabled button");
            Assert.False(cx.Update(app => w.PerformAccessibilityAction("view-1/nope", AccessibilityAction.Click, app)));
        });

        t.Test("tree/switching collection off empties the tree and raises TreeChanged once with the empty tree", () =>
        {
            var (cx, _) = Harness.Open((w, c) => Div().Id("form").Role(AccessibilityRole.Group).AriaLabel("Profile")
                .Child(Kit.Button("Save").Id("save")));
            var w = cx.Window!;
            var seen = new List<int>();
            w.AccessibilityTreeChanged += (_, tree) => seen.Add(tree.Nodes.Count);
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { 2 }, seen);
            w.AccessibilityActive = false;
            cx.RunUntilParked();
            Assert.Equal(0, w.AccessibilityTree.Nodes.Count, "tree emptied");
            Assert.SequenceEqual(new[] { 2, 0 }, seen, "bridges learn the tree is gone (they disconnect stale nodes)");
            w.Refresh();
            cx.RunUntilParked();
            Assert.SequenceEqual(new[] { 2, 0 }, seen, "no repeat while inactive");
        });

        t.Test("focus/focused node follows keyboard focus; AX Focus action focuses; active descendant inside a focused list", () =>
        {
            FocusHandle? list = null;
            int selected = 1;
            var (cx, h) = Harness.Open((w, c) =>
            {
                list ??= c.FocusHandle().TabStop(true);
                return Div().Id("root").Flex().FlexCol()
                    .Child(Kit.Button("A").Id("a"))
                    .Child(Div().Id("list").Role(AccessibilityRole.List).TrackFocus(list).AriaLabel("Fruits")
                        .Children(new[] { "apple", "pear", "plum" }.Select((f, i) => (IIntoElement)Div().Id(f).Role(AccessibilityRole.ListItem)
                            .AriaLabel(f).AriaPositionInSet(i + 1, 3).AriaSelected(i == selected).AriaActiveDescendant(i == selected).Child(f))));
            });
            var w = cx.Window!;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            Assert.Equal(-1, w.AccessibilityTree.Focused);
            cx.SimulateKeystrokes("tab");
            var tree = w.AccessibilityTree;
            Assert.Equal("view-1/root/a", tree.Nodes[tree.Focused].Id, "Tab focused the button");
            Assert.True(cx.Update(app => w.PerformAccessibilityAction("view-1/root/list", AccessibilityAction.Focus, app)));
            cx.RunUntilParked();
            tree = w.AccessibilityTree;
            Assert.Equal("view-1/root/list/pear", tree.Nodes[tree.Focused].Id, "active descendant reported while the list has focus");
            Assert.Equal(2, tree.Find("view-1/root/list/pear")!.PositionInSet);
        });

        t.Test("textinput/AccessibleLabel, AccessibleDescription and AccessibleDisabled land on the TextInput node; null clears (C2)", () =>
        {
            Entity<TextInput>? name = null, plain = null;
            var (cx, h) = Harness.Open((w, c) =>
            {
                if (name is null)
                {
                    name = TextInput.New(c, "Ada", "Your name");
                    name.Update(c, (t, _) => { t.AccessibleLabel = "Name"; t.AccessibleDescription = "Shown on your profile"; });
                }
                plain ??= TextInput.New(c, "", "Search");
                return Div().Id("form").Flex().FlexCol().W(200).Child(Div().H(30).Child(name)).Child(Div().H(30).Child(plain));
            });
            var w = cx.Window!;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var inputs = w.AccessibilityTree.Nodes.Where(n => n.Role == AccessibilityRole.TextInput).ToList();
            Assert.Equal(2, inputs.Count);
            Assert.Equal("Name", inputs[0].Label, "label from AccessibleLabel");
            Assert.Equal("Shown on your profile", inputs[0].Description);
            Assert.Equal("Ada", inputs[0].Value);
            Assert.False(inputs[0].Disabled);
            Assert.Equal(null, inputs[1].Label, "no label unless the owner sets one");
            Assert.Equal(null, inputs[1].Description);
            int changes = 0;
            w.AccessibilityTreeChanged += (_, _) => changes++;
            cx.Update(app => name!.Update(app, (t, c) => { t.AccessibleLabel = null; t.AccessibleDescription = "Required"; t.AccessibleDisabled = true; c.Notify(); }));
            cx.RunUntilParked();
            var n0 = w.AccessibilityTree.Nodes.First(n => n.Role == AccessibilityRole.TextInput);
            Assert.Equal(null, n0.Label, "null clears the label");
            Assert.Equal("Required", n0.Description);
            Assert.True(n0.Disabled, "AccessibleDisabled reports the field disabled");
            Assert.Equal(1, changes, "one tree change after Notify");
        });

        t.Test("focus/AriaActiveDescendantFor: the highlighted option of a sibling list is focused while the query field has focus (C2)", () =>
        {
            Entity<TextInput>? query = null;
            int highlight = 0; bool claim = true;
            var (cx, h) = Harness.Open((w, c) =>
            {
                query ??= TextInput.New(c, "", "Search");
                var owner = query.Read(c).FocusHandle;
                return Div().Id("root").Flex().FlexCol().W(240)
                    .Child(Kit.Button("Other").Id("other"))
                    .Child(Div().Id("combo").Role(AccessibilityRole.ComboBox).AriaLabel("Command").H(30).Child(query))
                    .Child(Div().Id("options").Role(AccessibilityRole.List).AriaLabel("Commands")
                        .Children(new[] { "open", "save", "quit" }.Select((f, i) => (IIntoElement)Div().Id(f).Role(AccessibilityRole.ListItem)
                            .AriaLabel(f).AriaSelected(i == highlight).AriaActiveDescendantFor(owner, claim && i == highlight).Child(f))));
            });
            var w = cx.Window!;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            Assert.Equal(-1, w.AccessibilityTree.Focused, "nothing focused: the claim does not count");
            cx.Update(app => query!.Read(app).FocusHandle.Focus(w));
            cx.RunUntilParked();
            var tree = w.AccessibilityTree;
            Assert.Equal("view-1/root/options/open", tree.Nodes[tree.Focused].Id, "highlighted option reported as focused while the query has focus");
            Assert.Equal(1, tree.Nodes.Count(n => n.Focused), "exactly one node has Focused");
            Assert.False(tree.Nodes.Single(n => n.Role == AccessibilityRole.TextInput).Focused, "the query node itself is not reported focused");
            cx.SimulateKeystrokes("a");   // typing still goes to the focused query field
            Assert.Equal("a", query!.Read(cx.App).Text);
            highlight = 2;
            cx.Update(_ => w.Refresh());
            cx.RunUntilParked();
            tree = w.AccessibilityTree;
            Assert.Equal("view-1/root/options/quit", tree.Nodes[tree.Focused].Id, "follows the highlight");
            claim = false;
            cx.Update(_ => w.Refresh());
            cx.RunUntilParked();
            tree = w.AccessibilityTree;
            Assert.Equal(AccessibilityRole.TextInput, tree.Nodes[tree.Focused].Role, "active: false clears the claim; the query node is focused again");
            claim = true;
            cx.Update(app => w.PerformAccessibilityAction("view-1/root/other", AccessibilityAction.Focus, app));
            cx.RunUntilParked();
            tree = w.AccessibilityTree;
            Assert.Equal("view-1/root/other", tree.Nodes[tree.Focused].Id, "focus elsewhere: the claim no longer counts");
        });

        t.Test("tree/a role on an element without an id is reported in AccessibilityWarnings once (C2, D-B-list-a11y)", () =>
        {
            var (cx, h) = Harness.Open((w, c) => Div().Child(Div().Role(AccessibilityRole.List).AriaLabel("Messages").Child("no id"))
                .Child(Div().Id("ok").Role(AccessibilityRole.Button).AriaLabel("Fine")));
            var w = cx.Window!;
            Assert.Equal(0, w.AccessibilityWarnings.Count, "nothing collected while accessibility is off");
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            cx.Update(_ => w.Refresh());
            cx.RunUntilParked();
            Assert.Equal(1, w.AccessibilityTree.Nodes.Count, "only the button with an id is a node");
            Assert.Equal(1, w.AccessibilityWarnings.Count, "one warning, not one per frame");
            Assert.True(w.AccessibilityWarnings[0].Contains("List node \"Messages\" dropped", StringComparison.Ordinal)
                && w.AccessibilityWarnings[0].Contains(".Id(", StringComparison.Ordinal), w.AccessibilityWarnings[0]);
        });

        t.Test("actions/custom actions (Increment/Decrement) on a slider", () =>
        {
            double value = 5;
            var (cx, h) = Harness.Open((w, c) => Div().Id("vol").Role(AccessibilityRole.Slider).AriaLabel("Volume")
                .AriaNumericValue(value, 0, 10, 1)
                .OnAccessibilityAction(AccessibilityAction.Increment, (_, _) => value++)
                .OnAccessibilityAction(AccessibilityAction.Decrement, (_, _) => value--));
            var w = cx.Window!;
            w.AccessibilityActive = true;
            cx.RunUntilParked();
            var n = w.AccessibilityTree.Find("view-1/vol")!;
            Assert.True(n.Actions.HasFlag(AccessibilityActions.Increment) && n.Actions.HasFlag(AccessibilityActions.Decrement));
            cx.Update(app => w.PerformAccessibilityAction("view-1/vol", AccessibilityAction.Increment, app));
            cx.RunUntilParked();
            Assert.Equal(6.0, w.AccessibilityTree.Find("view-1/vol")!.NumericValue);
        });
    });
}
