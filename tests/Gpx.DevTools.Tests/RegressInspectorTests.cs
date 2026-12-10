using Gpx;
using Gpx.DevTools;
using Gpx.Testing;

namespace Gpx.DevTools.Tests;

// Property tests for bugs fixed in the DevTools inspector.
static class RegressInspectorTests
{
    public static void Register(TestRegistry t) => t.Group("regress/inspector", t =>
    {
        // 0b2f999; 011def5 (held repeats); lost releases: the R9-REVIEW finding 1 fix (a fresh press forgets a stale consumed key)
        t.Test("the inspector consumes whole key and click pairs, never leaks its hotkey and leaves Escape to the app when idle", () =>
            Prop.ForAll(g => g.List(1, 12, g => (Kind: g.Pick(0, 0, 1, 2, 3, 4, 4, 5), Held: g.Int(0, 2), X: g.Float(0, 200), Y: g.Float(0, 120), Drop: g.Chance(0.35), Late: g.Chance(0.5), Right: g.Chance(0.3))), steps =>
            {
                var f = new Fixture();
                var ins = Inspector.Install(f.Window);
                f.Frame();
                var rec = f.Cx.StartRecording();
                var pw = f.Cx.PlatformWindow();
                int Count(RecordedKind kind, string key) => rec.Events.Count(e => e.Kind == kind && e.Keystroke == key);
                void Send(PlatformInput e) { pw.SimulateInput(e); f.Cx.RunUntilParked(); }
                MouseUpEvent? late = null;   // a release that arrives after the next click's press
                bool lateIsApps = false;     // whether its press reached the app (then the release does too)

                foreach (var s in steps)
                {
                    if (s.Kind == 3) { f.Frame(); if (ins.Active) ins.SelectById("card"); continue; }
                    if (s.Kind == 4)
                    {
                        var p = new Point(s.X, s.Y);
                        bool appsClick = !ins.PickMode;
                        int downsBefore = rec.Events.Count(e => e.Kind == RecordedKind.MouseDown), upsBefore = rec.Events.Count(e => e.Kind == RecordedKind.MouseUp);
                        Send(new MouseMoveEvent(p, null, default));
                        var button = s.Right ? MouseButton.Right : MouseButton.Left;
                        Send(new MouseDownEvent(button, p, default));
                        // An earlier release arrives now, while this other button is down. A fresh press of its own button means it was lost.
                        bool other = late is { } pending && pending.Button != button;
                        if (other) { if (lateIsApps) upsBefore++; Send(late!); }
                        late = null;
                        if (!s.Drop) Send(new MouseUpEvent(button, p, default));
                        else if (s.Late) (late, lateIsApps) = (new MouseUpEvent(button, p, default), appsClick);   // Drop: lost, or comes late
                        int appUps = rec.Events.Count(e => e.Kind == RecordedKind.MouseUp) - upsBefore;
                        Assert.Equal(appsClick ? (1, s.Drop ? 0 : 1) : (0, 0), (rec.Events.Count(e => e.Kind == RecordedKind.MouseDown) - downsBefore,
                            appUps), "a click outside pick mode reaches the app whole");
                        continue;
                    }
                    var key = Keystroke.Parse(s.Kind switch { 0 => "cmd-alt-i", 1 => "escape", 2 => "a", _ => "i" });   // "i": the hotkey's key, unmodified
                    bool escapeIsInspectors = ins.Active && (ins.PickMode || ins.Selected is not null);
                    int escapesBefore = Count(RecordedKind.KeyDown, "escape");
                    int plainDowns = Count(RecordedKind.KeyDown, key.ToString()), plainUps = Count(RecordedKind.KeyUp, key.ToString());
                    Send(new KeyDownEvent(key));
                    var state = (ins.Active, ins.PickMode);
                    for (int i = 0; i < s.Held; i++)
                    {
                        Send(new KeyDownEvent(key, IsHeld: true));
                        Assert.Equal(state, (ins.Active, ins.PickMode), "a held repeat changes nothing");
                    }
                    if (!s.Drop) Send(new KeyUpEvent(key));   // Drop: the release never arrives (focus moved, or a macOS Cmd key equivalent)
                    if (s.Kind is 2 or 5)
                        Assert.Equal((1 + s.Held, s.Drop ? 0 : 1), (Count(RecordedKind.KeyDown, key.ToString()) - plainDowns,
                            Count(RecordedKind.KeyUp, key.ToString()) - plainUps), $"a plain {key} press reaches the app whole, repeats and release included");
                    if (s.Kind == 1)
                        Assert.Equal(escapeIsInspectors ? 0 : 1 + s.Held, Count(RecordedKind.KeyDown, "escape") - escapesBefore,
                            $"escape reaches the app exactly when the inspector shows nothing to dismiss (active {state})");
                }

                Assert.Equal(0, rec.Events.Count(e => e.Keystroke == "cmd-alt-i"), "the hotkey never reaches the app");
                var down = new Dictionary<string, int>();
                var buttons = new List<MouseButton?>();
                foreach (var e in rec.Events)
                {
                    switch (e.Kind)
                    {
                        case RecordedKind.KeyDown: down[e.Keystroke!] = down.GetValueOrDefault(e.Keystroke!) + 1; break;
                        case RecordedKind.KeyUp:
                            Assert.True(down.GetValueOrDefault(e.Keystroke!) > 0, $"key-up {e.Keystroke} without its key-down");
                            down[e.Keystroke!] = 0;
                            break;
                        case RecordedKind.MouseDown: buttons.Add(e.Button); break;
                        case RecordedKind.MouseUp: Assert.True(buttons.Remove(e.Button), $"{e.Button} mouse-up without its mouse-down"); break;
                    }
                }
            }, cases: 150));
    });
}
