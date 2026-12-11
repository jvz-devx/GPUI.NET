using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX8003: two action types with the same action name. The first test shows the runtime effect: ActionRegistry throws when
/// the second type registers the name.</summary>
public static class Gpx8003Tests
{
    static class Editor { public sealed record Copy : IAction; }
    static class Terminal { public sealed record Copy : IAction; }

    public static void Register(TestRegistry t) => t.Group("GPX8003", t =>
    {
        t.Test("run time: two types with the default name 'Tests::Copy' cannot both register", () =>
        {
            Assert.Equal("Tests::Copy", ((IAction)new Editor.Copy()).Name);
            Assert.Equal("Tests::Copy", ((IAction)new Terminal.Copy()).Name);
            var registry = new ActionRegistry();
            registry.Register(new Editor.Copy());
            var error = Assert.Throws<ArgumentException>(() => registry.Register(new Terminal.Copy()));
            Assert.True(error.Message.Contains("'Tests::Copy'"), error.Message);
            registry.Register(new Editor.Copy());
        });

        t.Test("the catalog case: nested types with the same name in one namespace", () => Verify.Diagnostics("""
            using Gpx;

            namespace App.Ui;

            public static class Editor { public sealed record {|GPX8003:Copy|} : IAction; }
            public static class Terminal { public sealed record {|GPX8003:Copy|} : IAction; }
            """));

        t.Test("the message names both types, the shared name and a unique name to use", () =>
        {
            var compilation = Compiler.Compile("""
                namespace App.Ui { public static class Editor { public sealed record Copy : Gpx.IAction; } }
                namespace Other.Ui { public sealed record Copy : Gpx.IAction; }
                """);
            var messages = Compiler.Diagnostics(compilation).Select(d => d.GetMessage()).ToList();
            Assert.Equal(2, messages.Count);
            Assert.True(messages[0].Contains("'Ui::Copy'") && messages[0].Contains("'App.Ui.Editor.Copy'") && messages[0].Contains("'Other.Ui.Copy'") &&
                messages[0].Contains("\"Editor::Copy\""), messages[0]);
            Assert.True(messages[1].Contains("\"Other.Ui::Copy\""), messages[1]);
        });

        t.Test("types in different namespaces and files whose last segment matches", () => Verify.Diagnostics("""
            namespace Mail.Commands { sealed record {|GPX8003:Send|} : Gpx.IAction; }
            """, """
            namespace Chat.Commands { sealed record {|GPX8003:Send|} : Gpx.IAction; sealed record Receive : Gpx.IAction; }
            """));

        t.Test("a constant Name, an explicit one, or one inherited from a base, that matches another type's name", () => Verify.Diagnostics("""
            using Gpx;

            namespace App.Ui
            {
                sealed record {|GPX8003:Copy|} : IAction;
                sealed record {|GPX8003:Duplicate|} : IAction { public string Name => "Ui::Copy"; }
                sealed class {|GPX8003:Clone|} : IAction
                {
                    string IAction.Name { get { return "Ui::Copy"; } }
                    public override bool Equals(object? obj) => obj is Clone;
                    public override int GetHashCode() => 0;
                }
                abstract record Command : IAction { public string Name => "app::Command"; }
                sealed record {|GPX8003:Open|} : Command;
                sealed record {|GPX8003:Close|} : Command;
            }
            """));

        t.Test("a constant name registered for another type", () => Verify.Diagnostics("""
            using Gpx;

            namespace App.Ui;

            sealed record {|GPX8003:Copy|} : IAction;
            sealed record Save : IAction;
            static class Setup
            {
                const string CopyName = "Ui::Copy";
                public static void Run(ActionRegistry registry)
                {
                    registry.Register<Save>({|GPX8003:"Ui::Copy"|}, () => new Save());
                    registry.Register<Save>(name: {|GPX8003:CopyName|}, factory: _ => new Save());
                    registry.Register<Copy>("Ui::Copy", () => new Copy());
                    registry.Register<Save>("Ui::Save", () => new Save());
                }
            }
            """));

        t.Test("factories declared as IAction count as the action they build", () => Verify.Diagnostics("""
            using Gpx;

            namespace App.Ui;

            sealed record Copy : IAction;
            sealed record Paste : IAction;
            sealed record Cut : IAction;
            static class Setup
            {
                static IAction Make() => new Cut();
                public static void Run(ActionRegistry registry, bool flag)
                {
                    registry.Register<IAction>({|GPX8003:"app::Edit"|}, () => new Copy());
                    registry.Register<IAction>({|GPX8003:"app::Edit"|}, args => { return new Paste(); });
                    registry.Register<IAction>("app::Copy", () => new Copy());
                    registry.Register<IAction>("app::Copy", () => new Copy());
                    registry.Register<IAction>("app::Copy", Make);
                    registry.Register<IAction>("app::Copy", () => flag ? new Copy() : new Paste());
                }
            }
            """));

        t.Test("a type that takes the default name of a Gpx action", () => Verify.Diagnostics("""
            namespace MyApp.Gpx;

            sealed record {|GPX8003:NoAction|} : global::Gpx.IAction;
            sealed record Unrelated : global::Gpx.IAction;
            """));

        t.Test("no report: unique names, one type registered twice, computed names, generic arity, abstract types and interfaces", () => Verify.Diagnostics("""
            using Gpx;

            namespace App.Editor { sealed record Copy : IAction; sealed record Close<T> : IAction; }
            namespace App.Terminal { sealed record Copy : IAction; }
            namespace App.Misc
            {
                sealed record Close : IAction;
                sealed record Named(string Name) : IAction;
                sealed record Other(string Name) : IAction;
                sealed record Computed : IAction { public string Name => "Misc::" + nameof(Close).ToString(); }
                sealed record Getter : IAction { public string Name { get { var n = "Misc::Close"; return n; } } }
                abstract record Base : IAction;
                interface ICopy : IAction;
                static class Setup
                {
                    public static void Run(ActionRegistry registry, string name)
                    {
                        registry.Register<Close>("Misc::Close", () => new Close());
                        registry.Register<Close>("Misc::Close", _ => new Close());
                        registry.Register<Other>(name, () => new Other("Misc::Close"));
                        registry.Register(() => new Other("x"));
                    }
                    static void Generic<A>(ActionRegistry registry, Func<A> make) where A : IAction => registry.Register<A>("Misc::Close", make);
                }
            }
            sealed record Copy : IAction;
            """));

        t.Test("adversarial: structs, classes, a partial type and a type nested in a generic class collide like records", () => Verify.Diagnostics("""
            using Gpx;

            namespace A.Edit
            {
                struct {|GPX8003:Undo|} : IAction;
                partial class {|GPX8003:Redo|} : IAction { public override bool Equals(object? o) => o is Redo; public override int GetHashCode() => 0; }
                partial class Redo { }
            }
            namespace B.Edit
            {
                static class Outer<T> { public sealed record {|GPX8003:Undo|} : IAction; }
                sealed record {|GPX8003:Redo|} : IAction;
            }
            """));
    });
}
