using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Gpx.Analyzers.Tests;

/// <summary>GPX6008: an application that creates a Kit overlay and never calls Kit.Root. A compilation-end rule, so the probes are
/// compiled as console applications (the shared harness compiles libraries, where the rule stays off).</summary>
public static class Gpx6008Tests
{
    const string Usings = "using Gpx;\nusing Gpx.ComponentKit;\n";
    const string Main = "\nstatic class Program { static void Main() { } }\n";

    public static void Register(TestRegistry t)
    {
        t.Group("GPX6008", t =>
        {
            t.Test("an app with overlays and no Kit.Root is reported once, at the first overlay in file order", () => Exe(
                Usings + """
                sealed class Shell : IRender<Shell>
                {
                    bool _open;
                    public IIntoElement Render(Window w, Context<Shell> cx) =>
                        Ui.Div().Child(Kit.{|GPX6008:Popover|}("more", "More")).Child(Kit.Dialog("confirm", _open).Title("Delete?"));
                }
                """ + Main,
                Usings + """
                static class Menus
                {
                    public static IIntoElement Build() => Kit.CommandPalette("palette", true);
                    public static IIntoElement Other() => Kit.Select("theme", null);
                }
                """));

            t.Test("each overlay factory counts: Dialog, ContextMenu, DropdownMenu, Select, Popover, Tooltip, CommandPalette", () =>
            {
                foreach (string factory in new[] { "Dialog(\"d\", true)", "ContextMenu(\"m\", Ui.Div())", "DropdownMenu(\"dd\", \"File\")", "Select(\"s\", null)",
                             "Popover(\"p\", \"More\")", "Tooltip(\"t\", Ui.Div(), \"Hint\")", "CommandPalette(\"c\", false)" })
                {
                    string name = factory.Substring(0, factory.IndexOf('('));
                    Exe(Usings + $$"""
                        static class Views { public static IIntoElement Build() => Kit.{|GPX6008:{{name}}|}{{factory.Substring(name.Length)}}; }
                        """ + Main);
                }
            });

            t.Test("Kit.Root or new KitRoot anywhere in the app, a library, and an app with only buttons are not reported", () =>
            {
                string overlays = Usings + """
                    sealed class Shell : IRender<Shell>
                    {
                        public IIntoElement Render(Window w, Context<Shell> cx) => Ui.Div().Child(Kit.Dialog("confirm", true));
                    }
                    """;
                Exe(overlays, Usings + "static class Root { public static IIntoElement Wrap(IIntoElement e) => Kit.Root(e); }" + Main);
                Exe(overlays, Usings + "static class Root { public static IIntoElement Wrap(IIntoElement e) => new Gpx.ComponentKit.Base.KitRoot(e); }" + Main);
                Verify.Diagnostics(overlays);   // a library: the root may live in the app that uses it
                Exe(Usings + "static class Views { public static IIntoElement Build() => Kit.Button(\"Save\"); }" + Main);
            });

            t.Test("a referenced library that uses Kit may hold the root and silences it; one that uses only Gpx does not", () =>
            {
                string app = Usings + "static class Views { public static IIntoElement Build() => Kit.Dialog(\"d\", true); }" + Main;
                var kitLibrary = Library("KitShell", Usings + "public static class Shell { public static IIntoElement Wrap(IIntoElement e) => Kit.Root(e); }");
                var kitButNoRoot = Library("KitParts", Usings + "public static class Parts { public static IIntoElement Save() => Kit.Button(\"Save\"); }");
                var gpxLibrary = Library("Plain", Usings + "public static class Layout { public static IIntoElement Row() => Ui.Div(); }");
                Assert.Equal(0, Diagnostics(true, [kitLibrary], app).Count(d => d.Id == "GPX6008"));
                Assert.Equal(0, Diagnostics(true, [kitButNoRoot], app).Count(d => d.Id == "GPX6008"));
                Assert.Equal(1, Diagnostics(true, [gpxLibrary], app).Count(d => d.Id == "GPX6008"));
            });

            t.Test("adversarial: the report survives spellings and placements, and any root or Kit library silences it", () => Prop.ForAll(Case, c =>
            {
                var diagnostics = Diagnostics(c.Exe, c.References, c.Source);
                var other = diagnostics.Where(d => d.Id != "GPX6008").ToList();
                Assert.True(other.Count == 0, "unexpected diagnostics:\n  " + string.Join("\n  ", other.Select(Compiler.Describe)) + "\n" + c.Source);
                Assert.Equal(c.Expected ? 1 : 0, diagnostics.Count(d => d.Id == "GPX6008"), c.Source);
            }, cases: 80));
        });
    }

