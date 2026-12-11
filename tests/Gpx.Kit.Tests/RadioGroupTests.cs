using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class RadioGroupTests
{
    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static AccessibilityNode Node(AccessibilityTree t, AccessibilityRole role, string label) =>
        t.Nodes.Single(n => n.Role == role && n.Label == label);

    static string? FocusedLabel(TestAppContext cx) { var t = Ax(cx); return t.Focused >= 0 ? t.Nodes[t.Focused].Label : null; }

    public static void Register(TestRegistry t)
    {
        t.Group("radio", t =>
        {
            t.Test("click checks; Tab lands on the checked radio; arrows move and check, wrap and skip disabled; Space checks", () =>
            {
                string? plan = "pro";
                var log = new List<string>();
                var free = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Button("Before"))
                    .Child(Kit.RadioGroup("plan", plan).AriaLabel("Plan")
                        .Option("free", "Free").Option("pro", "Pro").Option("team", "Team", disabled: true).Option("ent", "Enterprise")
                        .OnChange((v, w2, _) => { log.Add(v); plan = v; w2.Refresh(); }).AnchoredBy(free)));
                Assert.Equal(2, cx.Window!.TabOrder.Count, "the button and one stop for the whole group");
                cx.SimulateKeystrokes("tab tab");
                Assert.Equal("Pro", FocusedLabel(cx), "Tab enters on the checked radio");
                cx.SimulateKeystrokes("down");
                Assert.Equal("ent", plan, "Down skips the disabled option and checks the next one");
                cx.SimulateKeystrokes("right");
                Assert.Equal("free", plan, "arrows wrap from the last to the first");
                cx.SimulateKeystrokes("up");
                Assert.Equal("ent", plan, "Up wraps from the first to the last");
                cx.SimulateKeystrokes("left");
                Assert.Equal("pro", plan);
                Assert.SequenceEqual(new[] { "ent", "free", "ent", "pro" }, log);

                plan = null;
                cx.Update(_ => cx.Window!.Refresh());
                cx.RunUntilParked();
                cx.Update(_ => cx.Window!.Blur());
                cx.SimulateKeystrokes("tab tab");
                Assert.Equal("Free", FocusedLabel(cx), "with nothing checked, Tab enters on the first enabled radio");
                Assert.Null(plan, "focusing a radio does not check it");
                cx.SimulateKeystrokes("space");
                Assert.Equal("free", plan, "Space checks the focused radio");
                cx.SimulateKeystrokes("space");
                Assert.Equal(5, log.Count, "Space on the checked radio calls nothing");

                cx.SimulateClick(new Point(H.B(free).Left + 6, H.B(free).Bottom - 6));
                Assert.Equal("ent", plan, "a click on the last radio checks it");
            });

            t.Test("disabled group is no tab stop and ignores clicks and keys", () =>
            {
                string? v = "a";
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.RadioGroup("g", v).Disabled().Option("a", "A").Option("b", "B")
                    .OnChange((x, w2, _) => { v = x; w2.Refresh(); }).AnchoredBy(a)));
                Assert.Equal(0, cx.Window!.TabOrder.Count);
                cx.SimulateClick(new Point(H.B(a).Left + 6, H.B(a).Bottom - 6));
                Assert.Equal("a", v);
                var tree = Ax(cx);
                Assert.True(Node(tree, AccessibilityRole.RadioButton, "B").Disabled, "radios of a disabled group are disabled");
                Assert.True(tree.Nodes.Single(n => n.Role == AccessibilityRole.Group).Disabled, "the group is disabled");
            });

            t.Test("a11y: Group with RadioButton nodes (checked, position, description, disabled); Click checks and focuses", () =>
            {
                string? size = "m";
                var cx = H.Open((w, app) => Div().P(10).Child(Kit.RadioGroup("size", size).AriaLabel("Size").Horizontal()
                    .Option("s", "Small", "Fits one").Option("m", "Medium").Option("l", "Large", disabled: true)
                    .OnChange((v, w2, _) => { size = v; w2.Refresh(); })));
                var tree = Ax(cx);
                var group = Node(tree, AccessibilityRole.Group, "Size");
                var small = Node(tree, AccessibilityRole.RadioButton, "Small");
                var medium = Node(tree, AccessibilityRole.RadioButton, "Medium");
                var large = Node(tree, AccessibilityRole.RadioButton, "Large");
                Assert.True(new[] { small, medium, large }.All(n => n.Parent == group.Index), "radios are children of the group");
                Assert.Equal(AccessibilityToggled.False, small.Toggled);
                Assert.Equal(AccessibilityToggled.True, medium.Toggled);
                Assert.Equal("Fits one", small.Description);
                Assert.Equal(1, small.PositionInSet); Assert.Equal(3, small.SizeOfSet); Assert.Equal(3, large.PositionInSet);
                Assert.True(large.Disabled && !large.Actions.HasFlag(AccessibilityActions.Click), "disabled radio has no Click action");
                Assert.True(cx.Update(app => cx.Window!.PerformAccessibilityAction(small.Id, AccessibilityAction.Click, app)), "Click handled");
                cx.RunUntilParked();
                Assert.Equal("s", size, "Click checks the radio");
                tree = Ax(cx);
                Assert.Equal(AccessibilityToggled.True, Node(tree, AccessibilityRole.RadioButton, "Small").Toggled);
                Assert.Equal("Small", tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null, "an accessibility press focuses the radio");
            });

            t.Test("regress/radio: arrow keys only ever check enabled options, and every enabled option is reachable", () =>
            {
                Prop.ForAll(g =>
                {
                    int n = g.Int(1, 6);
                    var disabled = Enumerable.Range(0, n).Select(_ => g.Chance(0.35)).ToArray();
                    int start = g.Int(-1, n - 1);
                    var keys = g.List(1, 12, g2 => g2.Pick("down", "up", "left", "right", "home", "end"));
                    return (disabled, start, keys);
                }, input =>
                {
                    var (disabled, start, keys) = input;
                    int n = disabled.Length;
                    string? value = start >= 0 && !disabled[start] ? "o" + start : null;
                    var cx = H.Open((w, app) =>
                    {
                        var g = Kit.RadioGroup("p", value).OnChange((v, w2, _) => { value = v; w2.Refresh(); });
                        for (int i = 0; i < n; i++) g.Option("o" + i, "Option " + i, disabled: disabled[i]);
                        return Div().P(10).Child(g);
                    });
                    var enabled = Enumerable.Range(0, n).Where(i => !disabled[i]).Select(i => "o" + i).ToHashSet();
                    Assert.Equal(enabled.Count > 0 ? 1 : 0, cx.Window!.TabOrder.Count, "one tab stop while an option is enabled");
                    if (enabled.Count == 0) return;
                    cx.SimulateKeystrokes("tab");
                    var seen = new HashSet<string>();
                    foreach (var k in keys)
                    {
                        cx.SimulateKeystrokes(k);
                        if (value is not null) { Assert.True(enabled.Contains(value), $"{k} checked {value}, which is disabled"); seen.Add(value); }
                    }
                    for (int i = 0; i < n; i++) { cx.SimulateKeystrokes("down"); seen.Add(value!); }
                    Assert.True(enabled.SetEquals(seen) || enabled.Count == 1, $"Down cycles through every enabled option: saw {string.Join(",", seen)}");
                }, cases: 60);
            });
        });
    }
}
