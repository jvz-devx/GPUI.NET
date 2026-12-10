using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0101: constant keystroke text that <c>Keystroke.Parse</c> or <c>new KeyBinding(...)</c> rejects. The analyzer runs the
/// parser Gpx compiles (src/Gpx/Keymap/KeymapSyntax.cs); <see cref="KeymapDifferentialTests"/> checks the two builds agree.</summary>
public static class Gpx0101Tests
{
    const string Redo = "sealed record Redo : IAction;";

    /// <summary>Bad keystroke expressions written the ways a user might, each reported on the marked span in every shape.</summary>
    static readonly (string Name, CallSiteShapes.Probe Probe)[] Bad =
    [
        ("a misspelled modifier in new KeyBinding", new("", Redo, """new KeyBinding({|GPX0101:"cmd-shfit-z"|}, new Redo())""")),
        ("a using alias for KeyBinding", new("using KB = Gpx.KeyBinding;", Redo, """new KB({|GPX0101:"ctrl-"|}, action)""")),
        ("using static Keystroke and a missing key", new("using static Gpx.Keystroke;", "", """Parse({|GPX0101:"ctrl-"|})""")),
        ("named arguments in another order", new("", "", """new KeyBinding(action: action, keystrokes: {|GPX0101:"secondary-ctrl-k"|})""")),
        ("the secondaryIsPlatform overload", new("", "", """Keystroke.Parse(secondaryIsPlatform: true, source: {|GPX0101:"cmd-secondary-k"|})""")),
        ("a target-typed new", new("", "", """(KeyBinding)new({|GPX0101:"ctrl-ctrl-a"|}, action)""")),
        ("a constant from another class", new("", "static class Keys { public const string Undo = \"cmd-zz\"; }", """new KeyBinding({|GPX0101:Keys.Undo|}, action, "Editor")""")),
        ("a folded concatenation", new("", "", """new KeyBinding({|GPX0101:"cmd-k " + "ctrl-"|}, action)""")),
        ("one branch of a conditional", new("", "", """new KeyBinding(app is null ? "ctrl-a" : {|GPX0101:@"ctrl-enterr"|}, action)""")),
        ("a blank sequence", new("", "", """new KeyBinding({|GPX0101:"   "|}, action, null, false)""")),
    ];

