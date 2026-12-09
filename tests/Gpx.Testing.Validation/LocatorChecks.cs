using System.Text.RegularExpressions;

namespace Gpx.Testing.Validation;

static class LocatorChecks
{
    static readonly TimeSpan F16 = TimeSpan.FromMilliseconds(16);

    public static void Register(TestRegistry t) => t.Group("locator", t =>
    {
        t.Test("exact names are whole-string and case-sensitive; Contains ignores case; regex is unanchored and strict when ambiguous", () =>
        {
            using var b = Bench.Open("exact-regex", (p, w, c) => El.Root(p)
                .Child(El.Button(p, "s", "Save", 10, 10)).Child(El.Button(p, "sa", "Save as…", 100, 10)).Child(El.Button(p, "auto", "Autosave", 190, 10)));
            var ui = b.Ui;
            Assert.Equal(1, ui.GetByRole(AccessibilityRole.Button, "Save").Count());
            Assert.Equal(0, ui.GetByRole(AccessibilityRole.Button, "save").Count(), "exact is case-sensitive");
            Assert.Equal(0, ui.GetByRole(AccessibilityRole.Button, "Sav").Count(), "exact is whole string");
            Assert.Equal(3, ui.GetByRole(AccessibilityRole.Button, TextMatch.Contains("SAVE")).Count());
            Assert.Equal(2, ui.GetByRole(AccessibilityRole.Button, new Regex("Save")).Count(), "regex is unanchored and case-sensitive");
            Assert.Equal(1, ui.GetByRole(AccessibilityRole.Button, new Regex("^Save$")).Count());
            var ex = Assert.Throws<LocatorException>(() => ui.GetByRole(AccessibilityRole.Button, new Regex("Save")).Click());
            Has.All(ex.Message, "GetByRole(Button, /Save/) resolved to 2 elements", "Button \"Save\"", "Button \"Save as…\"");
            Assert.Equal(0, b.P.Count("click"), "nothing clicked");
            ui.GetByRole(AccessibilityRole.Button, new Regex("^Save$")).Click();
            Assert.Equal(1, b.P.Count("click s"));
        });

        t.Test("duplicate names in different scopes: unscoped is strict with distinct paths; scoping, Filter(has) and Nth resolve it", () =>
        {
            using var b = Bench.Open("dup-scopes", (p, w, c) => El.Root(p)
                .Child(El.Box("d1", 0, 0, 190, 100).Role(AccessibilityRole.Dialog).AriaLabel("Delete file")
                    .Child(El.Button(p, "ok", "OK", 10, 40)).Child(Ui.Div().Id("t").Role(AccessibilityRole.StaticText).AriaLabel("Really delete?").H(Length.Px(10))))
                .Child(El.Box("d2", 200, 0, 190, 100).Role(AccessibilityRole.Dialog).AriaLabel("Rename file")
                    .Child(El.Button(p, "ok", "OK", 10, 40))));
            var ui = b.Ui;
            var ex = Assert.Throws<LocatorException>(() => ui.GetByRole(AccessibilityRole.Button, "OK").Click());
            Has.All(ex.Message, "resolved to 2 elements", "path=Dialog \"Delete file\" > Button \"OK\"", "path=Dialog \"Rename file\" > Button \"OK\"",
                "/root/d1/ok", "/root/d2/ok", "bounds=(10, 40, 80×24)", "bounds=(210, 40, 80×24)");
            ui.GetByRole(AccessibilityRole.Dialog, "Rename file").GetByRole(AccessibilityRole.Button, "OK").Click();
            Assert.Equal(1, b.P.Count("click ok"));
            var del = ui.GetByRole(AccessibilityRole.Dialog).Filter(has: ui.GetByText("Really delete?", exact: true));
            Assert.Equal("Delete file", del.Element().Name);
            var delOk = del.GetByRole(AccessibilityRole.Button, "OK").Element().Id;
            Assert.True(delOk.EndsWith("/d1/ok", StringComparison.Ordinal), delOk);
            Assert.Equal(ui.GetByRole(AccessibilityRole.Button, "OK").Nth(-1).Element().Id, ui.GetByRole(AccessibilityRole.Button, "OK").Nth(1).Element().Id);
            Has.All(ui.GetByRole(AccessibilityRole.Dialog, "Rename file").GetByRole(AccessibilityRole.Button, "OK").Nth(0).Description,
                "GetByRole(Dialog, \"Rename file\") >> GetByRole(Button, \"OK\") >> Nth(0)");
        });

        t.Test("missing role: names the role as absent and prints the top of the tree; missing name lists near misses of that role", () =>
        {
            using var b = Bench.Open("missing", (p, w, c) => El.Root(p).Child(El.Button(p, "a", "Apply", 10, 10)).Child(El.Button(p, "c", "Cancel", 100, 10)),
                new UiTestOptions { TimeoutFrames = 2 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.CheckBox, "Remember me").Click());
            Has.All(ex.Message, "No element has role CheckBox", "The tree has", "Button \"Apply\"", "attached: no element matches");
            var ex2 = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "OK").Click());
            Has.All(ex2.Message, "Click on GetByRole(Button, \"OK\") timed out after 2 retry frames", "Elements with role Button (2)", "Button \"Apply\"", "Button \"Cancel\"",
                ".Id(...) and .Role(...)", ".AccessibilityId");
            // Reading an element (no waiting) reports the same absence at once.
            var ex3 = Assert.Throws<LocatorException>(() => b.Ui.GetByRole(AccessibilityRole.Slider).Element());
            Has.All(ex3.Message, "No element has role Slider", "The tree has");
        });

