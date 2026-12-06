using Gpx.Components;

namespace Gpx.Testing.Validation;

static class ActionChecks
{
    static Div FocusButton(Probe p, Context<Probe> c, string id, string label, float x, float y)
    {
        if (!p.Handles.TryGetValue(id, out var h)) p.Handles[id] = h = c.FocusHandle();
        return El.Button(p, id, label, x, y).TrackFocus(h);
    }

    public static void Register(TestRegistry t) => t.Group("actions", t =>
    {
        t.Test("click modifiers, right button, double click counts, offset position", () =>
        {
            Modifiers mods = default; MouseButton? btn = null; int count = 0; Point? at = null;
            using var b = Bench.Open("click-opts", (p, w, c) => El.Root(p).Child(El.Box("t", 20, 20, 100, 40).Role(AccessibilityRole.Button).AriaLabel("T")
                .OnMouseDown(MouseButton.Left, (e, win, _) => { mods = e.Modifiers; btn = e.Button; count = e.ClickCount; at = e.Position; })
                .OnMouseDown(MouseButton.Right, (e, win, _) => { btn = e.Button; })));
            var tgt = b.Ui.GetByRole(AccessibilityRole.Button, "T");
            tgt.Click(new ClickOptions { Modifiers = Keys.Modifiers("alt-shift"), Position = new Point(5, 6) });
            Assert.True(mods.Alt && mods.Shift && !mods.Platform, mods.ToString());
            Assert.Equal(new Point(25, 26), at!.Value);
            tgt.DoubleClick();
            Assert.Equal(2, count);
            tgt.Click(new ClickOptions { Button = MouseButton.Right });
            Assert.Equal(MouseButton.Right, btn!.Value);
        });

        t.Test("FINDING Press on a focusable button must not click it first (Press is a keyboard action)", () =>
        {
            using var b = Bench.Open("press-side-effect", (p, w, c) => El.Root(p).Child(FocusButton(p, c, "ok", "OK", 20, 20)));
            b.Ui.GetByRole(AccessibilityRole.Button, "OK").Press("x");
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "OK")).ToBeFocused();
            Assert.Equal(0, b.P.Count("click ok"), "Press(\"x\") fired the button's click handler while focusing it");
        });

        // Corrected by lane C3 (was: "... and is listed in replayNotes"). The input recording now has a focus event (format version 2),
        // so a Focus() step is recorded and replayable instead of a replay note. Reason: coord/issues/C3-root-tv-focus-recorded.md.
        t.Test("Focus() uses the accessibility Focus action (no click side effect) and is recorded as a focus event, not a replay note", () =>
        {
            using var b = Bench.Open("focus-no-click", (p, w, c) => El.Root(p).Child(FocusButton(p, c, "ok", "OK", 20, 20)));
            b.Ui.GetByRole(AccessibilityRole.Button, "OK").Focus();
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "OK")).ToBeFocused();
            Assert.Equal(0, b.P.Count("click ok"));
            Assert.False(b.Ui.NotRecordedSteps.Any(s => s.Contains("accessibility Focus action", StringComparison.Ordinal)), string.Join("; ", b.Ui.NotRecordedSteps));
            Assert.True(b.Ui.Recording()!.Events.Any(e => e.Kind == RecordedKind.Focus), "focus event recorded");
        });

        t.Test("Focus on an element without a focus handle fails with a fix-it message", () =>
        {
            using var b = Bench.Open("focus-none", (p, w, c) => El.Root(p).Child(El.Button(p, "plain", "Plain", 20, 20)));
            var ex = Assert.Throws<LocatorException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Plain").Focus());
            Has.All(ex.Message, "cannot take keyboard focus", ".TrackFocus(handle)");
        });

        t.Test("Fill/Type/Clear go through the input handler; non-ASCII via IME commit; Fill on a non-text element fails at once", () =>
        {
            using var b = Bench.Open("fill-type", (p, w, c) => El.Root(p).Child(El.Field(p, "n", 10, 10)).Child(El.Button(p, "go", "Go", 250, 10)),
                init: (p, w, c) => El.Input(p, c, "n", "Name", text: "seed"));
            var n = b.Ui.GetByLabel("Name");
            n.Fill("Zoë 東京");
            Assert.Equal("Zoë 東京", El.Text(b, "n"));
            n.Type("!? ü");
            Assert.Equal("Zoë 東京!? ü", El.Text(b, "n"));
            n.Clear();
            Assert.Equal("", El.Text(b, "n"));
            var frames = b.Ui.RetryFrames;
            var ex = Assert.Throws<LocatorException>(() => b.Ui.GetByRole(AccessibilityRole.Button, "Go").Fill("x"));
            Has.All(ex.Message, "not editable");
        });

        t.Test("Fill into a text field covered by a blocking overlay: documented as not a pointer action (focus falls back to accessibility)", () =>
        {
            using var b = Bench.Open("fill-occluded", (p, w, c) => El.Root(p).Child(El.Field(p, "n", 10, 10))
                .Child(El.Box("veil", 0, 0, 300, 60).Occlude()), init: (p, w, c) => El.Input(p, c, "n", "Name"));
            b.Ui.GetByLabel("Name").Fill("typed under a veil");
            Assert.Equal("typed under a veil", El.Text(b, "n"));
            // Corrected by lane C3 (was: NotRecordedSteps.Count > 0, "the non-input focus is listed for replay"): the focus step is now a
            // recorded focus event that replays (coord/issues/C3-root-tv-focus-recorded.md).
            Assert.Equal(0, b.Ui.NotRecordedSteps.Count, string.Join("; ", b.Ui.NotRecordedSteps));
            Assert.True(b.Ui.Recording()!.Events.Any(e => e.Kind == RecordedKind.Focus), "the non-input focus is recorded as a focus event");
        });

        t.Test("Keyboard with nothing focused does not throw; key chords reach the focused key context", () =>
        {
            using var b = Bench.Open("keyboard", (p, w, c) => El.Root(p));
            b.Ui.Keyboard.Press("cmd-p");
            int before = b.P.Count("ping");
            b.Cx.Update(app => b.Cx.Window!.Focus(b.P.RootFocus!));
            b.Ui.Keyboard.Press("cmd-p cmd-p");
            Assert.Equal(before + 2, b.P.Count("ping"));
        });

        t.Test("clipboard is private to the session's headless app (two sessions do not share it)", () =>
        {
            using var a = Bench.Open("clip-a", (p, w, c) => El.Root(p));
            using var z = Bench.Open("clip-b", (p, w, c) => El.Root(p));
            a.Ui.Clipboard.WriteText("only-in-a");
            Assert.Equal("only-in-a", a.Ui.Clipboard.ReadText());
            Assert.True(z.Ui.Clipboard.ReadText() != "only-in-a", "clipboard leaked between sessions");
        });

        t.Test("Hover waits for pointer reachability; Mouse is raw and unchecked", () =>
        {
            bool hovered = false;
            using var b = Bench.Open("hover", (p, w, c) => El.Root(p).Child(El.Button(p, "h", "H", 20, 20).OnHover((on, win, _) => hovered = on)));
            b.Ui.GetByRole(AccessibilityRole.Button, "H").Hover();
            Assert.True(hovered);
            b.Ui.Mouse.Move(new Point(390, 290));
            Assert.False(hovered);
            b.Ui.Mouse.Click(new Point(60, 32));
            Assert.Equal(1, b.P.Count("click h"));
        });
    });
}
