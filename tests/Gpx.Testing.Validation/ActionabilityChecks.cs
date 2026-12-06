namespace Gpx.Testing.Validation;

/// <summary>Adversarial actionability: exact frame/virtual-time boundaries, movers, late enable, occluders, detach between
/// locate and act. Default budget: 60 frames / 1000 ms virtual, 16 ms per retry frame. An attempt at retry frame k runs at
/// t0 + 16k ms; the session throws after evaluating frame 60 (960 ms) because frames run out before 1000 ms.</summary>
static class ActionabilityChecks
{
    static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    static readonly TimeSpan F16 = TimeSpan.FromMilliseconds(16);

    static Bench Late(string test, double appearMs, UiTestOptions? o = null)
    {
        var b = Bench.Open(test, (p, w, c) => p.Get("shown", false) ? El.Root(p).Child(El.Button(p, "late", "Late", 20, 20)) : El.Root(p), o);
        b.At(Ms(appearMs), p => p.S["shown"] = true);
        return b;
    }

    public static void Register(TestRegistry t) => t.Group("actionability", t =>
    {
        t.Test("boundary: Click succeeds when the element appears at 944 ms (attached at frame 59, stable at frame 60)", () =>
        {
            using var b = Late("late-944", 944);
            b.Ui.GetByRole(AccessibilityRole.Button, "Late").Click();
            Assert.Equal(1, b.P.Count("click late"));
            Assert.Equal(60, b.Ui.RetryFrames, "retry frames used");
        });

        t.Test("boundary: Click fails when the element appears at 945 ms, and names 'stable' (attached only on the last frame)", () =>
        {
            using var b = Late("late-945", 945);
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Late").Click());
            Has.All(ex.Message, "timed out after 60 retry frames (960 ms virtual; budget 60 frames / 1000 ms)",
                "Condition that never held: stable: waiting for a second frame with the same bounds", "last observed: Button \"Late\"");
            Assert.Equal(0, b.P.Count("click"));
        });

        t.Test("boundary: Expect(...).ToBeVisible passes at 960 ms and fails at 961 ms (no stability needed)", () =>
        {
            using (var b = Late("vis-960", 960)) b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Late")).ToBeVisible();
            using (var b = Late("vis-961", 961))
            {
                var ex = Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Late")).ToBeVisible());
                Has.All(ex.Message, "Expect(GetByRole(Button, \"Late\")).ToBeVisible() failed after 60 retry frames (960 ms virtual",
                    "expected: visible", "actual:   no element matches (detached)");
            }
        });

        // Corrected by lane T2 (was: "…checked after the attempt, so it can overshoot by up to one FrameStep", which asserted the 112 ms
        // overshoot). Root decision on TV-T-timeout-overshoot: a wait may run 0 frames past its limit, so the last step is clamped and
        // the last attempt lands exactly on Timeout. Reason recorded in coord/issues/T2-root-tv-test-corrections.md.
        t.Test("boundary: the virtual-time budget is exact: the last attempt lands on Timeout, never past it", () =>
        {
            // Timeout 100 ms, frames effectively unlimited: attempts at 0,16,…,96 (elapsed < 100: retry), then a 4 ms step to 100 (last).
            var o = new UiTestOptions { TimeoutFrames = 10_000, Timeout = Ms(100) };
            using (var b = Late("vt-100", 100, o)) b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Late")).ToBeVisible();
            using (var b = Late("vt-101", 101, o))
            {
                var ex = Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Late")).ToBeVisible());
                Has.All(ex.Message, "after 7 retry frames (100 ms virtual; budget 10000 frames / 100 ms)");
            }
            using (var b = Late("vt-112", 112, o))
                Assert.Throws<ExpectationFailedException>(() => b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Late")).ToBeVisible());
        });

        t.Test("TimeoutFrames = 0 is rejected; TimeoutFrames = 1 gives exactly one retry", () =>
        {
            var cx = Gpx.Headless.TestAppContext.New(new Size(100, 100));
            try
            {
                cx.AddWindowView<Probe>((w, c) => new Probe());
                Assert.Throws<ArgumentOutOfRangeException>(() => UiSession.Headless(cx, null, new UiTestOptions { TimeoutFrames = 0 }));
            }
            finally { cx.Dispose(); }
            using var b = Late("tf-1", 16, new UiTestOptions { TimeoutFrames = 1 });
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Late")).ToBeVisible();
            Assert.Equal(1, b.Ui.RetryFrames);
        });

        t.Test("moves every frame forever: 'stable' with both bounds; a mover that stops is clicked at its final position", () =>
        {
            using (var b = Bench.Open("mover-forever", (p, w, c) => El.Root(p).Child(El.Button(p, "m", "Mover", p.Get("x", 0f) % 250, 20)), new UiTestOptions { TimeoutFrames = 8 }))
            {
                b.Every(F16, -1, p => p.S["x"] = p.Get("x", 0f) + 3f);
                var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Mover").Click());
                Has.All(ex.Message, "Condition that never held: stable: bounds changed between frames from (21, 20, 80×24) to (24, 20, 80×24)",
                    "Checks for Click: attached (exactly one match), visible, enabled, stable");
                Assert.Equal(0, b.P.Count("click"));
            }
            using (var b = Bench.Open("mover-stops", (p, w, c) => El.Root(p).Child(El.Button(p, "m", "Mover", p.Get("x", 0f), 20))))
            {
                b.Every(F16, 10, p => p.S["x"] = p.Get("x", 0f) + 20f);
                b.Ui.GetByRole(AccessibilityRole.Button, "Mover").Click();
                Assert.Equal(1, b.P.Count("click m"));
                Assert.Equal(200f, b.Ui.GetByRole(AccessibilityRole.Button, "Mover").Element().Bounds.Left);
            }
        });

        t.Test("enabled after N frames: waits exactly until enabled; a budget below N reports 'enabled' with the disabled element", () =>
        {
            Bench Mk(string n, UiTestOptions? o = null)
            {
                var b = Bench.Open(n, (p, w, c) => El.Root(p).Child(El.Button(p, "go", "Go", 20, 20).AriaDisabled(p.Get("ticks", 0) < 5)), o);
                b.Every(F16, 5, p => p.S["ticks"] = p.Get("ticks", 0) + 1);
                return b;
            }
            using (var b = Mk("enable-5"))
            {
                b.Ui.GetByRole(AccessibilityRole.Button, "Go").Click();
                Assert.Equal(1, b.P.Count("click go"));
                Assert.Equal(TimeSpan.FromMilliseconds(80), b.Ui.Driver.Now, "clicked on the first enabled frame (5 x 16 ms)");
            }
            using (var b = Mk("enable-late", new UiTestOptions { TimeoutFrames = 4 }))
            {
                var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Go").Click());
                Has.All(ex.Message, "Condition that never held: enabled: the element (or an ancestor) is marked disabled", "disabled id=");
            }
        });

        t.Test("disabled ancestor: a button inside a disabled group is not actionable", () =>
        {
            using var b = Bench.Open("disabled-ancestor", (p, w, c) => El.Root(p).Child(El.Box("grp", 0, 0, 300, 100).Role(AccessibilityRole.Group).AriaLabel("Form").AriaDisabled()
                .Child(El.Button(p, "go", "Go", 20, 20))), new UiTestOptions { TimeoutFrames = 2 });
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Go").Click());
            Has.All(ex.Message, "enabled: the element (or an ancestor) is marked disabled");
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "Go")).ToBeDisabled();
        });

        t.Test("clipped by an overflow-hidden container and zero-size elements are not visible", () =>
        {
            using var b = Bench.Open("clipped", (p, w, c) => El.Root(p)
                .Child(El.Box("clip", 0, 0, 200, 40).Role(AccessibilityRole.Group).AriaLabel("Clip").OverflowHidden()
                    .Child(El.Button(p, "inside", "Inside", 10, 5)).Child(El.Button(p, "below", "Below", 10, 80)))
                .Child(El.Button(p, "zero", "Zero", 250, 10, 0, 0)), new UiTestOptions { TimeoutFrames = 2 });
            var ui = b.Ui;
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Inside")).ToBeVisible();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Below")).ToBeHidden();
            ui.Expect(ui.GetByRole(AccessibilityRole.Button, "Zero")).ToBeHidden();
            var ex = Assert.Throws<ActionabilityTimeoutException>(() => ui.GetByRole(AccessibilityRole.Button, "Below").Click());
            Has.All(ex.Message, "Condition that never held: visible");
            Assert.Equal(0, b.P.Count("click"));
        });

        t.Test("occluded by a blocking overlay with an id: waits, then names the overlay; uncovered later: clicks the target", () =>
        {
            using var b = Bench.Open("occluded-id", (p, w, c) =>
            {
                var r = El.Root(p).Child(El.Button(p, "under", "Under", 20, 20));
                if (p.Get("cover", true)) r.Child(El.Box("veil", 0, 0, 300, 80).Occlude().OnClick((_, win, _) => p.Events.Add("click veil")));
                return r;
            });
            b.At(Ms(200), p => p.S["cover"] = false);
            b.Ui.GetByRole(AccessibilityRole.Button, "Under").Click();
            Assert.Equal(1, b.P.Count("click under"));
            Assert.Equal(0, b.P.Count("click veil"));
            Assert.True(b.Ui.Driver.Now >= Ms(200), "waited for the overlay to go");
        });

        t.Test("FINDING occluded by an anonymous blocking overlay inside the target's bounds: Click must not silently miss", () =>
        {
            using var b = Bench.Open("occluded-anon", (p, w, c) => El.Root(p)
                .Child(El.Button(p, "under", "Under", 20, 20))
                .Child(Ui.Div().Absolute().Left(Length.Px(50)).Top(Length.Px(22)).W(Length.Px(20)).H(Length.Px(20)).Occlude()),
                new UiTestOptions { TimeoutFrames = 3 });
            bool threw = false;
            try { b.Ui.GetByRole(AccessibilityRole.Button, "Under").Click(); } catch (ActionabilityTimeoutException e) { threw = true; Console.WriteLine("note occluded-anon: threw: " + e.Message.Split('\n')[1]); }
            if (!threw) Console.WriteLine("note occluded-anon: no throw, target clicks=" + b.P.Count("click under"));
            Assert.True(threw || b.P.Count("click under") == 1,
                $"Click returned without an error but the target got no click (overlay ate it); clicks={b.P.Count("click under")}");
        });

        t.Test("FINDING non-blocking overlay with an id over the target: Gpx delivers the click to the target, so Click must succeed", () =>
        {
            using var b = Bench.Open("glass", (p, w, c) => El.Root(p)
                .Child(El.Button(p, "under", "Under", 20, 20))
                .Child(El.Box("glass", 0, 0, 300, 80).OnHover((on, win, _) => { })), new UiTestOptions { TimeoutFrames = 3 });
            // Control: a forced click at the center reaches the target through the non-blocking hitbox.
            b.Ui.GetByRole(AccessibilityRole.Button, "Under").Click(new ClickOptions { Force = true });
            Assert.Equal(1, b.P.Count("click under"), "control: the click passes through a non-blocking hitbox");
            try { b.Ui.GetByRole(AccessibilityRole.Button, "Under").Click(); }
            catch (ActionabilityTimeoutException e) { Assert.Fail("false 'occluded' for a click Gpx would deliver: " + e.Message.Split('\n')[1]); }
            Assert.Equal(2, b.P.Count("click under"));
        });

        t.Test("FINDING detached between locate and act (element removes itself on hover): Click must fail or retry, not silently miss", () =>
        {
            using var b = Bench.Open("detach-on-hover", (p, w, c) => p.Get("gone", false) ? El.Root(p)
                : El.Root(p).Child(El.Button(p, "shy", "Shy", 20, 20).OnHover((on, win, _) => { if (on) { p.S["gone"] = true; win.Refresh(); } })),
                new UiTestOptions { TimeoutFrames = 3 });
            bool threw = false; string msg = "";
            try { b.Ui.GetByRole(AccessibilityRole.Button, "Shy").Click(); } catch (GpxTestingException e) { threw = true; msg = e.Message; }
            Assert.True(b.P.Get("gone", false), "precondition: hovering removed the element");
            Assert.True(threw, "Click returned normally although its target was detached before the press; clicks=" + b.P.Count("click"));
            Has.All(msg, "attached");
        });

        t.Test("duplicates appearing while waiting fail at once (strict), not at the timeout", () =>
        {
            using var b = Bench.Open("dup-late", (p, w, c) =>
            {
                var r = El.Root(p);
                if (p.Get("n", 0) >= 1) r.Child(El.Button(p, "x1", "X", 10, 10));
                if (p.Get("n", 0) >= 1) r.Child(El.Button(p, "x2", "X", 10, 50));
                return r;
            });
            b.At(Ms(48), p => p.S["n"] = 1);
            var ex = Assert.Throws<LocatorException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "X").Click());
            Has.All(ex.Message, "resolved to 2 elements");
            Assert.Equal(3, b.Ui.RetryFrames, "failed on the first frame that had both");
        });

        t.Test("no wall-clock waiting: a 30 s virtual timeout runs in well under a second of real time", () =>
        {
            using var b = Bench.Open("wall", (p, w, c) => El.Root(p), new UiTestOptions { TimeoutFrames = 100_000, Timeout = TimeSpan.FromSeconds(30), FrameStep = Ms(100) });
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Throws<ActionabilityTimeoutException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Never").Click());
            Assert.True(b.Ui.Driver.Now >= TimeSpan.FromSeconds(30), "virtual " + b.Ui.Driver.Now);
            Assert.Equal(300, b.Ui.RetryFrames);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"wall {sw.Elapsed.TotalMilliseconds:F0} ms");
        });
    });
}
