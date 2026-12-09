using Gpx.Components;

namespace Gpx.Testing.Tests;

static class LocatorTests
{
    internal static Div Field(Host h, string key, float x, float y) =>
        Ui.Div().Absolute().Left(Length.Px(x)).Top(Length.Px(y)).W(Length.Px(200)).H(Length.Px(24)).Child((Entity<TextInput>)h.State[key]);

    internal static void Input(Host h, Context<Host> c, string key, string label, string placeholder = "", string text = "")
    {
        var e = TextInput.New(c, text, placeholder);
        if (label.Length > 0) e.Read(c).AccessibleLabel = label;
        h.State[key] = e;
    }

    public static void Register(TestRegistry t) => t.Group("locator", t =>
    {
        t.Test("scoping, nth/first/last (negative from the end), filter by text, has, hasNot, visible", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(Ui.Div().Id("a").Role(AccessibilityRole.List).AriaLabel("Left").Absolute().Left(Length.Px(0)).Top(Length.Px(0)).W(Length.Px(150)).H(Length.Px(200))
                    .Child(Ui.Div().Id("x").Role(AccessibilityRole.ListItem).AriaLabel("One").H(Length.Px(20)))
                    .Child(Ui.Div().Id("y").Role(AccessibilityRole.ListItem).AriaLabel("Two").H(Length.Px(20))
                        .Child(Ui.Div().Id("badge").Role(AccessibilityRole.StaticText).AriaLabel("new").W(Length.Px(10)).H(Length.Px(10)))))
                .Child(Ui.Div().Id("b").Role(AccessibilityRole.List).AriaLabel("Right").Absolute().Left(Length.Px(200)).Top(Length.Px(0)).W(Length.Px(150)).H(Length.Px(200))
                    .Child(Ui.Div().Id("x").Role(AccessibilityRole.ListItem).AriaLabel("One").H(Length.Px(20)))
                    .Child(Ui.Div().Id("off").Role(AccessibilityRole.ListItem).AriaLabel("Offscreen").Absolute().Left(Length.Px(1000)).Top(Length.Px(0)).W(Length.Px(20)).H(Length.Px(20)))));
            var ui = r.Ui;
            var items = ui.GetByRole(AccessibilityRole.ListItem);
            Assert.Equal(4, items.Count());
            var right = ui.GetByRole(AccessibilityRole.List, "Right");
            Assert.Equal(2, right.GetByRole(AccessibilityRole.ListItem).Count(), "scoped to Right");
            Assert.Equal("Two", items.Nth(1).Element().Name);
            Assert.Equal("One", items.First().Element().Name);
            Assert.Equal("Offscreen", items.Last().Element().Name);
            Assert.Equal("One", items.Nth(-2).Element().Name);
            Assert.Equal(0, items.Nth(9).Count(), "out of range: no match");
            Assert.Equal(1, ui.GetByRole(AccessibilityRole.List).Filter(hasText: "Two").Count(), "hasText (descendant)");
            Assert.Equal("Left", ui.GetByRole(AccessibilityRole.List).Filter(has: ui.GetByRole(AccessibilityRole.StaticText, "new")).Element().Name);
            Assert.Equal("Right", ui.GetByRole(AccessibilityRole.List).Filter(hasNot: ui.GetByRole(AccessibilityRole.StaticText)).Element().Name);
            Assert.Equal(3, items.Filter(visible: true).Count(), "the offscreen item is not visible");
            Assert.False(right.GetByRole(AccessibilityRole.ListItem, "Offscreen").IsVisible());
            Assert.True(right.GetByRole(AccessibilityRole.ListItem, "One").Element().Path.StartsWith("List \"Right\" > ListItem \"One\"", StringComparison.Ordinal),
                right.GetByRole(AccessibilityRole.ListItem, "One").Element().Path);
            Assert.True(items.Filter(hasText: "One").Description.Contains("Filter(hasText: \"One\")", StringComparison.Ordinal), items.Filter(hasText: "One").Description);
        });

        t.Test("strict: duplicate names fail at once with every candidate (role, name, test id, bounds, visibility, enabled, path) and a suggestion", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(V.Button(h, "s1", "Save", 10, 10).AccessibilityId("save-top"))
                .Child(V.Button(h, "s2", "Save", 10, 50).AriaDisabled()));
            var ex = Assert.Throws<LocatorException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Save").Click());
            var m = ex.Message;
            foreach (var s in new[] { "resolved to 2 elements", "strict mode", "Button \"Save\" testId=\"save-top\"", "bounds=(10, 10, 80×24)", "bounds=(10, 50, 80×24)",
                         "visible", "disabled", "enabled", "path=Button \"Save\"", "/root/s1", "/root/s2", "Suggestion:", ".First()", "GetByTestId" })
                Assert.True(m.Contains(s, StringComparison.Ordinal), $"missing '{s}' in:\n{m}");
            Assert.Equal(0, r.H.Clicks, "nothing was clicked");
            Assert.Equal(0, r.Ui.RetryFrames, "a strict failure is immediate (no waiting)");
            r.Ui.GetByRole(AccessibilityRole.Button, "Save").First().Click();
            Assert.Equal(1, r.H.Clicks);
        });
    });
}
