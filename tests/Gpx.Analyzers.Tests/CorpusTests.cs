using System.Collections.Immutable;
using Gpx.Testing;
using Microsoft.CodeAnalysis;

namespace Gpx.Analyzers.Tests;

/// <summary>The false-positive corpus: every example and every src/ library compiles in memory exactly as its build does, with the SDK's
/// source generators, and must give no compiler error and no GPX diagnostic, not even a suppressed one. A rule that fires here is
/// either wrong or found a real bug; fix the code or the rule, never add a pragma just for the corpus.</summary>
public static class CorpusTests
{
    /// <summary>Projects the corpus must contain; guards against an empty or truncated analyzer-corpus.txt.</summary>
    static readonly string[] Required =
        ["examples/Workbench/Workbench.csproj", "examples/KitGallery/KitGallery.csproj", "src/Gpx/Gpx.csproj", "src/Gpx.Kit/Gpx.Kit.csproj", "src/Gpx.Components/Gpx.Components.csproj"];

    static readonly Lazy<ImmutableArray<ISourceGenerator>> s_generators = new(() =>
    {
        // The SDK generators ship next to the reference pack: packs/Microsoft.NETCore.App.Ref/<version>/analyzers/dotnet/cs.
        var reference = Corpus.Load().FrameworkReferences.FirstOrDefault(p => Path.GetFileName(p) == "System.Runtime.dll");
        if (reference is null) return [];
        string folder = Path.Combine(Path.GetDirectoryName(reference)!, "..", "..", "analyzers", "dotnet", "cs");
        return Directory.Exists(folder) ? Compiler.Generators(Directory.GetFiles(folder, "*.dll")) : [];
    });

    public static void Register(TestRegistry t) => t.Group("corpus", t =>
    {
        var corpus = Corpus.Load();
        string root = (TestFiles.SourceRoot() ?? "").Replace('\\', '/') + "/";
        t.Test("analyzer-corpus.txt lists the examples, Gpx, Gpx.Kit and Gpx.Components", () =>
        {
            Assert.True(corpus.FrameworkReferences.Count > 0, "no framework references in analyzer-corpus.txt");
            foreach (string required in Required) corpus.Project(required);
            Assert.True(s_generators.Value.Length > 0, "the SDK source generators were not found next to the reference pack");
        });
        foreach (var project in corpus.Projects.Values.OrderBy(p => p.Path, StringComparer.Ordinal))
        {
            string name = project.Path.StartsWith(root, StringComparison.Ordinal) ? project.Path[root.Length..] : Path.GetFileName(project.Path);
            t.Test($"{name} has no error and no GPX diagnostic", () =>
            {
                var compilation = corpus.Compile(project, s_generators.Value, out var generatorErrors);
                Assert.True(generatorErrors.IsEmpty, "generator errors:\n  " + string.Join("\n  ", generatorErrors.Select(Compiler.Describe)));
                var diagnostics = Compiler.Diagnostics(compilation, includeSuppressed: true);
                if (diagnostics.Length > 0)
                    Assert.Fail($"{diagnostics.Length} diagnostic(s):\n  " + string.Join("\n  ", diagnostics.Take(40).Select(Compiler.Describe)));
            });
        }
    });
}
