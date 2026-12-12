using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Gpx.Analyzers.Tests;

/// <summary>A project's compile inputs as MSBuild evaluated them (Corpus.targets).</summary>
public sealed class CorpusProject(string path)
{
    public string Path { get; } = path;
    public string AssemblyName { get; set; } = "";
    public bool ArchitectureChecks { get; set; }
    public bool AotChecks { get; set; }
    public string OutputType { get; set; } = "Library";
    public List<string> Defines { get; } = [];
    /// <summary>NoWarn IDs, suppressed as the build suppresses them (GPXRENDER, the experimental renderer API, is one).</summary>
    public List<string> NoWarn { get; } = [];
    public bool Unsafe { get; set; }
    public bool Nullable { get; set; }
    public List<string> References { get; } = [];
    public List<string> Sources { get; } = [];
    /// <summary>Implicit and explicit <c>&lt;Using&gt;</c> items as global using directives.</summary>
    public List<string> GlobalUsings { get; } = [];
}

/// <summary>analyzer-corpus.txt, written by Gpx.Analyzers.Tests.csproj at build time: every example and src/ project's compile inputs
/// and this test project's .NET reference assemblies.</summary>
public sealed class Corpus
{
    public Dictionary<string, CorpusProject> Projects { get; } = new(StringComparer.Ordinal);
    public List<string> FrameworkReferences { get; } = [];

    static readonly Lazy<Corpus> s_corpus = new(Read);

    public static Corpus Load() => s_corpus.Value;

    // Test IDs belong to the checkout MSBuild evaluated, not the output directory.
    public string SourceRoot
    {
        get
        {
            const string core = "src/Gpx/Gpx.csproj";
            return Project(core).Path[..^core.Length];
        }
    }

    static Corpus Read()
    {
        var corpus = new Corpus();
        string file = System.IO.Path.Combine(AppContext.BaseDirectory, "analyzer-corpus.txt");
        if (!File.Exists(file)) return corpus;
        foreach (string line in File.ReadLines(file))
        {
            var parts = line.Split('|');
            if (parts.Length < 3) continue;
            if (parts[0].Length == 0)
            {
                if (parts[1] == "framework") corpus.FrameworkReferences.Add(parts[2]);
                continue;
            }
            string key = Normalize(parts[0]);
            if (!corpus.Projects.TryGetValue(key, out var project)) corpus.Projects[key] = project = new CorpusProject(key);
            string value = parts[2];
            switch (parts[1])
            {
                case "assembly": project.AssemblyName = value; break;
                case "architecture": project.ArchitectureChecks |= value == "Gpx.Architecture.Analyzers"; break;
                case "aot": project.AotChecks = parts.Length == 5 && parts.Skip(2).All(v => string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)); break;
                case "output": project.OutputType = value; break;
                case "define": project.Defines.AddRange(value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "nowarn": project.NoWarn.AddRange(value.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "unsafe": project.Unsafe = value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "nullable": project.Nullable = value.Equals("enable", StringComparison.OrdinalIgnoreCase); break;
                case "ref": project.References.Add(Normalize(value)); break;
                case "compile": if (!project.Sources.Contains(value)) project.Sources.Add(value); break;
                case "using":
                    string alias = parts.Length > 3 ? parts[3] : "", isStatic = parts.Length > 4 ? parts[4] : "";
                    project.GlobalUsings.Add(alias.Length > 0 ? $"global using {alias} = global::{value};"
                        : isStatic.Equals("true", StringComparison.OrdinalIgnoreCase) ? $"global using static global::{value};" : $"global using global::{value};");
                    break;
            }
        }
        return corpus;
    }

    static string Normalize(string path) => System.IO.Path.GetFullPath(path).Replace('\\', '/');

    /// <summary>The project at <paramref name="repoRelativePath"/> (e.g. examples/Counter/Counter.csproj).</summary>
    public CorpusProject Project(string repoRelativePath) =>
        Projects.Values.FirstOrDefault(p => p.Path.EndsWith("/" + repoRelativePath, StringComparison.Ordinal))
        ?? throw new InvalidOperationException($"{repoRelativePath} is not in analyzer-corpus.txt ({Projects.Count} projects).");

    /// <summary>The assembly names <paramref name="project"/> references, directly or through other projects.</summary>
    public IEnumerable<string> ReferenceClosure(CorpusProject project)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>(project.References);
        while (stack.Count > 0)
        {
            string path = stack.Pop();
            if (!seen.Add(path) || !Projects.TryGetValue(path, out var reference)) continue;
            yield return reference.AssemblyName;
            foreach (string next in reference.References) stack.Push(next);
        }
    }

    readonly Dictionary<string, MetadataReference> _inMemory = new(StringComparer.Ordinal);

    /// <summary>The built assembly next to the test binary, or, for a project this binary does not reference (an example referenced by
    /// its UI tests), that project compiled in memory.</summary>
    MetadataReference Reference(string assemblyName, ImmutableArray<ISourceGenerator> generators)
    {
        if (File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll"))) return Compiler.GpxAssembly(assemblyName);
        lock (_inMemory)
        {
            if (_inMemory.TryGetValue(assemblyName, out var cached)) return cached;
            var project = Projects.Values.FirstOrDefault(p => p.AssemblyName == assemblyName)
                ?? throw new InvalidOperationException($"{assemblyName} is neither next to the test binary nor in analyzer-corpus.txt");
            return _inMemory[assemblyName] = Compile(project, generators, out _).ToMetadataReference();
        }
    }

    /// <summary>Compiles <paramref name="project"/> as its build does: same sources, defines, global usings, NoWarn, nullable and unsafe
    /// settings and output kind, against the framework and its referenced Gpx assemblies, with the SDK's source generators run.</summary>
    public CSharpCompilation Compile(CorpusProject project, ImmutableArray<ISourceGenerator> generators, out ImmutableArray<Diagnostic> generatorErrors)
    {
        var parse = Compiler.ParseOptions.WithPreprocessorSymbols(project.Defines);
        var trees = project.Sources.Select(f => CSharpSyntaxTree.ParseText(SourceText.From(File.ReadAllText(f)), parse, f))
            .Append(CSharpSyntaxTree.ParseText(string.Join("\n", project.GlobalUsings), parse, project.AssemblyName + ".GlobalUsings.g.cs"));
        var references = Compiler.Framework.Concat(ReferenceClosure(project).Distinct().Select(name => Reference(name, generators)));
        var options = Compiler.Options
            .WithOutputKind(project.OutputType.Equals("Exe", StringComparison.OrdinalIgnoreCase) ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary)
            .WithNullableContextOptions(project.Nullable ? NullableContextOptions.Enable : NullableContextOptions.Disable)
            .WithAllowUnsafe(project.Unsafe)
            .WithSpecificDiagnosticOptions(project.NoWarn.Distinct().Select(id => KeyValuePair.Create(id, ReportDiagnostic.Suppress)));
        var compilation = CSharpCompilation.Create(project.AssemblyName, trees, references, options);
        CSharpGeneratorDriver.Create(generators, parseOptions: parse).RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);
        generatorErrors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToImmutableArray();
        return (CSharpCompilation)generated;
    }
}
