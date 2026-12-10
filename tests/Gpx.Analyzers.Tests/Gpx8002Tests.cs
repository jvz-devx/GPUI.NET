using Gpx.Headless;
using Gpx.Testing;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX8002: a non-record action class that compares by reference, so keymap lookups with a new instance find no binding.
/// The first test shows the effect at run time.</summary>
public static class Gpx8002Tests
{
    sealed class SaveClass : IAction;
    sealed record SaveRecord : IAction;
    sealed class SaveEquatable : IAction, IEquatable<SaveEquatable>
    {
        public bool Equals(SaveEquatable? other) => other is not null;
    }

    public static void Register(TestRegistry t) => t.Group("GPX8002", t =>
    {
        t.Test("run time: a menu's new instance of a class action finds no shortcut; a record does; IEquatable alone does not help", () =>
        {
            using var cx = TestAppContext.New();
            cx.Update(app =>
            {
                app.BindKeys(new KeyBinding("ctrl-s", new SaveClass()), new KeyBinding("ctrl-r", new SaveRecord()), new KeyBinding("ctrl-e", new SaveEquatable()));
                Assert.Null(app.KeyEquivalentFor(new SaveClass()));
                Assert.Equal("r", app.KeyEquivalentFor(new SaveRecord())?.Key);
                Assert.Null(app.KeyEquivalentFor(new SaveEquatable()));
            });
        });

        t.Test("a stateless sealed action class becomes a record", () => Verify.CodeFix("""
            using Gpx;

            public sealed class {|GPX8002:Save|} : IAction { }

            static class Menu
            {
                internal sealed class {|GPX8002:Open|} : IAction
                {
                    public string Name => "menu::Open";
                }

                [Obsolete("x")]
                public sealed class {|GPX8002:Close|}<T> : IAction where T : class
                {
                }
            }
            """, """
            using Gpx;

            public sealed record Save : IAction;

            static class Menu
            {
                internal sealed record Open : IAction
                {
                    public string Name => "menu::Open";
                }

                [Obsolete("x")]
                public sealed record Close<T> : IAction where T : class;
            }
            """));

        t.Test("no fix when the record would change meaning: state, a base class, not sealed, partial, operators, a primary constructor", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class {|GPX8002:WithField|} : IAction { int _count; public int Count => _count++; }
            sealed class {|GPX8002:WithAutoProperty|} : IAction { public int Lines { get; init; } }
            sealed class {|GPX8002:WithEvent|} : IAction { public event Action? Done; public void Raise() => Done?.Invoke(); }
            class BaseThing { }
            sealed class {|GPX8002:Derived|} : BaseThing, IAction { }
            class {|GPX8002:Open|} : IAction { }
            sealed partial class {|GPX8002:Split|} : IAction { }
            sealed partial class Split { }
            sealed class {|GPX8002:WithOperator|} : IAction
            {
                public static bool operator ==(WithOperator? a, WithOperator? b) => true;
                public static bool operator !=(WithOperator? a, WithOperator? b) => false;
                public override int GetHashCode() => 0;
            }
            sealed class {|GPX8002:MoveBy|}(int lines) : IAction { public int Lines => lines; }
            sealed class {|GPX8002:Empty|}() : IAction { }
            sealed class {|GPX8002:EquatableOnly|} : IAction, IEquatable<EquatableOnly> { public bool Equals(EquatableOnly? other) => true; }
            """));

        t.Test("records, structs, abstract bases, Equals overrides (here or inherited) and non-actions are not reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed record Save : IAction;
            record struct Move(int Lines) : IAction;
            struct Plain : IAction { }
            abstract class EditBase : IAction { }
            sealed class Cut : IAction
            {
                public override bool Equals(object? obj) => obj is Cut;
                public override int GetHashCode() => 1;
            }
            abstract class ValueAction : IAction
            {
                public override bool Equals(object? obj) => obj?.GetType() == GetType();
                public override int GetHashCode() => GetType().GetHashCode();
            }
            sealed class Paste : ValueAction { }
            sealed class NotAnAction { }
            interface IEdit : IAction;
            """));

        t.Test("adversarial: nested, generic, partial-with-attribute and interface-inherited actions are reported", () => Verify.Diagnostics("""
            using Gpx;
            using A = Gpx.IAction;

            interface IEdit : IAction;
            static class Outer
            {
                public static class Inner { public sealed class {|GPX8002:Deep|} : IEdit { } }
                public sealed class {|GPX8002:Generic|}<T> : A { }
            }
            namespace Other
            {
                [System.Serializable]
                partial class {|GPX8002:Spread|} : Gpx.IAction { }
                partial class Spread { public void M() { } }
            }
            """));
    });
}
