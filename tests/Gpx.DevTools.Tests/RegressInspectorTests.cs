using Gpx;
using Gpx.DevTools;
using Gpx.Testing;

namespace Gpx.DevTools.Tests;

// Property tests for bugs fixed in the DevTools inspector.
static class RegressInspectorTests
{
    public static void Register(TestRegistry t) => t.Group("regress/inspector", t =>
    {
        // 0b2f999
        t.Test("the inspector consumes whole key and click pairs, never leaks its hotkey and leaves Escape to the app when idle", () =>
            Prop.ForAll(g => g.List(1, 12, g => (Kind: g.Int(0, 4), Held: g.Int(0, 2), X: g.Float(0, 200), Y: g.Float(0, 120))), steps =>
            {
                var f = new Fixture();
                var ins = Inspector.Install(f.Window);
                f.Frame();
                var rec = f.Cx.StartRecording();
                var pw = f.Cx.PlatformWindow();
                int Count(RecordedKind kind, string key) => rec.Events.Count(e => e.Kind == kind && e.Keystroke == key);
                void Send(PlatformInput e) { pw.SimulateInput(e); f.Cx.RunUntilParked(); }

                foreach (var s in steps)
                {
                    if (s.Kind == 3) { f.Frame(); if (ins.Active) ins.SelectById("card"); continue; }
                    if (s.Kind == 4)
                    {
                        var p = new Point(s.X, s.Y);
                        Send(new MouseMoveEvent(p, null, default));
                        Send(new MouseDownEvent(MouseButton.Left, p, default));
                        Send(new MouseUpEvent(MouseButton.Left, p, default));
                        continue;
                    }
                    var key = Keystroke.Parse(s.Kind switch { 0 => "cmd-alt-i", 1 => "escape", _ => "a" });
                    bool escapeIsInspectors = ins.Active && (ins.PickMode || ins.Selected is not null);
                    int escapesBefore = Count(RecordedKind.KeyDown, "escape");
                    Send(new KeyDownEvent(key));
                    var state = (ins.Active, ins.PickMode);
                    for (int i = 0; i < s.Held; i++)
                    {
                        Send(new KeyDownEvent(key, IsHeld: true));
                        Assert.Equal(state, (ins.Active, ins.PickMode), "a held repeat changes nothing");
                    }
                    Send(new KeyUpEvent(key));
                    if (s.Kind == 1)
                        Assert.Equal(escapeIsInspectors ? 0 : 1 + s.Held, Count(RecordedKind.KeyDown, "escape") - escapesBefore,
                            $"escape reaches the app exactly when the inspector shows nothing to dismiss (active {state})");
                }

                Assert.Equal(0, rec.Events.Count(e => e.Keystroke == "cmd-alt-i"), "the hotkey never reaches the app");
                var down = new Dictionary<string, int>();
                int buttons = 0;
                foreach (var e in rec.Events)
                {
                    switch (e.Kind)
                    {
                        case RecordedKind.KeyDown: down[e.Keystroke!] = down.GetValueOrDefault(e.Keystroke!) + 1; break;
                        case RecordedKind.KeyUp:
                            Assert.True(down.GetValueOrDefault(e.Keystroke!) > 0, $"key-up {e.Keystroke} without its key-down");
                            down[e.Keystroke!] = 0;
                            break;
                        case RecordedKind.MouseDown: buttons++; break;
                        case RecordedKind.MouseUp: Assert.True(buttons > 0, "mouse-up without its mouse-down"); buttons--; break;
                    }
                }
            }, cases: 80));
    });
}
