using Gpx.Architecture;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Gpx.Analyzers.Tests;

static class ArchitectureTests
{
    static readonly Lazy<MetadataReference[]> Framework = new(() =>
        Corpus.Load().FrameworkReferences.Select(p => MetadataReference.CreateFromFile(p)).ToArray());

    static CSharpCompilation Library(string name, string source) =>
        CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(source, Compiler.ParseOptions)], Framework.Value, Compiler.Options);

    static void Check(CSharpCompilation compilation, params string[] expected)
    {
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(e => e.ToString())));
        var diagnostics = compilation.WithAnalyzers([new ArchitectureAnalyzer()]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        Assert.SequenceEqual(expected.Order(), diagnostics.Select(d => d.Id).Order(), string.Join("\n", diagnostics));
    }

    public static void Register(TestRegistry t) => t.Group("architecture", t =>
    {
        t.Test("runtime projects keep their dependency direction and build guards", () =>
        {
            var corpus = Corpus.Load();
            string src = corpus.SourceRoot + "src/";
            var libraries = corpus.Projects.Values.Where(p => p.Path.StartsWith(src, StringComparison.Ordinal)
                && p.AssemblyName != "Gpx.Templates").ToDictionary(p => p.Path);
            Assert.True(libraries.Count >= 12, "Missing runtime projects in MSBuild corpus");
            foreach (var project in libraries.Values)
            {
                Assert.True(project.ArchitectureChecks, $"Missing private architecture analyzer: {project.Path}");
                Assert.True(project.AotChecks, $"Keep Native AOT and trim analysis enabled in {project.Path}");
                foreach (string edge in project.References)
                    Assert.True(libraries.TryGetValue(edge, out var dependency) &&
                        ArchitectureAnalyzer.Allows(project.AssemblyName, dependency.AssemblyName), $"{project.AssemblyName} -> {edge}");
                Assert.False(corpus.ReferenceClosure(project).Contains(project.AssemblyName), $"Cycle through {project.AssemblyName}");
            }
        });

        t.Test("core and platform siblings reject even unused backend references", () =>
        {
            var linux = Library("Gpx.Platform.Linux", "public class Linux {}").ToMetadataReference();
            Check(Library("Gpx", "").AddReferences(linux), "GPA001");
            Check(Library("Gpx.Platform.Windows", "").AddReferences(linux), "GPA001");
            Check(Library("Gpx.Desktop", "").AddReferences(linux));
        });

        t.Test("state owners reject exposed fields setters and writable refs", () =>
        {
            Check(Library("Gpx", """
                namespace Gpx;
                internal class WindowPointer {
                    public int Bad;
                    public readonly System.Collections.Generic.List<int> Items = new();
                    public int[] Buffer { get; } = new int[10];
                    internal int Mutable { get; set; }
                    private int position;
                    public ref int Leak => ref position;
                    public int X { get; private set; }
                    public readonly int Good;
                    public void Move(int x) { X = x; position = x; }
                }
                """), "GPA002", "GPA002", "GPA002", "GPA002", "GPA002");
        });

        t.Test("frame loops and UI waits distinguish deferred callbacks and cheap values", () =>
        {
            Check(Library("Gpx.Kit", """
                using System;
                using System.Collections.Generic;
                using System.Threading;
                using System.Threading.Tasks;
                class Control {
                    void Render(Task<int> task) {
                        Thread.Sleep(1);
                        task.Wait();
                        _ = task.Result;
                        _ = task.GetAwaiter().GetResult();
                        Action later = () => task.Wait();
                        var items = new List<int>();
                        foreach (var item in items) {
                            _ = new List<int>();
                            _ = new byte[item];
                            _ = new DateTime();
                        }
                    }
                    void Worker(Task task) => task.Wait();
                }
                """), "GPA003", "GPA003", "GPA003", "GPA003", "GPA004", "GPA004");
        });

        t.Test("private reflection is rejected and public type metadata stays usable", () =>
            Check(Library("Gpx", """
                using System.Reflection;
                class Probe {
                    void Read() {
                        _ = typeof(Probe).GetField("_value", BindingFlags.Instance | BindingFlags.NonPublic);
                        _ = typeof(Probe).GetFields(BindingFlags.Instance | BindingFlags.Public);
                        _ = GetType().Name;
                    }
                }
                """), "GPA007"));

        t.Test("app units reach each other only through AppCore", () =>
        {
            Check(Library("Gpx", """
                namespace Gpx;
                class AppCore {
                    public readonly AppWindows WindowRegistry = new();
                    public int WindowCount => WindowRegistry.Count;
                    public void Quit() {}
                }
                sealed class AppWindows { public int Count => 0; }
                sealed class AppGlobals { public void Set() {} }
                sealed class AppLifecycle(AppCore core) {
                    readonly AppGlobals _globals = new();
                    int Open() => core.WindowRegistry.Count;
                    void Close() { var registry = core.WindowRegistry; _globals.Set(); }
                    int Fine() { core.Quit(); Fine2(); return core.WindowCount; }
                    void Fine2() {}
                }
                """), "GPA008", "GPA008", "GPA008", "GPA008");
        });

        t.Test("subsystem complexity counts decisions and distinct services", () =>
        {
            string branches = string.Concat(Enumerable.Repeat("if (x > 0) x--;", 31));
            Check(Library("Gpx", $$"""
                namespace Gpx;
                interface A {} interface B {} interface C {} interface D {} interface E {} interface F {} interface G {}
                class WindowImages {
                    public WindowImages(A a, B b, C c, D d, E e, F f, G g) {}
                    public void Process(int x) { {{branches}} }
                }
                """), "GPA005", "GPA006");
        });
    });
}
