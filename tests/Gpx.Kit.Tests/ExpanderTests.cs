using Gpx;
using Gpx.ComponentKit;
using Gpx.ComponentKit.Base;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.ComponentKit.Tests;

static class ExpanderTests
{
    static AccessibilityTree Ax(TestAppContext cx)
    {
        cx.Window!.AccessibilityActive = true;
        cx.RunUntilParked();
        return cx.Window!.AccessibilityTree;
    }

    static AccessibilityNode Header(AccessibilityTree t, string title) =>
        t.Nodes.Single(n => n.Role == AccessibilityRole.Button && n.Label == title);

    static bool HasContent(AccessibilityTree t, string title) =>
        t.Nodes.Any(n => n.Role == AccessibilityRole.Group && n.Label == title);

    static Point HeaderPoint(KitAnchor a) => new(H.B(a).Left + 40, H.B(a).Top + 14);

    static bool Act(TestAppContext cx, string title, AccessibilityAction action)
    {
        var id = Header(Ax(cx), title).Id;
        bool handled = cx.Update(app => cx.Window!.PerformAccessibilityAction(id, action, app));
        cx.RunUntilParked();
        return handled;
    }

    public static void Register(TestRegistry t)
    {
        t.Group("expander", t =>
        {
            t.Test("header toggles with click, Enter and Space; content is built only while open; one tab stop", () =>
            {
                int built = 0;
                var log = new List<bool>();
                var a = new KitAnchor();
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Expander("adv", "Advanced").Description("Rarely needed")
                        .Content(() => { built++; return Div().Child("Body"); })
                        .OnOpenChange((v, _, _) => log.Add(v)).AnchoredBy(a))
                    .Child(Kit.Button("After")));
                Assert.Equal(0, built, "a closed section does not build its content");
                Assert.Equal(2, cx.Window!.TabOrder.Count, "the header and the button");
                Assert.False(HasContent(Ax(cx), "Advanced"));
                float closedHeight = H.B(a).Height;

                cx.SimulateClick(HeaderPoint(a));
                Assert.True(built > 0, "opening builds the content");
                Assert.True(HasContent(Ax(cx), "Advanced"), "the content group shows");
                Assert.True(H.B(a).Height > closedHeight, "the section grows to show the content");

                var tree = Ax(cx);
                Assert.Equal("Advanced", tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null, "the click focuses the header");
                cx.SimulateKeystrokes("enter");
                Assert.False(HasContent(Ax(cx), "Advanced"), "Enter closes it");
                int builtWhenClosed = built;
                cx.Update(_ => cx.Window!.Refresh());
                cx.RunUntilParked();
                Assert.Equal(builtWhenClosed, built, "a re-render while closed does not build the content");
                cx.SimulateKeystrokes("space");
                Assert.True(HasContent(Ax(cx), "Advanced"), "Space opens it");
                Assert.SequenceEqual(new[] { true, false, true }, log, "the handler hears every change");
            });

            t.Test("controlled: the header only reports; DefaultOpen starts open; disabled is no tab stop and ignores input", () =>
            {
                bool open = false;
                var log = new List<bool>();
                var a = new KitAnchor();
                var b = new KitAnchor();
                var d = new KitAnchor();
                bool disabledOpen = true;
                var cx = H.Open((w, app) => Div().P(10).Flex().FlexCol().Gap(8)
                    .Child(Kit.Expander("c", "Controlled").Open(open).DefaultOpen().Content(() => Div().Child("C"))
                        .OnOpenChange((v, _, _) => log.Add(v)).AnchoredBy(a))
                    .Child(Kit.Expander("u", "Uncontrolled").DefaultOpen().Content(() => Div().Child("U")).AnchoredBy(b))
                    .Child(Kit.Expander("d", "Off").Disabled().Open(disabledOpen).Content(() => Div().Child("D"))
                        .OnOpenChange((v, _, _) => disabledOpen = v).AnchoredBy(d)));
                var tree = Ax(cx);
                Assert.False(HasContent(tree, "Controlled"), "Open(false) wins over DefaultOpen");
                Assert.True(HasContent(tree, "Uncontrolled"), "DefaultOpen starts an uncontrolled section open");
                Assert.True(HasContent(tree, "Off"), "a disabled section still shows open content");

                cx.SimulateClick(HeaderPoint(a));
                Assert.SequenceEqual(new[] { true }, log, "the click asks to open");
                Assert.False(HasContent(Ax(cx), "Controlled"), "a controlled section waits for the app");
                open = true;
                cx.Update(_ => cx.Window!.Refresh());
                Assert.True(HasContent(Ax(cx), "Controlled"), "the app opens it");

                Assert.Equal(2, cx.Window!.TabOrder.Count, "the disabled header is no tab stop");
                cx.SimulateClick(HeaderPoint(d));
                Assert.True(disabledOpen, "a click on a disabled header does nothing");
                var off = Header(Ax(cx), "Off");
                Assert.True(off.Disabled, "the header is disabled");
                Assert.False(off.Actions.HasFlag(AccessibilityActions.Collapse) || off.Actions.HasFlag(AccessibilityActions.Click),
                    "a disabled header offers no actions");
            });

            t.Test("a11y: Button with label, description and expanded; content Group only while open; Expand, Collapse and Click", () =>
            {
                var cx = H.Open((w, app) => Div().P(10)
                    .Child(Kit.Expander("net", "Network").Description("Proxy and DNS").Content(() => Kit.Button("Inside"))));
                var tree = Ax(cx);
                var header = Header(tree, "Network");
                Assert.Equal(false, header.Expanded, "closed");
                Assert.Equal("Proxy and DNS", header.Description);
                Assert.True(header.Actions.HasFlag(AccessibilityActions.Expand) && header.Actions.HasFlag(AccessibilityActions.Click));

                Assert.True(Act(cx, "Network", AccessibilityAction.Expand), "Expand handled");
                tree = Ax(cx);
                Assert.Equal(true, Header(tree, "Network").Expanded, "Expand opens");
                var group = tree.Nodes.Single(n => n.Role == AccessibilityRole.Group && n.Label == "Network");
                Assert.True(tree.Nodes.Any(n => n.Label == "Inside" && n.Parent == group.Index), "the content sits in the group");
                Act(cx, "Network", AccessibilityAction.Expand);
                Assert.Equal(true, Header(Ax(cx), "Network").Expanded, "Expand on an open section keeps it open");

                Act(cx, "Network", AccessibilityAction.Collapse);
                Assert.Equal(false, Header(Ax(cx), "Network").Expanded, "Collapse closes");
                Act(cx, "Network", AccessibilityAction.Collapse);
                Assert.Equal(false, Header(Ax(cx), "Network").Expanded, "Collapse on a closed section keeps it closed");

                Act(cx, "Network", AccessibilityAction.Click);
                tree = Ax(cx);
                Assert.Equal(true, Header(tree, "Network").Expanded, "Click toggles");
                Assert.Equal("Network", tree.Focused >= 0 ? tree.Nodes[tree.Focused].Label : null, "an accessibility press focuses the header");
            });

            t.Test("regress/expander: content shows exactly when open, and Expand and Collapse never invert the state", () =>
            {
                Prop.ForAll(g =>
                {
                    bool controlled = g.Bool();
                    bool start = g.Bool();
                    var ops = g.List(1, 14, g2 => g2.Pick("click", "enter", "space", "expand", "collapse", "press"));
                    return (controlled, start, ops);
                }, input =>
                {
                    var (controlled, start, ops) = input;
                    bool appOpen = start;
                    var a = new KitAnchor();
                    var cx = H.Open((w, app) =>
                    {
                        var x = Kit.Expander("x", "Section").Content(() => Div().Child("Body"));
                        if (controlled) x.Open(appOpen).OnOpenChange((v, w2, _) => { appOpen = v; w2.Refresh(); });
                        else x.DefaultOpen(start);
                        return Div().P(10).Child(x.AnchoredBy(a));
                    });
                    bool model = start;
                    cx.SimulateKeystrokes("tab");
                    foreach (var op in ops)
                    {
                        switch (op)
                        {
                            case "click": cx.SimulateClick(HeaderPoint(a)); model = !model; break;
                            case "enter": cx.SimulateKeystrokes("enter"); model = !model; break;
                            case "space": cx.SimulateKeystrokes("space"); model = !model; break;
                            case "expand": Act(cx, "Section", AccessibilityAction.Expand); model = true; break;
                            case "collapse": Act(cx, "Section", AccessibilityAction.Collapse); model = false; break;
                            case "press": Act(cx, "Section", AccessibilityAction.Click); model = !model; break;
                        }
                        var tree = Ax(cx);
                        bool? expanded = Header(tree, "Section").Expanded;
                        Assert.Equal(model, expanded == true, $"after {op} the header says expanded={expanded}, expected {model}");
                        Assert.Equal(model, HasContent(tree, "Section"), $"after {op} the content shows only while open");
                        if (controlled) Assert.Equal(model, appOpen, $"after {op} the app holds {appOpen}");
                    }
                }, cases: 50);
            });
        });
    }
}
