namespace Gpx.Testing.Tests;

static class ActionabilityTests
{
    static readonly TimeSpan Ms16 = TimeSpan.FromMilliseconds(16);

    public static void Register(TestRegistry t) => t.Group("actionability", t =>
    {
        t.Test("appears late: Click waits on the virtual clock until the element is attached, then clicks once", () =>
        {
            using var r = Rig.Open((h, w, c) => h.Get("shown", false) ? V.Root(h).Child(V.Button(h, "late", "Late", 20, 20)) : V.Root(h));
            r.After(TimeSpan.FromMilliseconds(200), h => h.State["shown"] = true);
            var t0 = r.Ui.Driver.Now;
            r.Ui.GetByRole(AccessibilityRole.Button, "Late").Click();
            Assert.Equal(1, r.H.Clicks);
            Assert.True(r.Ui.Driver.Now - t0 >= TimeSpan.FromMilliseconds(200), $"virtual time passed: {(r.Ui.Driver.Now - t0).TotalMilliseconds} ms");
            Assert.True(r.Ui.RetryFrames >= 12, $"retry frames {r.Ui.RetryFrames}");
        });

        t.Test("appears too late: timeout names the attached condition and the frame + virtual-time budget", () =>
        {
            using var r = Rig.Open((h, w, c) => h.Get("shown", false) ? V.Root(h).Child(V.Button(h, "late", "Late", 20, 20)) : V.Root(h),
                new UiTestOptions { TimeoutFrames = 1000, Timeout = TimeSpan.FromMilliseconds(100) });
            r.After(TimeSpan.FromMilliseconds(500), h => h.State["shown"] = true);
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Late").Click());
            Assert.True(ex.Message.Contains("Condition that never held: attached: no element matches", StringComparison.Ordinal), ex.Message);
            Assert.True(ex.Message.Contains("ms virtual; budget 1000 frames / 100 ms", StringComparison.Ordinal), ex.Message);
            Assert.Equal(0, r.H.Clicks);
        });

        t.Test("moves: Click waits until the bounds are the same on two consecutive frames, then hits the final position", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "mover", "Mover", h.Get("x", 0f), 20)));
            r.Every(Ms16, 6, h => h.State["x"] = h.Get("x", 0f) + 30f);
            r.Ui.GetByRole(AccessibilityRole.Button, "Mover").Click();
            Assert.Equal(1, r.H.Clicks);
            Assert.Equal(180f, r.Ui.GetByRole(AccessibilityRole.Button, "Mover").Element().Bounds.Left, "clicked after it stopped at x=180");
            Assert.True(r.Ui.RetryFrames >= 6, $"retry frames {r.Ui.RetryFrames}");
        });

        t.Test("never stops moving: timeout says 'stable' with the last two bounds", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "mover", "Mover", h.Get("x", 0f) % 200, 20)),
                new UiTestOptions { TimeoutFrames = 10 });
            r.Every(Ms16, -1, h => h.State["x"] = h.Get("x", 0f) + 7f);
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Mover").Click());
            Assert.True(ex.Message.Contains("Condition that never held: stable: bounds changed between frames from (", StringComparison.Ordinal), ex.Message);
            Assert.True(ex.Message.Contains("Tree excerpt (last frame):", StringComparison.Ordinal) && ex.Message.Contains("→ Button \"Mover\"", StringComparison.Ordinal), ex.Message);
            Assert.Equal(0, r.H.Clicks);
        });

        t.Test("disabled then enabled: Click waits for enabled", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "go", "Go", 20, 20).AriaDisabled(h.Get("disabled", true))));
            r.After(TimeSpan.FromMilliseconds(100), h => h.State["disabled"] = false);
            r.Ui.GetByRole(AccessibilityRole.Button, "Go").Click();
            Assert.Equal(1, r.H.Clicks);
            Assert.True(r.Ui.Driver.Now >= TimeSpan.FromMilliseconds(100));
        });

        t.Test("stays disabled: timeout says 'enabled' and shows the disabled element", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "go", "Go", 20, 20).AriaDisabled()), new UiTestOptions { TimeoutFrames = 5 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Go").Click());
            Assert.True(ex.Message.Contains("Condition that never held: enabled", StringComparison.Ordinal) && ex.Message.Contains("disabled id=", StringComparison.Ordinal) && ex.Message.Contains("/root/go", StringComparison.Ordinal), ex.Message);
            Assert.Equal(0, r.H.Clicks);
        });

        t.Test("occluded then uncovered: Click waits until the hit test reaches the element", () =>
        {
            using var r = Rig.Open((h, w, c) =>
            {
                var root = V.Root(h).Child(V.Button(h, "under", "Under", 20, 20));
                if (h.Get("overlay", true))
                    root.Child(Ui.Div().Id("overlay").Absolute().Left(Length.Px(0)).Top(Length.Px(0)).W(Length.Px(300)).H(Length.Px(100)).Occlude()
                        .OnClick((_, _, _) => h.Log.Add("overlay clicked")));
                return root;
            });
            r.After(TimeSpan.FromMilliseconds(120), h => h.State["overlay"] = false);
            r.Ui.GetByRole(AccessibilityRole.Button, "Under").Click();
            Assert.Equal(1, r.H.Clicks);
            Assert.False(r.H.Log.Contains("overlay clicked"), string.Join(",", r.H.Log));
        });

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

        t.Test("hidden (outside the viewport): timeout says 'visible'", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(V.Button(h, "far", "Far", 900, 20)), new UiTestOptions { TimeoutFrames = 3 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Far").Click());
            Assert.True(ex.Message.Contains("Condition that never held: visible", StringComparison.Ordinal) && ex.Message.Contains("hidden", StringComparison.Ordinal), ex.Message);
        });

        t.Test("no wall clock: a 1 s virtual timeout costs well under a second of real time", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h), new UiTestOptions { TimeoutFrames = 100_000, Timeout = TimeSpan.FromSeconds(1) });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Throws<ActionabilityTimeoutException>(() => r.Ui.GetByRole(AccessibilityRole.Button, "Nope").Click());
            Assert.True(r.Ui.Driver.Now >= TimeSpan.FromSeconds(1), $"virtual {r.Ui.Driver.Now}");
            Assert.True(r.Ui.RetryFrames >= 62 && r.Ui.RetryFrames <= 64, $"1000 ms / 16 ms steps: {r.Ui.RetryFrames} frames");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"wall {sw.Elapsed.TotalMilliseconds} ms");
        });
    });
}
