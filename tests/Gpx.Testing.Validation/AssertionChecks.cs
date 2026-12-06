using System.Text.RegularExpressions;

namespace Gpx.Testing.Validation;

static class AssertionChecks
{
    public static void Register(TestRegistry t) => t.Group("assertions", t =>
    {
        t.Test("failure text: expected vs actual, the locator, the budget, the element and a tree excerpt with the target marked", () =>
        {
            using var b = Bench.Open("expect-text", (p, w, c) => El.Root(p).Child(El.Button(p, "go", "Go", 20, 20).AriaDisabled()), new UiTestOptions { TimeoutFrames = 3 });
            var ex = Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Go")).ToBeEnabled());
            Has.All(ex.Message, "Expect(GetByRole(Button, \"Go\")).ToBeEnabled() failed after 3 retry frames (48 ms virtual; budget 3 frames / 1000 ms)",
                "  expected: enabled", "  actual:   disabled", "  element:  Button \"Go\"", "Tree excerpt (last frame):", "→ Button \"Go\"");
        });

        t.Test("Not negation reads 'expected: not …'; strict assertions fail at once on duplicates; ToHaveCount is not strict", () =>
        {
            using var b = Bench.Open("expect-not", (p, w, c) => El.Root(p).Child(El.Button(p, "a", "Dup", 10, 10)).Child(El.Button(p, "b", "Dup", 10, 50)),
                new UiTestOptions { TimeoutFrames = 2 });
            var dup = b.Ui.GetByRole(AccessibilityRole.Button, "Dup");
            var ex = Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(dup.First()).Not.ToBeVisible());
            Has.All(ex.Message, ".Not.ToBeVisible() failed", "expected: not visible");
            int before = b.Ui.RetryFrames;
            var ex2 = Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(dup).ToBeVisible());
            Has.All(ex2.Message, "resolved to 2 elements");
            Assert.Equal(before, b.Ui.RetryFrames, "strict expectation failures do not wait");
            b.Ui.Expect(dup).ToHaveCount(2);
        });

        t.Test("expect-with-retry: ToHaveCount and ToHaveText converge on the virtual clock", () =>
        {
            using var b = Bench.Open("expect-retry", (p, w, c) =>
            {
                var r = El.Root(p);
                for (int i = 0; i < p.Get("n", 0); i++) r.Child(El.Button(p, "i" + i, "Row " + i, 10, 10 + i * 30));
                return r.Child(Ui.Div().Id("st").Role(AccessibilityRole.StaticText).AriaLabel("Loaded " + p.Get("n", 0)).Absolute().Left(Length.Px(200)).Top(Length.Px(10)).W(Length.Px(100)).H(Length.Px(20)));
            });
            b.Every(TimeSpan.FromMilliseconds(16), 4, p => p.S["n"] = p.Get("n", 0) + 1);
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, new Regex("^Row "))).ToHaveCount(4);
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.StaticText)).ToHaveText("Loaded 4");
            Assert.Equal(TimeSpan.FromMilliseconds(64), b.Ui.Driver.Now);
        });

        t.Test("ToHaveValue / ToBeFocused / ToHaveRole / ToHaveAccessibleName on a text field", () =>
        {
            using var b = Bench.Open("expect-field", (p, w, c) => El.Root(p).Child(El.Field(p, "n", 10, 10)), init: (p, w, c) => El.Input(p, c, "n", "Name", text: "Ada"));
            var n = b.Ui.GetByLabel("Name");
            b.Ui.Expect(n).ToHaveValue("Ada");
            b.Ui.Expect(n).ToHaveRole(AccessibilityRole.TextInput);
            b.Ui.Expect(n).ToHaveAccessibleName("Name");
            b.Ui.Expect(n).Not.ToBeFocused();
            n.Fill("Grace");
            b.Ui.Expect(n).ToBeFocused();
            var ex = Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(n).WithTimeoutFrames(1).ToHaveValue("Ada"));
            Has.All(ex.Message, "expected: value \"Ada\"", "actual:   value \"Grace\"");
        });
    });
}
