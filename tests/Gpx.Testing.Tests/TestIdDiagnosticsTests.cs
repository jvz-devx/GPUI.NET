namespace Gpx.Testing.Tests;

static class TestIdDiagnosticsTests
{
    public static void Register(TestRegistry tests)
    {
        tests.Test("test id diagnostics/missing test id points to matching element id", MissingTestId);
        tests.Test("test id diagnostics/focused element with only an element id suggests the fix", FocusedTestId);
    }

    static void MissingTestId()
    {
        using var rig = Rig.Open((host, _, _) => V.Root(host).Role(AccessibilityRole.Group).AriaLabel("Panel")
            .Child(V.Button(host, "save", "Save", 0, 0))
            .Child(Ui.Div().Id("status").Role(AccessibilityRole.StaticText).AriaLabel("Ready"))
            .Child(Ui.Div().Id("layout-only")),
            new UiTestOptions { TimeoutFrames = 1 });

        var save = rig.Ui.GetByTestId("save");
        AssertHint(Assert.Throws<ActionabilityTimeoutException>(() => save.Click()), "save");
        AssertHint(Assert.Throws<ExpectationFailedException>(() => rig.Ui.Expect(save).ToBeVisible()), "save");
        var status = rig.Ui.GetByRole(AccessibilityRole.Group, "Panel").GetByTestId("status").First();
        AssertHint(Assert.Throws<ExpectationFailedException>(() => rig.Ui.Expect(status).ToHaveText("Ready")), "status");
        AssertHint(Assert.Throws<ActionabilityTimeoutException>(() => status.WaitFor(LocatorState.Attached)), "status");

        var noRole = Assert.Throws<LocatorException>(() => rig.Ui.GetByTestId("layout-only").Element());
        AssertHint(noRole, "layout-only");
        Assert.True(noRole.Message.Contains("also has .Role(...)", StringComparison.Ordinal), noRole.Message);

        var unknown = Assert.Throws<LocatorException>(() => rig.Ui.GetByTestId("ave").Element());
        Assert.True(!unknown.Message.Contains(".Id(\"ave\")", StringComparison.Ordinal), unknown.Message);
    }

    static void FocusedTestId()
    {
        FocusHandle? addFocus = null;
        using var rig = Rig.Open((host, _, _) => V.Root(host)
            .Child(V.Button(host, "add", "Add", 0, 0).TrackFocus(addFocus!)),
            new UiTestOptions { TimeoutFrames = 1 }, init: (_, _, context) => addFocus = context.FocusHandle());

        rig.Ui.GetByRole(AccessibilityRole.Button, "Add").Focus();
        AssertHint(Assert.Throws<ExpectationFailedException>(() => rig.Ui.Expect(rig.Ui.Focused()).ToHaveTestId("add")), "add");
    }

    static void AssertHint(Exception failure, string id)
    {
        Assert.True(failure.Message.Contains($"currently has .Id(\"{id}\")", StringComparison.Ordinal), failure.Message);
        Assert.True(failure.Message.Contains($".AccessibilityId(\"{id}\")", StringComparison.Ordinal), failure.Message);
    }
}
