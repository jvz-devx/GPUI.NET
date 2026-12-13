namespace Gpx.Testing.Tests;

static class LocatorTests
{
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

        // R15-NOTES dogfood: status text had to be repeated as .Role(StaticText).AriaLabel(text) before GetByText found it.
        t.Test("GetByText finds plain text in a div, inside a group too; a button's caption still resolves to the button", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(Ui.Div().Absolute().Left(Length.Px(0)).Top(Length.Px(0)).Child("Saved to notes.txt"))
                .Child(Ui.Div().Id("panel").Role(AccessibilityRole.Group).AriaLabel("Status").Absolute().Left(Length.Px(0)).Top(Length.Px(40))
                    .Child(Ui.Div().Child("3 of 10 notes")))
                .Child(V.Button(h, "save", "Save", 10, 80).Child("Save")));
            var ui = r.Ui;
            ui.Expect(ui.GetByText("Saved to notes.txt", exact: true)).ToBeVisible();
            ui.Expect(ui.GetByText("notes.txt")).ToHaveCount(1);
            ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "3 of 10 notes")).ToBeVisible();
            ui.Expect(ui.GetByRole(AccessibilityRole.Group, "Status").GetByText("3 of 10")).ToHaveCount(1);
            Assert.Equal(AccessibilityRole.Button, ui.GetByText("Save", exact: true).Element().Role, "the caption is not a second node");
        });

        t.Test("GetByLabel finds the field, not its visible label text next to it", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(Ui.Div().Absolute().Left(Length.Px(0)).Top(Length.Px(0)).Child("Dataset name"))
                .Child(Ui.Div().Id("name").Role(AccessibilityRole.TextInput).AriaLabel("Dataset name").AriaValue("Q3")
                    .Absolute().Left(Length.Px(0)).Top(Length.Px(30)).W(Length.Px(100)).H(Length.Px(20))));
            var ui = r.Ui;
            Assert.Equal(AccessibilityRole.TextInput, ui.GetByLabel("Dataset name").Element().Role);
            ui.Expect(ui.GetByRole(AccessibilityRole.StaticText, "Dataset name")).ToHaveCount(1);
        });

        t.Test("strict: duplicate names fail at once with every candidate (role, name, test id, bounds, visibility, enabled, path) and a suggestion", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(V.Button(h, "s1", "Save", 10, 10).AccessibilityId("save-top"))
                .Child(V.Button(h, "s2", "Save", 10, 50).AriaDisabled()));
            Failure.Reports<LocatorException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Save").Click(),
                "resolved to 2 elements", "strict mode", "Button \"Save\" testId=\"save-top\"", "bounds=(10, 10, 80×24)", "bounds=(10, 50, 80×24)",
                "visible", "disabled", "enabled", "path=Button \"Save\"", "/root/s1", "/root/s2", "Suggestion:", ".First()", "GetByTestId");
            Assert.Equal(0, r.H.Clicks, "nothing was clicked");
            Assert.Equal(0, r.Ui.RetryFrames, "a strict failure is immediate (no waiting)");
            r.Ui.GetByRole(AccessibilityRole.Button, "Save").First().Click();
            Assert.Equal(1, r.H.Clicks);
        });
    });
}
