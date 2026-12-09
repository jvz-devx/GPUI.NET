using System.Text.RegularExpressions;

namespace Gpx.Testing.Tests;

static class ExpectTests
{
    public static void Register(TestRegistry t) => t.Group("expect", t =>
    {
        t.Test("ToBeAttached and Not.ToBeAttached reject duplicate matches without retrying", () =>
        {
            using var rig = Rig.Open((host, win, cx) => V.Root(host).Child(V.Button(host, "one", "Same", 10, 10)).Child(V.Button(host, "two", "Same", 110, 10)));
            var ui = rig.Ui;
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Missing")).Not.ToBeAttached();
            var matching = ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Same"));
            int before = ui.RetryFrames;
            foreach (var assertion in new[] { matching, matching.Not })
            {
                var error = Assert.Throws<ExpectationFailedException>(assertion.ToBeAttached);
                Assert.True(error.Message.Contains("resolved to 2 elements", StringComparison.Ordinal), error.Message);
            }
            Assert.Equal(before, ui.RetryFrames);
        });

        t.Test("retries on the virtual clock until the value arrives", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "name", 10, 10)),
                init: (h, w, c) => LocatorTests.Input(h, c, "name", "Status"));
            var input = (Entity<Gpx.Components.TextInput>)r.H.State["name"];
            r.Cx.App.Spawn(async app =>
            {
                await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(300));
                input.Update(app, (ti, c) => { ti.SetText("ready", c); return true; });
            });
            r.Ui.Expect(r.Ui.GetByLabel("Status")).ToHaveValue("ready");
            Assert.True(r.Ui.Driver.Now >= TimeSpan.FromMilliseconds(300));
            r.Ui.Expect(r.Ui.GetByLabel("Status")).ToHaveValue(new Regex("^rea"));
            r.Ui.Expect(r.Ui.GetByLabel("Status")).ToHaveRole(AccessibilityRole.TextInput);
            r.Ui.Expect(r.Ui.GetByLabel("Status")).ToHaveAccessibleName("Status");
        });

        t.Test("failure: expected vs actual, the locator, the budget, the element and a tree excerpt", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "go", "Go", 10, 10).AriaDisabled()).Child(V.Button(h, "x", "Other", 100, 10)),
                new UiTestOptions { TimeoutFrames = 4 });
            var go = r.Ui.GetByRole(AccessibilityRole.Button, "Go");
            var ex = Assert.Throws<ExpectationFailedException>(() => r.Ui.Expect(go).ToBeEnabled());
            var m = ex.Message;
            foreach (var s in new[] { "Expect(GetByRole(Button, \"Go\")).ToBeEnabled() failed after 4 retry frames (64 ms virtual; budget 4 frames / 1000 ms)", "expected: enabled", "actual:   disabled",
                         "element:  Button \"Go\"", "Tree excerpt (last frame):", "→ Button \"Go\"" })
                Assert.True(m.Contains(s, StringComparison.Ordinal), $"missing '{s}' in:\n{m}");
            r.Ui.Expect(go).ToBeDisabled();
            r.Ui.Expect(go).ToHaveText("Go");
            var ex2 = Assert.Throws<ExpectationFailedException>(() => r.Ui.Expect(go).ToHaveText("Stop"));
            Assert.True(ex2.Message.Contains("expected: text \"Stop\"", StringComparison.Ordinal) && ex2.Message.Contains("actual:   text \"Go\"", StringComparison.Ordinal), ex2.Message);
        });

        t.Test("count, hidden, not visible (and its failure text), attached, strict duplicates fail at once", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "a", "Same", 10, 10)).Child(V.Button(h, "b", "Same", 100, 10)).Child(V.Button(h, "far", "Far", 900, 10)),
                new UiTestOptions { TimeoutFrames = 3 });
            var ui = r.Ui;
            ui.Expect(ui.GetByRole(AccessibilityRole.Button)).ToHaveCount(3);
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Far")).ToBeHidden();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Far")).Not.ToBeVisible();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Gone")).ToBeHidden();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Far")).ToBeAttached();
            var negated = Assert.Throws<ExpectationFailedException>(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Same").First()).Not.ToBeVisible());
            Assert.True(negated.Message.Contains(".Not.ToBeVisible() failed", StringComparison.Ordinal) && negated.Message.Contains("expected: not visible", StringComparison.Ordinal), negated.Message);
            int before = ui.RetryFrames;
            var ex = Assert.Throws<ExpectationFailedException>(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Same")).ToBeVisible());
            Assert.True(ex.Message.Contains("resolved to 2 elements", StringComparison.Ordinal), ex.Message);
            Assert.Equal(before, ui.RetryFrames, "a strict violation fails at once, without retrying");
            var ex2 = Assert.Throws<ExpectationFailedException>(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button)).ToHaveCount(2));
            Assert.True(ex2.Message.Contains("expected: 2 matches", StringComparison.Ordinal) && ex2.Message.Contains("actual:   3 matches", StringComparison.Ordinal), ex2.Message);
        });
    });
}
