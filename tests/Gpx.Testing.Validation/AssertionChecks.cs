using System.Text.RegularExpressions;

namespace Gpx.Testing.Validation;

static class AssertionChecks
{
    public static void Register(TestRegistry t) => t.Group("assertions", t =>
    {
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
    });
}
