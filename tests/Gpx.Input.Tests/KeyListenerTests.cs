using Gpx;
using Gpx.Headless;
using Gpx.Testing;
using static Gpx.Ui;

namespace Gpx.Input.Tests;

// PARITY 2.9.6 (GPUI: on_key_down / on_key_up / capture_key_down / capture_key_up / on_modifiers_changed). Added by B (C/C2 finished).
static class KeyListenerTests
{
    public static void Register(TestRegistry t) => t.Group("key-listeners", t =>
    {
        t.Test("key down/up: capture root-to-focus then bubble focus-to-root, only on the focus path; StopPropagation ends each phase", () =>
        {
            var log = new List<string>();
            FocusHandle field = null!;
            bool stopInChild = false, stopInCapture = false;
            var (cx, h) = Harness.Open((w, ctx) =>
            {
                field ??= ctx.FocusHandle();
                return Div().Id("root").SizeFull()
                    .CaptureKeyDown((e, _, app) => { log.Add("root capture down " + e.Keystroke.Key); if (stopInCapture) app.StopPropagation(); })
                    .OnKeyDown((e, _, _) => log.Add("root down " + e.Keystroke.Key))
                    .CaptureKeyUp((e, _, _) => log.Add("root capture up " + e.Keystroke.Key))
                    .OnKeyUp((e, _, _) => log.Add("root up " + e.Keystroke.Key))
                    .Child(Div().Id("field").W(20).H(20).TrackFocus(field)
                        .CaptureKeyDown((e, _, _) => log.Add("field capture down"))
                        .OnKeyDown((e, _, app) => { log.Add("field down"); if (stopInChild) app.StopPropagation(); })
                        .OnKeyUp((e, _, _) => log.Add("field up")))
                    .Child(Div().Id("other").W(20).H(20).OnKeyDown((_, _, _) => log.Add("other down")).OnKeyUp((_, _, _) => log.Add("other up")));
            });
            var w = cx.Window!;
            cx.Update(app => field.Focus(w)); cx.RunUntilParked();
            cx.SimulateKeystrokes("a");
            Assert.Equal("root capture down a,field capture down,field down,root down a,root capture up a,field up,root up a", string.Join(",", log),
                "capture root-first, bubble leaf-first; up events too; the element off the focus path gets nothing");
            log.Clear(); stopInChild = true;
            cx.SimulateKeystrokes("b");
            Assert.Equal("root capture down b,field capture down,field down,root capture up b,field up,root up b", string.Join(",", log), "StopPropagation in the focused element's OnKeyDown: root bubble skipped");
            log.Clear(); stopInChild = false; stopInCapture = true;
            cx.SimulateKeystrokes("c");
            Assert.True(log.Count > 0 && log[0] == "root capture down c" && !log.Contains("field capture down") && !log.Contains("field down") && !log.Contains("root down c"),
                "StopPropagation in the root's capture listener stops the rest of key down: " + string.Join(",", log));
        });

        t.Test("keystroke Parse/ToString (GPUI parse/unparse): aliases, canonical modifier order, named keys and the '-' key round-trip", () =>
        {
            var k = Keystroke.Parse("cmd-shift-z");
            Assert.True(k.Modifiers.Platform && k.Modifiers.Shift && !k.Modifiers.Control && k.Key == "z", "cmd-shift-z");
            Assert.Equal("shift-cmd-z", k.ToString(), "canonical order ctrl, alt, shift, cmd, fn");
            Assert.Equal(Keystroke.Parse("super-option-control-left"), Keystroke.Parse("ctrl-alt-cmd-left"), "aliases super/option/control");
            Assert.Equal("-", Keystroke.Parse("ctrl--").Key, "the minus key");
            foreach (var s in new[] { "enter", "ctrl-a", "alt-left", "shift-tab", "ctrl-alt-shift-cmd-fn-f12", "cmd--", "pageup", "space" })
                Assert.Equal(s, Keystroke.Parse(s).ToString(), "round trip " + s);
            Assert.Null(Keystroke.Parse("ctrl-a").KeyChar, "parsed keystrokes carry no KeyChar (bindings match on Key)");
        });

        t.Test("modifiers changed reaches OnModifiersChanged listeners on the focus path with the new modifiers", () =>
        {
            var seen = new List<string>();
            FocusHandle field = null!;
            var (cx, h) = Harness.Open((w, ctx) =>
            {
                field ??= ctx.FocusHandle();
                return Div().Id("root").SizeFull().OnModifiersChanged((e, _, _) => seen.Add("root " + e.Modifiers.Shift + "/" + e.Modifiers.Platform))
                    .Child(Div().Id("field").W(20).H(20).TrackFocus(field).OnModifiersChanged((e, _, _) => seen.Add("field " + e.Modifiers.Shift + "/" + e.Modifiers.Platform)));
            });
            var w = cx.Window!;
            cx.Update(app => field.Focus(w)); cx.RunUntilParked();
            cx.SimulateModifiersChanged(new Modifiers(Shift: true));
            cx.SimulateModifiersChanged(new Modifiers(Shift: true, Platform: true));
            cx.SimulateModifiersChanged(default);
            Assert.Equal("field True/False,root True/False,field True/True,root True/True,field False/False,root False/False", string.Join(",", seen),
                "each change, focused element first then ancestors");
        });
    });
}
