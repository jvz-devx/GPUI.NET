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
                .OnMouseDown(MouseButton.Right, (e, win, _) => { btn = e.Button; }))
                .Child(El.Button(p, "plain", "Plain", 200, 20)));
            var tgt = b.Ui.GetByRole(AccessibilityRole.Button, "T");
            tgt.Click(new ClickOptions { Modifiers = Keys.Modifiers("alt-shift"), Position = new Point(5, 6) });
            Assert.True(mods.Alt && mods.Shift && !mods.Platform, mods.ToString());
            Assert.Equal(new Point(25, 26), at!.Value);
            tgt.DoubleClick();
            Assert.Equal(2, count);
            b.Ui.GetByRole(AccessibilityRole.Button, "Plain").DoubleClick();
            Assert.Equal(2, b.P.Count("click plain"), "a double click delivers two click events");
            tgt.Click(new ClickOptions { Button = MouseButton.Right });
            Assert.Equal(MouseButton.Right, btn!.Value);
        });

        // Focus() produces a replayable focus event, not a replay note.
        t.Test("Focus() uses the accessibility Focus action (no click side effect) and is recorded as a focus event, not a replay note", () =>
        {
            using var b = Bench.Open("focus-no-click", (p, w, c) => El.Root(p).Child(FocusButton(p, c, "ok", "OK", 20, 20)));
            b.Ui.GetByRole(AccessibilityRole.Button, "OK").Focus();
            b.Ui.Expect(b.Ui.GetByRole(AccessibilityRole.Button, "OK")).ToBeFocused();
            Assert.Equal(0, b.P.Count("click ok"));
            Assert.False(b.Ui.NotRecordedSteps.Any(s => s.Contains("accessibility Focus action", StringComparison.Ordinal)), string.Join("; ", b.Ui.NotRecordedSteps));
            Assert.True(b.Ui.Recording()!.Events.Any(e => e.Kind == RecordedKind.Focus), "focus event recorded");
        });

        t.Test("Fill into a text field covered by a blocking overlay: documented as not a pointer action (focus falls back to accessibility)", () =>
        {
            using var b = Bench.Open("fill-occluded", (p, w, c) => El.Root(p).Child(El.Field(p, "n", 10, 10))
                .Child(El.Box("veil", 0, 0, 300, 60).Occlude()), init: (p, w, c) => El.Input(p, c, "n", "Name"));
            b.Ui.GetByLabel("Name").Fill("typed under a veil");
            Assert.Equal("typed under a veil", El.Text(b, "n"));
            // Focus is replayed from its recorded event.
            Assert.Equal(0, b.Ui.NotRecordedSteps.Count, string.Join("; ", b.Ui.NotRecordedSteps));
            Assert.True(b.Ui.Recording()!.Events.Any(e => e.Kind == RecordedKind.Focus), "the non-input focus is recorded as a focus event");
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