    sealed record OverlayCase(string Source, bool Exe, MetadataReference[] References, string Library, bool Expected)
    {
        public override string ToString() => (Exe ? "exe" : "library") + (Expected ? " expected" : " clean") + " referencing " + Library + "\n" + Source;
    }

    static OverlayCase Case(Gen g)
    {
        var (name, args) = g.Pick(("Dialog", "(\"d\", true)"), ("Popover", "(\"p\", \"More\")"), ("Select", "(\"s\", \"a\")"),
            ("Tooltip", "(\"t\", Ui.Div(), \"Hint\")"), ("CommandPalette", "(\"c\", false)"), ("DropdownMenu", "(\"dd\", \"File\")"));
        string staticUsing = "";
        string call = g.Pick(0, 1, 2) switch
        {
            0 => $"Kit.{name}{args}",
            1 => $"global::Gpx.ComponentKit.Kit.{name}{args}",
            _ => (staticUsing = "using static Gpx.ComponentKit.Kit;\n") is { } ? $"{name}{args}" : "",
        };
        string placement = g.Pick(
            "sealed class V : IRender<V> {{ public IIntoElement Render(Window w, Context<V> cx) => Ui.Div().Child({0}); }}",
            "static class H {{ public static IIntoElement Make() {{ var o = {0}; return o; }} }}",
            "static class H {{ static readonly Func<IIntoElement> s_make = () => {0}; }}",
            "sealed class V : IRender<V> {{ public IIntoElement Render(Window w, Context<V> cx) {{ if (w.IsClosed) return Ui.Div(); return {0}; }} }}");
        var (root, hasRoot) = g.Pick(("", false), ("static class R { public static IIntoElement W(IIntoElement e) => Kit.Root(e); }", true),
            ("static class R { public static IIntoElement W(IIntoElement e) => new Gpx.ComponentKit.Base.KitRoot(e); }", true));
        bool exe = g.Chance(0.75);
        // A project reference: none, a Gpx-only library (the app still owns the root), or a Kit library (it may hold the root).
        var (library, kitLibrary) = g.Pick(("nothing", false), ("a Gpx-only library", false), ("a Kit library", true));
        MetadataReference[] references = library switch
        {
            "a Gpx-only library" => [s_plainLibrary.Value],
            "a Kit library" => [s_kitLibrary.Value],
            _ => [],
        };
        string source = Usings + staticUsing + string.Format(placement, call) + "\n" + root + (exe ? Main : "");
        return new OverlayCase(source, exe, references, library, exe && !hasRoot && !kitLibrary);
    }

    /// <summary>Like <see cref="Verify.Diagnostics"/>, for files compiled into a console application.</summary>
    static void Exe(params string[] markup)
    {
        var parsed = markup.Select(Markup.Parse).ToArray();
        var expected = parsed.SelectMany((p, i) => p.Expected.Select(e => $"{e.Id} Probe{i}.cs {e.Span} '{p.Source.Substring(e.Span.Start, e.Span.Length)}'")).ToList();
        var diagnostics = Diagnostics(true, [], parsed.Select(p => p.Source).ToArray());
        var actual = diagnostics.Select(d => $"{d.Id} {d.Location.SourceTree?.FilePath} {d.Location.SourceSpan} '{d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan)}'").ToList();
        if (!expected.SequenceEqual(actual))
            Assert.Fail("diagnostics differ\n  expected:\n    " + string.Join("\n    ", expected) +
                        "\n  actual:\n    " + string.Join("\n    ", diagnostics.Select(Compiler.Describe)));
    }

    static System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics(bool exe, MetadataReference[] references, params string[] sources)
    {
        var compilation = Compiler.Compile(sources).AddReferences(references);
        if (exe) compilation = compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.ConsoleApplication));
        return Compiler.Diagnostics(compilation);
    }

    static readonly Lazy<MetadataReference> s_kitLibrary = new(() =>
        Library("KitShell", Usings + "public static class Shell { public static IIntoElement Wrap(IIntoElement e) => Kit.Root(e); }"));
    static readonly Lazy<MetadataReference> s_plainLibrary = new(() =>
        Library("Plain", Usings + "public static class Layout { public static IIntoElement Row() => Ui.Div(); }"));

    /// <summary>A library compiled to a real image, so its assembly references are the ones it uses, as in a project reference.</summary>
    static MetadataReference Library(string name, string source)
    {
        var compilation = Compiler.Compile(source).WithAssemblyName(name);
        using var stream = new System.IO.MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, "library does not compile:\n  " + string.Join("\n  ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }
}
