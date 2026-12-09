namespace Gpx.Testing.Tests;

static class ExpectDiagnosticsTests
{
    public static void Register(TestRegistry tests) => tests.Group("expect diagnostics", tests =>
    {
        tests.Test("timeout explains a missing accessibility ID in an empty tree and in an unrelated tree", () =>
        {
            foreach (bool emptyTree in new[] { true, false })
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
                string tree = emptyTree ? "empty tree" : "unrelated tree";
                Assert.True(error.Message.Contains("dropped: the element has no id", StringComparison.Ordinal), tree + ": " + error.Message);
                Assert.True(error.Message.Contains("both .Id(...) and .Role(...)", StringComparison.Ordinal), tree + ": " + error.Message);
            }
        });
    });
}
