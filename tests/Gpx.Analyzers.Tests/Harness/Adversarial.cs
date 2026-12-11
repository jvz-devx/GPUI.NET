using System.Collections.Immutable;
using Gpx.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Gpx.Analyzers.Tests;

/// <summary>One adversarial run: the file after the transformations, which of them applied, and the rejections each site got.</summary>
public sealed record AdversarialRun(string Source, IReadOnlyList<string> Applied, ImmutableArray<Diagnostic> Diagnostics, ImmutableArray<TextSpan> Sites)
{
    public override string ToString() => $"[{string.Join(" > ", Applied)}]\n{Source}";
}

/// <summary>Runs <see cref="Transformations"/> over a probe and checks a rule's invariant on the result.
/// <list type="bullet">
/// <item><see cref="Rejected"/>: every site (the call that a rejection diagnostic covers in the original probe) still gets exactly one
/// diagnostic from <c>ids</c>, and the file has no other error or GPX diagnostic.</item>
/// <item><see cref="Clean"/>: the file still has no error and no GPX diagnostic.</item>
/// </list>
/// A rule test drives these through <c>Prop.ForAll</c> with <see cref="Generate"/>, so a failure names the transformations, the seed and
/// the transformed source.</summary>
public static class Adversarial
{
    /// <summary>Marks a site: an invocation or object creation whose diagnostic the run tracks.</summary>
    public static readonly SyntaxAnnotation Site = new("gpx-adversarial-site");

    /// <summary>A probe and a random sequence of one to <paramref name="maxSteps"/> transformations from <paramref name="pool"/>.</summary>
    public static (string Source, Transformation[] Steps, Gen Random) Generate(Gen g, IReadOnlyList<string> sources, IReadOnlyList<Transformation> pool, int maxSteps = 3)
    {
        string source = sources[g.Int(0, sources.Count - 1)];
        var steps = Enumerable.Range(0, g.Int(1, maxSteps)).Select(_ => pool[g.Int(0, pool.Count - 1)]).ToArray();
        return (source, steps, new Gen(g.NextULong()));
    }

    /// <summary>Annotates the sites of <paramref name="source"/> (the innermost call around each diagnostic in <paramref name="ids"/>)
    /// and applies <paramref name="steps"/> in order; a step that does not apply is skipped. Each step's output must print and re-parse
    /// to the same tree.</summary>
    public static AdversarialRun Run(string source, IEnumerable<Transformation> steps, Gen random, ISet<string> ids)
    {
        var tree = Parse(source);
        var root = (CompilationUnitSyntax)tree.GetRoot();
        var sites = Compiler.Diagnostics(Compiler.Compile([tree])).Where(d => ids.Contains(d.Id) && d.Location.SourceTree == tree)
            .Select(d => root.FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true).AncestorsAndSelf()
                .First(n => n is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax))
            .Distinct().ToList();
        root = root.ReplaceNodes(sites, (_, rewritten) => rewritten.WithAdditionalAnnotations(Site));
        var applied = new List<string>();
        foreach (var step in steps)
        {
            if (step.Apply(Context(root, random)) is not { } next) continue;
            var reparsed = Parse(next.ToFullString()).GetRoot();
            if (FirstDifference(reparsed, next) is { } difference)
                throw new AssertionException($"'{step.Name}' produced text that parses differently ({difference}):\n{next.ToFullString()}");
            root = next;
            applied.Add(step.Name);
        }
        string text = root.ToFullString();
        var final = Parse(text);
        return new AdversarialRun(text, applied, Compiler.Diagnostics(Compiler.Compile([final])),
            root.GetAnnotatedNodes(Site).Select(n => n.Span).ToImmutableArray());
    }

    /// <summary>Every site has exactly one diagnostic from <paramref name="ids"/>, and nothing else is reported.</summary>
    public static void Rejected(AdversarialRun run, ISet<string> ids)
    {
        Assert.True(run.Sites.Length > 0, "the probe has no site\n" + run);
        var perSite = new int[run.Sites.Length];
        var unexpected = new List<Diagnostic>();
        foreach (var d in run.Diagnostics)
        {
            int site = -1;
            if (ids.Contains(d.Id) && d.Location.SourceTree?.FilePath == "Probe0.cs")
                for (int i = 0; i < run.Sites.Length; i++)
                    if (run.Sites[i].IntersectsWith(d.Location.SourceSpan) && (site < 0 || run.Sites[i].Length < run.Sites[site].Length)) site = i;
            if (site < 0) unexpected.Add(d);
            else perSite[site]++;
        }
        if (unexpected.Count > 0 || perSite.Any(n => n != 1))
            Assert.Fail($"rejections per site [{string.Join(", ", perSite)}], unexpected:\n  {string.Join("\n  ", unexpected.Select(Compiler.Describe))}\n" +
                        $"all:\n  {string.Join("\n  ", run.Diagnostics.Select(Compiler.Describe))}\n{run}");
    }

    /// <summary>No error and no GPX diagnostic.</summary>
    public static void Clean(AdversarialRun run)
    {
        if (run.Diagnostics.Length > 0)
            Assert.Fail($"{run.Diagnostics.Length} diagnostic(s):\n  {string.Join("\n  ", run.Diagnostics.Select(Compiler.Describe))}\n{run}");
    }

    /// <summary>The first place where two trees differ in structure (node and token kinds, nesting depth) or token text, ignoring
    /// trivia; null when they are the same tree. SyntaxFactory.AreEquivalent(topLevel: false) is not used: it reported some blocks
    /// built with SyntaxFactory.Block as different from the same text parsed, although every node and token in them matched by kind,
    /// nesting depth and text.</summary>
    static string? FirstDifference(SyntaxNode parsed, SyntaxNode built)
    {
        static List<(SyntaxNodeOrToken Item, int Depth)> Walk(SyntaxNode root) =>
            root.DescendantNodesAndTokensAndSelf().Select(n => (n, n.IsNode ? n.AsNode()!.Ancestors().Count() : n.AsToken().Parent!.Ancestors().Count() + 1)).ToList();
        var a = Walk(parsed);
        var b = Walk(built);
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            if (!a[i].Item.IsKind(b[i].Item.Kind()) || a[i].Depth != b[i].Depth || a[i].Item.IsMissing != b[i].Item.IsMissing ||
                a[i].Item.IsToken && a[i].Item.AsToken().Text != b[i].Item.AsToken().Text)
                return $"parsed {a[i].Item.Kind()} '{a[i].Item}' vs built {b[i].Item.Kind()} '{b[i].Item}' at {a[i].Item.SpanStart}";
        return a.Count == b.Count ? null : $"{a.Count} vs {b.Count} nodes and tokens";
    }

    static SyntaxTree Parse(string text) => CSharpSyntaxTree.ParseText(text, Compiler.ParseOptions, "Probe0.cs");

    static TransformContext Context(CompilationUnitSyntax root, Gen random)
    {
        var tree = CSharpSyntaxTree.Create(root, Compiler.ParseOptions, "Probe0.cs");
        var model = Compiler.Compile([tree]).GetSemanticModel(tree);
        return new TransformContext((CompilationUnitSyntax)tree.GetRoot(), model, random, next => Context(next, random));
    }
}
