using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Gpx.Analyzers.Tests;

/// <summary>In-memory C# compilations against the real built Gpx assemblies, analysed with every GPX analyzer.
/// <para><see cref="Compile(string[])"/> compiles sources against the .NET reference assemblies of the pinned SDK plus Gpx,
/// Gpx.Components and Gpx.Kit (the copies next to this test binary). <see cref="Diagnostics"/> returns what a test asserts on:
/// every compiler error, every GPX diagnostic and every analyzer crash (AD0001), in source order. Analyzers and code fixes are
/// discovered by reflection, so a new rule is picked up without registering it here.</para></summary>
public static class Compiler
{
    /// <summary>The C# version of the repo (LangVersion=latest).</summary>
    public static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    /// <summary>A class library with nullable annotations and unsafe code allowed, like the repo's projects.</summary>
    public static readonly CSharpCompilationOptions Options = new(OutputKind.DynamicallyLinkedLibrary,
        nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true);

    /// <summary>Framework reference assemblies plus Gpx, Gpx.Components and Gpx.Kit.</summary>
    public static ImmutableArray<MetadataReference> References => s_references.Value;

    /// <summary>Every <c>[DiagnosticAnalyzer]</c> in Gpx.Analyzers.</summary>
    public static ImmutableArray<DiagnosticAnalyzer> Analyzers { get; } = Discover<DiagnosticAnalyzer>(typeof(GpxRules).Assembly);

    /// <summary>Every <c>[ExportCodeFixProvider]</c> in Gpx.Analyzers.CodeFixes.</summary>
    public static ImmutableArray<CodeFixProvider> CodeFixes { get; } = Discover<CodeFixProvider>(typeof(global::Gpx.Analyzers.CodeFixes.UseSpawnCodeFix).Assembly);

    static readonly Lazy<ImmutableArray<MetadataReference>> s_references = new(() =>
        Framework.Concat(new[] { "Gpx", "Gpx.Components", "Gpx.Kit" }.Select(GpxAssembly)).ToImmutableArray());

    /// <summary>The .NET reference assemblies this test project compiled against (from analyzer-corpus.txt, written at build time),
    /// or the running runtime's assemblies when that file is missing.</summary>
    public static ImmutableArray<MetadataReference> Framework => s_framework.Value;

    static readonly Lazy<ImmutableArray<MetadataReference>> s_framework = new(() =>
    {
        var paths = Corpus.Load().FrameworkReferences;
        if (paths.Count == 0)
            paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Where(p => Path.GetFileName(p) is var n && (n.StartsWith("System.") || n is "mscorlib.dll" or "netstandard.dll")).ToList();
        return paths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();
    });

    static readonly Dictionary<string, MetadataReference> s_gpx = new(StringComparer.Ordinal);

    /// <summary>The built assembly <paramref name="name"/> (Gpx, Gpx.Kit, Gpx.Platform.Linux, Gpx.TestKit, ...) next to this binary.</summary>
    public static MetadataReference GpxAssembly(string name)
    {
        lock (s_gpx)
        {
            if (!s_gpx.TryGetValue(name, out var reference))
            {
                string path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
                if (!File.Exists(path)) throw new FileNotFoundException($"{name}.dll is not next to the test binary; add a ProjectReference.", path);
                s_gpx[name] = reference = MetadataReference.CreateFromFile(path);
            }
            return reference;
        }
    }

    /// <summary>The SDK's implicit usings (ImplicitUsings=enable in Directory.Build.props) plus Gpx, as one file. Every compilation and
    /// test document gets it, so probes read like repo code.</summary>
    public const string GlobalUsings =
        "global using global::System;\nglobal using global::System.Collections.Generic;\nglobal using global::System.IO;\n" +
        "global using global::System.Linq;\nglobal using global::System.Net.Http;\nglobal using global::System.Threading;\n" +
        "global using global::System.Threading.Tasks;\n";

    /// <summary>The <see cref="GlobalUsings"/> file.</summary>
    public static SyntaxTree GlobalUsingsTree() => CSharpSyntaxTree.ParseText(GlobalUsings, ParseOptions, "GlobalUsings.g.cs");

    /// <summary>Parses each source as its own file (Probe0.cs, Probe1.cs, ...) and compiles them into one library.</summary>
    public static CSharpCompilation Compile(params string[] sources) =>
        Compile(sources.Select((s, i) => CSharpSyntaxTree.ParseText(s, ParseOptions, $"Probe{i}.cs")));

    /// <summary>Compiles the trees and <see cref="GlobalUsings"/> into one library named Probe against <see cref="References"/>.</summary>
    public static CSharpCompilation Compile(IEnumerable<SyntaxTree> trees) =>
        CSharpCompilation.Create("Probe", trees.Append(GlobalUsingsTree()), References, Options);

    /// <summary>Compiler errors, GPX diagnostics (including suppressed ones when <paramref name="includeSuppressed"/>) and analyzer
    /// crashes (AD0001), ordered by file and position.</summary>
    public static ImmutableArray<Diagnostic> Diagnostics(Compilation compilation, bool includeSuppressed = false) =>
        Diagnostics(compilation, concurrent: true, includeSuppressed);

