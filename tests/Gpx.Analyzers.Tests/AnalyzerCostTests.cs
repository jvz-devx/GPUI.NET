using System.Collections.Immutable;
using System.Diagnostics;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Gpx.Analyzers.Tests;

// The baseline of the cost measurement below: an analyzer that registers nothing, so its time is the analyzer driver's own.
// It is never loaded by a compiler, which is what the analyzer-authoring rules guard against.
#pragma warning disable RS1038, RS1041, RS1036, RS2008
[DiagnosticAnalyzer(LanguageNames.CSharp)]
sealed class NoOpAnalyzer : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor s_rule = new("NOOP0001", "No-op", "No-op", "Baseline", DiagnosticSeverity.Hidden, true);
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [s_rule];
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    }
}
#pragma warning restore RS1038, RS1041, RS1036, RS2008

/// <summary>What the GPX analyzers cost when one file is edited, the way the IDE analyzes it (docs/ANALYZERS.md, "Analyzer cost").
/// Runs only when GPX_ANALYZER_COST names an output file (scripts/gx/analyzer-cost.sh sets it); otherwise it does nothing. For the
/// largest source file of Workbench, KitGallery and Gpx.Kit it appends a comment (a fresh compilation per edit, as the IDE gets),
/// then times the compiler's semantic diagnostics for that file, a no-op analyzer, and every GPX analyzer on that file, over six
/// edits after a warm-up. Compilation-end actions are not included: the IDE runs them only for full-solution analysis.</summary>
public static class AnalyzerCostTests
{
    static double Analyze(Compilation compilation, SyntaxTree tree, ImmutableArray<DiagnosticAnalyzer> analyzers, out CompilationWithAnalyzers analyzed)
    {
        var model = compilation.GetSemanticModel(tree);
        _ = model.GetDiagnostics();
        var options = new CompilationWithAnalyzersOptions(new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty), null,
            concurrentAnalysis: true, logAnalyzerExecutionTime: true, reportSuppressedDiagnostics: false);
        analyzed = compilation.WithAnalyzers(analyzers, options);
        var clock = Stopwatch.StartNew();
        _ = analyzed.GetAnalyzerSyntaxDiagnosticsAsync(tree, CancellationToken.None).GetAwaiter().GetResult();
        _ = analyzed.GetAnalyzerSemanticDiagnosticsAsync(model, null, CancellationToken.None).GetAwaiter().GetResult();
        return clock.Elapsed.TotalMilliseconds;
    }

    static double Median(List<double> values) { values.Sort(); return values[values.Count / 2]; }

    public static void Register(TestRegistry t) => t.Test("analyzer cost: one edited file, compiler against GPX analyzers (only with GPX_ANALYZER_COST)", () =>
    {
        if (Environment.GetEnvironmentVariable("GPX_ANALYZER_COST") is not { Length: > 0 } output) return;
        var corpus = Corpus.Load();
        string runtime = corpus.FrameworkReferences.First(p => Path.GetFileName(p) == "System.Runtime.dll");
        var generators = Compiler.Generators(Directory.GetFiles(Path.Combine(Path.GetDirectoryName(runtime)!, "..", "..", "analyzers", "dotnet", "cs"), "*.dll"));
        var lines = new List<string> { $"cores {Environment.ProcessorCount}" };
        foreach (string path in new[] { "examples/Workbench/Workbench.csproj", "examples/KitGallery/KitGallery.csproj", "src/Gpx.Kit/Gpx.Kit.csproj" })
        {
            var compilation = corpus.Compile(corpus.Project(path), generators, out _);
            var tree = compilation.SyntaxTrees.Where(s => !s.FilePath.Contains("/obj/") && !s.FilePath.EndsWith(".g.cs", StringComparison.Ordinal))
                .OrderByDescending(s => s.Length).First();
            List<double> compiler = [], noop = [], gpx = [];
            var perRule = new Dictionary<string, double>(StringComparer.Ordinal);
            double callbacks = 0;
            const int edits = 6;
            for (int i = 0; i <= edits; i++)
            {
                var edited = tree.WithChangedText(tree.GetText().Replace(tree.Length, 0, $"\n// edit {i}\n"));
                var clock = Stopwatch.StartNew();
                _ = compilation.ReplaceSyntaxTree(tree, edited).GetSemanticModel(edited).GetDiagnostics();
                double bind = clock.Elapsed.TotalMilliseconds;
                double baseline = Analyze(compilation.ReplaceSyntaxTree(tree, edited), edited, [new NoOpAnalyzer()], out _);
                double rules = Analyze(compilation.ReplaceSyntaxTree(tree, edited), edited, Compiler.Analyzers, out var analyzed);
                if (i == 0) continue; // warm-up
                compiler.Add(bind); noop.Add(baseline); gpx.Add(rules);
                foreach (var analyzer in Compiler.Analyzers)
                {
                    double ms = analyzed.GetAnalyzerTelemetryInfoAsync(analyzer, CancellationToken.None).GetAwaiter().GetResult().ExecutionTime.TotalMilliseconds;
                    perRule[analyzer.GetType().Name] = perRule.GetValueOrDefault(analyzer.GetType().Name) + ms;
                    callbacks += ms;
                }
            }
            lines.Add($"{path} | {Path.GetFileName(tree.FilePath)} ({tree.GetText().Lines.Count} lines) | compiler semantic diagnostics {Median(compiler):F1} ms | " +
                $"no-op analyzer {Median(noop):F1} ms | GPX analyzers {Median(gpx):F1} ms (min {gpx.Min():F1}, max {gpx.Max():F1}), callbacks {callbacks / edits:F1} ms");
            foreach (var (name, ms) in perRule.OrderByDescending(p => p.Value).Take(5))
                lines.Add($"  {name} {ms / edits:F2} ms");
        }
        File.WriteAllLines(output, lines);
    });
}