    public static void Register(TestRegistry t) => t.Group("GPX0101", t =>
    {
        t.Test("a misspelled modifier is fixed when exactly one modifier name is close", () => Verify.CodeFix("""
            using Gpx;

            sealed record Redo : IAction;

            static class Probe
            {
                public static KeyBinding[] Bindings() =>
                [
                    new KeyBinding({|GPX0101:"cmd-shfit-z"|}, new Redo()),
                    new KeyBinding({|GPX0101:"cmd-k   ctl-left"|}, new Redo(), "Editor"),
                    new KeyBinding({|GPX0101:"Contrl-a"|}, new Redo()),
                ];

                public static Keystroke Parse() => Keystroke.Parse({|GPX0101:"altt-x"|});
            }
            """, """
            using Gpx;

            sealed record Redo : IAction;

            static class Probe
            {
                public static KeyBinding[] Bindings() =>
                [
                    new KeyBinding("cmd-shift-z", new Redo()),
                    new KeyBinding("cmd-k   ctrl-left", new Redo(), "Editor"),
                    new KeyBinding("control-a", new Redo()),
                ];

                public static Keystroke Parse() => Keystroke.Parse("alt-x");
            }
            """));

        t.Test("other errors have no fix: missing key, repeated or ambiguous modifier, secondary with ctrl, unknown key, constants", () => Verify.NoCodeFix("""
            using Gpx;

            static class Keys { public const string Bad = "shfit-a"; }

            static class Probe
            {
                public static void Check(IAction action)
                {
                    _ = Keystroke.Parse({|GPX0101:"ctrl-"|});
                    _ = Keystroke.Parse({|GPX0101:"shift-shift-a"|});
                    _ = Keystroke.Parse({|GPX0101:"fx-a"|});
                    _ = Keystroke.Parse({|GPX0101:"win-secondary-a"|});
                    _ = Keystroke.Parse({|GPX0101:"ctrl-escap"|});
                    _ = Keystroke.Parse({|GPX0101:"ctrl-f36"|});
                    _ = Keystroke.Parse({|GPX0101:"ctrl- a"|});
                    _ = new KeyBinding({|GPX0101:Keys.Bad|}, action);
                    _ = new KeyBinding({|GPX0101:""|}, action);
                }
            }
            """));

        t.Test("valid keystrokes and text the runtime does not parse are not reported", () => Verify.Diagnostics("""
            using Gpx;
            using Gpx.ComponentKit;

            static class Probe
            {
                public static void Check(App app, IAction action, string userText)
                {
                    _ = new KeyBinding("cmd-shift-z", action);
                    _ = new KeyBinding("cmd-k cmd-s", action, "Editor && !ReadOnly");
                    _ = new KeyBinding("secondary-s", action, null, secondaryIsPlatform: true);
                    _ = Keystroke.Parse("-");
                    _ = Keystroke.Parse("ctrl--");
                    _ = Keystroke.Parse("Unknown-42");
                    _ = Keystroke.Parse("shift-unknown-7");
                    _ = Keystroke.Parse("f35");
                    _ = Keystroke.Parse("Control-Option-PageUp");
                    _ = Keystroke.Parse("cmd-😀");
                    _ = Keystroke.Parse("secondary");
                    _ = Keystroke.Parse(userText);
                    _ = Keystroke.Parse($"ctrl-{userText}");
                    _ = new KeyBinding(userText + "-a", action);
                    _ = KeyDisplay.Format("Ctrl+S, not binding syntax");
                    _ = Kit.MenuItem("Save").Shortcut("Ctrl+S");
                    _ = Kit.Command("Save").Shortcut("not a keystroke");
                    _ = new PlatformMenuItem("Save", action, "Ctrl+S");
                }
            }
            """));

        foreach (var (name, probe) in Bad)
            t.Test($"adversarial: {name} is reported in every shape", () =>
            {
                foreach (var (shape, source) in CallSiteShapes.All(probe))
                    try { Verify.Diagnostics(source); }
                    catch (AssertionException e) { throw new AssertionException($"shape '{shape}': {e.Message}"); }
            });

        t.Test("adversarial: the valid forms of the same calls stay silent in every shape", () =>
        {
            foreach (var probe in new CallSiteShapes.Probe[]
            {
                new("using KB = Gpx.KeyBinding;", Redo, """new KB("cmd-shift-z", new Redo())"""),
                new("using static Gpx.Keystroke;", "", """Parse("ctrl-a")"""),
                new("", "", """new KeyBinding(action: action, keystrokes: "secondary-k")"""),
                new("", "static class Keys { public const string Undo = \"cmd-z\"; }", """new KeyBinding(Keys.Undo, action, "Editor")"""),
                new("", "", """new KeyBinding(app is null ? "ctrl-a" : "ctrl-enter", action)"""),
            })
                foreach (var (shape, source) in CallSiteShapes.All(probe))
                    try { Verify.Diagnostics(source); }
                    catch (AssertionException e) { throw new AssertionException($"shape '{shape}': {e.Message}"); }
        });

        t.Test("blind spots stay silent: text built at run time, keymap JSON and test-driver keystrokes", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                static string Bad() => "ctrl-";

                public static void Check(App app, IAction action)
                {
                    _ = new KeyBinding(Bad(), action);
                    string local = "ctrl-";
                    _ = Keystroke.Parse(local);
                    _ = app.LoadKeymap("[{\"bindings\": {\"ctrl-\": \"x::Y\"}}]");
                }
            }
            """));
    });
}
