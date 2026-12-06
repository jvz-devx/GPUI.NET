using Gpx.Components;

namespace Gpx.Testing.Tests;

static class ActionTests
{
    public static void Register(TestRegistry t) => t.Group("actions", t =>
    {
        t.Test("click with modifiers, double click (click counts 1 then 2), hover in and out", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(V.Button(h, "a", "A", 20, 20).OnHover((on, win, _) => { h.Hovered = on; win.Refresh(); }))
                .Child(V.Button(h, "b", "B", 200, 20)));
            var a = r.Ui.GetByRole(AccessibilityRole.Button, "A");
            a.Click(new ClickOptions { Modifiers = Keys.Modifiers("cmd-shift") });
            Assert.Equal(1, r.H.Clicks);
            Assert.True(r.H.LastModifiers.Platform && r.H.LastModifiers.Shift && !r.H.LastModifiers.Alt, r.H.LastModifiers.ToString());
            a.DoubleClick();
            Assert.Equal(3, r.H.Clicks, "a double click is two clicks");
            Assert.Equal(2, r.H.LastClickCount);
            r.Ui.GetByRole(AccessibilityRole.Button, "B").Hover();
            Assert.False(r.H.Hovered);
            a.Hover();
            Assert.True(r.H.Hovered);
            Assert.Throws<ArgumentException>(() => Keys.Modifiers("cmd-hyper"));
        });

        t.Test("fill and type go through the input handler; focus and blur; press a chord from the keymap", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "name", 10, 10)).Child(LocatorTests.Field(h, "city", 10, 60)).Child(V.Button(h, "go", "Go", 250, 10)),
                init: (h, w, c) => { LocatorTests.Input(h, c, "name", "Name", text: "old"); LocatorTests.Input(h, c, "city", "City"); });
            var ui = r.Ui;
            var name = ui.GetByLabel("Name");
            name.Fill("Ada");
            ui.Expect(name).ToHaveValue("Ada");
            ui.Expect(name).ToBeFocused();
            name.Type(" Lovelace é");
            ui.Expect(name).ToHaveValue("Ada Lovelace é");
            Assert.Equal("Ada Lovelace é", ((Entity<TextInput>)r.H.State["name"]).Read(r.Cx.App).Text);
            name.Clear();
            ui.Expect(name).ToHaveValue("");
            var city = ui.GetByLabel("City");
            city.Focus();
            ui.Expect(city).ToBeFocused();
            ui.Expect(name).Not.ToBeFocused();
            city.Blur();
            ui.Expect(city).Not.ToBeFocused();
            name.Fill("xy");   // two characters: only a working select-all leaves the field empty after one backspace
            name.Press("secondary-a backspace");   // the host's select-all (cmd-a on macOS, ctrl-a on Windows/Linux)
            ui.Expect(name).ToHaveValue("");
            // A chord bound in the root's key context: focus the root view, then press.
            r.Cx.Update(app => r.Cx.Window!.Focus(r.H.RootFocus!));
            ui.Keyboard.Press("cmd-s");
            Assert.True(r.H.Log.Contains("save"), string.Join(",", r.H.Log));
            var ex = Assert.Throws<LocatorException>(() => ui.GetByRole(AccessibilityRole.Button, "Go").Fill("x"));
            Assert.True(ex.Message.Contains("not editable", StringComparison.Ordinal), ex.Message);
        });

        t.Test("clipboard is the private headless clipboard; paste into a field through its key binding", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h).Child(LocatorTests.Field(h, "name", 10, 10)),
                init: (h, w, c) => LocatorTests.Input(h, c, "name", "Name"));
            var ui = r.Ui;
            ui.Clipboard.WriteText("from-clipboard");
            Assert.Equal("from-clipboard", r.Cx.ClipboardText, "the headless platform's clipboard, not the system one");
            ui.GetByLabel("Name").Press(OperatingSystem.IsMacOS() ? "cmd-v" : "ctrl-v");
            ui.Expect(ui.GetByLabel("Name")).ToHaveValue("from-clipboard");
            ui.GetByLabel("Name").Press(OperatingSystem.IsMacOS() ? "cmd-a cmd-x" : "ctrl-a ctrl-x");
            Assert.Equal("from-clipboard", ui.Clipboard.ReadText());
            ui.Expect(ui.GetByLabel("Name")).ToHaveValue("");
        });

        t.Test("wheel sends a pixel scroll at the element center (positive deltaY scrolls down); Perform runs an accessibility action", () =>
        {
            using var r = Rig.Open((h, w, c) => V.Root(h)
                .Child(Ui.Div().Id("list").Role(AccessibilityRole.ScrollArea).AriaLabel("Scroller").Absolute().Left(Length.Px(10)).Top(Length.Px(10)).W(Length.Px(100)).H(Length.Px(100))
                    .OnScrollWheel((e, win, _) => { h.ScrollY += e.Delta.Delta.Y; win.Refresh(); }))
                .Child(Ui.Div().Id("slider").Role(AccessibilityRole.Slider).AriaLabel("Volume").AriaNumericValue(h.Get("vol", 5.0), 0, 10).Absolute().Left(Length.Px(200)).Top(Length.Px(10)).W(Length.Px(100)).H(Length.Px(20))
                    .OnAccessibilityAction(AccessibilityAction.Increment, (win, _) => { h.State["vol"] = h.Get("vol", 5.0) + 1; win.Refresh(); })));
            var ui = r.Ui;
            ui.GetByRole(AccessibilityRole.ScrollArea, "Scroller").Wheel(0, 50);
            Assert.Equal(-50f, r.H.ScrollY, "platform delta: negative Y moves content up (scrolls down)");
            var vol = ui.GetByRole(AccessibilityRole.Slider, "Volume");
            vol.Perform(AccessibilityAction.Increment);
            Assert.Equal(6.0, vol.Element().Node.NumericValue);
            var ex = Assert.Throws<LocatorException>(() => vol.Perform(AccessibilityAction.Expand));
            Assert.True(ex.Message.Contains("does not offer Expand", StringComparison.Ordinal), ex.Message);
        });

        t.Test("WaitFor states: visible, hidden, detached", () =>
        {
            using var r = Rig.Open((h, w, c) => h.Get("shown", false) ? V.Root(h).Child(V.Button(h, "x", "X", 10, 10)) : V.Root(h));
            var x = r.Ui.GetByRole(AccessibilityRole.Button, "X");
            r.After(TimeSpan.FromMilliseconds(50), h => h.State["shown"] = true);
            x.WaitFor(LocatorState.Visible);
            r.After(TimeSpan.FromMilliseconds(50), h => h.State["shown"] = false);
            x.WaitFor(LocatorState.Detached);
            x.WaitFor(LocatorState.Hidden);
            r.Ui.WaitFor(() => r.H.Clicks == 0, "no clicks");
            var ex = Assert.Throws<WaitTimeoutException>(() => r.Ui.WaitFor(() => false, "never", timeoutFrames: 2));
            Assert.True(ex.Message.Contains("WaitFor(never) did not hold after 2 retry frames", StringComparison.Ordinal), ex.Message);
        });
    });

}
