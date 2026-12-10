using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX0102: a constant key context or context predicate that the runtime parser rejects. The analyzer runs the parser Gpx
/// compiles (src/Gpx/Keymap/KeymapSyntax.cs); <see cref="KeymapDifferentialTests"/> checks the two builds agree.</summary>
public static class Gpx0102Tests
{
    static readonly (string Name, CallSiteShapes.Probe Probe)[] Bad =
    [
        ("a dangling && in a binding context", new("", "", """new KeyBinding("up", action, {|GPX0102:"Counter &&"|})""")),
        ("an element key context with an operator", new("", "", """Ui.Div().KeyContext({|GPX0102:"Editor && mode"|})""")),
        ("the string conversion to KeyContext", new("", "", """(KeyContext){|GPX0102:"=full"|}""")),
        ("KeyContext.Parse through using static", new("using static Gpx.KeyContext;", "", """Parse({|GPX0102:"Editor ("|})""")),
        ("a predicate parsed directly", new("", "", """KeyBindingContextPredicate.Parse({|GPX0102:"a == b == c"|})""")),
        ("a named context argument with a constant", new("", "static class Contexts { public const string Bad = \"!a == b\"; }",
            """new KeyBinding(context: {|GPX0102:Contexts.Bad|}, action: action, keystrokes: "up")""")),
        ("one branch of a conditional", new("", "", """Ui.Div().KeyContext(app is null ? "Editor" : {|GPX0102:"Editor mode=full)"|})""")),
        ("a key context constructor", new("using KC = Gpx.KeyContext;", "", """new KC({|GPX0102:"Editor, Terminal"|})""")),
    ];

    public static void Register(TestRegistry t) => t.Group("GPX0102", t =>
    {
        t.Test("invalid contexts and predicates are reported on the constant and have no fix", () => Verify.NoCodeFix("""
            using Gpx;

            sealed record Inc : IAction;

            static class Probe
            {
                public static void Check(App app, Window window)
                {
                    _ = new KeyBinding("up", new Inc(), {|GPX0102:"Counter &&"|});
                    _ = new KeyBinding("up", new Inc(), {|GPX0102:"Workspace >"|}, true);
                    _ = KeyBindingContextPredicate.Parse({|GPX0102:""|});
                    _ = KeyBindingContextPredicate.Parse({|GPX0102:"(a || b"|});
                    _ = KeyBindingContextPredicate.Parse({|GPX0102:"mode == "|});
                    _ = Ui.Div().KeyContext({|GPX0102:"Editor !ReadOnly"|});
                    window.SetKeyContext({|GPX0102:"a = = b"|});
                    KeyContext context = {|GPX0102:"&"|};
                }
            }
            """));

        t.Test("valid contexts and predicates are not reported, including blank binding contexts and empty key=value values", () => Verify.Diagnostics("""
            using Gpx;
            using Gpx.Components;

            sealed record Inc : IAction;

            static class Probe
            {
                public static void Check(App app, Window window, string dynamic)
                {
                    _ = new KeyBinding("up", new Inc(), "Counter && !Editing");
                    _ = new KeyBinding("up", new Inc(), "Workspace > (Editor || Terminal) && mode != vim");
                    _ = new KeyBinding("up", new Inc(), "(a) == b");
                    _ = new KeyBinding("up", new Inc(), "   ");
                    _ = new KeyBinding("up", new Inc(), "");
                    _ = new KeyBinding("up", new Inc(), null);
                    _ = new KeyBinding("up", new Inc(), TextInputActions.MultiLineKeyContext);
                    _ = Ui.Div().KeyContext("Editor mode = full");
                    _ = Ui.Div().KeyContext("mode =");
                    _ = Ui.Div().KeyContext("");
                    _ = Ui.Div().KeyContext(new KeyContext("x-y _z é"));
                    window.SetKeyContext("Editor mode=full");
                    KeyContext context = "Editor";
                    _ = KeyContext.Parse(dynamic);
                    _ = KeyBindingContextPredicate.Parse(dynamic + "&&");
                    _ = window.BindingsForActionInContext(new Inc(), "Editor", app);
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
                new("", "", """new KeyBinding("up", action, "Counter && !Editing")"""),
                new("", "", """Ui.Div().KeyContext(app is null ? "Editor" : "Editor mode=full")"""),
                new("using static Gpx.KeyContext;", "", """Parse("Editor mode=full")"""),
                new("using KC = Gpx.KeyContext;", "", """(KC)"Editor Terminal" """),
            })
                foreach (var (shape, source) in CallSiteShapes.All(probe))
                    try { Verify.Diagnostics(source); }
                    catch (AssertionException e) { throw new AssertionException($"shape '{shape}': {e.Message}"); }
        });

        t.Test("blind spots stay silent: contexts built at run time or passed through a local", () => Verify.Diagnostics("""
            using Gpx;

            static class Probe
            {
                public static void Check(App app, IAction action, bool flag)
                {
                    string context = "Counter &&";
                    _ = new KeyBinding("up", action, context);
                    _ = Ui.Div().KeyContext(string.Concat("Editor", " &&"));
                }
            }
            """));
    });
}
