namespace Gpx.Testing.Tests;

/// <summary>The wait, timeout and frame-boundary cases live in Gpx.Testing.Validation (ActionabilityChecks), which pins them to exact
/// frames. This file keeps the one case that suite does not assert: the message for a target that stays covered.</summary>
static class ActionabilityTests
{
    public static void Register(TestRegistry t) => t.Group("actionability", t =>
    {
        t.Test("stays occluded: timeout says 'receives pointer events' and names the element in front", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "under", "Under", 20, 20))
                .Child(Ui.Div().Id("overlay").Absolute().Left(Length.Px(0)).Top(Length.Px(0)).W(Length.Px(300)).H(Length.Px(100)).Occlude()),
                new UiTestOptions { TimeoutFrames = 4 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Under").Click());
            Assert.True(ex.Message.Contains("root/overlay\" at (0, 0, 300×100), in front of the target (occluded)", StringComparison.Ordinal) && ex.Message.Contains("Condition that never held: receives pointer events: at 60,32 the topmost element there is \"", StringComparison.Ordinal), ex.Message);
            Assert.Equal(0, r.H.Clicks);
            // force skips the checks (and so clicks the overlay, which here has no listener).
            r.Ui.GetByRole(AccessibilityRole.Button, "Under").Click(new ClickOptions { Force = true });
            Assert.Equal(0, r.H.Clicks);
        });
    });
}
