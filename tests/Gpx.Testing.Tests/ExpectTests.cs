using System.Text.RegularExpressions;

namespace Gpx.Testing.Tests;

static class Failure
{
    internal static void Reports<T>(Action action, params string[] expected) where T : Exception
    {
        string message = Assert.Throws<T>(action).Message;
        foreach (var part in expected)
            Assert.True(message.Contains(part, StringComparison.Ordinal), $"missing '{part}' in:\n{message}");
    }
}

static class ExpectTests
{
    public static void Register(TestRegistry t) => t.Group("expect", t =>
    {
        t.Test("retries on the virtual clock until the value arrives", () =>
        {
            using var r = Rig.OpenField("name", "Status");
            var input = (Entity<Gpx.Components.TextInput>)r.H.State["name"];
            r.Cx.App.Spawn(async app =>
            {
                await app.BackgroundExecutor.Timer(TimeSpan.FromMilliseconds(300));
#pragma warning disable GPX4003 // a released input is a test bug, so the throw should surface
                input.Update(app, (ti, c) => { ti.SetText("ready", c); return true; });
#pragma warning restore GPX4003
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
            Failure.Reports<ExpectationFailedException>(() => r.Ui.Expect(go).ToBeEnabled(),
                "Expect(GetByRole(Button, \"Go\")).ToBeEnabled() failed after 4 retry frames (64 ms virtual; budget 4 frames / 1000 ms)", "expected: enabled", "actual:   disabled",
                "element:  Button \"Go\"", "Tree excerpt (last frame):", "→ Button \"Go\"");
            r.Ui.Expect(go).ToBeDisabled();
            r.Ui.Expect(go).ToHaveText("Go");
            Failure.Reports<ExpectationFailedException>(() => r.Ui.Expect(go).ToHaveText("Stop"), "expected: text \"Stop\"", "actual:   text \"Go\"");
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
            Failure.Reports<ExpectationFailedException>(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Same").First()).Not.ToBeVisible(),
                ".Not.ToBeVisible() failed", "expected: not visible");
            int before = ui.RetryFrames;
            Failure.Reports<ExpectationFailedException>(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Same")).ToBeVisible(),
                "resolved to 2 elements");
            Assert.Equal(before, ui.RetryFrames, "a strict violation fails at once, without retrying");
            Failure.Reports<ExpectationFailedException>(() => ui.Expect(ui.GetByRole(AccessibilityRole.Button)).ToHaveCount(2),
                "expected: 2 matches", "actual:   3 matches");
        });
    });
}