    /// <summary><see cref="Diagnostics(Compilation, bool)"/> with the driver's concurrent execution on or off.</summary>
    public static ImmutableArray<Diagnostic> Diagnostics(Compilation compilation, bool concurrent, bool includeSuppressed)
    {
        var analyzed = compilation.WithAnalyzers(Analyzers, AnalyzerOptions(concurrent, includeSuppressed));
        var analyzer = analyzed.GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        return compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            .Concat(analyzer.Where(IsRelevant))
            .OrderBy(d => d.Location.SourceTree?.FilePath, StringComparer.Ordinal).ThenBy(d => d.Location.SourceSpan.Start).ThenBy(d => d.Id)
            .ToImmutableArray();
    }

    /// <summary>The GPX diagnostics of each tree, analysed one file at a time in the order given, on one analyzer session (as an IDE
    /// analyses open documents): compilation-start state is shared between the files, so analysis order can show up in the result.</summary>
    public static ImmutableArray<Diagnostic> DiagnosticsPerTree(Compilation compilation, IEnumerable<SyntaxTree> order, bool concurrent)
    {
        var crashes = new System.Collections.Concurrent.ConcurrentBag<string>();
        var options = new CompilationWithAnalyzersOptions(new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty),
            onAnalyzerException: (exception, analyzer, diagnostic) => crashes.Add($"{analyzer.GetType().Name}: {exception}"),
            concurrentAnalysis: concurrent, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: false);
        var analyzed = compilation.WithAnalyzers(Analyzers, options);
        var all = ImmutableArray.CreateBuilder<Diagnostic>();
        foreach (var tree in order)
        {
            var found = analyzed.GetAnalyzerSemanticDiagnosticsAsync(analyzed.Compilation.GetSemanticModel(tree), null, CancellationToken.None).GetAwaiter().GetResult();
            all.AddRange(found.Where(IsRelevant));
        }
        if (!crashes.IsEmpty) throw new Gpx.Testing.AssertionException("analyzer crashed:\n" + string.Join("\n", crashes));
        return all.OrderBy(d => d.Location.SourceTree?.FilePath, StringComparer.Ordinal).ThenBy(d => d.Location.SourceSpan.Start).ThenBy(d => d.Id)
            .ToImmutableArray();
    }

    static CompilationWithAnalyzersOptions AnalyzerOptions(bool concurrent, bool includeSuppressed) =>
        new(new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty), onAnalyzerException: null,
            concurrentAnalysis: concurrent, logAnalyzerExecutionTime: false, reportSuppressedDiagnostics: includeSuppressed);

    /// <summary>True for diagnostics tests assert on: errors, GPX rules and analyzer crashes.</summary>
    public static bool IsRelevant(Diagnostic d) => d.Severity == DiagnosticSeverity.Error || IsRule(d.Id) || d.Id == "AD0001";

    /// <summary>A GPX analyzer rule ID (GPXnnnn); GPXRENDER, the experimental-API ID, is not one.</summary>
    public static bool IsRule(string id) => id.Length == 7 && id.StartsWith("GPX", StringComparison.Ordinal) && id.Skip(3).All(char.IsAsciiDigit);

    /// <summary>One line per diagnostic: <c>ID file(line,col): 'source text' message</c>.</summary>
    public static string Describe(Diagnostic d)
    {
        var span = d.Location.GetLineSpan();
        string text = d.Location.SourceTree?.GetText().ToString(d.Location.SourceSpan) ?? "";
        return $"{d.Id} {span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1}): '{text}' {d.GetMessage()}";
    }

    static ImmutableArray<T> Discover<T>(Assembly assembly) where T : class =>
        assembly.GetTypes().Where(t => typeof(T).IsAssignableFrom(t) && !t.IsAbstract &&
                (t.IsDefined(typeof(DiagnosticAnalyzerAttribute)) || t.IsDefined(typeof(ExportCodeFixProviderAttribute))))
            .OrderBy(t => t.FullName, StringComparer.Ordinal).Select(t => (T)Activator.CreateInstance(t)!).ToImmutableArray();

    /// <summary>Loads source generators (the SDK's LibraryImport, Regex and JSON generators) from analyzer DLLs, resolving their
    /// sibling dependencies from the same folder.</summary>
    public static ImmutableArray<ISourceGenerator> Generators(IEnumerable<string> paths)
    {
        var loader = new Loader();
        return paths.SelectMany(p => new AnalyzerFileReference(p, loader).GetGenerators(LanguageNames.CSharp)).ToImmutableArray();
    }

    sealed class Loader : IAnalyzerAssemblyLoader
    {
        readonly HashSet<string> _folders = new(StringComparer.Ordinal);

        public void AddDependencyLocation(string fullPath)
        {
            lock (_folders)
                if (_folders.Add(Path.GetDirectoryName(fullPath)!))
                {
                    string folder = Path.GetDirectoryName(fullPath)!;
                    AssemblyLoadContext.Default.Resolving += (context, name) =>
                    {
                        string candidate = Path.Combine(folder, name.Name + ".dll");
                        return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
                    };
                }
        }

        public Assembly LoadFromPath(string fullPath)
        {
            AddDependencyLocation(fullPath);
            var name = AssemblyName.GetAssemblyName(fullPath);
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => AssemblyName.ReferenceMatchesDefinition(a.GetName(), name) && a.GetName().Version == name.Version)
                ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(fullPath);
        }
    }
}
