namespace Gpx.Testing.Tests;

static class ExpectDiagnosticsTests
{
    public static void Register(TestRegistry tests) => tests.Group("expect diagnostics", tests =>
    {
        foreach (bool emptyTree in new[] { true, false })
        {
            tests.Test($"timeout explains a missing accessibility ID in an {(emptyTree ? "empty" : "unrelated")} tree", () =>
            {
                using var rig = Rig.Open((host, _, _) =>
                {
                    var root = V.Root(host).Child(Ui.Div().Role(AccessibilityRole.Button).AriaLabel("Save"));
                    if (!emptyTree)
                        root.Child(Ui.Div().Id("status").Role(AccessibilityRole.StaticText).AriaLabel("Ready"));
                    return root;
                });
                var ui = rig.Ui;
                var error = Assert.Throws<ExpectationFailedException>(() =>
                    ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Save")).WithTimeoutFrames(3).ToBeVisible());
                Assert.True(error.Message.Contains("dropped: the element has no id", StringComparison.Ordinal), error.Message);
                Assert.True(error.Message.Contains("both .Id(...) and .Role(...)", StringComparison.Ordinal), error.Message);
            });
        }
    });
}
