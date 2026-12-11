using System.Runtime.CompilerServices;
using Gpx.Platform.Mac;
using Gpx.Platform.Mac.Native;
using Gpx.Testing;

namespace Gpx.Wgpu.Tests;

/// <summary>Display-free checks of MacWindow's event translation. The native event path for these events touches no AppKit state,
/// so they run on an uninitialized MacWindow on every OS.</summary>
static unsafe class MacInputTests
{
    public static void Register(TestRegistry tests) => tests.Group("mac-input", group =>
    {
        // R12-ARCH: every flagsChanged was raised, so Caps Lock and a second held modifier key sent repeated ModifiersChanged.
        group.Test("modifiers: ModifiersChanged is raised only when the modifiers differ from the last one raised, on random flag streams", () =>
            Prop.ForAll(g => g.List(1, 20, g => (Flags: (uint)g.Int(0, 63), Move: g.Chance(0.3))), events =>
            {
                var window = (MacWindow)RuntimeHelpers.GetUninitializedObject(typeof(MacWindow));
                var raised = new List<Modifiers>();
                window.OnInput = e => { if (e is ModifiersChangedEvent m) raised.Add(m.Modifiers); return DispatchEventResult.Unhandled; };
                var expected = new List<Modifiers>();
                foreach (var (flags, move) in events)
                {
                    // A mouse move with other modifiers in between updates the window's modifier state, not the last raised change.
                    var ev = new GpxEvent { Type = move ? Ev.MouseMove : Ev.FlagsChanged, Modifiers = flags, Button = -1 };
                    window.HandleNativeEvent(&ev);
                    if (move) continue;
                    var mods = new Modifiers(Control: (flags & Ev.Ctrl) != 0, Alt: (flags & Ev.Alt) != 0, Shift: (flags & Ev.Shift) != 0,
                        Platform: (flags & Ev.Cmd) != 0, Function: (flags & Ev.Fn) != 0);
                    if (expected.Count == 0 || expected[^1] != mods) expected.Add(mods);
                    Assert.Equal(mods, window.Modifiers, "the window's modifiers follow every flagsChanged");
                }
                Assert.SequenceEqual(expected, raised);
            }, cases: 300));
    });
}
