using Gpx.Headless;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX8004: <c>Global&lt;G&gt;</c> or <c>UpdateGlobal&lt;G&gt;</c> for an assembly-private global type that nothing sets. The first
/// test shows the runtime effect: both reads throw until something sets the global.</summary>
public static class Gpx8004Tests
{
    sealed class Prefs { public int Size { get; set; } = 12; }

    public static void Register(TestRegistry t) => t.Group("GPX8004", t =>
    {
        t.Test("run time: Global and UpdateGlobal throw until the global is set; GlobalOrDefault creates it", () =>
        {
            using var cx = TestAppContext.New();
            cx.Update(app =>
            {
                var error = Assert.Throws<InvalidOperationException>(() => app.Global<Prefs>());
                Assert.True(error.Message.Contains("Fix:"), error.Message);
                Assert.Throws<InvalidOperationException>(() => app.UpdateGlobal<Prefs>((p, _) => p.Size++));
                Assert.Equal(12, app.GlobalOrDefault(() => new Prefs()).Size);
                app.UpdateGlobal<Prefs>((p, _) => p.Size++);
                Assert.Equal(13, app.Global<Prefs>().Size);
            });
        });

        t.Test("Global becomes GlobalOrDefault with the parameterless constructor, which also covers UpdateGlobal", () => Verify.CodeFix("""
            using Gpx;

            sealed class Prefs { public int Size { get; set; } }
            static class Use
            {
                public static int Size(App app) => app.{|GPX8004:Global<Prefs>|}().Size;
                public static void Grow(App app) => app.{|GPX8004:UpdateGlobal<Prefs>|}((p, _) => p.Size++);
                public static int Shrink(App app) => app.{|GPX8004:UpdateGlobal<Prefs, int>|}((p, _) => --p.Size);
            }
            """, """
            using Gpx;

            sealed class Prefs { public int Size { get; set; } }
            static class Use
            {
                public static int Size(App app) => app.GlobalOrDefault<Prefs>(() => new Prefs()).Size;
                public static void Grow(App app) => app.UpdateGlobal<Prefs>((p, _) => p.Size++);
                public static int Shrink(App app) => app.UpdateGlobal<Prefs, int>((p, _) => --p.Size);
            }
            """));

        t.Test("FixAll fixes reads through Context, ?. and an alias, keeping the type as written", () => Verify.CodeFix("""
            using Gpx;
            using P = Outer.Prefs;

            public static class Outer
            {
                internal sealed class Prefs { }
                internal sealed class Layout { }
                sealed class Model { }
                static object A(Context<Model> cx) => cx.{|GPX8004:Global<P>|}();
                static object? B(App? app) => app?.{|GPX8004:Global<Outer.Layout>|}();
            }
            """, """
            using Gpx;
            using P = Outer.Prefs;

            public static class Outer
            {
                internal sealed class Prefs { }
                internal sealed class Layout { }
                sealed class Model { }
                static object A(Context<Model> cx) => cx.GlobalOrDefault<P>(() => new P());
                static object? B(App? app) => app?.GlobalOrDefault<Outer.Layout>(() => new Outer.Layout());
            }
            """));

        t.Test("no fix without a usable parameterless constructor, or for UpdateGlobal", () => Verify.NoCodeFix("""
            using Gpx;

            sealed class Hidden { Hidden() { } }
            abstract class Base { }
            sealed class Sized(int size) { public int Size => size; }
            interface IPrefs { }
            sealed class Counter { public int Count; }
            static class Use
            {
                public static object A(App app) => app.{|GPX8004:Global<Hidden>|}();
                public static object B(App app) => app.{|GPX8004:Global<Base>|}();
                public static object C(App app) => app.{|GPX8004:Global<Sized>|}();
                public static object D(App app) => app.{|GPX8004:Global<IPrefs>|}();
                public static void E(App app) => app.{|GPX8004:UpdateGlobal|}((Counter c, App _) => c.Count++);
            }
            """));

        t.Test("no report: set or defaulted anywhere, public types, non-throwing reads, type-parameter reads and the async guard", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Set { }
            sealed class Defaulted { }
            public sealed class Shared { }
            sealed class Probed { }
            public class Host { protected internal sealed class Nested { } }
            static class Use
            {
                public static object A(App app) => app.Global<Set>();
                public static object B(App app) => app.Global<Defaulted>();
                public static object C(App app) => app.Global<Shared>();
                public static object D(App app) => app.Global<Host.Nested>();
                public static bool E(App app) => app.HasGlobal<Probed>() && app.TryGlobal<Probed>() is not null && app.RemoveGlobal<Probed>();
                public static T F<T>(App app) where T : class => app.Global<T>();
                public static void G(App app) => {|CS0619:app.UpdateGlobal<Set>(async (s, a) => await Task.Yield())|};
            }
            """, """
            using Gpx;

            static class Startup
            {
                public static void Run(App app)
                {
                    app.SetGlobal(new Set());
                    _ = app.GlobalOrDefault(() => new Defaulted());
                }
            }
            """));

        t.Test("a setter whose type argument is a type parameter could set any global, so nothing is reported", () => Verify.Diagnostics("""
            using Gpx;

            sealed class Prefs { }
            static class Use
            {
                public static object A(App app) => app.Global<Prefs>();
                public static void Install<G>(App app, G value) where G : class => app.SetGlobal(value);
            }
            """));

        t.Test("adversarial: a base-typed setter, another generic argument and a type in a generic class are not the global read", () => Verify.Diagnostics("""
            using Gpx;

            class Base { }
            sealed class Derived : Base { }
            sealed class Box<T> { }
            static class Holder<T> { internal sealed class Slot { } }
            static class Use
            {
                public static void Init(App app)
                {
                    app.SetGlobal<Base>(new Derived());
                    app.SetGlobal(new Box<int>());
                    app.SetGlobal(new Holder<int>.Slot());
                }
                public static object A(App app) => app.{|GPX8004:Global<Derived>|}();
                public static object B(App app) => app.{|GPX8004:Global<Box<string>>|}();
                public static object C(App app) => app.Global<Box<int>>();
                public static object D(App app) => app.{|GPX8004:Global<Holder<string>.Slot>|}();
            }
            """));

        t.Test("adversarial: with InternalsVisibleTo only a private type is reported, since a friend assembly can set the rest", () => Verify.Diagnostics("""
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Friend")]
            public static class Friendly
            {
                internal sealed class Shared { }
                sealed class Own { }
                static object A(Gpx.App app) => app.Global<Shared>();
                static object B(Gpx.App app) => app.{|GPX8004:Global<Own>|}();
            }
            """));

        t.Test("a type handed to a library that references Gpx may be set there; one handed to a library without Gpx may not", () =>
        {
            var library = CSharpCompilation.Create("Lib", [CSharpSyntaxTree.ParseText("""
                namespace Lib;
                public static class Globals
                {
                    public static void Provide<T>(Gpx.App app, T value) where T : class => app.SetGlobal(value);
                    public static void Keep<T>(T value) { }
                }
                public sealed class Slot<T> where T : class { public void Install(Gpx.App app, T value) => app.SetGlobal(value); }
                """, Compiler.ParseOptions)], Compiler.References, Compiler.Options);
            var plain = CSharpCompilation.Create("Plain", [CSharpSyntaxTree.ParseText("namespace Plain; public static class Bag { public static void Keep<T>(T value) { } }",
                Compiler.ParseOptions)], Compiler.Framework, Compiler.Options);
            var compilation = Compiler.Compile("""
                using Gpx;
                sealed class Inferred { }
                sealed class Explicit { }
                sealed class Constructed { }
                sealed class Unset { }
                static class Use
                {
                    static void Init(App app)
                    {
                        Lib.Globals.Provide(app, new Inferred());
                        Lib.Globals.Keep<Explicit[]>([]);
                        new Lib.Slot<Constructed>().Install(app, new Constructed());
                        Plain.Bag.Keep(new Unset());
                    }
                    static object A(App app) => app.Global<Inferred>();
                    static object B(App app) => app.Global<Explicit>();
                    static object C(App app) => app.Global<Constructed>();
                    static object D(App app) => app.Global<Unset>();
                }
                """).AddReferences(library.ToMetadataReference(), plain.ToMetadataReference());
            var reported = Compiler.Diagnostics(compilation).Select(Compiler.Describe).ToList();
            Assert.Equal(1, reported.Count, string.Join("\n", reported));
            Assert.True(reported[0].Contains("GPX8004") && reported[0].Contains("'Unset'"), reported[0]);
        });

        t.Test("the message names the type and the read", () =>
        {
            var compilation = Compiler.Compile("sealed class Prefs { }\nstatic class Use { static void M(Gpx.App app) => app.UpdateGlobal<Prefs>((p, _) => { }); }");
            var message = Compiler.Diagnostics(compilation).Single().GetMessage();
            Assert.True(message.Contains("'Prefs'") && message.Contains("UpdateGlobal") && message.Contains("new Prefs()"), message);
        });
    });
}