        t.Test("role-only duplicates: strict message counts every match and truncates past 12 candidates", () =>
        {
            using var b = Bench.Open("many", (p, w, c) =>
            {
                var r = El.Root(p);
                for (int i = 0; i < 15; i++) r.Child(El.Button(p, "b" + i, "Item " + i, 5 + (i % 4) * 95, 5 + (i / 4) * 30));
                return r;
            });
            var ex = Assert.Throws<LocatorException>(() => b.Ui.GetByRole(AccessibilityRole.Button).Click());
            Has.All(ex.Message, "resolved to 15 elements", "12) Button \"Item 11\"", "… 3 more");
            Has.None(ex.Message, "Button \"Item 12\"");
        });

        t.Test("stable test ids: GetByTestId keeps resolving while the accessible name changes every frame", () =>
        {
            using var b = Bench.Open("testid-stable", (p, w, c) => El.Root(p)
                .Child(El.Button(p, "counter", "Count " + p.Get("n", 0), 10, 10).AccessibilityId("counter-btn")), new UiTestOptions { TimeoutFrames = 5 });
            b.Every(F16, -1, p => p.S["n"] = p.Get("n", 0) + 1);
            b.Ui.GetByTestId("counter-btn").Click();
            Assert.Equal(1, b.P.Count("click counter"));
            b.Ui.Expect(b.Ui.GetByTestId("counter-btn")).ToHaveTestId("counter-btn");
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Count 0").Click());
            Has.All(ex.Message, "attached: no element matches", "Elements with role Button (1)", "testId=\"counter-btn\"");
        });

        t.Test("label, text (innermost, exact), placeholder and Where queries", () =>
        {
            using var b = Bench.Open("queries", (p, w, c) => El.Root(p).Child(El.Field(p, "email", 10, 10)).Child(El.Field(p, "anon", 10, 50))
                .Child(El.Box("g", 10, 100, 300, 60).Role(AccessibilityRole.Group).AriaLabel("Orders for Ada")
                    .Child(Ui.Div().Id("i").Role(AccessibilityRole.ListItem).AriaLabel("Ada").H(Length.Px(20)))),
                init: (p, w, c) => { El.Input(p, c, "email", "Email", "you@example.com"); El.Input(p, c, "anon", "", "Search orders"); });
            var ui = b.Ui;
            Assert.Equal(AccessibilityRole.TextInput, ui.GetByLabel("Email").Element().Role);
            Assert.Equal(0, ui.GetByLabel("email").Count(), "label exact is case-sensitive");
            Assert.Equal(1, ui.GetByLabel(new Regex("^E")).Count());
            Assert.Equal(1, ui.GetByPlaceholder("Search orders").Count());
            Assert.Equal(1, ui.GetByRole(AccessibilityRole.TextInput, "Search orders").Count(), "unlabeled field: placeholder is the accessible name");
            Assert.Equal("Ada", ui.GetByText("ada").Element().Name, "innermost only");
            Assert.Equal(1, ui.GetByText("Ada", exact: true).Count());
            Assert.Equal(1, ui.GetByText(new Regex("Ada")).Count(), "regex text keeps only the innermost match, not the group that contains it");
            Assert.Equal(2, ui.Where(n => n.Label?.Contains("Ada", StringComparison.Ordinal) == true, "label has Ada").Count());
        });

        t.Test("Nth out of range during an action waits and then reports the Nth step in the locator", () =>
        {
            using var b = Bench.Open("nth-range", (p, w, c) => El.Root(p).Child(El.Button(p, "a", "A", 10, 10)), new UiTestOptions { TimeoutFrames = 2 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button).Nth(3).Click());
            Has.All(ex.Message, "GetByRole(Button) >> Nth(3)", "attached: no element matches");
        });
    });
}
